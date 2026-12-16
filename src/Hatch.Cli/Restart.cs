using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// What the loop's own source looked like at a moment: a hash per file, and one
/// digest over the lot.
/// </summary>
/// <remarks>
/// <para>Source and not the built binary, because the restart's whole job is to
/// run <em>new code</em>, and new code arrives as source that something else
/// still has to build. A print taken over the binary would only change once the
/// rebuild had already happened, which is one step too late to be the thing
/// that asks for it.</para>
///
/// <para>Not a git object either - <c>git rev-parse HEAD:scripts/hatch.sh</c>
/// answers for what is committed, and the files on disk are what runs. A
/// checkout with a local edit on it gives the right answer from the disk and
/// only sometimes from the index.</para>
/// </remarks>
public sealed record SelfPrint(IReadOnlyDictionary<string, string> Files, string Digest)
{
    /// <summary>Nothing read yet, which matches no tree at all.</summary>
    public static readonly SelfPrint Nothing = new(new Dictionary<string, string>(StringComparer.Ordinal), "");

    /// <summary>
    /// The paths that were added, removed or altered since <paramref name="older"/>,
    /// sorted - which is what a restart prints to say why it is restarting.
    /// </summary>
    public IReadOnlyList<string> ChangedFrom(SelfPrint older)
    {
        var changed = new List<string>();

        foreach (var (path, hash) in Files)
            if (!older.Files.TryGetValue(path, out var was) || was != hash)
                changed.Add(path);

        foreach (var path in older.Files.Keys)
            if (!Files.ContainsKey(path))
                changed.Add(path);

        changed.Sort(StringComparer.Ordinal);
        return changed;
    }
}

/// <summary>
/// Reading the loop's own source, behind an interface for the same reason
/// <see cref="IWorkspace"/> is one: a test asserts what the loop decides when
/// its source changes underneath it, without a git tree to change.
/// </summary>
public interface ISelf
{
    SelfPrint Take();
}

/// <summary>The real one, over the files this program is compiled from.</summary>
/// <remarks>
/// <para>Four places, and each is in the set for a reason.
/// <c>src/Hatch.Cli</c> is the loop. <c>src/Hatch.Contracts</c> is what
/// it is compiled against, so a wire record that changed is a runner that has
/// to be rebuilt. And <c>scripts/hatch.sh</c> and <c>scripts/hatch.ps1</c> are
/// in it because each resolves the runner and reads the settings - a night that
/// improved the script is a night running the old one until somebody stops it,
/// which is the thing being built away from.</para>
///
/// <para>Paths are recorded repo-relative with forward slashes and sorted
/// ordinally before hashing, so the digest is the same number on either
/// platform rather than something a Windows operator gets a different answer
/// for.</para>
/// </remarks>
public sealed class LoopSource(string root) : ISelf
{
    /// <summary>What the loop is made of, repo-relative.</summary>
    internal static readonly string[] Paths =
    [
        "scripts/hatch.sh",
        "scripts/hatch.ps1",
        "src/Hatch.Cli",
        "src/Hatch.Contracts",
    ];

    public SelfPrint Take()
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var relative in Paths)
        {
            var full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

            if (File.Exists(full))
            {
                Add(relative, full);
                continue;
            }

            if (!Directory.Exists(full)) continue;

            foreach (var file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
            {
                var under = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');

                // Build output is not source: it changes on every compile, and a
                // loop that restarted because it had just been built would never
                // do anything else.
                if (Built(under)) continue;

                Add(under, file);
            }
        }

        var whole = new StringBuilder();
        foreach (var (path, hash) in files) whole.Append(path).Append('\0').Append(hash).Append('\n');

        return new SelfPrint(files, Hash(Encoding.UTF8.GetBytes(whole.ToString())));

        void Add(string path, string full)
        {
            try
            {
                files[path] = Hash(File.ReadAllBytes(full));
            }
            catch (IOException)
            {
                // A file being written as it is read - a checkout mid-reset, an
                // editor saving. It reads as absent this time and is read again
                // next pass; a restart on the pass after is the right answer and
                // a crash is not.
            }
            catch (UnauthorizedAccessException)
            {
                // Same.
            }
        }
    }

    private static bool Hidden(string segment) => segment is "bin" or "obj";

    private static bool Built(string path) => path.Split('/').Any(Hidden);

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

/// <summary>One increment's reported tokens and the instant it ended, an entry of the rolling sixty-minute window.</summary>
public sealed record TokenEntry(DateTimeOffset At, long Tokens);

/// <summary>A model whose pull failed, the instant the loop may ask for it again, and the reason the server gave.</summary>
public sealed record PullRetry(string Model, DateTimeOffset At, string Reason);

/// <summary>A model the runner has stopped offering, until an instant or - where that is null - for the rest of the run.</summary>
public sealed record NarrowedModel(string Model, DateTimeOffset? Until);

/// <summary>
/// What one incarnation of the loop hands to the next: everything a bound is
/// measured against, so a restart cannot be a way of starting the night over.
/// </summary>
/// <remarks>
/// Written by the outgoing process and read by the incoming one, at a path the
/// supervisor names once per night in <c>HATCH_NIGHT_STATE</c>. It is not one of
/// <see cref="Settings.FileNames"/>: an operator never sets it, and a stale one
/// cannot be read by a later night because the path belongs to the supervisor
/// that made it and goes with it.
/// </remarks>
public sealed record NightState
{
    /// <summary>Increments run so far, across every incarnation.</summary>
    public int Runs { get; init; }

    /// <summary>What they cost, in dollars.</summary>
    public decimal Spent { get; init; }

    /// <summary>How many increments reported tokens and no price, so a restart does not forget them. Absent in an older state file, which reads as none.</summary>
    public int Unpriced { get; init; }

    /// <summary>The tokens the increments reported, so a restart neither forgets them nor re-opens a <c>--max-tokens</c> cap. Absent in an older state file, which reads as none.</summary>
    public long Tokens { get; init; }

    /// <summary>The increments of the last sixty minutes that reported tokens, so a restart neither forgets an hour's spending nor re-opens a <c>--max-tokens-per-hour</c> wait. Absent in an older state file, which reads as none.</summary>
    public IReadOnlyList<TokenEntry> Window { get; init; } = [];

    /// <summary>The most tokens any sixty minutes of the night has held, so the morning's report is the whole night's. Absent in an older state file, which reads as none.</summary>
    public long PeakHour { get; init; }

    /// <summary>How many increments reported no token count, so a restart does not forget them. Absent in an older state file, which reads as none.</summary>
    public int Unreported { get; init; }

    /// <summary>When the first incarnation started, so the elapsed time is the night's.</summary>
    public DateTimeOffset Started { get; init; }

    /// <summary>The failure streak as it stood, so a restart is not a way to clear it.</summary>
    public int Fails { get; init; }

    /// <summary>How many times the loop has come back so far.</summary>
    public int Restarts { get; init; }

    /// <summary>
    /// The instant <c>--until</c> resolved to when it was typed. Carried rather
    /// than recomputed: <c>--until 23:59</c> typed at 23:58 and re-read at 00:01
    /// resolves to tomorrow, and extends the night by a day.
    /// </summary>
    public DateTimeOffset? UntilAt { get; init; }

    /// <summary>
    /// The log file this night has been writing, carried so the next incarnation
    /// appends to the same file. Absent in an older state file, which reads as null.
    /// </summary>
    public string? LogPath { get; init; }

    /// <summary>The tally's lists, so the morning's report is the whole night's.</summary>
    public IReadOnlyList<string> Moved { get; init; } = [];

    public IReadOnlyList<string> Stalled { get; init; } = [];

    /// <summary>
    /// The tickets a first-in-a-row increment let go of quietly, rather than
    /// flagged - its own list, because a restart mid-night must not lose the
    /// difference between the two.
    /// </summary>
    public IReadOnlyList<string> LetGo { get; init; } = [];

    public IReadOnlyList<string> Interrupted { get; init; } = [];

    /// <summary>The tickets put down for an emergency issue - its own list, the same reason <see cref="Interrupted"/> is.</summary>
    public IReadOnlyList<string> Preempted { get; init; } = [];

    /// <summary>
    /// The models the runner has stopped offering, still in force - so a restart does not offer them again.
    /// Null when read from a file written before this existed: the generated reader fills a missing
    /// init-only property with its type's default, not the initializer, so a reader coalesces.
    /// </summary>
    public IReadOnlyList<NarrowedModel> Narrowed { get; init; } = [];

    /// <summary>The tickets a clamp fired on and left where it found them - its own list, the same reason <see cref="Interrupted"/> is.</summary>
    public IReadOnlyList<string> Clamped { get; init; } = [];

    /// <summary>
    /// The last increment ran out of Claude usage, and this is when it expects
    /// to reset - carried the way <see cref="UntilAt"/> is, so a restart during
    /// the wait comes back still waiting for the same instant.
    /// </summary>
    public DateTimeOffset? ExhaustedUntil { get; init; }

    /// <summary>Whether <see cref="ExhaustedUntil"/> came from the session, or is the one-hour backstop.</summary>
    public bool ExhaustedKnown { get; init; } = true;

    /// <summary>The instant the limit behind <see cref="ExhaustedUntil"/> was first hit - carried the same way, so a restart mid-wait does not reset the clamp's own clock.</summary>
    public DateTimeOffset? ExhaustedAt { get; init; }

    /// <summary>"session" or "weekly" - which window the limit behind <see cref="ExhaustedUntil"/> belongs to.</summary>
    public string? ExhaustedWindow { get; init; }

    /// <summary>Whether <see cref="ExhaustedUntil"/> is the reset a session or a refused check reported - carried, so a restart mid-wait does not let a probe end it early.</summary>
    public bool ExhaustedReported { get; init; }

    /// <summary>Runs in a row whose agent never started - carried, so a restart does not forgive them.</summary>
    public int UnstartedStreak { get; init; }

    /// <summary>Runs the night over whose agent never started.</summary>
    public int UnstartedRuns { get; init; }

    /// <summary>The instant the runner may check its agent again, or null when it is not paused for that - carried so a restart comes back paused to the same instant.</summary>
    public DateTimeOffset? AgentDownUntil { get; init; }

    /// <summary>Why the runner is paused: <see cref="Tally.NotStarting"/>.</summary>
    public string? AgentDownKind { get; init; }

    /// <summary>The last line the CLI said, already scrubbed.</summary>
    public string? AgentDownLine { get; init; }

    /// <summary>The rung of the back-off the next pause takes.</summary>
    public int AgentDownStep { get; init; }

    /// <summary>When the open pause began.</summary>
    public DateTimeOffset? AgentDownSince { get; init; }

    /// <summary>Seconds paused in spells already closed.</summary>
    public long AgentDownSeconds { get; init; }

    /// <summary>
    /// The models whose last pull failed, with when each may be asked for again,
    /// so a restart does not hammer a server that just refused. Absent in an
    /// older state file, which reads as none - and the generated reader fills a
    /// missing init-only property with null, so a reader coalesces.
    /// </summary>
    public IReadOnlyList<PullRetry> PullRetries { get; init; } = [];

    /// <summary>
    /// What is at <paramref name="path"/>, or null - which is a fresh night.
    /// A file that is missing, unreadable or malformed reads as null rather than
    /// throwing: the worst a lost state file may cost is a night's bookkeeping,
    /// and a loop that would not start because of one is worse.
    /// </summary>
    public static NightState? Read(string? path)
    {
        if (path is not { Length: > 0 } || !File.Exists(path)) return null;

        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), HatchJson.Default.NightState);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Hand it forward. Answers whether it got there.</summary>
    public bool Write(string? path)
    {
        if (path is not { Length: > 0 }) return false;

        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, HatchJson.Default.NightState));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Take it away, on every ending that is not a restart - so that the file on
    /// disk means "a loop is coming back" and never "a loop once ran here".
    /// </summary>
    public static void Forget(string? path)
    {
        if (path is not { Length: > 0 }) return;

        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The supervisor's trap removes it too. Two owners, and neither has
            // to succeed for the other to.
        }
    }
}
