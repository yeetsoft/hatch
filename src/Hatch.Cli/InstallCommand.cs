using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch install</c>: puts a dependency on this machine, in the directory
/// Hatch owns (<see cref="Toolchain"/>), with no administrator.
/// </summary>
/// <remarks>
/// <para>Reads the machine-bound settings layers and nothing on the board, so it
/// works with nothing configured - the way <see cref="ImageCommand"/> does. Only
/// the .NET SDK and PowerShell have a host recipe so far; the other ids say what to do instead.</para>
///
/// <para>Several SDKs share one folder, so an install never writes into it
/// directly. The installer runs into a staging directory beside it, and only a
/// finished result is merged into <c>dotnet</c> - the <c>sdk</c> directory last,
/// so an <c>sdk/&lt;version&gt;</c> that is there is a whole SDK. A download or
/// unpack that fails is deleted and leaves nothing on <c>PATH</c>.</para>
/// </remarks>
public sealed partial record InstallCommand(Terminal Say)
{
    /// <summary>Microsoft's installer for macOS and Linux - the address the image recipe uses.</summary>
    public const string DotnetScriptUrl = "https://dot.net/v1/dotnet-install.sh";

    /// <summary>Microsoft's installer for Windows PowerShell, beside the one above.</summary>
    public const string DotnetPowerShellScriptUrl = "https://dot.net/v1/dotnet-install.ps1";

    /// <summary>How long an installer gets before its whole process tree is killed.</summary>
    public static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(15);

    public static readonly string[] InstallUsage =
    [
        "usage: hatch install <id>[@<version>]...",
        "",
        "  hatch install dotnet@10.0.100   the .NET SDK, that exact version",
        "  hatch install dotnet@10         ...the latest SDK of a channel: 10, or 10.0",
        "  hatch install pwsh@7            PowerShell 7: the latest stable 7.x release",
        "  hatch install pwsh@7.6          ...the latest 7.6.x, or pwsh@7.6.2 for exactly that",
        "  hatch install pwsh              the latest stable release, whichever it is",
        "  hatch install dotnet@10 dotnet@8   several, each reported; non-zero if any failed",
        "",
        "  Puts the dependency in the `toolchains` folder beside the per-user file",
        "  `hatch config` writes, one subfolder per id. It needs no administrator. Every",
        "  hatch command puts that folder's tools first on its own PATH, and on the",
        "  PATH of everything it starts, so `hatch queue` advertises what was just",
        "  installed with no restart.",
        "",
        "  Only the .NET SDK and PowerShell have a recipe on this host so far. The SDK",
        "  needs a version: one or two components is a channel and gets its latest, three",
        "  is that exact SDK, which is not downloaded again if the folder already has it.",
        "  Its installer script is downloaded fresh each time from Microsoft. PowerShell",
        "  is the archive for this platform from the PowerShell release feed, checked",
        "  against the sha256 the release publishes and unpacked into the `pwsh` folder;",
        "  its version has one, two or three components, or none for the latest. docker,",
        "  postgres and make say how to install them by hand.",
        "",
        "  Refused where HATCH_INSTALL is off (`hatch config --install on|off`), and",
        "  inside a container image, which is built from its declaration instead -",
        "  see `hatch image`.",
    ];

    /// <summary>The machine-bound settings, folded highest layer first - what <see cref="Settings.Layers"/> returns.</summary>
    public Func<string, (string? Value, Settings.Layer From)> Fold { get; init; } =
        _ => (null, Settings.Layer.Unset);

    /// <summary>The toolchain directory. A seam, so a test never touches the machine's own.</summary>
    public string Root { get; init; } = Toolchain.Root();

    /// <summary><c>windows</c>, <c>macos</c> or <c>linux</c>. A seam.</summary>
    public string Os { get; init; } = Detect.CurrentOs();

    /// <summary>Whether this process runs inside a container image. A seam.</summary>
    public Func<bool> InContainer { get; init; } = InRealContainer;

    /// <summary>
    /// Fetches a URL to a file, answering null or the sentence saying why it could not. A seam, because a
    /// test has no network and must not need one.
    /// </summary>
    public Func<string, string, CancellationToken, Task<string?>> Download { get; init; } = DownloadAsync;

    /// <summary>
    /// Runs an installer: the file, its arguments, the directory to run in and the variables to set over the
    /// inherited ones. A seam, because a test has no installer to run.
    /// </summary>
    public Func<string, string[], string, IReadOnlyDictionary<string, string?>, CancellationToken, Task<ProbeResult>> Run { get; init; } =
        (file, args, directory, environment, ct) => Detect.ProbeIn(file, args, InstallTimeout, ct, directory, environment);

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(Say, InstallUsage);
        if (args.Length == 0 || args.Any(arg => arg.StartsWith('-')))
            return Usage.Refuse(Say, "install takes one or more dependencies, like dotnet@10.0.100", InstallUsage);

        var (raw, _) = Fold("HATCH_INSTALL");
        if (Settings.ParseInstall(raw, out var off) is { } sentence)
        {
            Say.Complain($"""
                hatch: HATCH_INSTALL - {sentence}

                  Fix it with `hatch config --install on|off`, or change the exported variable.
                """);
            return 1;
        }

        if (off)
        {
            Say.Complain("hatch: installing is off on this machine (HATCH_INSTALL=off) - `hatch config --install on` turns it back on.");
            return 1;
        }

        if (InContainer())
        {
            Say.Complain(
                "hatch: this runner is inside a container image, which is built from the declaration - " +
                "add the dependency to .hatch/dependencies.json and rebuild it with `hatch image build`.");
            return 1;
        }

        var failed = false;
        foreach (var arg in args)
        {
            var (ok, line) = await InstallOneAsync(arg, ct);
            if (ok) Say.Line(line);
            else
            {
                Say.Complain(line);
                failed = true;
            }
        }

        return failed ? 1 : 0;
    }

    /// <summary>One dependency, <c>id@version</c>: whether it was put on this machine and the sentence saying so.</summary>
    internal async Task<(bool Ok, string Line)> InstallOneAsync(string arg, CancellationToken ct)
    {
        var at = arg.IndexOf('@');
        var id = at < 0 ? arg : arg[..at];
        var version = at < 0 ? null : arg[(at + 1)..];

        var name = version is null ? id : $"{id} {version}";
        string Failed(string why) => $"hatch: could not install {name} - {why}";

        if (Dependencies.Default.IdProblem(id) is { } idProblem) return (false, Failed(idProblem));
        if (DependencyVersion.Problem(version) is { } versionProblem) return (false, Failed(versionProblem));

        switch (id)
        {
            case "docker":
                return (false, Failed("install Docker Desktop, or Docker with the platform's package manager, by hand"));
            case "postgres":
                return (false, Failed("install PostgreSQL with the platform's package manager, or run it in Docker, by hand"));
            case "make":
                return (false, Failed("install the platform's build tools, which bring make, by hand"));
            case "dotnet":
                return await InstallDotnetAsync(name, version, ct);
            case "pwsh":
                return await InstallPwshAsync(name, version, ct);
            default:
                return (false, Failed("no host recipe yet"));
        }
    }

    private async Task<(bool Ok, string Line)> InstallDotnetAsync(string name, string? version, CancellationToken ct)
    {
        string Failed(string why) => $"hatch: could not install {name} - {why}";

        if (version is null)
            return (false, Failed("a version is needed, like dotnet@10 for the latest 10.0 SDK or dotnet@10.0.100 for that one"));

        var exact = version.Split('.').Length == 3;
        var folder = Toolchain.Folder(Root, "dotnet");

        if (exact && Directory.Exists(Path.Combine(folder, "sdk", version)))
            return (true, $"hatch: dotnet {version} is already in {folder}");

        var rootExisted = Directory.Exists(Root);
        var folderExisted = Directory.Exists(folder);
        var staging = Path.Combine(Root, $".staging-dotnet-{Guid.NewGuid():N}");
        var scratch = Directory.CreateTempSubdirectory("hatch-install-").FullName;

        try
        {
            var windows = Os == "windows";
            var script = Path.Combine(scratch, windows ? "dotnet-install.ps1" : "dotnet-install.sh");

            if (await Download(windows ? DotnetPowerShellScriptUrl : DotnetScriptUrl, script, ct) is { } downloadProblem)
                return (false, Failed(downloadProblem));

            Directory.CreateDirectory(staging);

            // A channel for a major or major.minor, an exact version for three
            // components - the rule src/Hatch.Contracts/recipes/dotnet.Dockerfile holds.
            var channel = exact ? version : version.Contains('.') ? version : $"{version}.0";
            var (file, arguments) = windows
                ?
                (Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                    new[]
                    {
                        "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
                        exact ? "-Version" : "-Channel", channel, "-InstallDir", staging, "-NoPath",
                    })
                : ("bash",
                    new[]
                    {
                        script, exact ? "--version" : "--channel", channel, "--install-dir", staging, "--no-path",
                    });

            var environment = new Dictionary<string, string?>
            {
                ["DOTNET_NOLOGO"] = "1",
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            };

            var ran = await Run(file, arguments, scratch, environment, ct);
            if (!ran.Completed)
                return (false, Failed($"the installer did not finish within {InstallTimeout.TotalMinutes:0} minutes, or would not start"));
            if (ran.ExitCode != 0)
                return (false, Failed(LastLine(ran.Output) ?? $"the installer exited with code {ran.ExitCode}"));

            var installed = NewestSdk(staging);
            if (installed is null) return (false, Failed("the installer finished but left no SDK"));

            // The newest SDK's muxer runs every older one, so only a newest-or-equal install replaces it.
            var held = NewestSdk(folder);
            var replaceMuxer = held is null || string.CompareOrdinal(VersionKey(installed), VersionKey(held)) >= 0;

            try
            {
                Merge(staging, folder, topLevel: true, replaceMuxer);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!folderExisted) TryDelete(folder);
                return (false, Failed(e.Message));
            }

            return (true, $"hatch: installed dotnet {installed} to {folder}");
        }
        finally
        {
            TryDelete(staging);
            TryDelete(scratch);
            if (!rootExisted && Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any())
                TryDelete(Root);
        }
    }

    /// <summary>The newest SDK version directory an installer left under <paramref name="staging"/>, or null.</summary>
    private static string? NewestSdk(string staging)
    {
        var sdk = Path.Combine(staging, "sdk");
        if (!Directory.Exists(sdk)) return null;

        return Directory.EnumerateDirectories(sdk)
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderByDescending(name => VersionKey(name), StringComparer.Ordinal)
            .FirstOrDefault();
    }

    // Digit runs padded so "10.0.100" sorts above "9.0.300" and a prerelease below its release.
    private static string VersionKey(string name) =>
        string.Join('.', name.Split('.').Select(part => part.Length > 0 && part.All(char.IsAsciiDigit) ? part.PadLeft(9, '0') : "0" + part));

    /// <summary>
    /// <paramref name="source"/> moved into <paramref name="destination"/>: an entry the destination does
    /// not have is moved, a directory it has is merged into, and a file it has is kept - except the
    /// <c>dotnet</c> muxer at the top, which is replaced with the one just installed when
    /// <paramref name="replaceMuxer"/> says this is the newest SDK, since the newest host runs every older one. <c>sdk</c> goes last, so a version directory that is there
    /// was moved whole.
    /// </summary>
    private static void Merge(string source, string destination, bool topLevel, bool replaceMuxer = false)
    {
        Directory.CreateDirectory(destination);

        var entries = Directory.EnumerateFileSystemEntries(source)
            .OrderBy(entry => topLevel && Path.GetFileName(entry) == "sdk" ? 1 : 0)
            .ThenBy(entry => entry, StringComparer.Ordinal)
            .ToArray();

        foreach (var entry in entries)
        {
            var name = Path.GetFileName(entry);
            var target = Path.Combine(destination, name);

            if (Directory.Exists(entry))
            {
                if (Directory.Exists(target)) Merge(entry, target, topLevel: false);
                else Directory.Move(entry, target);
            }
            else if (!File.Exists(target)) File.Move(entry, target);
            else if (topLevel && replaceMuxer && name is "dotnet" or "dotnet.exe") File.Move(entry, target, overwrite: true);
        }
    }

    private static string? LastLine(string output) =>
        output.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0);

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What is left is a staging directory nothing reads; the next install makes its own.
        }
    }

    internal static bool InRealContainer() =>
        File.Exists(ImageCommand.BakedPath)
        || MachineFacts.InContainer(File.Exists, path =>
        {
            try { return File.ReadAllText(path); }
            catch { return null; }
        });

    private static async Task<string?> DownloadAsync(string url, string destination, CancellationToken ct)
    {
        try
        {
            // The PowerShell archive is about 70 MB. GitHub answers 403 to a request with no User-Agent,
            // and the name is generic: no person, no host.
            using var client = new HttpClient { Timeout = InstallTimeout };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("hatch-install");
            if (new Uri(url).Host == "api.github.com")
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return $"{url} answered {(int)response.StatusCode}";

            await using var file = File.Create(destination);
            await response.Content.CopyToAsync(file, ct);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException && !ct.IsCancellationRequested)
        {
            return $"could not download {url}: {e.Message}";
        }
    }
}
