using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hatch.Cli;

/// <summary>
/// The reading-only conversation turn. What holds it to reading is a Codex
/// permission profile and its network proxy, both set from the spawn: the whole
/// disk readable and nothing writable, and the board the one host that answers.
/// Never <c>-s</c>, whose read-only mode cuts the board off, and never a
/// <c>--dangerously-*</c> flag.
/// </summary>
public partial class CodexAdapter
{
    /// <summary>The permission profile a turn runs under.</summary>
    private const string TalkProfile = "hatch-talk";

    /// <summary>Stands in for the board's host in the check, which only needs a proxy to exist.</summary>
    private const string CheckHost = "localhost";

    /// <summary>Tools that reach outside the sandbox, or that a turn has no use for.</summary>
    private static readonly string[] TalkDisabled =
    [
        "apps", "plugins", "remote_plugin", "hooks", "multi_agent", "browser_use", "browser_use_external",
        "computer_use", "in_app_browser", "image_generation",
    ];

    /// <summary>What the check found: null until it has run, then "" or the refusal.</summary>
    private string? _talk;

    public bool TakesSessionId => false;

    public ITurnReader CreateTurnReader(ConversationTurnRequest request) =>
        new CodexTurnReader(request.Directory, request.Resume);

    /// <summary>
    /// False on Windows, and wherever the sandbox a turn would run under does
    /// not hold on this machine. Checked once, by running a command inside it.
    /// </summary>
    public bool CanConverse(out string refusal)
    {
        if (!CanSpawn(out refusal)) return false;

        _talk ??= CheckSandbox();
        refusal = _talk;
        return refusal.Length == 0;
    }

    private string CheckSandbox()
    {
        if (windows ?? OperatingSystem.IsWindows())
            return $"{DisplayName} cannot hold a conversation on Windows, where nothing shows its sandbox holds a turn to reading";

        var probe = Path.Combine(Path.GetTempPath(), $"hatch-sandbox-{Guid.NewGuid():N}");
        var start = new ProcessStartInfo
        {
            FileName = Bin,
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        start.ArgumentList.Add("sandbox");
        foreach (var arg in TalkFeatures()) start.ArgumentList.Add(arg);
        foreach (var arg in TalkPermissions(CheckHost, localBinding: false, Denied([]))) start.ArgumentList.Add(arg);
        start.ArgumentList.Add("-P");
        start.ArgumentList.Add(TalkProfile);
        start.ArgumentList.Add("--");
        start.ArgumentList.Add("/bin/sh");
        start.ArgumentList.Add("-c");
        // echo, not ':': a refused redirect on a special builtin ends the shell.
        start.ArgumentList.Add($"echo ran; echo \"proxy=$HTTP_PROXY\"; echo x > '{probe}'");

        try
        {
            var said = (sandboxRun ?? RunCheck)(start);
            var lines = said.Split('\n', StringSplitOptions.TrimEntries);

            var why = !lines.Contains("ran") ? "its sandbox could not run a command here"
                : File.Exists(probe) ? "its sandbox let a command write a file here"
                : !lines.Any(l => l.StartsWith("proxy=", StringComparison.Ordinal) && l.Length > "proxy=".Length)
                    ? "its sandbox did not put a command behind the network proxy here"
                    : null;

            return why is null ? "" : $"{DisplayName} cannot hold a conversation: {why}, so a turn cannot be held to reading";
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException
            or TimeoutException)
        {
            return $"{DisplayName} cannot hold a conversation: its sandbox could not be checked here, so a turn cannot be held to reading";
        }
        finally
        {
            try
            {
                File.Delete(probe);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The check's standard output. The exit code is not read: the refused write is meant to fail.</summary>
    private static string RunCheck(ProcessStartInfo start)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("no process");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException();
        }

        process.WaitForExit();
        _ = errors.Result;
        return output.Result;
    }

    public ProcessStartInfo BuildConversationTurn(ConversationTurnRequest request)
    {
        // A reading turn gets no AddDirs: --add-dir grants writes, and the whole disk is readable already.
        // One in a conversation that holds the machine (HA-3605) is meant to write, so each checkout is
        // named to the CLI, which makes it writable.
        var start = Base(new SessionRequest(
            request.Directory, request.Model, request.Effort, request.Prompt, Quiet: false,
            AddDirs: request.Writes ? request.AddDirs : [], DeniedTools: [], Settings: request.Settings), exec: true);

        var args = start.ArgumentList;
        args.Add("--json");
        args.Add("--skip-git-repo-check");
        args.Add("--ignore-user-config");
        args.Add("--ignore-rules");
        foreach (var arg in TalkFeatures(proxy: !request.Writes)) args.Add(arg);

        Config(args, "analytics.enabled=false");
        Config(args, "approval_policy=\"never\"");
        if (!request.Writes) Config(args, $"default_permissions=\"{TalkProfile}\"");
        Config(args, $"model_reasoning_effort={MapEffort(request.Effort)}");

        // Codex is told where the code is in words, since naming it to the CLI
        // as a directory would make it writable. Where it is to write it is
        // named as a directory instead, and the instructions follow.
        var told = new List<string>();
        if (!request.Writes && request.AddDirs.Count > 0)
            told.Add("The code is checked out at: " + string.Join(", ", request.AddDirs));
        if (request.Instructions is { Length: > 0 } instructions) told.Add(instructions);
        if (told.Count > 0) Config(args, $"developer_instructions={Toml(string.Join("\n\n", told))}");

        if (request.Writes)
        {
            // One flag, as the unattended session has it. It carries no way to deny a file: the .env files
            // a reading turn is refused are readable to this one, which is why the docs say so.
            args.Add("--approve-for-me");
        }
        else
        {
            var host = BoardHost(request.Settings);
            foreach (var arg in TalkPermissions(host, host is not null && IsLocal(host), Denied(request.AddDirs))) args.Add(arg);
        }

        // Last, and only on a resume: what follows is read as the subcommand's own.
        if (request.Resume)
        {
            args.Add("resume");
            args.Add(request.AgentSessionId);
            args.Add("-");
        }

        start.Environment[Cli.ConversationVariable] = request.ConversationId;
        start.Environment.Remove(Cli.SessionIssueVariable);

        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;

        return start;
    }

    private static void Config(ICollection<string> args, string pair)
    {
        args.Add("-c");
        args.Add(pair);
    }

    private static IEnumerable<string> TalkFeatures(bool proxy = true)
    {
        if (proxy)
        {
            yield return "--enable";
            yield return "network_proxy";
        }

        foreach (var feature in TalkDisabled)
        {
            yield return "--disable";
            yield return feature;
        }
    }

    /// <summary>The profile as <c>-c</c> pairs, shared by the turn and the check so what is checked is what runs.</summary>
    private static List<string> TalkPermissions(string? host, bool localBinding, IReadOnlyList<string> denied)
    {
        var args = new List<string>();
        var root = $"permissions.{TalkProfile}";

        var files = new StringBuilder("{\":root\"=\"read\"");
        foreach (var path in denied) files.Append(',').Append(Toml(path)).Append("=\"deny\"");
        Config(args, $"{root}.filesystem={files.Append('}')}");

        if (host is null) return args;

        Config(args, $"{root}.network.enabled=true");
        Config(args, $"{root}.network.domains={{{Toml(host)}=\"allow\"}}");
        if (localBinding) Config(args, $"{root}.network.allow_local_binding=true");
        return args;
    }

    /// <summary>The secrets a turn may not read: this user's Hatch folder, the Codex login and each checkout's own env files.</summary>
    private static IReadOnlyList<string> Denied(IReadOnlyList<string> checkouts)
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

        var paths = new List<string> { Settings.UserFolder(), Path.Combine(home, "auth.json") };
        foreach (var checkout in checkouts)
        {
            paths.Add(Path.Combine(checkout, ".env"));
            paths.Add(Path.Combine(checkout, "scripts", ".env"));
        }

        // Absolute paths only: a glob is refused.
        return [.. paths.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>A TOML basic string.</summary>
    private static string Toml(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";

    private static string? BoardHost(Settings? settings) =>
        settings is not null && Uri.TryCreate(settings.Base, UriKind.Absolute, out var origin) && origin.IdnHost.Length > 0
            ? origin.IdnHost
            : null;

    /// <summary>Whether a host is this machine or a private network, which the proxy refuses without being told.</summary>
    private bool IsLocal(string host)
    {
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(host, out var literal) ? [literal] : (resolve ?? Dns.GetHostAddresses)(host);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            return false;
        }

        return addresses.Any(IsPrivate);
    }

    private static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;

        var b = address.GetAddressBytes();
        return b[0] switch
        {
            10 => true,
            172 => b[1] is >= 16 and <= 31,
            192 => b[1] == 168,
            169 => b[1] == 254,
            // The shared range private meshes hand out, which is no public address either.
            100 => b[1] is >= 64 and <= 127,
            _ => false,
        };
    }
}
