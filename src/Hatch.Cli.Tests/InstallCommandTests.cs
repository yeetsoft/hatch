namespace Hatch.Cli.Tests;

/// <summary>
/// <c>install</c> - a .NET SDK put in the directory Hatch owns, with the download and
/// the installer both faked and a temp directory standing in for the machine's own.
/// </summary>
public sealed class InstallCommandTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-install-test-").FullName;
    private readonly Transcript _say = new();
    private readonly List<(string File, string[] Args, IReadOnlyDictionary<string, string?> Environment)> _runs = [];
    private readonly List<string> _downloads = [];

    private string Root => Path.Combine(_temp, "Application Support", "toolchains");

    private string Dotnet => Path.Combine(Root, "dotnet");

    private string Said => string.Join("\n", _say.Said);

    private string Complained => string.Join("\n", _say.Complained);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    /// <summary>What an installer leaves in its install directory: a muxer, a host and one SDK.</summary>
    private static void Lay(string installDir, string sdk, string muxer = "muxer")
    {
        Directory.CreateDirectory(Path.Combine(installDir, "sdk", sdk));
        File.WriteAllText(Path.Combine(installDir, "sdk", sdk, "dotnet.dll"), sdk);
        Directory.CreateDirectory(Path.Combine(installDir, "host", "fxr", sdk));
        File.WriteAllText(Path.Combine(installDir, "dotnet"), muxer);
    }

    private static string After(string[] args, string flag) => args[Array.IndexOf(args, flag) + 1];

    private InstallCommand Command(
        string? setting = null, bool container = false, string os = "linux", string channelSdk = "10.0.103",
        Func<string[], ProbeResult>? runs = null, string? downloadProblem = null) =>
        new(_say)
        {
            Root = Root,
            Os = os,
            Fold = name => name == "HATCH_INSTALL" && setting is not null
                ? (setting, Settings.Layer.Environment)
                : (null, Settings.Layer.Unset),
            InContainer = () => container,
            Download = (url, destination, _) =>
            {
                _downloads.Add(url);
                if (downloadProblem is not null) return Task.FromResult<string?>(downloadProblem);

                File.WriteAllText(destination, "# the script");
                return Task.FromResult<string?>(null);
            },
            Run = (file, args, _, environment, _) =>
            {
                _runs.Add((file, args, environment));
                if (runs is not null) return Task.FromResult(runs(args));

                var install = After(args, os == "windows" ? "-InstallDir" : "--install-dir");
                var exact = args.Contains(os == "windows" ? "-Version" : "--version");
                Lay(install, exact ? After(args, os == "windows" ? "-Version" : "--version") : channelSdk);
                return Task.FromResult(new ProbeResult(true, 0, "installed"));
            },
        };

    // ---- the happy path ----

    [Fact]
    public async Task An_exact_version_is_installed_into_the_toolchain_directory_and_reported()
    {
        Assert.Equal(0, await Command().RunAsync(["dotnet@10.0.100"], default));

        Assert.Equal($"hatch: installed dotnet 10.0.100 to {Dotnet}", Said);
        Assert.True(Directory.Exists(Path.Combine(Dotnet, "sdk", "10.0.100")));
        Assert.True(File.Exists(Path.Combine(Dotnet, "dotnet")));
        Assert.Equal([Dotnet], Toolchain.Directories(Root));
    }

    [Fact]
    public async Task The_installer_script_is_downloaded_fresh_from_the_address_the_image_recipe_uses()
    {
        await Command().RunAsync(["dotnet@10.0.100"], default);
        await Command().RunAsync(["dotnet@9.0.200"], default);

        // The address src/Hatch.Contracts/recipes/dotnet.Dockerfile curls.
        Assert.Equal(["https://dot.net/v1/dotnet-install.sh", "https://dot.net/v1/dotnet-install.sh"], _downloads);
    }

    [Fact]
    public async Task On_macOS_and_Linux_the_script_runs_under_bash_with_an_exact_version_and_a_staging_directory()
    {
        await Command().RunAsync(["dotnet@10.0.100"], default);

        var (file, args, environment) = Assert.Single(_runs);
        Assert.Equal("bash", file);
        Assert.EndsWith("dotnet-install.sh", args[0]);
        Assert.Equal("10.0.100", After(args, "--version"));
        Assert.DoesNotContain("--channel", args);
        Assert.StartsWith(Path.Combine(Root, ".staging-dotnet-"), After(args, "--install-dir"));
        Assert.Equal("1", environment["DOTNET_NOLOGO"]);
        Assert.Equal("1", environment["DOTNET_CLI_TELEMETRY_OPTOUT"]);
    }

    [Fact]
    public async Task On_Windows_the_script_runs_under_Windows_PowerShell_without_a_profile_or_a_policy()
    {
        Assert.Equal(0, await Command(os: "windows").RunAsync(["dotnet@10.0.100"], default));

        var (file, args, _) = Assert.Single(_runs);
        Assert.EndsWith("powershell.exe", file);
        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"], args[..4]);
        Assert.EndsWith("dotnet-install.ps1", args[4]);
        Assert.Equal("10.0.100", After(args, "-Version"));
        Assert.Equal([InstallCommand.DotnetPowerShellScriptUrl], _downloads);
    }

    [Theory]
    [InlineData("dotnet@10", "10.0")]
    [InlineData("dotnet@10.0", "10.0")]
    [InlineData("dotnet@9", "9.0")]
    public async Task One_or_two_components_install_the_channels_latest_and_say_which_version_that_was(string arg, string channel)
    {
        Assert.Equal(0, await Command().RunAsync([arg], default));

        var (_, args, _) = Assert.Single(_runs);
        Assert.Equal(channel, After(args, "--channel"));
        Assert.DoesNotContain("--version", args);
        Assert.Equal($"hatch: installed dotnet 10.0.103 to {Dotnet}", Said);
    }

    [Fact]
    public async Task A_channel_runs_the_script_even_when_an_sdk_of_it_is_already_there()
    {
        await Command().RunAsync(["dotnet@10.0.100"], default);

        Assert.Equal(0, await Command().RunAsync(["dotnet@10"], default));

        Assert.Equal(2, _runs.Count);
        Assert.True(Directory.Exists(Path.Combine(Dotnet, "sdk", "10.0.103")));
    }

    // ---- the skip ----

    [Fact]
    public async Task An_exact_sdk_already_there_is_not_downloaded_again()
    {
        await Command().RunAsync(["dotnet@10.0.100"], default);
        _downloads.Clear();
        _runs.Clear();

        Assert.Equal(0, await Command().RunAsync(["dotnet@10.0.100"], default));

        Assert.Empty(_downloads);
        Assert.Empty(_runs);
        Assert.EndsWith($"hatch: dotnet 10.0.100 is already in {Dotnet}", Said);
    }

    // ---- staging and merging ----

    [Fact]
    public async Task A_second_sdk_is_merged_beside_the_first_and_the_first_is_kept()
    {
        await Command().RunAsync(["dotnet@9.0.200"], default);
        await Command().RunAsync(["dotnet@10.0.100"], default);

        Assert.True(Directory.Exists(Path.Combine(Dotnet, "sdk", "9.0.200")));
        Assert.True(Directory.Exists(Path.Combine(Dotnet, "sdk", "10.0.100")));
        Assert.True(Directory.Exists(Path.Combine(Dotnet, "host", "fxr", "9.0.200")));
        Assert.True(Directory.Exists(Path.Combine(Dotnet, "host", "fxr", "10.0.100")));
        Assert.Equal("10.0.100", File.ReadAllText(Path.Combine(Dotnet, "sdk", "10.0.100", "dotnet.dll")));
    }

    [Fact]
    public async Task The_newest_installs_muxer_replaces_the_old_one_and_an_older_install_does_not_replace_it()
    {
        var newer = Command(runs: args => Laid(args, "10.0.100", "ten"));
        var older = Command(runs: args => Laid(args, "9.0.200", "nine"));

        await Command(runs: args => Laid(args, "9.0.200", "nine")).RunAsync(["dotnet@9.0.200"], default);
        Assert.Equal("nine", File.ReadAllText(Path.Combine(Dotnet, "dotnet")));

        await newer.RunAsync(["dotnet@10.0.100"], default);
        Assert.Equal("ten", File.ReadAllText(Path.Combine(Dotnet, "dotnet")));

        await older.RunAsync(["dotnet@9.0.100"], default);
        Assert.Equal("ten", File.ReadAllText(Path.Combine(Dotnet, "dotnet")));
    }

    private static ProbeResult Laid(string[] args, string sdk, string muxer)
    {
        Lay(After(args, "--install-dir"), sdk, muxer);
        return new ProbeResult(true, 0, "");
    }

    [Fact]
    public async Task The_staging_directory_is_gone_after_a_success()
    {
        await Command().RunAsync(["dotnet@10.0.100"], default);

        Assert.Equal([Dotnet], Directory.GetFileSystemEntries(Root));
    }

    // ---- failure ----

    [Fact]
    public async Task A_failed_run_reports_the_tools_last_line_and_leaves_nothing_on_PATH()
    {
        var command = Command(runs: args =>
        {
            Lay(After(args, "--install-dir"), "10.0.100");
            return new ProbeResult(true, 1, "downloading\nthe archive was truncated\n\n");
        });

        Assert.Equal(1, await command.RunAsync(["dotnet@10.0.100"], default));

        Assert.Equal("hatch: could not install dotnet 10.0.100 - the archive was truncated", Complained);
        Assert.False(Directory.Exists(Root));
        Assert.Empty(Toolchain.Directories(Root));
        var environment = new Dictionary<string, string?> { ["PATH"] = "/usr/bin" };
        Toolchain.Apply(environment, Root);
        Assert.Equal("/usr/bin", environment["PATH"]);
    }

    [Fact]
    public async Task A_failed_run_leaves_an_earlier_install_exactly_as_it_was()
    {
        await Command().RunAsync(["dotnet@9.0.200"], default);
        var before = Directory.GetFileSystemEntries(Root, "*", SearchOption.AllDirectories).Order().ToArray();

        var command = Command(runs: args =>
        {
            Lay(After(args, "--install-dir"), "10.0.100");
            return new ProbeResult(true, 2, "boom");
        });
        Assert.Equal(1, await command.RunAsync(["dotnet@10.0.100"], default));

        Assert.Equal(before, Directory.GetFileSystemEntries(Root, "*", SearchOption.AllDirectories).Order().ToArray());
    }

    [Fact]
    public async Task A_download_that_fails_is_reported_and_runs_nothing()
    {
        var command = Command(downloadProblem: "could not download the script: no network");

        Assert.Equal(1, await command.RunAsync(["dotnet@10.0.100"], default));

        Assert.Equal("hatch: could not install dotnet 10.0.100 - could not download the script: no network", Complained);
        Assert.Empty(_runs);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task An_installer_that_never_finishes_or_will_not_start_is_a_failure()
    {
        var command = Command(runs: _ => new ProbeResult(false, -1, ""));

        Assert.Equal(1, await command.RunAsync(["dotnet@10.0.100"], default));

        Assert.StartsWith("hatch: could not install dotnet 10.0.100 - the installer did not finish", Complained);
        Assert.False(Directory.Exists(Dotnet));
    }

    [Fact]
    public async Task An_installer_that_succeeds_and_leaves_no_sdk_is_a_failure()
    {
        var command = Command(runs: _ => new ProbeResult(true, 0, ""));

        Assert.Equal(1, await command.RunAsync(["dotnet@10.0.100"], default));

        Assert.Equal("hatch: could not install dotnet 10.0.100 - the installer finished but left no SDK", Complained);
    }

    // ---- ids and versions ----

    [Fact]
    public async Task A_bare_dotnet_is_refused_with_a_sentence_asking_for_a_version()
    {
        Assert.Equal(1, await Command().RunAsync(["dotnet"], default));

        Assert.Equal(
            "hatch: could not install dotnet - a version is needed, like dotnet@10 for the latest 10.0 SDK or dotnet@10.0.100 for that one",
            Complained);
        Assert.Empty(_runs);
    }

    [Theory]
    [InlineData("docker", "install Docker Desktop, or Docker with the platform's package manager, by hand")]
    [InlineData("postgres", "install PostgreSQL with the platform's package manager, or run it in Docker, by hand")]
    [InlineData("make", "install the platform's build tools, which bring make, by hand")]
    public async Task The_ones_installed_by_hand_say_how(string id, string how)
    {
        Assert.Equal(1, await Command().RunAsync([id], default));

        Assert.Equal($"hatch: could not install {id} - {how}", Complained);
        Assert.Empty(_runs);
        Assert.Empty(_downloads);
    }

    [Theory]
<<<<<<< HEAD
    [InlineData("node")]
=======
    [InlineData("pwsh")]
>>>>>>> refs/remotes/origin/main
    [InlineData("playwright-browsers")]
    public async Task The_ones_with_no_recipe_yet_say_so(string id)
    {
        Assert.Equal(1, await Command().RunAsync([$"{id}@22"], default));

        Assert.Equal($"hatch: could not install {id} 22 - no host recipe yet", Complained);
    }

    [Fact]
    public async Task An_id_off_the_master_list_gets_the_sentence_the_list_gives()
    {
        Assert.Equal(1, await Command().RunAsync(["ruby@3"], default));

        Assert.Equal(
            $"hatch: could not install ruby 3 - {Hatch.Contracts.Dependencies.Default.IdProblem("ruby")}", Complained);
        Assert.Contains("is not a dependency Hatch knows", Complained);
    }

    [Theory]
    [InlineData("dotnet@ten")]
    [InlineData("dotnet@10.0.100.1")]
    [InlineData("dotnet@")]
    public async Task A_version_that_is_not_one_to_three_whole_numbers_is_refused(string arg)
    {
        Assert.Equal(1, await Command().RunAsync([arg], default));

        Assert.Contains("a version is one to three dotted whole numbers", Complained);
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Several_ids_are_each_reported_and_one_failure_fails_the_command()
    {
        var code = await Command().RunAsync(["dotnet@10.0.100", "make", "dotnet@9.0.200"], default);

        Assert.Equal(1, code);
        Assert.Equal(
            $"hatch: installed dotnet 10.0.100 to {Dotnet}\nhatch: installed dotnet 9.0.200 to {Dotnet}", Said);
        Assert.Contains("hatch: could not install make - ", Complained);
    }

    [Fact]
    public async Task Several_ids_that_all_succeed_exit_zero()
    {
        Assert.Equal(0, await Command().RunAsync(["dotnet@10.0.100", "dotnet@9.0.200"], default));
    }

    // ---- refusals before any id ----

    [Theory]
    [InlineData("off")]
    [InlineData(" OFF ")]
    public async Task With_installing_off_it_refuses_and_touches_nothing(string setting)
    {
        Assert.Equal(1, await Command(setting).RunAsync(["dotnet@10.0.100"], default));

        Assert.Contains("installing is off on this machine (HATCH_INSTALL=off)", Complained);
        Assert.Empty(_downloads);
        Assert.False(Directory.Exists(Root));
    }

    [Theory]
    [InlineData("on")]
    [InlineData("")]
    public async Task With_installing_on_or_unset_it_installs(string setting)
    {
        Assert.Equal(0, await Command(setting).RunAsync(["dotnet@10.0.100"], default));
    }

    [Fact]
    public async Task A_bad_setting_refuses_in_the_words_every_command_uses()
    {
        Assert.Equal(1, await Command("maybe").RunAsync(["dotnet@10.0.100"], default));

        Assert.Contains("hatch: HATCH_INSTALL - \"maybe\" is not on or off", Complained);
        Assert.Contains("hatch config --install on|off", Complained);
    }

    [Fact]
    public async Task Inside_a_container_image_it_refuses_and_says_the_image_is_built_from_the_declaration()
    {
        Assert.Equal(1, await Command(container: true).RunAsync(["dotnet@10.0.100"], default));

        Assert.Contains("container image", Complained);
        Assert.Contains("built from the declaration", Complained);
        Assert.Empty(_downloads);
    }

    [Fact]
    public async Task Off_is_refused_before_the_container_and_the_container_before_any_id()
    {
        await Command("off", container: true).RunAsync(["ruby"], default);
        Assert.Contains("installing is off", Complained);

        var again = new Transcript();
        var command = Command(container: true) with { Say = again };
        await command.RunAsync(["ruby"], default);
        Assert.Contains("container image", string.Join("\n", again.Complained));
    }

    // ---- usage ----

    [Fact]
    public async Task Help_prints_the_usage_and_asking_for_nothing_refuses()
    {
        Assert.Equal(0, await Command().RunAsync(["--help"], default));
        Assert.Equal(InstallCommand.InstallUsage, _say.Said);

        Assert.Equal(1, await Command().RunAsync([], default));
        Assert.Contains("install takes one or more dependencies", Complained);
    }
}
