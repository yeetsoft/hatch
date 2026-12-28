using Hatch.Api.Services.Auth;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What one read built for one caller, handed to the next caller who would
/// have built the same thing (HA-3229). <see cref="ReviewShare"/> and
/// <see cref="TrainShare"/> are two of them, each with its own cache.
/// </summary>
/// <remarks>
/// <para>A running loop asks every five seconds, so several loops ask the same
/// question many times a minute and almost always get the same answer. An
/// answer is kept for callers with the same <em>key</em> - the scope that
/// decides which boards they may see, and the checkouts they declared -
/// and it is used only while all of these hold:</para>
///
/// <list type="number">
/// <item><see cref="BoardVersion"/> is where it stood <em>before</em> the answer
/// was built. A write to anything the answer reads moves it, so the next
/// caller builds afresh: a row moved into the merges column, or a build that
/// passes, is seen at the next tick.</item>
/// <item>The clock has not reached the earliest moment a judgement in the answer
/// changes with time on its own (<see cref="Built.FlipAt"/>), and not
/// <see cref="Life"/> after the build began.</item>
/// <item>The answer is not one that failed. A caller that waited on a build that
/// was cancelled or failed builds its own.</item>
/// </list>
///
/// <para>A caller that asks while an answer is being built waits for that
/// build rather than starting another. The first caller's cancellation never
/// cancels anybody else's.</para>
///
/// <para>The share lives in this process, as does the version. With one
/// replica (the supported install) that is the whole board. With several, a
/// write through another replica is seen when <see cref="Life"/> ends.</para>
/// </remarks>
public abstract class AnswerShare<T>(BoardVersion version, TimeProvider time, IOptions<HatchOptions> options)
{
    /// <summary>An answer, and the earliest instant it changes with nothing written.</summary>
    public sealed record Built(T Answer, DateTimeOffset? FlipAt);

    private sealed class Entry(long version, DateTimeOffset startedAt, Task<Built> task) : IDisposable
    {
        public long Version { get; } = version;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public Task<Built> Task { get; } = task;

        /// <summary>Set when the build finishes: the instant the answer stops being handed out.</summary>
        public DateTimeOffset? EndsAt { get; set; }

        /// <summary>Removes the entry when it ends, for a share that holds something large (<see cref="AnswerShare{T}.DropsWhenEnded"/>).</summary>
        public ITimer? Drop { get; set; }

        public void Dispose() => Drop?.Dispose();
    }

    private const int SweepAbove = 64;

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = [];

    /// <summary>How long an answer may be shared. Zero is not at all; a negative setting reads as zero.</summary>
    public TimeSpan Life => TimeSpan.FromSeconds(Math.Max(0, options.Value.ReviewShareSeconds));

    /// <summary>The counter an answer is kept under. <see cref="BoardVersion.Current"/> unless a share reads more than the review answer does.</summary>
    protected virtual long Version(BoardVersion board) => board.Current;

    /// <summary>
    /// Whether the entry is removed by a timer the moment it ends, rather than the next time a caller
    /// sweeps. For an answer that is large, so that it does not outlive its life on a copy nobody asks.
    /// </summary>
    protected virtual bool DropsWhenEnded => false;

    /// <summary>
    /// The answer for <paramref name="key"/>: the one in hand if it is still
    /// good, else the one being built, else a new one built by
    /// <paramref name="build"/> with the caller's own cancellation.
    /// </summary>
    public Task<T> GetAsync(
        string key, Func<CancellationToken, Task<Built>> build, CancellationToken ct) =>
        GetAsync(key, (_, token) => build(token), ct);

    /// <summary>
    /// As above, where the build is told the latest instant its answer can be handed out: the build's start
    /// and <see cref="Life"/>. A build that is itself shared and has to end no later than another says so
    /// through <see cref="Built.FlipAt"/>.
    /// </summary>
    public async Task<T> GetAsync(
        string key, Func<DateTimeOffset, CancellationToken, Task<Built>> build, CancellationToken ct)
    {
        var life = Life;
        if (life <= TimeSpan.Zero) return (await build(time.GetUtcNow(), ct)).Answer;

        // The version first, so that a write that lands while the answer is
        // being built leaves the answer under a number that is already behind.
        var seen = Version(version);
        var now = time.GetUtcNow();

        Entry? wait = null;
        Entry? mine = null;
        TaskCompletionSource<Built>? source = null;

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var held) && held.Version == seen && !Ended(held, now))
            {
                wait = held;
            }
            else
            {
                source = new TaskCompletionSource<Built>(TaskCreationOptions.RunContinuationsAsynchronously);
                mine = new Entry(seen, now, source.Task);
                // A copy keeps one entry for a key: what it replaces is let go, not kept for its timer.
                if (_entries.TryGetValue(key, out var replaced)) replaced.Dispose();
                _entries[key] = mine;
                if (_entries.Count > SweepAbove) Sweep(seen, now);
            }
        }

        if (wait is not null)
        {
            try
            {
                return (await wait.Task.WaitAsync(ct)).Answer;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // The caller that was building went away or failed. That is
                // theirs and not this caller's: build one's own.
                Forget(key, wait);
                return (await build(time.GetUtcNow(), ct)).Answer;
            }
        }

        try
        {
            var built = await build(mine!.StartedAt + life, ct);
            var ends = mine.StartedAt + life;
            if (built.FlipAt is { } flip && flip < ends) ends = flip;
            lock (_gate)
            {
                mine.EndsAt = ends;
                if (DropsWhenEnded && _entries.TryGetValue(key, out var current) && ReferenceEquals(current, mine))
                {
                    var entry = mine;
                    var due = ends - time.GetUtcNow();
                    mine.Drop = time.CreateTimer(_ => Forget(key, entry), null, due > TimeSpan.Zero ? due : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
                }
            }
            source!.SetResult(built);
            return built.Answer;
        }
        catch (Exception e)
        {
            Forget(key, mine!);
            source!.SetException(e);
            // Nobody may be waiting on it; observed here so that is not an unobserved fault.
            _ = source.Task.Exception;
            throw;
        }
    }

    /// <summary>Still being built is not ended - a caller joins it. Built, it is good until its end. Called under the lock.</summary>
    private static bool Ended(Entry entry, DateTimeOffset now) => entry.EndsAt is { } ends && now >= ends;

    private void Forget(string key, Entry entry)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var held) && ReferenceEquals(held, entry)) _entries.Remove(key);
        }

        entry.Dispose();
    }

    /// <summary>How many entries this share holds. For a test that says a copy keeps at most one.</summary>
    internal int Held
    {
        get { lock (_gate) return _entries.Count; }
    }

    /// <summary>Drops what can no longer be handed out. Called under the lock.</summary>
    private void Sweep(long seen, DateTimeOffset now)
    {
        foreach (var (k, e) in _entries.ToList())
            if (e.Version != seen || (e.EndsAt is { } ends && now >= ends) || e.Task.IsFaulted || e.Task.IsCanceled)
            {
                _entries.Remove(k);
                e.Dispose();
            }
    }
}

/// <summary>What <c>GET /api/work/review</c> built for one caller, shared with the next who would build the same.</summary>
public sealed class ReviewShare(BoardVersion version, TimeProvider time, IOptions<HatchOptions> options)
    : AnswerShare<IReadOnlyList<ReviewCheckDto>>(version, time, options);

/// <summary>
/// What <c>GET /api/trains</c> built for one caller, shared with the next who would build the same.
/// </summary>
/// <remarks>
/// <para>It lives as long as <see cref="ReviewShare"/> does: <see cref="AnswerShare{T}.Life"/> reads
/// <see cref="HatchOptions.ReviewShareSeconds"/> for both, so one setting says how stale a poll may be.</para>
///
/// <para>Runners and comments are not inputs to <see cref="BoardVersion"/>, so a write to them does not
/// end an answer. A driver's liveness and its last words may therefore be up to
/// <see cref="AnswerShare{T}.Life"/> old. The answer still ends early at the moment the driver would be
/// heard from no longer (see <see cref="TrainsRead"/>), which is the one change in it that happens with
/// nothing written.</para>
///
/// <para>A row's events are not an input to <see cref="BoardVersion"/> either (<c>EfHatchIssueEvent</c> is in its
/// ignored list), so a row's events may be up to <see cref="AnswerShare{T}.Life"/> old, as its comments are.</para>
/// </remarks>
public sealed class TrainShare(BoardVersion version, TimeProvider time, IOptions<HatchOptions> options)
    : AnswerShare<TrainsDto>(version, time, options);

/// <summary>
/// The board's priority tree, and the instant the share stops handing it out. The tree is the boards-only one
/// (<c>PriorityTree.ForAsync</c> with the filters ignored): the same for every caller, each of whom lays its own
/// scope over it with <see cref="PriorityTree.WithVisible"/>.
/// </summary>
public sealed record SharedTree(PriorityTree Tree, DateTimeOffset EndsAt);

/// <summary>
/// The one priority tree a copy keeps for the board, the board's health strip, the attention panel and the work
/// queue to read (HA-3890). It lives as long as <see cref="ReviewShare"/> does and ends on a write to anything
/// the tree or a scan's load reads (<see cref="BoardVersion.LoadCurrent"/>). A copy keeps one, and a timer drops
/// it when its life ends.
/// </summary>
/// <remarks>
/// A claim does not move the counter, so the claims, the work-in-progress meter and the holds a claim puts on its
/// relatives may trail a take by up to <see cref="AnswerShare{T}.Life"/>. A take itself, and each card's own
/// claim on the board, are read fresh.
/// </remarks>
public sealed class TreeShare(BoardVersion version, TimeProvider time, IOptions<HatchOptions> options)
    : AnswerShare<SharedTree>(version, time, options)
{
    /// <summary>The one key: the tree is not narrowed by who asks.</summary>
    public const string Key = "boards";

    protected override long Version(BoardVersion board) => board.LoadCurrent;

    protected override bool DropsWhenEnded => true;

    /// <summary>The tree in hand, the one being built, or a new one built on the caller's context.</summary>
    public Task<SharedTree> ReadAsync(HatchContext db, IActorDirectory actors, CancellationToken ct) =>
        GetAsync(Key, async (ends, token) =>
            new Built(new SharedTree(await PriorityTree.ForAsync(db, actors, token, ignoreFilters: true), ends), null), ct);

    /// <summary>
    /// The tree a display path reads, as <see cref="PriorityTree.ForReaderAsync"/> gives it: the shared tree with
    /// this caller's own scope laid over it. The scope is read now, from the caller's own context, never kept.
    /// </summary>
    public async Task<PriorityTree> ForReaderAsync(HatchContext db, IActorDirectory actors, CancellationToken ct) =>
        (await ReadAsync(db, actors, ct)).Tree.WithVisible(await PriorityTree.VisibleIdsAsync(db, ct));
}

/// <summary>
/// The one <see cref="ScanLoad"/> a copy keeps for the attention panel and the work queue to fold (HA-3890),
/// built on the one tree <see cref="TreeShare"/> holds and so never older than it. What depends on who asks - the
/// claim lineage and the playbooks - is laid over it after the share, never kept in it.
/// </summary>
public sealed class LoadShare(BoardVersion version, TimeProvider time, IOptions<HatchOptions> options)
    : AnswerShare<ScanLoad>(version, time, options)
{
    /// <summary>The one key: the load is not narrowed by who asks.</summary>
    public const string Key = "load";

    protected override long Version(BoardVersion board) => board.LoadCurrent;

    protected override bool DropsWhenEnded => true;
}
