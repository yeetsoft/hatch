using Hatch.Api.Services.Auth;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The claim, and the one place its rule lives: how long a lease survives, when
/// it is over, what it looks like on the wire, and the sentence that names its
/// holder.
///
/// A class rather than a static so it can hold the TTL, and a singleton because
/// it is a pure function with a class around it - it reads
/// <see cref="HatchOptions"/> and touches neither the clock nor, except through
/// a context handed to it, the database.
/// </summary>
/// <remarks>
/// <para>Every judgement here takes <c>now</c> rather than reading it, so one
/// scan judges every row on a board against a single instant. A pass in which
/// the clock moved between two rows would be a pass that could fold one card
/// and not its neighbour for no reason anybody could reconstruct.</para>
///
/// <para>The writes are the other half of it, and they are why this class
/// exists rather than four copies of a predicate in a controller. Each one is a
/// single conditional <c>UPDATE</c> carrying the guarantee in its
/// <c>WHERE</c>: a take matches only a row nothing live holds, and a refresh or
/// a release matches only a row still carrying the caller's own token. That is
/// what closes the window between a request's read and its write - a runner
/// whose lease expired mid-increment cannot clear the lease that replaced
/// it.</para>
///
/// <para><see cref="Microsoft.EntityFrameworkCore.RelationalQueryableExtensions"/>'s
/// <c>ExecuteUpdateAsync</c> runs outside the change tracker, so an event
/// written beside one of these is a second statement. They are deliberately not
/// wrapped in a transaction: a crash between the two loses a trail row and no
/// correctness.</para>
/// </remarks>
public sealed class IssueClaims(IOptions<HatchOptions> options)
{
    /// <summary>
    /// The TTL a claim is judged against, in seconds. Guarded here and nowhere
    /// else: a configured zero or a negative would make every claim dead on
    /// arrival, and a misconfigured TTL should cost a fallback rather than a
    /// board nobody may claim.
    /// </summary>
    public int TtlSeconds { get; } =
        options.Value.ClaimTtlSeconds > 0 ? options.Value.ClaimTtlSeconds : new HatchOptions().ClaimTtlSeconds;

    /// <summary>
    /// The window a silent claim is judged against, in
    /// seconds - see <see cref="HatchOptions.StallLapseMinutes"/>. Guarded the
    /// way <see cref="TtlSeconds"/> is, with one difference: zero is not a
    /// misconfiguration here but the operator turning lapsing off, so it is
    /// kept rather than replaced with the fallback. Only a negative value -
    /// which nothing before this could ever have meant - falls back.
    /// </summary>
    public int StallLapseSeconds { get; } = options.Value.StallLapseMinutes switch
    {
        0 => 0,
        > 0 => options.Value.StallLapseMinutes * 60,
        _ => new HatchOptions().StallLapseMinutes * 60,
    };

    /// <summary>
    /// How long a marked issue is folded before the loop picks it back up by
    /// itself, in seconds - see <see cref="HatchOptions.StallResumeMinutes"/>.
    /// Guarded the way <see cref="StallLapseSeconds"/> is: zero is kept as
    /// "never resume unattended", and only a negative value falls back.
    /// </summary>
    public int StallResumeSeconds { get; } = options.Value.StallResumeMinutes switch
    {
        0 => 0,
        > 0 => options.Value.StallResumeMinutes * 60,
        _ => new HatchOptions().StallResumeMinutes * 60,
    };

    /// <summary>
    /// How many consecutive stalls an issue may resume through before it
    /// holds for a person instead - see
    /// <see cref="HatchOptions.StallResumeLimit"/>.
    /// </summary>
    public int StallResumeLimit { get; } = options.Value.StallResumeLimit > 0
        ? options.Value.StallResumeLimit
        : new HatchOptions().StallResumeLimit;

    /// <summary>
    /// How many releases in a row that spent nothing pause a runner session -
    /// see <see cref="HatchOptions.RunnerPauseAfter"/>. Zero is kept as "never
    /// pause", and only a negative value falls back.
    /// </summary>
    public int RunnerPauseAfter { get; } = options.Value.RunnerPauseAfter switch
    {
        0 => 0,
        > 0 => options.Value.RunnerPauseAfter,
        _ => new HatchOptions().RunnerPauseAfter,
    };

    /// <summary>
    /// How many claims of one ticket by one holder, unmoved, pause a runner
    /// session - see <see cref="HatchOptions.RunnerPauseClaims"/>. Zero is kept
    /// as "never pause", and only a negative value falls back.
    /// </summary>
    public int RunnerPauseClaims { get; } = options.Value.RunnerPauseClaims switch
    {
        0 => 0,
        > 0 => options.Value.RunnerPauseClaims,
        _ => new HatchOptions().RunnerPauseClaims,
    };

    /// <summary>How far back <see cref="RunnerPauseClaims"/> counts. A constant, not an option, as <see cref="RepeatClaimsCheck.Recent"/> is.</summary>
    public static readonly TimeSpan RunnerPauseClaimsWindow = TimeSpan.FromHours(1);

    /// <summary>
    /// How many runners recusing from one ticket make the board ask about human
    /// work - see <see cref="HatchOptions.HumanWorkAskAfterRecusals"/>. Zero is
    /// kept as "never ask", and only a negative value falls back.
    /// </summary>
    public int HumanWorkAskAfterRecusals { get; } = options.Value.HumanWorkAskAfterRecusals switch
    {
        0 => 0,
        > 0 => options.Value.HumanWorkAskAfterRecusals,
        _ => new HatchOptions().HumanWorkAskAfterRecusals,
    };

    /// <summary>
    /// How long a paused session stands down, in minutes - see
    /// <see cref="HatchOptions.RunnerPauseMinutes"/>. Zero or less falls back.
    /// </summary>
    public int RunnerPauseMinutes { get; } = options.Value.RunnerPauseMinutes switch
    {
        > 0 => options.Value.RunnerPauseMinutes,
        _ => new HatchOptions().RunnerPauseMinutes,
    };

    /// <summary>The heartbeat at or after which a claim is still alive.</summary>
    public DateTimeOffset Cutoff(DateTimeOffset now) => now.AddSeconds(-TtlSeconds);

    /// <summary>
    /// The instant at or after which a claim is not yet quiet, or null when
    /// lapsing is off - see <see cref="IsQuiet"/>.
    /// </summary>
    public DateTimeOffset? QuietCutoff(DateTimeOffset now) =>
        StallLapseSeconds > 0 ? now.AddSeconds(-StallLapseSeconds) : null;

    /// <summary>
    /// Whether something holds this issue right now. Exactly at the cutoff is
    /// alive; one tick past it is not. A claim that has gone quiet is not
    /// live either, however recently it was heartbeat - see
    /// <see cref="IsQuiet"/> - and neither is one past its cap, however
    /// recently it spoke - see <see cref="IsOverRun"/>.
    /// </summary>
    public bool IsLive(ClaimSnapshot? claim, DateTimeOffset now) =>
        claim is { Token: not null, HeartbeatAt: { } beat } && beat >= Cutoff(now)
            && !IsQuiet(claim, now) && !IsOverRun(claim, now);

    /// <summary>
    /// The quiet window this claim is judged against, in seconds: its own
    /// <see cref="ClaimSnapshot.QuietLimitSeconds"/> where it carries a positive
    /// one, or <see cref="StallLapseSeconds"/> otherwise - a null or
    /// non-positive column falls back to the global exactly as no column at
    /// all would, and a positive column applies even where the global is off.
    /// </summary>
    public int WindowFor(ClaimSnapshot claim) =>
        claim.QuietLimitSeconds is { } own && own > 0 ? own : StallLapseSeconds;

    /// <summary>
    /// Whether a live-looking claim has gone quiet: the later of its
    /// <see cref="ClaimSnapshot.ClaimedAt"/> and <see cref="ClaimSnapshot.ChatterAt"/>
    /// is older than <see cref="WindowFor"/>. A bare heartbeat does not
    /// count - it says a process is still alive, not that anybody is still
    /// looking at this ticket, and a runner that never sends a line at all
    /// (<c>--quiet</c>) is measured from when it was claimed.
    /// </summary>
    public bool IsQuiet(ClaimSnapshot claim, DateTimeOffset now)
    {
        var window = WindowFor(claim);
        if (window <= 0 || claim.ClaimedAt is not { } claimedAt) return false;

        var last = claim.ChatterAt is { } chatter && chatter > claimedAt ? chatter : claimedAt;
        return last < now.AddSeconds(-window);
    }

    /// <summary>
    /// Whether a claim has outlived its own cap: <see cref="ClaimSnapshot.ClaimedAt"/>
    /// is older than <see cref="ClaimSnapshot.MaxRunSeconds"/>. Runs from the
    /// take, and neither a heartbeat nor a line of chatter moves it - it is the
    /// ceiling on a run that keeps looking alive. A null or non-positive cap, or
    /// a claim with no <c>ClaimedAt</c>, is never over-run. Exactly at the cap
    /// is still within it; one tick past is not.
    /// </summary>
    public bool IsOverRun(ClaimSnapshot claim, DateTimeOffset now)
    {
        if (claim.MaxRunSeconds is not { } cap || cap <= 0 || claim.ClaimedAt is not { } claimedAt) return false;

        return claimedAt < now.AddSeconds(-cap);
    }

    /// <summary>
    /// A row holding a live claim at <paramref name="now"/> - the SQL shape of
    /// <see cref="IsLive"/>, for a query EF can translate. EF will not
    /// translate <c>Expression.Invoke</c> or a <c>!</c> over an
    /// <c>Expression&lt;Func&lt;&gt;&gt;</c>, so this and <see cref="Takeable"/>
    /// are two whole expressions rather than one negating the other - each
    /// comment below names the exact comparison <see cref="Takeable"/> flips.
    /// </summary>
    internal Expression<Func<EfHatchIssue, bool>> Live(DateTimeOffset now)
    {
        var cutoff = Cutoff(now);
        var globalCutoff = QuietCutoff(now);

        return i => i.ClaimToken != null && i.ClaimHeartbeatAt >= cutoff
            && (i.ClaimQuietLimitSeconds > 0
                ? (i.ClaimChatterAt ?? i.ClaimedAt) >= now.AddSeconds(-i.ClaimQuietLimitSeconds.Value)
                : (globalCutoff == null || (i.ClaimChatterAt ?? i.ClaimedAt) >= globalCutoff))
            && (i.ClaimMaxRunSeconds > 0 ? i.ClaimedAt >= now.AddSeconds(-i.ClaimMaxRunSeconds.Value) : true);
    }

    /// <summary>
    /// A row with no live claim at <paramref name="now"/> - the exact negation
    /// of <see cref="Live"/>, written out rather than derived from it: every
    /// <c>&gt;=</c> becomes <c>&lt;</c>, every <c>== null</c> becomes
    /// <c>!= null</c> and back.
    /// </summary>
    private Expression<Func<EfHatchIssue, bool>> Takeable(DateTimeOffset now)
    {
        var cutoff = Cutoff(now);
        var globalCutoff = QuietCutoff(now);

        return i => i.ClaimToken == null || i.ClaimHeartbeatAt == null || i.ClaimHeartbeatAt < cutoff
            || (i.ClaimQuietLimitSeconds > 0
                ? (i.ClaimChatterAt ?? i.ClaimedAt) < now.AddSeconds(-i.ClaimQuietLimitSeconds.Value)
                : (globalCutoff != null && (i.ClaimChatterAt ?? i.ClaimedAt) < globalCutoff))
            // A CASE, not an AND: Postgres does not promise AND short-circuits, and
            // the interval is built from a column that is null on every claim
            // with no cap - the same reason the quiet window above is a ternary.
            || (i.ClaimMaxRunSeconds > 0 ? i.ClaimedAt < now.AddSeconds(-i.ClaimMaxRunSeconds.Value) : false);
    }

    /// <summary>
    /// The claim as a client draws it, or null where there is none <em>or it
    /// has expired</em>. A dead claim is not handed out to be drawn: nobody
    /// downstream should have to redo this arithmetic, and a card showing a
    /// holder that stopped existing four hours ago is worse than a card showing
    /// nothing.
    /// </summary>
    public IssueClaimDto? Project(ClaimSnapshot? claim, DateTimeOffset now) =>
        IsLive(claim, now)
            ? new IssueClaimDto(
                claim!.ClaimedBy ?? "", claim.Runner ?? "",
                claim.ClaimedAt ?? claim.HeartbeatAt!.Value, claim.HeartbeatAt!.Value,
                claim.Chatter, claim.ChatterAt,
                TtlSeconds, WindowFor(claim))
            : null;

    /// <summary>
    /// The one sentence a live claim prints, wherever it is printed: in the
    /// <c>409</c> refusing a second claim, in the row <c>work/queue</c> folds,
    /// and in the dispatch <c>work/{key}</c> refuses. One method called three
    /// times, so a holder-shaped fold cannot come to read three ways.
    /// </summary>
    /// <param name="subject">
    /// What is being worked, from the reader's side: <c>this</c> for the issue
    /// itself, or a relative's key and where it sits, as in
    /// <c>HA-12, above this,</c> with its own comma, since a clause set off by
    /// commas needs one on each side - so the three shapes a fold can take are one
    /// format string and cannot drift apart.
    /// </param>
    public string Sentence(ClaimSnapshot claim, DateTimeOffset now, string subject = "this") =>
        $"{claim.ClaimedBy} is working {subject} from {claim.Runner}, last heard from {Ago(claim.HeartbeatAt, now)}";

    /// <summary>
    /// How long ago, at the resolution somebody reading a refusal at a terminal
    /// cares about. Seconds under a minute because the interesting case is a
    /// lease taken moments ago by the runner in the next window; minutes after
    /// that, because past a minute nobody is counting.
    /// </summary>
    private static string Ago(DateTimeOffset? at, DateTimeOffset now)
    {
        if (at is not { } beat) return "never";

        var since = now - beat;
        if (since < TimeSpan.FromSeconds(10)) return "just now";
        if (since < TimeSpan.FromMinutes(1)) return $"{(int)since.TotalSeconds} seconds ago";

        var minutes = (int)since.TotalMinutes;
        return minutes == 1 ? "1 minute ago" : $"{minutes} minutes ago";
    }

    // ---- The line of the tree ----

    /// <summary>
    /// The board's tree and its live claims, read once and judged against one
    /// instant - the input to <see cref="ClaimLineage.Holder"/>.
    /// </summary>
    /// <remarks>
    /// Two <c>AsNoTracking</c> reads, the second of which is the negation of
    /// the predicate <see cref="TryTakeAsync"/> writes under. The tree comes
    /// out in <c>(Rank, Id)</c> order so that the children of each node are
    /// already in the order the board draws them, which is the order
    /// <see cref="ClaimLineage.Holder"/> names a holder in.
    /// </remarks>
    public async Task<ClaimLineage> LineageAsync(HatchContext db, IActorDirectory actors, DateTimeOffset now, CancellationToken ct, PriorityTree? priorities = null)
    {
        priorities ??= await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);

        // Off the house-wide tree rather than a scoped read of Issues, with the
        // caller's own scope applied here instead: an id outside it is left out
        // of parents and keys exactly as the old scoped query left it out of
        // its own result, so a hidden ancestor still stops a climb and a hidden
        // descendant is never named. The live set comes the same way, by
        // IsLive against the claim the tree already carries - no second read.
        var parents = new Dictionary<long, long?>();
        var keys = new Dictionary<long, string>();
        var live = new Dictionary<long, ClaimSnapshot>();

        foreach (var id in priorities.OrderedIds)
        {
            if (!priorities.TryGet(id, out var row) || !db.CanSeeProject(priorities.ProjectOf(id))) continue;

            parents[id] = row.ParentId;
            keys[id] = row.Key;

            if (priorities.Claim(id) is { } claim && IsLive(claim, now)) live[id] = claim;
        }

        var children = new Dictionary<long, List<long>>();
        foreach (var id in priorities.OrderedIds)
        {
            // A parent id pointing at nothing, or outside the scope above, is
            // a root, as it is in Rollup.
            if (!parents.TryGetValue(id, out var parentId)) continue;
            if (parentId is not { } parent || !parents.ContainsKey(parent)) continue;

            if (!children.TryGetValue(parent, out var siblings)) children[parent] = siblings = [];
            siblings.Add(id);
        }

        // Which tasks share a parent's branch, and which parent: two of them
        // working at once push to the same branch. Read only when something
        // holds a claim at all - a lineage with nobody in it never asks.
        var shared = new Dictionary<long, long>();
        if (live.Count > 0)
            foreach (var id in keys.Keys)
                if (priorities.SharedStoryOf(id) is { } story) shared[id] = story;

        return new ClaimLineage(this, now, parents, keys, children, live, shared);
    }

    /// <summary>
    /// Runs after a take has landed, and answers the sentence naming a relative
    /// who holds a live claim - having let go of the new lease first - or null
    /// where the line is clear and the take stands.
    /// </summary>
    /// <remarks>
    /// Take first, then look. A conditional <c>UPDATE</c> fences one row and a
    /// line of the tree is many, so two takes on a parent and its child from
    /// one pre-claim state each write their own row and no <c>WHERE</c> can see
    /// the other. Looking after the write does: whichever take looks second
    /// sees the first. The worst case is that both look before either lets go
    /// and both release, and the next pass tries again; two runners never both
    /// keep a claim.
    /// </remarks>
    public async Task<string?> ConfirmLineAsync(
        HatchContext db, IActorDirectory actors, long issueId, Guid token, DateTimeOffset now, CancellationToken ct)
    {
        var lineage = await LineageAsync(db, actors, now, ct);
        if (lineage.Holder(issueId, token) is not { } sentence) return null;

        await TryReleaseAsync(db, issueId, token, ct);
        return sentence;
    }

    // ---- The writes ----

    /// <summary>
    /// Takes the lease, and answers whether it was taken. One conditional
    /// <c>UPDATE</c>: the <c>WHERE</c> is the exact negation of
    /// <see cref="IsLive"/>, so the guarantee lives on the write and two
    /// requests that both decided against the same pre-claim state cannot both
    /// come away holding it.
    /// </summary>
    /// <remarks>
    /// The chatter is cleared with the take. A new lease does not inherit the
    /// last one's last words. All three playbook columns are written whatever
    /// the take named, so a takeover never inherits the lapsed lease's window
    /// or cap: <paramref name="playbookId"/> is the table row to store (null
    /// for a file row, which has none), <paramref name="quietLimitSeconds"/> the
    /// window the named playbook carries (null for the board's own) and
    /// <paramref name="maxRunSeconds"/> its run cap (null for none).
    /// </remarks>
    public async Task<bool> TryTakeAsync(
        HatchContext db, long issueId, Guid token, string actor, string runner, int? playbookId,
        int? quietLimitSeconds, int? maxRunSeconds, DateTimeOffset now, CancellationToken ct)
    {
        return await db.Issues
            .Where(i => i.Id == issueId)
            .Where(Takeable(now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimToken, token)
                .SetProperty(i => i.ClaimedBy, actor)
                .SetProperty(i => i.ClaimRunner, runner)
                .SetProperty(i => i.ClaimedAt, now)
                .SetProperty(i => i.ClaimHeartbeatAt, now)
                .SetProperty(i => i.ClaimChatter, (string?)null)
                .SetProperty(i => i.ClaimChatterAt, (DateTimeOffset?)null)
                .SetProperty(i => i.ClaimPlaybookId, playbookId)
                .SetProperty(i => i.ClaimQuietLimitSeconds, quietLimitSeconds)
                .SetProperty(i => i.ClaimMaxRunSeconds, maxRunSeconds), ct) == 1;
    }

    /// <summary>
    /// Refreshes a live lease, and answers whether there was one to refresh.
    /// Both halves of the predicate matter: the token fences a runner whose
    /// lease was retaken, and the cutoff ends a lease whose own token is still
    /// on the row - once it is over it is over, and a late heartbeat does not
    /// resurrect it.
    /// </summary>
    /// <param name="chatter">
    /// The line to carry: null leaves whatever is there alone, and an empty
    /// string clears it. Already normalised by the caller - see
    /// <see cref="IssueClaimController"/>.
    /// </param>
    /// <param name="playbook">
    /// Null - no playbook named - leaves <c>ClaimPlaybookId</c>,
    /// <c>ClaimQuietLimitSeconds</c> and <c>ClaimMaxRunSeconds</c> alone. A
    /// value overwrites all three: its <c>Id</c> is the table row to store,
    /// null for a repo-sourced file row (which has none), its <c>Limit</c> the
    /// window the playbook carries, null for the board's own, and its
    /// <c>MaxRun</c> the run cap it carries, null for none. A tuple rather than a bare id, because
    /// "a file row was named" and "nothing was named" are different writes.
    /// </param>
    public async Task<bool> TryRefreshAsync(
        HatchContext db, long issueId, Guid token, string? chatter, (int? Id, int? Limit, int? MaxRun)? playbook, DateTimeOffset now,
        CancellationToken ct)
    {
        var live = db.Issues.Where(i => i.Id == issueId && i.ClaimToken == token).Where(Live(now));

        var written = (chatter, playbook) switch
        {
            (null, null) => await live.ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimHeartbeatAt, now), ct),
            (null, { } p) => await live.ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimHeartbeatAt, now)
                .SetProperty(i => i.ClaimPlaybookId, p.Id)
                .SetProperty(i => i.ClaimQuietLimitSeconds, p.Limit)
                .SetProperty(i => i.ClaimMaxRunSeconds, p.MaxRun), ct),
            ("", null) => await live.ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimHeartbeatAt, now)
                .SetProperty(i => i.ClaimChatter, (string?)null)
                .SetProperty(i => i.ClaimChatterAt, (DateTimeOffset?)null), ct),
            ("", { } p) => await live.ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimHeartbeatAt, now)
                .SetProperty(i => i.ClaimChatter, (string?)null)
                .SetProperty(i => i.ClaimChatterAt, (DateTimeOffset?)null)
                .SetProperty(i => i.ClaimPlaybookId, p.Id)
                .SetProperty(i => i.ClaimQuietLimitSeconds, p.Limit)
                .SetProperty(i => i.ClaimMaxRunSeconds, p.MaxRun), ct),
            (_, null) => await live.ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimHeartbeatAt, now)
                .SetProperty(i => i.ClaimChatter, chatter)
                .SetProperty(i => i.ClaimChatterAt, (DateTimeOffset?)now), ct),
            (_, { } p) => await live.ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ClaimHeartbeatAt, now)
                .SetProperty(i => i.ClaimChatter, chatter)
                .SetProperty(i => i.ClaimChatterAt, (DateTimeOffset?)now)
                .SetProperty(i => i.ClaimPlaybookId, p.Id)
                .SetProperty(i => i.ClaimQuietLimitSeconds, p.Limit)
                .SetProperty(i => i.ClaimMaxRunSeconds, p.MaxRun), ct),
        };

        return written == 1;
    }

    /// <summary>
    /// Clears the lease this token holds, and answers whether it held one.
    /// Unlike <see cref="TryRefreshAsync"/> there is no cutoff in the
    /// predicate: a matching token may tidy up a lease that expired underneath
    /// it, because the row is still the holder's and nobody else has taken it.
    /// </summary>
    public async Task<bool> TryReleaseAsync(
        HatchContext db, long issueId, Guid token, CancellationToken ct) =>
        await Clear(db.Issues.Where(i => i.Id == issueId && i.ClaimToken == token), ct) == 1;

    /// <summary>
    /// Clears whatever is there, whoever holds it - the operator's clobber, and
    /// the only write here with no token in its predicate. Answers whether
    /// there was anything to clear, so releasing an unclaimed issue can write
    /// no event.
    /// </summary>
    public async Task<bool> ClearAsync(
        HatchContext db, long issueId, CancellationToken ct) =>
        await Clear(db.Issues.Where(i => i.Id == issueId && i.ClaimToken != null), ct) == 1;

    /// <summary>The ten columns back to unclaimed, written once so the two release lanes cannot clear different things.</summary>
    private static Task<int> Clear(IQueryable<EfHatchIssue> rows, CancellationToken ct) =>
        rows.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.ClaimToken, (Guid?)null)
            .SetProperty(i => i.ClaimedBy, (string?)null)
            .SetProperty(i => i.ClaimRunner, (string?)null)
            .SetProperty(i => i.ClaimedAt, (DateTimeOffset?)null)
            .SetProperty(i => i.ClaimHeartbeatAt, (DateTimeOffset?)null)
            .SetProperty(i => i.ClaimChatter, (string?)null)
            .SetProperty(i => i.ClaimChatterAt, (DateTimeOffset?)null)
            .SetProperty(i => i.ClaimPlaybookId, (int?)null)
            .SetProperty(i => i.ClaimQuietLimitSeconds, (int?)null)
            .SetProperty(i => i.ClaimMaxRunSeconds, (int?)null), ct);
}

/// <summary>
/// An issue's nine claim columns, lifted off the row so that everything
/// judging a claim - a controller with an entity in hand, a scan with a
/// projection, a board read that never materialised an entity at all - asks the
/// same question of the same shape.
/// </summary>
public sealed record ClaimSnapshot(
    Guid? Token,
    string? ClaimedBy,
    string? Runner,
    DateTimeOffset? ClaimedAt,
    DateTimeOffset? HeartbeatAt,
    string? Chatter,
    DateTimeOffset? ChatterAt,
    int? QuietLimitSeconds = null,
    int? MaxRunSeconds = null)
{
    public static ClaimSnapshot Of(EfHatchIssue issue) => new(
        issue.ClaimToken,
        issue.ClaimedBy,
        issue.ClaimRunner,
        issue.ClaimedAt,
        issue.ClaimHeartbeatAt,
        issue.ClaimChatter,
        issue.ClaimChatterAt,
        issue.ClaimQuietLimitSeconds,
        issue.ClaimMaxRunSeconds);
}


/// <summary>
/// Who is working what, along each line of the tree, judged against one
/// instant. Answers the one question the dispatcher and the take both ask: does
/// somebody hold a live claim on an ancestor or a descendant of this issue?
/// </summary>
/// <remarks>
/// Ancestor or descendant, and nothing else. Siblings and cousins share no line
/// - a parent's session builds what its children describe, and no other pair
/// can duplicate each other. The one exception is two tasks under a story that
/// shares one branch and one pull request: they are siblings and they push to
/// the same branch, so they are one line for the purpose of who may be working.
/// </remarks>
public sealed class ClaimLineage
{
    /// <summary>A lineage with nobody in it, for a refused scan.</summary>
    public static readonly ClaimLineage Empty = new(null, default, [], [], [], [], []);

    private readonly IssueClaims? _claims;
    private readonly DateTimeOffset _now;
    private readonly Dictionary<long, long?> _parents;
    private readonly Dictionary<long, string> _keys;
    private readonly Dictionary<long, List<long>> _children;
    private readonly Dictionary<long, ClaimSnapshot> _live;
    private readonly Dictionary<long, long> _sharedStory;

    internal ClaimLineage(
        IssueClaims? claims, DateTimeOffset now,
        Dictionary<long, long?> parents, Dictionary<long, string> keys,
        Dictionary<long, List<long>> children, Dictionary<long, ClaimSnapshot> live,
        Dictionary<long, long> sharedStory)
    {
        _sharedStory = sharedStory;
        _claims = claims;
        _now = now;
        _parents = parents;
        _keys = keys;
        _children = children;
        _live = live;
    }

    /// <summary>
    /// The sentence naming who is working a relative of this issue, or null.
    /// </summary>
    /// <param name="heldToken">
    /// The caller's own token: a claim carrying it is the caller's and folds
    /// nothing, up or down - a session holding a story must still be able to
    /// read its own tasks.
    /// </param>
    /// <remarks>
    /// One holder. Up first, nearest ancestor first, with a <c>seen</c> guard
    /// for the same reason <c>DependencyGate.Unmet</c> has one; then down,
    /// breadth-first in board order, so the nearest descendant is the one named.
    /// The issue's own claim is not this method's business.
    /// </remarks>
    public string? Holder(long issueId, Guid? heldToken)
    {
        if (_claims is null || _live.Count == 0) return null;

        var seen = new HashSet<long> { issueId };
        long? at = _parents.GetValueOrDefault(issueId);

        while (at is { } id && seen.Add(id))
        {
            if (Named(id, heldToken, "above this") is { } above) return above;

            at = _parents.GetValueOrDefault(id);
        }

        seen = [issueId];
        var generation = new List<long> { issueId };

        while (generation.Count > 0)
        {
            var next = new List<long>();

            foreach (var id in generation)
            foreach (var child in _children.TryGetValue(id, out var kids) ? kids : [])
            {
                if (!seen.Add(child)) continue;

                if (Named(child, heldToken, "below this") is { } below) return below;

                next.Add(child);
            }

            generation = next;
        }

        // Then sideways, for a task whose parent shares one branch: a sibling
        // under the same parent that somebody is working would be pushing to the
        // very branch this one would. Claimed ones only, in the order they were filed, so the
        // sentence names the same sibling on every pass.
        if (_sharedStory.TryGetValue(issueId, out var story))
        {
            foreach (var id in _live.Keys.Where(id => id != issueId && _sharedStory.GetValueOrDefault(id, -1) == story)
                         .Order())
            {
                if (Named(id, heldToken, "sharing its parent's branch") is { } beside) return beside;
            }
        }

        return null;
    }

    private string? Named(long id, Guid? heldToken, string where)
    {
        if (!_live.TryGetValue(id, out var claim) || claim.Token == heldToken) return null;

        return _claims!.Sentence(claim, _now, $"{_keys.GetValueOrDefault(id, "an issue")}, {where},");
    }
}
