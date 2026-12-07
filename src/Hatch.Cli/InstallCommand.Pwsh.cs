using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// The PowerShell 7 recipe of <see cref="InstallCommand"/>: the release archive for this platform, chosen from
/// the vendor's own release feed, checked against the hash the release publishes, and unpacked into the
/// toolchain directory's <c>pwsh</c> folder.
/// </summary>
/// <remarks>
/// <para>PowerShell ships as an archive per platform, so nothing here needs a package manager or an
/// administrator, and nothing shells out to <c>tar</c> or <c>unzip</c>. The archive is unpacked into a staging
/// directory and only a copy that runs (<c>pwsh --version</c>) replaces the folder - the old one is moved
/// aside first and put back if the swap fails.</para>
/// </remarks>
public sealed partial record InstallCommand
{
    /// <summary>The vendor's release list - the first hundred are far more than every stable 7.x.</summary>
    public const string PwshFeedUrl = "https://api.github.com/repos/PowerShell/PowerShell/releases?per_page=100";

    /// <summary>One release by tag, to which <c>v&lt;version&gt;</c> is appended.</summary>
    public const string PwshTagUrl = "https://api.github.com/repos/PowerShell/PowerShell/releases/tags/";

    /// <summary>The file a release publishes its archives' sha256 hashes in.</summary>
    public const string PwshHashesAsset = "hashes.sha256";

    /// <summary><c>x64</c> or <c>arm64</c> - the others have no PowerShell archive. A seam.</summary>
    public string Arch { get; init; } = CurrentArch();

    /// <summary>Whether this Linux is built on musl (Alpine), which PowerShell's archive does not run on. A seam.</summary>
    public Func<bool> Musl { get; init; } = () => File.Exists("/etc/alpine-release");

    // Never DOTNET_SYSTEM_GLOBALIZATION_INVARIANT: the image recipe sets it for pwsh alone, through a wrapper,
    // and `pwsh.check` fails an image where it leaks.
    private static readonly IReadOnlyDictionary<string, string?> PwshEnvironment = new Dictionary<string, string?>
    {
        ["DOTNET_NOLOGO"] = "1",
        ["POWERSHELL_TELEMETRY_OPTOUT"] = "1",
        ["POWERSHELL_UPDATECHECK"] = "Off",
    };

    private static readonly Regex StableTag = new(@"^v(\d+)\.(\d+)\.(\d+)$", RegexOptions.Compiled);

    private string PwshFile => Os == "windows" ? "pwsh.exe" : "pwsh";

    private static string CurrentArch() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        var other => other.ToString().ToLowerInvariant(),
    };

    private sealed record PwshRelease(string Version, IReadOnlyDictionary<string, string> Assets);

    private async Task<(bool Ok, string Line)> InstallPwshAsync(string name, string? version, CancellationToken ct)
    {
        string Failed(string why) => $"hatch: could not install {name} - {why}";

        var windows = Os == "windows";
        var folder = Toolchain.Folder(Root, "pwsh");
        var exact = version is not null && version.Split('.').Length == 3;

        if (Os == "linux" && Musl())
            return (false, Failed("PowerShell's archive does not run on Linux built on musl, like Alpine - use a glibc distribution"));
        if (Arch is not ("x64" or "arm64") || Os is not ("windows" or "macos" or "linux"))
            return (false, Failed($"PowerShell publishes no archive for {Os} on {Arch}"));

        // An exact version that is already there needs no network at all.
        if (exact && DependencyVersion.Matches(version, await InstalledPwshAsync(folder, ct)))
            return (true, AlreadyThere(version!, folder));

        var rootExisted = Directory.Exists(Root);
        var staging = Path.Combine(Root, $".staging-pwsh-{Guid.NewGuid():N}");
        var old = Path.Combine(Root, $".old-pwsh-{Guid.NewGuid():N}");
        var scratch = Directory.CreateTempSubdirectory("hatch-install-").FullName;

        try
        {
            var feed = Path.Combine(scratch, "release-feed.json");
            if (await Download(exact ? PwshTagUrl + "v" + version : PwshFeedUrl, feed, ct) is { } feedProblem)
                return (false, Failed(exact && feedProblem.Contains(" answered 404")
                    ? $"PowerShell has no release v{version}"
                    : feedProblem));

            var release = ChoosePwshRelease(feed, version, out var releaseProblem);
            if (release is null) return (false, Failed(releaseProblem!));

            // A channel learns its release from the feed; if that is already here, only the archive is skipped.
            if (!exact && DependencyVersion.Matches(release.Version, await InstalledPwshAsync(folder, ct)))
                return (true, AlreadyThere(release.Version, folder));

            var archive = windows
                ? $"PowerShell-{release.Version}-win-{Arch}.zip"
                : $"powershell-{release.Version}-{(Os == "macos" ? "osx" : "linux")}-{Arch}.tar.gz";

            if (!release.Assets.TryGetValue(archive, out var archiveUrl))
                return (false, Failed($"release v{release.Version} has no asset {archive}"));
            if (!release.Assets.TryGetValue(PwshHashesAsset, out var hashesUrl))
                return (false, Failed($"release v{release.Version} has no asset {PwshHashesAsset}"));

            var hashes = Path.Combine(scratch, PwshHashesAsset);
            if (await Download(hashesUrl, hashes, ct) is { } hashesProblem) return (false, Failed(hashesProblem));

            // File.ReadAllText honours a byte-order mark: 7.6.10 publishes the file as UTF-16.
            var expected = HashFor(File.ReadAllText(hashes), archive);
            if (expected is null)
                return (false, Failed($"{PwshHashesAsset} has no line for {archive}, so it cannot be checked"));

            var file = Path.Combine(scratch, archive);
            if (await Download(archiveUrl, file, ct) is { } archiveProblem) return (false, Failed(archiveProblem));

            string actual;
            await using (var stream = File.OpenRead(file))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));

            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                return (false, Failed(
                    $"{archive} has sha256 {Short(actual)}... but the release publishes {Short(expected)}... - nothing was unpacked"));

            Directory.CreateDirectory(staging);
            try
            {
                if (windows) ZipFile.ExtractToDirectory(file, staging);
                else
                {
                    await using var archiveStream = File.OpenRead(file);
                    await using var gzip = new GZipStream(archiveStream, CompressionMode.Decompress);
                    await TarFile.ExtractToDirectoryAsync(gzip, staging, overwriteFiles: true, ct);
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return (false, Failed($"could not unpack {archive}: {e.Message}"));
            }

            var home = PwshHome(staging);
            if (home is null) return (false, Failed($"{archive} unpacked with no {PwshFile} in it"));

            var binary = Path.Combine(home, PwshFile);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(
                    binary,
                    File.GetUnixFileMode(binary) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);

            // Bytes HttpClient fetched carry no quarantine mark; this keeps a mirror or a copied archive from bringing one back.
            if (Os == "macos")
                await Run("xattr", ["-dr", "com.apple.quarantine", home], scratch, new Dictionary<string, string?>(), ct);

            var ran = await Run(binary, ["--version"], scratch, PwshEnvironment, ct);
            if (!ran.Completed)
                return (false, Failed($"the unpacked {PwshFile} did not finish within {InstallTimeout.TotalMinutes:0} minutes, or would not start"));
            if (ran.ExitCode != 0)
            {
                var why = LastLine(ran.Output) ?? $"{PwshFile} exited with code {ran.ExitCode}";
                if (ran.Output.Contains("ICU", StringComparison.OrdinalIgnoreCase)) why += " - install libicu";
                return (false, Failed(why));
            }

            var moved = false;
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Move(folder, old);
                    moved = true;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return (false, Failed(windows ? $"{e.Message} - close any running pwsh and try again" : e.Message));
            }

            try
            {
                Directory.Move(home, folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!moved) return (false, Failed(e.Message));

                try
                {
                    Directory.Move(old, folder);
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    return (false, Failed($"{e.Message} - the earlier install is in {old}"));
                }

                return (false, Failed(e.Message));
            }

            TryDelete(old);
            return (true, $"hatch: installed pwsh {release.Version} to {folder}");
        }
        finally
        {
            TryDelete(staging);
            TryDelete(scratch);
            if (!rootExisted && Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any())
                TryDelete(Root);
        }
    }

    private static string AlreadyThere(string version, string folder) => $"hatch: pwsh {version} is already in {folder}";

    /// <summary>The version the <c>pwsh</c> in <paramref name="folder"/> reports, or null when there is none or it will not run.</summary>
    private async Task<string?> InstalledPwshAsync(string folder, CancellationToken ct)
    {
        var binary = Path.Combine(folder, PwshFile);
        if (!File.Exists(binary)) return null;

        var ran = await Run(binary, ["--version"], folder, PwshEnvironment, ct);
        return ran is { Completed: true, ExitCode: 0 } ? Detect.ParsePwsh(ran.Output) : null;
    }

    /// <summary>
    /// The highest stable release of <paramref name="feed"/> (a list, or one release) that
    /// <paramref name="version"/> asks for - a bare request takes the highest of all.
    /// Null, with the sentence saying why, when there is none.
    /// </summary>
    private static PwshRelease? ChoosePwshRelease(string feed, string? version, out string? problem)
    {
        problem = null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(feed));
            var items = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : [document.RootElement];

            PwshRelease? best = null;
            (int, int, int) bestKey = default;

            foreach (var item in items)
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (Flag(item, "draft") || Flag(item, "prerelease")) continue;
                if (!item.TryGetProperty("tag_name", out var tagElement) || tagElement.GetString() is not { } tag) continue;
                if (StableTag.Match(tag) is not { Success: true } match) continue;

                var number = tag[1..];
                if (!DependencyVersion.Matches(version, number)) continue;

                var key = (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value));
                if (best is not null && key.CompareTo(bestKey) <= 0) continue;

                var assets = new Dictionary<string, string>(StringComparer.Ordinal);
                if (item.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var asset in list.EnumerateArray())
                        if (asset.TryGetProperty("name", out var assetName) && assetName.GetString() is { } assetNameText
                            && asset.TryGetProperty("browser_download_url", out var url) && url.GetString() is { } urlText)
                            assets[assetNameText] = urlText;

                best = new PwshRelease(number, assets);
                bestKey = key;
            }

            if (best is null)
                problem = version is null
                    ? "the release feed lists no stable PowerShell release"
                    : $"the release feed lists no stable PowerShell {version} release";

            return best;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            problem = "the release feed was not the JSON this expects";
            return null;
        }
    }

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>The hash <c>hashes.sha256</c> gives for <paramref name="asset"/>: lines of <c>&lt;hex&gt; *&lt;name&gt;</c>.</summary>
    private static string? HashFor(string text, string asset)
    {
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 2) continue;

            var name = parts[1].TrimStart('*').Trim();
            if (string.Equals(name, asset, StringComparison.OrdinalIgnoreCase) && parts[0].All(char.IsAsciiHexDigit))
                return parts[0];
        }

        return null;
    }

    private static string Short(string hash) => hash.Length > 12 ? hash[..12].ToLowerInvariant() : hash.ToLowerInvariant();

    /// <summary>The directory holding <c>pwsh</c> in an unpacked archive: its top, or its one folder.</summary>
    private string? PwshHome(string staging)
    {
        if (File.Exists(Path.Combine(staging, PwshFile))) return staging;

        var folders = Directory.GetDirectories(staging);
        return folders.Length == 1 && File.Exists(Path.Combine(folders[0], PwshFile)) ? folders[0] : null;
    }
}
