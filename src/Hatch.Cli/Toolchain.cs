namespace Hatch.Cli;

/// <summary>
/// The directory Hatch installs toolchains into, and the rule that puts what is in
/// it first on this process's <c>PATH</c>.
/// </summary>
/// <remarks>
/// <para>One subdirectory per dependency id, beside the per-user file
/// <c>hatch config</c> writes, so it is the operator's own and needs no
/// administrator. <c>hatch install</c> fills it; every <c>hatch</c> command reads
/// it, so a tool installed a moment ago is advertised by the next
/// <c>hatch queue</c> with no restart.</para>
///
/// <para>Only what is there is used: with no directory, or an id whose
/// subdirectory is missing, nothing changes.</para>
/// </remarks>
public static class Toolchain
{
    /// <summary>The folder name under the per-user folder.</summary>
    public const string FolderName = "toolchains";

    /// <summary>The environment variable the .NET SDK reads to find itself.</summary>
    public const string DotnetRootVariable = "DOTNET_ROOT";

    /// <summary>
    /// Each id Hatch can install, and the subdirectory of its own folder whose
    /// contents belong on <c>PATH</c>, in the order they are put there. The .NET
<<<<<<< HEAD
    /// SDK's muxer and PowerShell's <c>pwsh</c> both sit at the top of their folders,
    /// so their subdirectories are empty. PowerShell carries its own runtime, so it
    /// sets no <c>DOTNET_ROOT</c>.
    /// </summary>
    private static readonly (string Id, string Tools)[] Tools = [("dotnet", ""), ("pwsh", "")];
=======
    /// SDK's muxer sits at the top of its folder, so its subdirectory is empty. So
    /// is Node.js's on Windows, where <c>node.exe</c>, <c>npm.cmd</c> and
    /// <c>npx.cmd</c> sit at the top of the unpacked archive; on macOS and Linux
    /// they are in <c>bin</c>.
    /// </summary>
    private static readonly (string Id, string Tools)[] Tools =
        [("dotnet", ""), ("node", OperatingSystem.IsWindows() ? "" : "bin")];
>>>>>>> refs/remotes/origin/main

    /// <summary>The toolchain directory under the per-user folder.</summary>
    public static string Root() => Path.Combine(Settings.UserFolder(), FolderName);

    /// <summary>Where one id lives under <paramref name="root"/>.</summary>
    public static string Folder(string root, string id) => Path.Combine(root, id);

    /// <summary>
    /// The tool directories under <paramref name="root"/> that exist, in the order
    /// they belong on <c>PATH</c> - empty where the directory is not there.
    /// </summary>
    public static IReadOnlyList<string> Directories(string root)
    {
        var found = new List<string>();
        foreach (var (id, tools) in Tools)
        {
            var folder = Folder(root, id);
            var directory = tools.Length == 0 ? folder : Path.Combine(folder, tools);
            if (Directory.Exists(directory)) found.Add(directory);
        }

        return found;
    }

    /// <summary>
    /// <paramref name="environment"/> with each existing tool directory of
    /// <paramref name="root"/> first on <c>PATH</c>, and <c>DOTNET_ROOT</c> at the
    /// .NET subdirectory when there is one. Idempotent: applying it twice leaves
    /// what applying it once did. Where nothing is installed it changes nothing,
    /// <c>PATH</c> included. The <c>PATH</c> key is matched case-insensitively on
    /// Windows, where the real one is <c>Path</c>.
    /// </summary>
    public static void Apply(IDictionary<string, string?> environment, string? root = null)
    {
        var directories = Directories(root ?? Root());
        if (directories.Count == 0) return;

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var key = environment.Keys.FirstOrDefault(name => string.Equals(name, "PATH", comparison)) ?? "PATH";

        var existing = environment.TryGetValue(key, out var held) ? held ?? "" : "";
        var rest = existing.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => !directories.Any(directory => string.Equals(entry, directory, comparison)));

        environment[key] = string.Join(Path.PathSeparator, directories.Concat(rest));

        var dotnet = Folder(root ?? Root(), "dotnet");
        if (Directory.Exists(dotnet)) environment[DotnetRootVariable] = dotnet;
    }

    /// <summary>
    /// <see cref="Apply"/> to <paramref name="environment"/> and to this process's
    /// own variables, so everything it starts - the agent, git, the detection
    /// probes - inherits the same <c>PATH</c>. Answers the tool directories applied.
    /// </summary>
    public static IReadOnlyList<string> ApplyToProcess(IDictionary<string, string?> environment, string? root = null)
    {
        var directories = Directories(root ?? Root());
        if (directories.Count == 0) return directories;

        Apply(environment, root);

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var key = environment.Keys.First(name => string.Equals(name, "PATH", comparison));
        Environment.SetEnvironmentVariable("PATH", environment[key]);
        if (environment.TryGetValue(DotnetRootVariable, out var dotnetRoot))
            Environment.SetEnvironmentVariable(DotnetRootVariable, dotnetRoot);

        return directories;
    }
}
