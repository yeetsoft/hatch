using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>install playwright-browsers</c> - <c>npm ci</c> and <c>npx playwright install</c> run inside a checkout,
/// with the checkout, node's own presence and every process run all faked, so nothing real is ever started.
/// </summary>
public sealed class InstallPlaywrightBrowsersTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-install-playwright-test-").FullName;
    private readonly string _checkout;
    private readonly Transcript _say = new();
    private readonly List<(string File, string[] Args, string Directory)> _runs = [];
    private readonly List<string> _reapplied = [];
    private readonly List<string> _downloads = [];

    public InstallPlaywrightBrowsersTests()
    {
        _checkout = Path.Combine(_temp, "checkout");
        Directory.CreateDirectory(_checkout);
    }

    private string Root => Path.Combine(_temp, "Application Support", "toolchains");

    private string Node => Path.Combine(Root, "node");

    private string Said => string.Join("\n", _say.Said);

    private string Complained => string.Join("\n", _say.Complained);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static string? Lockfile(string checkout, bool present) => present ? Touch(Path.Combine(checkout, "package-lock.json")) : null;

    private static string Touch(string path)
    {
        File.WriteAllText(path, "{}");
        return path;
    }

    /// <summary>A command whose checkout, whether node answers, and the result of each child process are all given.</summary>
    private InstallCommand Command(
        string os = "linux", string? checkout = "default", bool nodeOnPath = true,
        ProbeResult? ci = null, ProbeResult? install = null) =>
        new(_say)
        {
            Root = Root,
            Os = os,
            InContainer = () => false,
            CheckoutRoot = () => checkout == "default" ? _checkout : checkout,
            ReapplyToolchain = root => _reapplied.Add(root),
            Download = (url, _, _) =>
            {
                _downloads.Add(url);
                return Task.FromResult<string?>("no network in this test");
            },
            Run = (file, args, directory, _, _) =>
            {
                _runs.Add((file, args, directory));
                return Task.FromResult(file switch
                {
                    "node" or "node.exe" => nodeOnPath ? new ProbeResult(true, 0, "v22.10.0") : new ProbeResult(false, -1, ""),
                    "npm" or "npm.cmd" => ci ?? new ProbeResult(true, 0, "added 1 package"),
                    "npx" or "npx.cmd" => install ?? new ProbeResult(true, 0, "downloaded chromium, firefox, webkit"),
                    _ => throw new InvalidOperationException($"unexpected run: {file}"),
                });
            },
        };

    // ---- the checkout ----

    [Fact]
    public async Task Outside_a_checkout_it_refuses_and_says_it_needs_one()
    {
        Assert.Equal(1, await Command(checkout: null).RunAsync(["playwright-browsers"], default));

        Assert.Equal("hatch: could not install playwright-browsers - needs a checkout, and this is not one", Complained);
        Assert.Empty(_runs);
    }

    // ---- the happy path ----

    [Fact]
    public async Task With_a_lockfile_npm_ci_runs_before_npx_playwright_install_in_the_checkout()
    {
        Lockfile(_checkout, present: true);

        Assert.Equal(0, await Command().RunAsync(["playwright-browsers"], default));

        Assert.Equal($"hatch: installed playwright-browsers in {_checkout}", Said);
        Assert.Equal(
        [
            ("node", _checkout),
            ("npm", _checkout),
            ("npx", _checkout),
        ], _runs.Select(r => (r.File, r.Directory)));
        Assert.Equal(["ci"], _runs[1].Args);
        Assert.Equal(["playwright", "install"], _runs[2].Args);
    }

    [Fact]
    public async Task With_no_lockfile_npm_ci_is_skipped_and_npx_playwright_install_still_runs()
    {
        Assert.Equal(0, await Command().RunAsync(["playwright-browsers"], default));

        Assert.Equal(["node", "npx"], _runs.Select(r => r.File));
    }

    [Fact]
    public async Task On_Windows_the_cmd_shims_are_run()
    {
        Assert.Equal(0, await Command(os: "windows").RunAsync(["playwright-browsers"], default));

        Assert.Equal(["node.exe", "npx.cmd"], _runs.Select(r => r.File));
    }

    // ---- node first ----

    [Fact]
    public async Task Node_missing_installs_it_first_through_its_own_recipe()
    {
        var command = Command(nodeOnPath: false) with
        {
            Download = (url, destination, _) =>
            {
                _downloads.Add(url);
                if (!_nodeFiles.TryGetValue(url, out var bytes)) return Task.FromResult<string?>($"{url} answered 404");

                File.WriteAllBytes(destination, bytes);
                return Task.FromResult<string?>(null);
            },
        };

        Assert.Equal(0, await command.RunAsync(["playwright-browsers"], default));

        Assert.Contains($"hatch: installed node 22.10.0 to {Node} (latest long-term support)", _say.Said);
        Assert.Equal([Root], _reapplied);
        // The probe for node, then npx - npm ci has no lockfile here.
        Assert.Equal(["node", "npx"], _runs.Select(r => r.File));
    }

    [Fact]
    public async Task Node_present_is_not_installed_again()
    {
        Assert.Equal(0, await Command(nodeOnPath: true).RunAsync(["playwright-browsers"], default));

        Assert.Empty(_reapplied);
        Assert.DoesNotContain(_say.Said, line => line.Contains("installed node"));
    }

    [Fact]
    public async Task A_failed_node_install_fails_the_command_and_runs_nothing_else()
    {
        var command = Command(nodeOnPath: false);

        Assert.Equal(1, await command.RunAsync(["playwright-browsers"], default));

        Assert.Equal("hatch: could not install node - no network in this test", Complained);
        Assert.Equal(["node"], _runs.Select(r => r.File));
    }

    // ---- failure ----

    [Fact]
    public async Task A_failed_npm_ci_reports_its_last_line_and_npx_never_runs()
    {
        Lockfile(_checkout, present: true);
        var command = Command(ci: new ProbeResult(true, 1, "npm ERR! code EUSAGE\nnpm ERR! missing script\n"));

        Assert.Equal(1, await command.RunAsync(["playwright-browsers"], default));

        Assert.Equal("hatch: could not install playwright-browsers - npm ERR! missing script", Complained);
        Assert.Equal(["node", "npm"], _runs.Select(r => r.File));
    }

    [Fact]
    public async Task A_failed_npx_playwright_install_reports_its_last_line()
    {
        var command = Command(os: "macos", install: new ProbeResult(true, 1, "Error: spawn ENOENT\n"));

        Assert.Equal(1, await command.RunAsync(["playwright-browsers"], default));

        Assert.Equal("hatch: could not install playwright-browsers - Error: spawn ENOENT", Complained);
    }

    [Theory]
    [InlineData("linux", true)]
    [InlineData("macos", false)]
    [InlineData("windows", false)]
    public async Task On_Linux_a_failed_install_also_says_install_deps_needs_an_administrator(string os, bool mentionsInstallDeps)
    {
        var command = Command(os: os, install: new ProbeResult(true, 1, "Host system is missing dependencies to run browsers.\n"));

        Assert.Equal(1, await command.RunAsync(["playwright-browsers"], default));

        Assert.Equal(mentionsInstallDeps, Complained.Contains("npx playwright install-deps", StringComparison.Ordinal));
        Assert.Equal(mentionsInstallDeps, Complained.Contains("needs an administrator", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_install_that_never_finishes_or_will_not_start_is_a_failure()
    {
        var command = Command(install: new ProbeResult(false, -1, ""));

        Assert.Equal(1, await command.RunAsync(["playwright-browsers"], default));

        Assert.StartsWith(
            "hatch: could not install playwright-browsers - npx playwright install did not finish", Complained);
    }

    // ---- version ----

    [Fact]
    public async Task A_version_is_refused_since_it_comes_from_the_checkouts_own_lockfile()
    {
        Assert.Equal(1, await Command().RunAsync(["playwright-browsers@1.63.0"], default));

        Assert.Equal(
            "hatch: could not install playwright-browsers 1.63.0 - the version comes from the checkout's own package-lock.json, not one given here",
            Complained);
        Assert.Empty(_runs);
    }

    // ---- the node release this test's fake nodejs.org serves, for the "node first" case ----

    private readonly Dictionary<string, byte[]> _nodeFiles = BuildNodeFiles();

    private static Dictionary<string, byte[]> BuildNodeFiles()
    {
        const string release = "22.10.0";
        var files = new Dictionary<string, byte[]>
        {
            [NodeRelease.IndexUrl] = Encoding.UTF8.GetBytes($"[{{\"version\":\"v{release}\",\"lts\":\"Jod\"}}]"),
        };

        var name = NodeRelease.ArchiveName(release, "linux", "x64")!;
        var archive = Archive(release, "linux", "x64");
        files[NodeRelease.ReleaseUrl(release) + name] = archive;
        files[NodeRelease.ShasumsUrl(release)] =
            Encoding.UTF8.GetBytes($"{Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant()}  {name}\n");

        return files;
    }

    /// <summary>A tiny real archive in the shape nodejs.org's is: one top folder holding the tools.</summary>
    private static byte[] Archive(string version, string os, string arch)
    {
        var top = $"node-v{version}-linux-{arch}";
        using var output = new MemoryStream();

        {
            using var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true);
            using var tar = new TarWriter(gzip, leaveOpen: true);
            foreach (var (name, text) in new[] { ("bin/node", "node" + version), ("bin/npm", "npm"), ("bin/npx", "npx") })
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, $"{top}/{name}")
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)),
                });
        }

        return output.ToArray();
    }
}
