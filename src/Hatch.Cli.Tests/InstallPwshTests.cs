using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>install pwsh</c> - PowerShell 7 from the vendor's release feed, with the feed, the hashes file and the
/// archives all faked by URL (a tiny real archive built in memory per platform) and the unpacked
/// <c>pwsh --version</c> faked too. A temp directory stands in for the machine's toolchain directory.
/// </summary>
public sealed class InstallPwshTests : IDisposable
{
    private sealed record Rel(string Tag, bool Draft = false, bool Pre = false, bool NoAssets = false);

    private enum Hashes { Good, Wrong, NoLine, Utf16 }

    private static readonly Rel[] Default =
    [
        new("v7.7.0-preview.1", Pre: true),
        new("v7.7.1", Draft: true),
        new("v7.6.10"),
        new("v7.6.2"),
        new("v7.6.0-rc.1", Pre: true),
        new("v7.5.4"),
        new("v6.2.7"),
    ];

    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-install-pwsh-test-").FullName;
    private readonly Transcript _say = new();
    private readonly List<(string File, string[] Args, IReadOnlyDictionary<string, string?> Environment)> _runs = [];
    private readonly List<string> _downloads = [];
    private readonly Dictionary<string, byte[]> _archives = [];

    private string Root => Path.Combine(_temp, "Application Support", "toolchains");

    private string Pwsh => Path.Combine(Root, "pwsh");

    private string Said => string.Join("\n", _say.Said);

    private string Complained => string.Join("\n", _say.Complained);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static string ArchiveName(string version, string os, string arch) => os switch
    {
        "windows" => $"PowerShell-{version}-win-{arch}.zip",
        "macos" => $"powershell-{version}-osx-{arch}.tar.gz",
        _ => $"powershell-{version}-linux-{arch}.tar.gz",
    };

    private static readonly (string Os, string Arch)[] Platforms =
        [("windows", "x64"), ("windows", "arm64"), ("macos", "x64"), ("macos", "arm64"), ("linux", "x64"), ("linux", "arm64")];

    /// <summary>A real archive of the platform's kind: <c>pwsh</c> (or <c>pwsh.exe</c>) holding the version, and a module file.</summary>
    private byte[] Archive(string name)
    {
        if (_archives.TryGetValue(name, out var held)) return held;

        var version = Regex.Match(name, @"-(\d+\.\d+\.\d+)-").Groups[1].Value;
        var stream = new MemoryStream();

        if (name.EndsWith(".zip"))
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var (entry, content) in new[] { ("pwsh.exe", version), ("Modules/Core/core.psm1", "module") })
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write(content);
            }
        }
        else
        {
            using var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true);
            using var tar = new TarWriter(gzip, leaveOpen: true);
            foreach (var (entry, content) in new[] { ("pwsh", version), ("Modules/Core/core.psm1", "module") })
            {
                // No execute bit on purpose: the install adds it.
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, entry)
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
                    Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                });
            }
        }

        return _archives[name] = stream.ToArray();
    }

    private byte[] HashesFile(Rel release, Hashes mode)
    {
        var version = release.Tag[1..];
        var lines = Platforms
            .Select(p => ArchiveName(version, p.Os, p.Arch))
            .Where(name => mode != Hashes.NoLine || !name.Contains("linux-x64"))
            .Select(name =>
            {
                var hash = Convert.ToHexString(SHA256.HashData(Archive(name)));
                if (mode == Hashes.Wrong) hash = new string('0', hash.Length);
                return mode == Hashes.Utf16 ? $"{hash} *{name}" : $"{hash.ToLowerInvariant()} *{name}";
            });
        var text = string.Join("\r\n", lines) + "\r\n";

        var utf16 = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        return mode == Hashes.Utf16 ? [.. utf16.GetPreamble(), .. utf16.GetBytes(text)] : Encoding.UTF8.GetBytes(text);
    }

    private static string Json(Rel release)
    {
        var version = release.Tag[1..];
        var names = release.NoAssets
            ? []
            : Platforms.Select(p => ArchiveName(version, p.Os, p.Arch)).Append("hashes.sha256").ToArray();

        return JsonSerializer.Serialize(new
        {
            tag_name = release.Tag,
            draft = release.Draft,
            prerelease = release.Pre,
            assets = names.Select(name => new { name, browser_download_url = $"https://example.test/{release.Tag}/{name}" }),
        });
    }

    private InstallCommand Command(
        string os = "linux", string arch = "x64", Rel[]? releases = null, Hashes hashes = Hashes.Good,
        Func<string, ProbeResult?>? version = null, bool musl = false, string? setting = null,
        bool container = false, string? feedProblem = null)
    {
        releases ??= Default;

        return new InstallCommand(_say)
        {
            Root = Root,
            Os = os,
            Arch = arch,
            Musl = () => musl,
            Fold = name => name == "HATCH_INSTALL" && setting is not null
                ? (setting, Settings.Layer.Environment)
                : (null, Settings.Layer.Unset),
            InContainer = () => container,
            Download = (url, destination, _) =>
            {
                _downloads.Add(url);

                if (url == InstallCommand.PwshFeedUrl || url.StartsWith(InstallCommand.PwshTagUrl))
                {
                    if (feedProblem is not null) return Task.FromResult<string?>(feedProblem);

                    if (url == InstallCommand.PwshFeedUrl)
                    {
                        File.WriteAllText(destination, "[" + string.Join(",", releases.Select(Json)) + "]");
                        return Task.FromResult<string?>(null);
                    }

                    var tag = url[InstallCommand.PwshTagUrl.Length..];
                    if (releases.FirstOrDefault(r => r.Tag == tag) is not { } found)
                        return Task.FromResult<string?>($"{url} answered 404");

                    File.WriteAllText(destination, Json(found));
                    return Task.FromResult<string?>(null);
                }

                var parts = url["https://example.test/".Length..].Split('/');
                var release = releases.First(r => r.Tag == parts[0]);
                File.WriteAllBytes(destination, parts[1] == "hashes.sha256" ? HashesFile(release, hashes) : Archive(parts[1]));
                return Task.FromResult<string?>(null);
            },
            Run = (file, args, _, environment, _) =>
            {
                _runs.Add((file, args, environment));

                if (Path.GetFileName(file) is "pwsh" or "pwsh.exe" && args is ["--version"])
                {
                    if (version?.Invoke(file) is { } answer) return Task.FromResult(answer);
                    return Task.FromResult(new ProbeResult(true, 0, $"PowerShell {File.ReadAllText(file)}\n"));
                }

                return Task.FromResult(new ProbeResult(true, 0, ""));
            },
        };
    }

    private static bool Staging(string file) => file.Contains(".staging-pwsh-");

    private string Installed() => File.ReadAllText(Path.Combine(Pwsh, "pwsh"));

    // ---- choosing the release ----

    [Theory]
    [InlineData("pwsh@7", "7.6.10")]
    [InlineData("pwsh@7.6", "7.6.10")]
    [InlineData("pwsh@7.5", "7.5.4")]
    [InlineData("pwsh", "7.6.10")]
    public async Task A_channel_or_a_bare_id_takes_the_highest_stable_release_it_matches_and_says_which(string arg, string chosen)
    {
        Assert.Equal(0, await Command().RunAsync([arg], default));

        // 7.6.10 beats 7.6.2 numerically; the preview, the rc and the draft 7.7.1 are skipped.
        Assert.Equal($"hatch: installed pwsh {chosen} to {Pwsh}", Said);
        Assert.Equal(chosen, Installed());
        Assert.Equal([InstallCommand.PwshFeedUrl], _downloads.Where(url => url.StartsWith("https://api.")));
    }

    [Fact]
    public async Task Three_components_ask_for_that_release_by_tag_and_do_not_list_the_feed()
    {
        Assert.Equal(0, await Command().RunAsync(["pwsh@7.6.2"], default));

        Assert.Equal($"hatch: installed pwsh 7.6.2 to {Pwsh}", Said);
        Assert.Equal("7.6.2", Installed());
        Assert.Equal(InstallCommand.PwshTagUrl + "v7.6.2", _downloads[0]);
        Assert.DoesNotContain(InstallCommand.PwshFeedUrl, _downloads);
    }

    [Fact]
    public async Task A_release_the_feed_does_not_have_is_a_failure_in_one_sentence()
    {
        Assert.Equal(1, await Command().RunAsync(["pwsh@9"], default));
        Assert.Equal("hatch: could not install pwsh 9 - the release feed lists no stable PowerShell 9 release", Complained);

        Assert.Equal(1, await Command().RunAsync(["pwsh@7.9.9"], default));
        Assert.Contains("hatch: could not install pwsh 7.9.9 - PowerShell has no release v7.9.9", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task A_feed_that_cannot_be_read_is_reported_with_the_reason()
    {
        Assert.Equal(1, await Command(feedProblem: "could not download the feed: no network").RunAsync(["pwsh@7"], default));

        Assert.Equal("hatch: could not install pwsh 7 - could not download the feed: no network", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task A_release_without_the_platforms_asset_fails_by_naming_it()
    {
        var command = Command(releases: [new Rel("v7.6.2", NoAssets: true)]);

        Assert.Equal(1, await command.RunAsync(["pwsh@7.6.2"], default));

        Assert.Equal("hatch: could not install pwsh 7.6.2 - release v7.6.2 has no asset powershell-7.6.2-linux-x64.tar.gz", Complained);
    }

    // ---- the hash ----

    [Fact]
    public async Task An_archive_that_matches_no_published_hash_unpacks_nothing_and_names_both_hashes()
    {
        Assert.Equal(1, await Command(hashes: Hashes.Wrong).RunAsync(["pwsh@7"], default));

        Assert.Contains("hatch: could not install pwsh 7 - powershell-7.6.10-linux-x64.tar.gz has sha256 ", Complained);
        Assert.Contains("but the release publishes 000000000000... - nothing was unpacked", Complained);
        Assert.Empty(_runs);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task A_hashes_file_with_no_line_for_the_archive_unpacks_nothing()
    {
        Assert.Equal(1, await Command(hashes: Hashes.NoLine).RunAsync(["pwsh@7"], default));

        Assert.Equal(
            "hatch: could not install pwsh 7 - hashes.sha256 has no line for powershell-7.6.10-linux-x64.tar.gz, so it cannot be checked",
            Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task A_hashes_file_the_vendor_publishes_as_utf16_with_a_byte_order_mark_is_read()
    {
        Assert.Equal(0, await Command(hashes: Hashes.Utf16).RunAsync(["pwsh@7"], default));

        Assert.Equal("7.6.10", Installed());
    }

    // ---- the platform ----

    [Theory]
    [InlineData("windows", "x64", "PowerShell-7.6.10-win-x64.zip")]
    [InlineData("windows", "arm64", "PowerShell-7.6.10-win-arm64.zip")]
    [InlineData("macos", "x64", "powershell-7.6.10-osx-x64.tar.gz")]
    [InlineData("macos", "arm64", "powershell-7.6.10-osx-arm64.tar.gz")]
    [InlineData("linux", "x64", "powershell-7.6.10-linux-x64.tar.gz")]
    [InlineData("linux", "arm64", "powershell-7.6.10-linux-arm64.tar.gz")]
    public async Task Each_platform_and_architecture_gets_its_own_archive_unpacked_whole(string os, string arch, string asset)
    {
        Assert.Equal(0, await Command(os, arch).RunAsync(["pwsh@7"], default));

        Assert.Contains($"https://example.test/v7.6.10/{asset}", _downloads);
        var binary = Path.Combine(Pwsh, os == "windows" ? "pwsh.exe" : "pwsh");
        Assert.Equal("7.6.10", File.ReadAllText(binary));
        Assert.True(File.Exists(Path.Combine(Pwsh, "Modules", "Core", "core.psm1")));
        Assert.Equal([Pwsh], Toolchain.Directories(Root));
    }

    [Fact]
    public async Task On_Unix_the_unpacked_pwsh_is_made_executable()
    {
        if (OperatingSystem.IsWindows()) return;

        await Command().RunAsync(["pwsh@7"], default);

        Assert.True(File.GetUnixFileMode(Path.Combine(Pwsh, "pwsh")).HasFlag(UnixFileMode.UserExecute));
    }

    [Theory]
    [InlineData("linux", "x86")]
    [InlineData("macos", "arm")]
    [InlineData("windows", "x86")]
    public async Task An_architecture_with_no_archive_is_refused_naming_the_platform(string os, string arch)
    {
        Assert.Equal(1, await Command(os, arch).RunAsync(["pwsh@7"], default));

        Assert.Equal($"hatch: could not install pwsh 7 - PowerShell publishes no archive for {os} on {arch}", Complained);
        Assert.Empty(_downloads);
    }

    [Fact]
    public async Task Alpine_is_refused_because_the_archive_needs_glibc()
    {
        Assert.Equal(1, await Command(musl: true).RunAsync(["pwsh@7"], default));

        Assert.Contains("musl, like Alpine", Complained);
        Assert.Empty(_downloads);
    }

    [Fact]
    public async Task On_macOS_the_quarantine_mark_is_cleared_from_what_was_unpacked()
    {
        await Command("macos", "arm64").RunAsync(["pwsh@7"], default);

        var xattr = Assert.Single(_runs, run => run.File == "xattr");
        Assert.Equal(["-dr", "com.apple.quarantine"], xattr.Args[..2]);
        Assert.Contains(".staging-pwsh-", xattr.Args[2]);

        _runs.Clear();
        await Command("linux").RunAsync(["pwsh@7.6.2"], default);
        Assert.DoesNotContain(_runs, run => run.File == "xattr");
    }

    // ---- the skip ----

    [Fact]
    public async Task An_exact_version_already_there_is_not_downloaded_again()
    {
        await Command().RunAsync(["pwsh@7.6.2"], default);
        _downloads.Clear();

        Assert.Equal(0, await Command().RunAsync(["pwsh@7.6.2"], default));

        Assert.Empty(_downloads);
        Assert.EndsWith($"hatch: pwsh 7.6.2 is already in {Pwsh}", Said);
    }

    [Fact]
    public async Task A_channel_already_there_reads_the_feed_and_skips_only_the_archive()
    {
        await Command().RunAsync(["pwsh@7"], default);
        _downloads.Clear();

        Assert.Equal(0, await Command().RunAsync(["pwsh@7"], default));

        Assert.Equal([InstallCommand.PwshFeedUrl], _downloads);
        Assert.EndsWith($"hatch: pwsh 7.6.10 is already in {Pwsh}", Said);
    }

    [Fact]
    public async Task An_older_install_is_replaced_by_the_newer_release_of_the_channel()
    {
        await Command().RunAsync(["pwsh@7.6.2"], default);

        Assert.Equal(0, await Command().RunAsync(["pwsh@7"], default));

        Assert.Equal("7.6.10", Installed());
        Assert.Equal([Pwsh], Directory.GetFileSystemEntries(Root));
    }

    // ---- failure leaves things as they were ----

    [Fact]
    public async Task A_pwsh_that_will_not_run_reports_its_last_line_and_leaves_an_earlier_install_alone()
    {
        await Command().RunAsync(["pwsh@7.5.4"], default);

        var command = Command(version: file => Staging(file) ? new ProbeResult(true, 134, "starting\nbad ELF interpreter\n") : null);
        Assert.Equal(1, await command.RunAsync(["pwsh@7.6.10"], default));

        Assert.Equal("hatch: could not install pwsh 7.6.10 - bad ELF interpreter", Complained);
        Assert.Equal("7.5.4", Installed());
        Assert.Equal([Pwsh], Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task A_pwsh_that_cannot_find_ICU_is_told_to_install_libicu()
    {
        var command = Command(version: _ => new ProbeResult(true, 134,
            "Couldn't find a valid ICU package installed on the system.\nSet the configuration flag System.Globalization.Invariant"));

        Assert.Equal(1, await command.RunAsync(["pwsh@7"], default));

        Assert.EndsWith("- install libicu", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task A_swap_that_fails_puts_the_earlier_install_back_and_leaves_no_directory_behind()
    {
        await Command().RunAsync(["pwsh@7.5.4"], default);

        // The unpacked folder vanishes after it was checked, so moving it into place throws.
        var command = Command(version: file =>
        {
            if (!Staging(file)) return null;

            var answer = new ProbeResult(true, 0, $"PowerShell {File.ReadAllText(file)}");
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
            return answer;
        });
        Assert.Equal(1, await command.RunAsync(["pwsh@7.6.10"], default));

        Assert.StartsWith("hatch: could not install pwsh 7.6.10 - ", Complained);
        Assert.Equal("7.5.4", Installed());
        Assert.Equal([Pwsh], Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task No_staging_or_old_directory_is_left_after_a_success()
    {
        await Command().RunAsync(["pwsh@7.5.4"], default);
        await Command().RunAsync(["pwsh@7"], default);

        Assert.Equal([Pwsh], Directory.GetFileSystemEntries(Root));
    }

    // ---- the environment ----

    [Fact]
    public async Task Pwsh_runs_with_telemetry_and_update_checks_off_and_never_with_invariant_globalization()
    {
        await Command().RunAsync(["pwsh@7"], default);
        await Command().RunAsync(["pwsh@7"], default);

        Assert.NotEmpty(_runs);
        foreach (var (_, _, environment) in _runs)
        {
            Assert.False(environment.ContainsKey("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"));
            Assert.Equal("1", environment["POWERSHELL_TELEMETRY_OPTOUT"]);
            Assert.Equal("Off", environment["POWERSHELL_UPDATECHECK"]);
        }
    }

    // ---- the refusals HA-3176 made ----

    [Fact]
    public async Task With_installing_off_or_inside_a_container_pwsh_is_refused_and_nothing_is_fetched()
    {
        Assert.Equal(1, await Command(setting: "off").RunAsync(["pwsh@7"], default));
        Assert.Contains("installing is off on this machine (HATCH_INSTALL=off)", Complained);

        Assert.Equal(1, await Command(container: true).RunAsync(["pwsh@7"], default));
        Assert.Contains("built from the declaration", Complained);

        Assert.Empty(_downloads);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task Pwsh_and_an_unknown_id_together_are_each_reported()
    {
        var command = Command(setting: "on");
        Assert.Equal(1, await command.RunAsync(["pwsh@7.6.2", "ruby"], default));

        Assert.Equal($"hatch: installed pwsh 7.6.2 to {Pwsh}", Said);
        Assert.Contains("hatch: could not install ruby - ", Complained);
    }
}
