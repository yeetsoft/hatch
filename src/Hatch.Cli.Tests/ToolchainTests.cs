namespace Hatch.Cli.Tests;

/// <summary>
/// <see cref="Toolchain"/>: the directory <c>hatch install</c> fills, and the rule
/// that puts what is in it first on <c>PATH</c>. A temp directory stands in for
/// the machine's own.
/// </summary>
public sealed class ToolchainTests : IDisposable
{
    private readonly string _root = Path.Combine(Directory.CreateTempSubdirectory("hatch-toolchain-").FullName, "toolchains");

    private string Dotnet => Path.Combine(_root, "dotnet");

    private static Dictionary<string, string?> Env(string? path) =>
        new() { ["PATH"] = path, ["HOME"] = "/home/someone" };

    private static string Joined(params string[] entries) => string.Join(Path.PathSeparator, entries);

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_root)!, recursive: true);

    [Fact]
    public void The_toolchain_directory_is_beside_the_per_user_file()
    {
        Assert.Equal(Path.Combine(Settings.UserFolder(), "toolchains"), Toolchain.Root());
    }

    [Fact]
    public void No_directory_means_no_change()
    {
        var environment = Env("/usr/bin");

        Toolchain.Apply(environment, _root);

        Assert.Equal("/usr/bin", environment["PATH"]);
        Assert.False(environment.ContainsKey("DOTNET_ROOT"));
    }

    [Fact]
    public void An_empty_toolchain_directory_means_no_change()
    {
        Directory.CreateDirectory(_root);
        var environment = Env("/usr/bin");

        Toolchain.Apply(environment, _root);

        Assert.Equal("/usr/bin", environment["PATH"]);
        Assert.False(environment.ContainsKey("DOTNET_ROOT"));
    }

    [Fact]
    public void An_installed_pwsh_goes_on_PATH_after_dotnet_and_sets_no_DOTNET_ROOT()
    {
        var pwsh = Path.Combine(_root, "pwsh");
        Directory.CreateDirectory(pwsh);
        var environment = Env(Joined("/usr/bin"));

        Toolchain.Apply(environment, _root);
        Assert.Equal(Joined(pwsh, "/usr/bin"), environment["PATH"]);
        Assert.False(environment.ContainsKey("DOTNET_ROOT"));

        Directory.CreateDirectory(Dotnet);
        var both = Env(Joined("/usr/bin"));
        Toolchain.Apply(both, _root);
        Assert.Equal(Joined(Dotnet, pwsh, "/usr/bin"), both["PATH"]);
        Assert.Equal(Dotnet, both["DOTNET_ROOT"]);
    }

    [Fact]
    public void An_installed_dotnet_goes_first_on_PATH_and_is_DOTNET_ROOT()
    {
        Directory.CreateDirectory(Dotnet);
        var environment = Env(Joined("/usr/bin", "/bin"));

        Toolchain.Apply(environment, _root);

        Assert.Equal(Joined(Dotnet, "/usr/bin", "/bin"), environment["PATH"]);
        Assert.Equal(Dotnet, environment["DOTNET_ROOT"]);
        Assert.Equal("/home/someone", environment["HOME"]);
    }

    [Fact]
    public void Applying_it_twice_is_applying_it_once()
    {
        Directory.CreateDirectory(Dotnet);
        var environment = Env(Joined("/usr/bin", "/bin"));

        Toolchain.Apply(environment, _root);
        var once = environment["PATH"];
        Toolchain.Apply(environment, _root);

        Assert.Equal(once, environment["PATH"]);
        Assert.Equal(1, once!.Split(Path.PathSeparator).Count(entry => entry == Dotnet));
    }

    [Fact]
    public void A_copy_further_down_PATH_is_brought_to_the_front_not_added_again()
    {
        Directory.CreateDirectory(Dotnet);
        var environment = Env(Joined("/usr/bin", Dotnet));

        Toolchain.Apply(environment, _root);

        Assert.Equal(Joined(Dotnet, "/usr/bin"), environment["PATH"]);
    }

    [Fact]
    public void A_missing_PATH_becomes_the_toolchain_directory_alone()
    {
        Directory.CreateDirectory(Dotnet);
        var environment = new Dictionary<string, string?>();

        Toolchain.Apply(environment, _root);

        Assert.Equal(Dotnet, environment["PATH"]);
    }

    [Fact]
    public void A_path_with_a_space_in_it_is_kept_whole()
    {
        var spaced = Path.Combine(Path.GetDirectoryName(_root)!, "Application Support", "toolchains");
        Directory.CreateDirectory(Path.Combine(spaced, "dotnet"));
        var environment = Env("/usr/bin");

        Toolchain.Apply(environment, spaced);

        Assert.Equal(Path.Combine(spaced, "dotnet") + Path.PathSeparator + "/usr/bin", environment["PATH"]);
    }

    [Fact]
    public void On_Windows_the_PATH_key_is_found_whatever_its_case()
    {
        if (!OperatingSystem.IsWindows()) return;

        Directory.CreateDirectory(Dotnet);
        var environment = new Dictionary<string, string?> { ["Path"] = @"C:\Windows" };

        Toolchain.Apply(environment, _root);

        Assert.Equal(Joined(Dotnet, @"C:\Windows"), environment["Path"]);
        Assert.False(environment.ContainsKey("PATH"));
    }

    // On macOS and Linux Node.js's tools are in bin; on Windows they are at the top of its folder.
    private string NodeTools =>
        OperatingSystem.IsWindows() ? Path.Combine(_root, "node") : Path.Combine(_root, "node", "bin");

    [Fact]
    public void An_installed_node_goes_first_on_PATH_by_its_tools_folder()
    {
        Directory.CreateDirectory(NodeTools);
        var environment = Env(Joined("/usr/bin", "/bin"));

        Toolchain.Apply(environment, _root);

        Assert.Equal(Joined(NodeTools, "/usr/bin", "/bin"), environment["PATH"]);
        Assert.False(environment.ContainsKey("DOTNET_ROOT"));
    }

    [Fact]
    public void Node_and_dotnet_are_both_put_first_in_a_fixed_order()
    {
        Directory.CreateDirectory(NodeTools);
        Directory.CreateDirectory(Dotnet);
        var environment = Env("/usr/bin");

        Toolchain.Apply(environment, _root);

        Assert.Equal(Joined(Dotnet, NodeTools, "/usr/bin"), environment["PATH"]);
    }

    [Fact]
    public void An_empty_node_folder_changes_nothing_on_macOS_and_Linux()
    {
        if (OperatingSystem.IsWindows()) return;

        Directory.CreateDirectory(Path.Combine(_root, "node"));
        var environment = Env("/usr/bin");

        Toolchain.Apply(environment, _root);

        Assert.Equal("/usr/bin", environment["PATH"]);
    }

    [Fact]
    public void Directories_lists_only_what_exists()
    {
        Assert.Empty(Toolchain.Directories(_root));

        Directory.CreateDirectory(Dotnet);

        Assert.Equal([Dotnet], Toolchain.Directories(_root));
    }

    [Fact]
    public void The_login_shell_script_puts_the_toolchain_first_again_and_quotes_it()
    {
        var script = Detect.ShellScript("dotnet", ["--list-sdks"], ["/Users/me/Library/Application Support/hatch/toolchains/dotnet"]);

        Assert.Equal(
            "PATH='/Users/me/Library/Application Support/hatch/toolchains/dotnet':\"$PATH\"; printf 'hatch-probe\\n'; dotnet --list-sdks",
            script);
    }

    [Fact]
    public void The_login_shell_script_is_unchanged_with_nothing_installed()
    {
        Assert.Equal("printf 'hatch-probe\\n'; node --version", Detect.ShellScript("node", ["--version"], []));
    }
}
