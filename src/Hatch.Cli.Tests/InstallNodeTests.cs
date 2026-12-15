using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>install node@...</c> - Node.js unpacked into the directory Hatch owns, with the vendor's index, checksum
/// list and archive all faked by URL, and a temp directory standing in for the machine's own.
/// </summary>
public sealed class InstallNodeTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-install-node-test-").FullName;
    private readonly Transcript _say = new();
    private readonly List<string> _downloads = [];

    // Newest first, with a prerelease on top, as the vendor lists them.
    private const string Index = """
        [
          {"version":"v27.0.0-alpha.0.1.1","lts":false},
          {"version":"v24.2.0","lts":"Krypton"},
          {"version":"v22.10.0","lts":"Jod"},
          {"version":"v22.9.0","lts":"Jod"},
          {"version":"v22.1.3","lts":"Jod"},
          {"version":"v22.1.0","lts":"Jod"},
          {"version":"v20.5.0","lts":"Iron"}
        ]
        """;

    private string Root => Path.Combine(_temp, "Application Support", "toolchains");

    private string Node => Path.Combine(Root, "node");

    private string Said => string.Join("\n", _say.Said);

    private string Complained => string.Join("\n", _say.Complained);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    /// <summary>A tiny real archive in the shape the vendor's is: one top folder holding the tools.</summary>
    private static byte[] Archive(string version, string os, string arch, string marker)
    {
        var top = $"node-v{version}-{(os == "windows" ? "win" : os == "macos" ? "darwin" : "linux")}-{arch}";
        using var output = new MemoryStream();

        if (os == "windows")
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var (name, text) in new[] { ("node.exe", marker), ("npm.cmd", "npm"), ("npx.cmd", "npx") })
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{top}/{name}").Open());
                writer.Write(text);
            }
        }
        else
        {
            using var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true);
            using var tar = new TarWriter(gzip, leaveOpen: true);
            foreach (var (name, text) in new[] { ("bin/node", marker), ("bin/npm", "npm"), ("bin/npx", "npx") })
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, $"{top}/{name}")
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)),
                });
        }

        return output.ToArray();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>
    /// A command whose network is a dictionary: the index, and per release a checksum list and an archive.
    /// <paramref name="serve"/> changes the archive that is served; the list still vouches for the original
    /// unless <paramref name="vouch"/> says it vouches for what is served.
    /// </summary>
    private InstallCommand Command(
        string os = "linux", string arch = "x64", string setting = "", bool container = false,
        Func<byte[], byte[]>? serve = null, bool vouch = false, string? listedAs = null,
        string? index = Index, bool upperHash = false)
    {
        var files = new Dictionary<string, byte[]>();
        if (index is not null) files[NodeRelease.IndexUrl] = Encoding.UTF8.GetBytes(index);

        foreach (var release in new[] { "22.10.0", "22.1.3", "22.1.0", "22.9.0", "24.2.0", "20.5.0" })
        {
            var name = NodeRelease.ArchiveName(release, os, arch)!;
            var original = Archive(release, os, arch, "node" + release);
            var served = serve is null ? original : serve(original);
            var hash = Sha(vouch ? served : original);

            files[NodeRelease.ReleaseUrl(release) + name] = served;
            files[NodeRelease.ShasumsUrl(release)] = Encoding.UTF8.GetBytes(
                $"{new string('0', 64)}  node-v{release}-other-x64.tar.gz\n{(upperHash ? hash.ToUpperInvariant() : hash)}  {listedAs ?? name}\n");
        }

        return new InstallCommand(_say)
        {
            Root = Root,
            Os = os,
            Arch = arch,
            Fold = name => name == "HATCH_INSTALL" && setting.Length > 0
                ? (setting, Settings.Layer.Environment)
                : (null, Settings.Layer.Unset),
            InContainer = () => container,
            Download = (url, destination, _) =>
            {
                _downloads.Add(url);
                if (!files.TryGetValue(url, out var bytes)) return Task.FromResult<string?>($"{url} answered 404");

                File.WriteAllBytes(destination, bytes);
                return Task.FromResult<string?>(null);
            },
        };
    }

    private string Marker(string os = "linux") =>
        File.ReadAllText(os == "windows" ? Path.Combine(Node, "node.exe") : Path.Combine(Node, "bin", "node"));

    private string Held() => File.ReadAllText(Path.Combine(Node, InstallCommand.NodeVersionFile)).Trim();

    // ---- which release ----

    [Theory]
    [InlineData("node@22", "22.10.0")]
    [InlineData("node@22.1", "22.1.3")]
    [InlineData("node@22.1.0", "22.1.0")]
    public async Task One_two_or_three_components_install_the_latest_of_that_channel_or_that_exact_release(string arg, string release)
    {
        Assert.Equal(0, await Command().RunAsync([arg], default));

        Assert.Equal($"hatch: installed node {release} to {Node}", Said);
        Assert.Equal(release, Held());
        Assert.Equal("node" + release, Marker());
        Assert.True(File.Exists(Path.Combine(Node, "bin", "npm")));
        Assert.True(File.Exists(Path.Combine(Node, "bin", "npx")));
    }

    [Fact]
    public async Task An_exact_release_skips_the_index()
    {
        await Command().RunAsync(["node@22.1.0"], default);

        Assert.DoesNotContain(NodeRelease.IndexUrl, _downloads);
        Assert.Equal(
            [NodeRelease.ShasumsUrl("22.1.0"), NodeRelease.ReleaseUrl("22.1.0") + "node-v22.1.0-linux-x64.tar.gz"], _downloads);
    }

    [Fact]
    public async Task A_bare_node_installs_the_latest_long_term_support_release_and_says_so()
    {
        Assert.Equal(0, await Command().RunAsync(["node"], default));

        Assert.Equal($"hatch: installed node 24.2.0 to {Node} (latest long-term support)", Said);
        Assert.Equal("24.2.0", Held());
    }

    [Fact]
    public async Task A_prerelease_is_never_installed()
    {
        Assert.Equal(1, await Command().RunAsync(["node@27"], default));

        Assert.Equal("hatch: could not install node 27 - nodejs.org lists no release of 27", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task A_release_that_does_not_exist_says_so()
    {
        Assert.Equal(1, await Command().RunAsync(["node@22.7.7"], default));

        Assert.Equal("hatch: could not install node 22.7.7 - no such release: node 22.7.7", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task An_index_that_cannot_be_fetched_is_a_failure()
    {
        Assert.Equal(1, await Command(index: null).RunAsync(["node@22"], default));

        Assert.Contains("answered 404", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task An_index_that_cannot_be_read_is_a_failure()
    {
        Assert.Equal(1, await Command(index: "<html>").RunAsync(["node@22"], default));

        Assert.Contains("the release index from nodejs.org is not readable", Complained);
        Assert.False(Directory.Exists(Root));
    }

    // ---- the checksum ----

    [Fact]
    public async Task A_checksum_that_does_not_match_installs_nothing_and_leaves_no_staging_directory()
    {
        var command = Command(serve: archive => [.. archive, 0]);

        Assert.Equal(1, await command.RunAsync(["node@22.1.0"], default));

        Assert.Contains("does not match the SHA-256 nodejs.org publishes", Complained);
        Assert.False(Directory.Exists(Root));
        Assert.Empty(Toolchain.Directories(Root));
    }

    [Fact]
    public async Task A_bad_checksum_leaves_an_earlier_install_alone()
    {
        await Command().RunAsync(["node@22.1.0"], default);

        Assert.Equal(1, await Command(serve: archive => [.. archive, 0]).RunAsync(["node@20.5.0"], default));

        Assert.Equal("22.1.0", Held());
        Assert.Equal([Node], Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task The_checksum_is_compared_without_regard_to_case()
    {
        Assert.Equal(0, await Command(upperHash: true).RunAsync(["node@22.1.0"], default));
    }

    [Fact]
    public async Task A_platform_the_list_has_no_line_for_is_refused_by_name()
    {
        Assert.Equal(1, await Command(listedAs: "something-else.tar.gz").RunAsync(["node@22.1.0"], default));

        Assert.Equal("hatch: could not install node 22.1.0 - node 22.1.0 has no build for linux on x64", Complained);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task An_architecture_with_no_build_is_refused_by_name_before_any_download()
    {
        Assert.Equal(1, await new InstallCommand(_say) { Root = Root, Os = "linux", Arch = "riscv64", InContainer = () => false }.RunAsync(["node@22"], default));

        Assert.Equal("hatch: could not install node 22 - Node.js has no build for the riscv64 architecture", Complained);
        Assert.False(Directory.Exists(Root));
    }

    // ---- unpacking and swapping ----

    [Fact]
    public async Task An_archive_that_will_not_unpack_keeps_the_previous_node()
    {
        await Command().RunAsync(["node@22.1.0"], default);

        // The checksum list vouches for the garbage, so only the unpack can refuse it.
        var command = Command(serve: _ => Encoding.UTF8.GetBytes("not an archive"), vouch: true);

        Assert.Equal(1, await command.RunAsync(["node@20.5.0"], default));

        Assert.Contains("would not unpack", Complained);
        Assert.Equal("22.1.0", Held());
        Assert.Equal([Node], Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task One_version_lives_in_the_folder_and_a_new_one_replaces_it_whole()
    {
        await Command().RunAsync(["node@22.1.0"], default);
        File.WriteAllText(Path.Combine(Node, "left-over"), "from the old one");

        Assert.Equal(0, await Command().RunAsync(["node@20"], default));

        Assert.Equal("20.5.0", Held());
        Assert.False(File.Exists(Path.Combine(Node, "left-over")));
        Assert.Equal([Node], Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task The_staging_directory_is_gone_after_a_success()
    {
        await Command().RunAsync(["node@22"], default);

        Assert.Equal([Node], Directory.GetFileSystemEntries(Root));
    }

    [Fact]
    public async Task The_new_node_is_found_on_PATH_and_detected_with_no_restart()
    {
        await Command().RunAsync(["node@22.1.0"], default);

        var environment = new Dictionary<string, string?> { ["PATH"] = "/usr/bin" };
        Toolchain.Apply(environment, Root);

        var tools = OperatingSystem.IsWindows() ? Node : Path.Combine(Node, "bin");
        Assert.StartsWith(tools + Path.PathSeparator, environment["PATH"]);
        Assert.Equal("22.1.0", Detect.ParseNode("v22.1.0\n"));
    }

    // ---- already present ----

    [Fact]
    public async Task A_version_already_there_is_not_downloaded_again()
    {
        await Command().RunAsync(["node@22.1.0"], default);
        _downloads.Clear();

        Assert.Equal(0, await Command().RunAsync(["node@22.1.0"], default));

        Assert.Empty(_downloads);
        Assert.EndsWith($"hatch: node 22.1.0 is already in {Node}", Said);
    }

    [Fact]
    public async Task A_channel_whose_latest_is_already_there_fetches_the_index_and_no_archive()
    {
        await Command().RunAsync(["node@22.1"], default);
        _downloads.Clear();

        Assert.Equal(0, await Command().RunAsync(["node@22.1"], default));

        Assert.Equal([NodeRelease.IndexUrl], _downloads);
        Assert.EndsWith($"hatch: node 22.1.3 is already in {Node}", Said);
    }

    [Fact]
    public async Task A_bare_node_already_at_the_latest_long_term_support_says_so()
    {
        await Command().RunAsync(["node"], default);
        _downloads.Clear();

        Assert.Equal(0, await Command().RunAsync(["node"], default));

        Assert.Equal([NodeRelease.IndexUrl], _downloads);
        Assert.EndsWith($"hatch: node 24.2.0 is already in {Node} (latest long-term support)", Said);
    }

    // ---- Windows ----

    [Fact]
    public async Task On_Windows_the_zip_is_chosen_and_node_exe_is_checked_for()
    {
        Assert.Equal(0, await Command(os: "windows").RunAsync(["node@22.1.0"], default));

        Assert.Contains(NodeRelease.ReleaseUrl("22.1.0") + "node-v22.1.0-win-x64.zip", _downloads);
        Assert.Equal("node22.1.0", Marker("windows"));
        Assert.True(File.Exists(Path.Combine(Node, "npm.cmd")));
    }

    // ---- refusals ----

    [Fact]
    public async Task With_installing_off_it_refuses_and_touches_nothing()
    {
        Assert.Equal(1, await Command(setting: "off").RunAsync(["node@22"], default));

        Assert.Contains("installing is off on this machine (HATCH_INSTALL=off)", Complained);
        Assert.Empty(_downloads);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task Inside_a_container_image_it_refuses()
    {
        Assert.Equal(1, await Command(container: true).RunAsync(["node@22"], default));

        Assert.Contains("built from the declaration", Complained);
        Assert.Empty(_downloads);
    }

    [Fact]
    public async Task A_bad_version_is_refused_before_any_download()
    {
        Assert.Equal(1, await Command().RunAsync(["node@twenty"], default));

        Assert.Contains("a version is one to three dotted whole numbers", Complained);
        Assert.Empty(_downloads);
    }
}
