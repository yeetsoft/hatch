using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// <c>hatch install</c>: puts a dependency on this machine, in the directory
/// Hatch owns (<see cref="Toolchain"/>), with no administrator.
/// </summary>
/// <remarks>
/// <para>Reads the machine-bound settings layers and nothing on the board, so it
/// works with nothing configured - the way <see cref="ImageCommand"/> does. Only
<<<<<<< HEAD
/// the .NET SDK and PowerShell have a host recipe so far; the other ids say what to do instead.</para>
=======
/// the .NET SDK and Node.js have a host recipe so far; the other ids say what to do instead.</para>
>>>>>>> refs/remotes/origin/main
///
/// <para>Several SDKs share one folder, so an install never writes into it
/// directly. The installer runs into a staging directory beside it, and only a
/// finished result is merged into <c>dotnet</c> - the <c>sdk</c> directory last,
/// so an <c>sdk/&lt;version&gt;</c> that is there is a whole SDK. A download or
/// unpack that fails is deleted and leaves nothing on <c>PATH</c>.</para>
///
/// <para>Node.js holds one version at a time, so it is unpacked into a staging directory and swapped
/// in for the <c>node</c> folder whole: the old folder is moved aside, the new one moved in, and the
/// old one put back if that second move fails.</para>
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
<<<<<<< HEAD
        "  hatch install pwsh@7            PowerShell 7: the latest stable 7.x release",
        "  hatch install pwsh@7.6          ...the latest 7.6.x, or pwsh@7.6.2 for exactly that",
        "  hatch install pwsh              the latest stable release, whichever it is",
=======
        "  hatch install node@22           Node.js, with npm: the latest 22.x release",
        "  hatch install node@22.1         ...the latest 22.1.x; node@22.1.0 is that exact release",
        "  hatch install node              the latest long-term-support release",
>>>>>>> refs/remotes/origin/main
        "  hatch install dotnet@10 dotnet@8   several, each reported; non-zero if any failed",
        "",
        "  Puts the dependency in the `toolchains` folder beside the per-user file",
        "  `hatch config` writes, one subfolder per id. It needs no administrator. Every",
        "  hatch command puts that folder's tools first on its own PATH, and on the",
        "  PATH of everything it starts, so `hatch queue` advertises what was just",
        "  installed with no restart.",
        "",
<<<<<<< HEAD
        "  Only the .NET SDK and PowerShell have a recipe on this host so far. The SDK",
        "  needs a version: one or two components is a channel and gets its latest, three",
        "  is that exact SDK, which is not downloaded again if the folder already has it.",
        "  Its installer script is downloaded fresh each time from Microsoft. PowerShell",
        "  is the archive for this platform from the PowerShell release feed, checked",
        "  against the sha256 the release publishes and unpacked into the `pwsh` folder;",
        "  its version has one, two or three components, or none for the latest. docker,",
        "  postgres and make say how to install them by hand.",
=======
        "  Only the .NET SDK and Node.js have a recipe on this host so far. The SDK",
        "  needs a version: one or two components is a channel and gets its latest,",
        "  three is that exact SDK, which is not downloaded again if the folder already",
        "  has it. The installer script is downloaded fresh each time from Microsoft.",
        "  Node.js takes the same one, two or three components, from nodejs.org, and",
        "  checks the archive against the published SHA-256 list before unpacking it;",
        "  one version lives in the `node` folder at a time. docker, postgres and make",
        "  say how to install them by hand.",
>>>>>>> refs/remotes/origin/main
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

    /// <summary>The processor architecture in the vendor's words: <c>x64</c>, <c>arm64</c>, or whatever else this is. A seam.</summary>
    public string Arch { get; init; } = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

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

    /// <summary>Whether this host can install <paramref name="id"/> itself - the .NET SDK and Node.js so far.</summary>
    public static bool HasHostRecipe(string id) => id is "dotnet" or "node";

    /// <summary>
    /// What to do by hand for <paramref name="id"/>, as the clause after <c>could not install X - </c>, or null
    /// where this host installs it (see <see cref="HasHostRecipe"/>).
    /// </summary>
    public static string? ManualHint(string id) => id switch
    {
        "docker" => "install Docker Desktop, or Docker with the platform's package manager, by hand",
        "postgres" => "install PostgreSQL with the platform's package manager, or run it in Docker, by hand",
        "make" => "install the platform's build tools, which bring make, by hand",
        "dotnet" or "node" => null,
        _ => "no host recipe yet",
    };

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

<<<<<<< HEAD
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
<<<<<<< HEAD
            case "pwsh":
                return await InstallPwshAsync(name, version, ct);
=======
            case "node":
                return await InstallNodeAsync(name, version, ct);
>>>>>>> refs/remotes/origin/main
            default:
                return (false, Failed("no host recipe yet"));
        }
=======
        if (ManualHint(id) is { } hint) return (false, Failed(hint));

        return id == "node"
            ? await InstallNodeAsync(name, version, ct)
            : await InstallDotnetAsync(name, version, ct);
>>>>>>> refs/remotes/origin/main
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

    /// <summary>The file in a Node.js folder that says which release it holds.</summary>
    public const string NodeVersionFile = ".hatch-version";

    private async Task<(bool Ok, string Line)> InstallNodeAsync(string name, string? version, CancellationToken ct)
    {
        string Failed(string why) => $"hatch: could not install {name} - {why}";

        if (Arch is not ("x64" or "arm64")) return (false, Failed($"Node.js has no build for the {Arch} architecture"));
        if (NodeRelease.ArchiveName("0.0.0", Os, Arch) is null) return (false, Failed($"Node.js has no build for {Os}"));

        var windows = Os == "windows";
        var folder = Toolchain.Folder(Root, "node");
        var rootExisted = Directory.Exists(Root);
        var scratch = Directory.CreateTempSubdirectory("hatch-install-").FullName;
        var staging = Path.Combine(Root, $".staging-node-{Guid.NewGuid():N}");
        var aside = Path.Combine(Root, $".staging-node-old-{Guid.NewGuid():N}");
        var swapped = false;

        try
        {
            string release;
            if (version is not null && NodeRelease.IsExact(version)) release = version;
            else
            {
                var index = Path.Combine(scratch, "index.json");
                if (await Download(NodeRelease.IndexUrl, index, ct) is { } indexProblem) return (false, Failed(indexProblem));

                string? chosen;
                try { chosen = NodeRelease.Choose(File.ReadAllText(index), version); }
                catch (System.Text.Json.JsonException) { return (false, Failed("the release index from nodejs.org is not readable")); }

                if (chosen is null) return (false, Failed($"nodejs.org lists no release of {version}"));
                release = chosen;
            }

            var which = version is null ? " (latest long-term support)" : "";

            if (HeldVersion(folder) == release)
                return (true, $"hatch: node {release} is already in {folder}{which}");

            var shasums = Path.Combine(scratch, "SHASUMS256.txt");
            if (await Download(NodeRelease.ShasumsUrl(release), shasums, ct) is { } shasumsProblem)
                return (false, Failed(shasumsProblem.EndsWith("answered 404") ? $"no such release: node {release}" : shasumsProblem));

            var file = NodeRelease.ArchiveName(release, Os, Arch)!;
            if (NodeRelease.Checksum(File.ReadAllText(shasums), file) is not { } expected)
                return (false, Failed($"node {release} has no build for {Os} on {Arch}"));

            var archive = Path.Combine(scratch, file);
            if (await Download(NodeRelease.ReleaseUrl(release) + file, archive, ct) is { } archiveProblem)
                return (false, Failed(archiveProblem));

            string actual;
            await using (var stream = File.OpenRead(archive))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                return (false, Failed($"{file} does not match the SHA-256 nodejs.org publishes for it, so nothing was unpacked"));

            string unpacked;
            try
            {
                Directory.CreateDirectory(staging);
                if (windows) ZipFile.ExtractToDirectory(archive, staging);
                else
                {
                    await using var compressed = File.OpenRead(archive);
                    await using var tar = new GZipStream(compressed, CompressionMode.Decompress);
                    await TarFile.ExtractToDirectoryAsync(tar, staging, overwriteFiles: false, ct);
                }

                var top = Directory.GetFileSystemEntries(staging);
                if (top.Length != 1 || !Directory.Exists(top[0])) return (false, Failed($"{file} did not unpack to one folder"));

                unpacked = top[0];
                File.WriteAllText(Path.Combine(unpacked, NodeVersionFile), release + "\n");
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return (false, Failed($"{file} would not unpack: {e.Message}"));
            }

            var binary = windows ? Path.Combine(unpacked, "node.exe") : Path.Combine(unpacked, "bin", "node");
            if (!File.Exists(binary)) return (false, Failed($"{file} unpacked with no {Path.GetRelativePath(unpacked, binary)} in it"));

            try
            {
                var held = Directory.Exists(folder);
                if (held) Directory.Move(folder, aside);

                try
                {
                    Directory.Move(unpacked, folder);
                }
                catch
                {
                    if (held) Directory.Move(aside, folder);
                    throw;
                }

                swapped = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return (false, Failed(e.Message));
            }

            return (true, $"hatch: installed node {release} to {folder}{which}");
        }
        finally
        {
            TryDelete(staging);
            // Kept only when the old folder was moved aside and could not be moved back.
            if (swapped || !Directory.Exists(aside) || Directory.Exists(folder)) TryDelete(aside);
            TryDelete(scratch);
            if (!rootExisted && Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any())
                TryDelete(Root);
        }
    }

    /// <summary>The release a Node.js folder says it holds, or null where there is none or it says nothing.</summary>
    private static string? HeldVersion(string folder)
    {
        try
        {
            var path = Path.Combine(folder, NodeVersionFile);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (IOException)
        {
            return null;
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

    /// <summary>Whether this process runs inside a container image - the real answer, from the baked file and the container facts.</summary>
    public static bool InRealContainer() =>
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
