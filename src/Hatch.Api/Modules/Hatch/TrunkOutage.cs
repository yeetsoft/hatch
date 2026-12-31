using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Why <see cref="EfHatchIssueEvent.TrunkFixChanged"/> was written: the <c>why</c> in its payload.</summary>
public static class TrunkFixReasons
{
    /// <summary>A bug was filed from the failing trunk and attached to it.</summary>
    public const string Filed = "filed";

    /// <summary>A build on the trunk passed, so the outage is over.</summary>
    public const string Passed = "passed";

    /// <summary>A failing verdict arrived for a sha first heard after the issue reached a terminal column.</summary>
    public const string ClosedBeforeSha = "closed-before-sha";

    /// <summary>The issue moved to a deferred column.</summary>
    public const string Deferred = "deferred";

    /// <summary>A person ticked the issue as the trunk's fix.</summary>
    public const string Ticked = "ticked";

    /// <summary>A person cleared the tick.</summary>
    public const string Unticked = "unticked";

    /// <summary>A person ticked another issue, which took the name from this one.</summary>
    public const string Replaced = "replaced";

    /// <summary>A pre-approved issue already in flight was elected to carry the fix, and no bug was filed.</summary>
    public const string Elected = "elected";

    /// <summary>An elected issue was let go because no runner worked it for <see cref="TrunkFixQuiet.Window"/>; a bug is filed in its place.</summary>
    public const string Quiet = "quiet";

    public static readonly IReadOnlyList<string> All = [Filed, Passed, ClosedBeforeSha, Deferred, Elected, Ticked, Unticked, Replaced, Quiet];
}

/// <summary>
/// One trunk's outage as the board holds it - what <see cref="TrunkOutages"/>
/// answers, so no later story reads the table itself.
/// </summary>
/// <param name="Open">Whether the trunk counts as failing - <see cref="TrunkBuildFailing.Is"/>.</param>
/// <param name="Checks">Every check name failed since the outage began; empty when none has.</param>
/// <param name="Sha">The trunk's tip the verdict is about.</param>
/// <param name="Since">When the trunk began failing, or null where it is not failing or that was not kept.</param>
/// <param name="FixIssueKey">The issue fixing it, or null when none is named.</param>
/// <param name="FixIssueId">The id of the same issue, which a judge compares against the issue it is asked about; null when none is named.</param>
/// <param name="Ended">The last outage that ended - what it failed, the sha that passed and when - or null where none has.</param>
public sealed record TrunkOutage(
    bool Open, IReadOnlyList<string> Checks, string Sha, DateTimeOffset? Since, string? FixIssueKey, long? FixIssueId = null,
    EndedOutage? Ended = null);

/// <summary>
/// An outage that is over: the checks it failed, the trunk's sha that passed and
/// when the board heard it. Kept so a branch whose build failed only as the trunk did
/// is judged against it once the trunk is passing again.
/// </summary>
public sealed record EndedOutage(IReadOnlyList<string> Checks, string Sha, DateTimeOffset At)
{
    /// <summary>The ended outage a stored row holds, or null where none has ended.</summary>
    public static EndedOutage? Read(string? checks, string? sha, DateTimeOffset? at) =>
        at is { } when && sha is not null && EfHatchTrunkBuild.ReadOutageChecks(checks) is { Count: > 0 } names
            ? new EndedOutage(names, sha, when)
            : null;

    /// <summary>
    /// Whether a failed build is the ended outage's: it began before the pass, so the
    /// trunk's fault could be why; it fails at least one check and every one is among
    /// the outage's; and the branch it is about does not already hold the trunk, so
    /// bringing it current is something that could change the build. Where the trunk
    /// is failing again the outage is not ended and the caller has none to ask.
    /// </summary>
    public bool Covers(EfHatchBuildCheck build, EfHatchMergeCheck merge)
    {
        if (build.ShaSince >= At || merge.HoldsTrunk == true) return false;

        var names = EfHatchBuildCheck.ReadFailing(build.Failing).Select(f => f.Name).ToList();
        return names.Count > 0 && names.All(n => Checks.Contains(n, StringComparer.Ordinal));
    }
}

/// <summary>
/// Every trunk's open fix, keyed by repository and trunk branch, loaded once per
/// pass so the merge judge can ask about a trunk without a query of its own.
/// </summary>
public sealed class TrunkOutageMap
{
    /// <summary>A map that names no outage: every answer is as it was without one.</summary>
    public static readonly TrunkOutageMap Empty = new([]);

    private readonly Dictionary<(string Canonical, string Trunk), TrunkOutage> _outages;

    public TrunkOutageMap(Dictionary<(string Canonical, string Trunk), TrunkOutage> outages) => _outages = outages;

    /// <summary>
    /// Every issue a trunk names as its fix, failing or not: the order of the board, the walk
    /// and the merge train puts these first.
    /// </summary>
    public IReadOnlySet<long> FixIssueIds =>
        _outages.Values.Where(o => o.FixIssueId is not null).Select(o => o.FixIssueId!.Value).ToHashSet();

    /// <summary>
    /// Whether <paramref name="issueId"/> is the named fix of a trunk that is
    /// failing now, in one of <paramref name="canonicals"/>.
    /// </summary>
    public bool IsFixing(long issueId, IEnumerable<string> canonicals)
    {
        var repositories = canonicals.ToHashSet(StringComparer.Ordinal);
        return _outages.Any(o => o.Value.Open && o.Value.FixIssueId == issueId && repositories.Contains(o.Key.Canonical));
    }

    /// <summary>The outage that last ended on one trunk, or null while the trunk is failing or none has ended.</summary>
    public EndedOutage? Ended(string canonical, string trunk) =>
        _outages.TryGetValue((canonical, trunk), out var outage) && !outage.Open ? outage.Ended : null;

    /// <summary>The outage on one trunk, only while it is failing and an issue is named as its fix.</summary>
    public TrunkOutage? For(string canonical, string trunk) =>
        _outages.TryGetValue((canonical, trunk), out var outage) && outage.Open && outage.FixIssueKey is not null
            ? outage
            : null;
}

/// <summary>
/// The one reader of a trunk's outage. A row's fix issue is read through
/// <c>Include(FixIssue).ThenInclude(Project)</c> where a key is needed.
/// </summary>
public static class TrunkOutages
{
    /// <summary>The outage a stored row describes. <see cref="EfHatchTrunkBuild.FixIssue"/> and its project must be loaded for the key to be there.</summary>
    public static TrunkOutage Of(EfHatchTrunkBuild row) => new(
        TrunkBuildFailing.Is(row.Verdict, row.Failing),
        EfHatchTrunkBuild.ReadOutageChecks(row.OutageChecks),
        row.Sha,
        row.FailingSince,
        FixKey(row),
        row.FixIssueId,
        EndedOutage.Read(row.EndedChecks, row.EndedSha, row.EndedAt));

    /// <summary>The key of the issue a row names, or null. Needs the issue and its project loaded.</summary>
    public static string? FixKey(EfHatchTrunkBuild row) =>
        row.FixIssue is { } fix ? IssueKey.Format(fix.Project!.Key, fix.Number) : null;

    /// <summary>The outage on one repository's trunk, or null where the board holds no verdict for it (or the caller may not read it).</summary>
    public static async Task<TrunkOutage?> ForAsync(HatchContext db, string canonical, string trunk, CancellationToken ct)
    {
        var row = await db.TrunkBuilds.AsNoTracking()
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .FirstOrDefaultAsync(t => t.Canonical == canonical && t.Trunk == trunk, ct);
        return row is null ? null : Of(row);
    }

    /// <summary>
    /// Every trunk that names an issue as its fix, or has an outage that ended, in one query. It reads the
    /// columns of the outage and the fix's key, never the fix issue's own row:
    /// a scan that loads no description must not load one here. The order of the
    /// board may not depend on which repositories the caller can see, so the trunk
    /// query filter is off: only a trunk's own columns and the fix's id are read, and
    /// the merge judge asks only about the trunks of a row's own repositories. The
    /// fix's key comes from <paramref name="tree"/> where the caller holds one, and
    /// otherwise from one read of the issues by id, which the caller's own scope
    /// filters: a fix the caller cannot see has no key, so no row waits for it.
    /// </summary>
    public static async Task<TrunkOutageMap> OpenFixesAsync(HatchContext db, IActorDirectory actors, CancellationToken ct, PriorityTree? tree = null)
    {
        var rows = await db.TrunkBuilds.AsNoTracking().IgnoreQueryFilters()
            .Where(t => t.FixIssueId != null || t.EndedAt != null)
            .Select(t => new
            {
                t.Canonical, t.Trunk, t.Verdict, t.Failing, t.OutageChecks, t.Sha, t.FailingSince, t.FixIssueId,
                t.EndedChecks, t.EndedSha, t.EndedAt,
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return TrunkOutageMap.Empty;

        var fixIds = rows.Where(r => r.FixIssueId is not null).Select(r => r.FixIssueId!.Value).Distinct().ToList();
        Dictionary<long, string> keys = [];
        if (fixIds.Count > 0 && tree is not null)
        {
            foreach (var id in fixIds)
                if (tree.TryGet(id, out var row)) keys[id] = row.Key;
        }
        else if (fixIds.Count > 0)
        {
            var ids = fixIds;
            keys = (await db.Issues.AsNoTracking().Where(i => ids.Contains(i.Id))
                    .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
                    .ToListAsync(ct))
                .ToDictionary(i => i.Id, i => IssueKey.Format(i.ProjectKey, i.Number));
        }

        // A parked fix holds nothing: the trunk reads as having no fix named. The
        // row keeps the name, so it counts again when the ticket comes back.
        var parked = await ParkedAsync(db, actors, tree, fixIds, ct);
        var named = rows.Select(r => r.FixIssueId is { } id && parked.Contains(id) ? r with { FixIssueId = null } : r).ToList();

        return new TrunkOutageMap(named.ToDictionary(
            r => (r.Canonical, r.Trunk),
            r => new TrunkOutage(
                TrunkBuildFailing.Is(r.Verdict, r.Failing),
                EfHatchTrunkBuild.ReadOutageChecks(r.OutageChecks),
                r.Sha,
                r.FailingSince,
                r.FixIssueId is { } fixId ? keys.GetValueOrDefault(fixId) : null,
                r.FixIssueId,
                EndedOutage.Read(r.EndedChecks, r.EndedSha, r.EndedAt))));
    }

    /// <summary>
    /// The outage on every trunk of <paramref name="canonicals"/>, in one query,
    /// keyed on the repository and the trunk. A trunk the board holds no verdict
    /// for has no entry.
    /// </summary>
    public static Task<IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>> ForAsync(
        HatchContext db, IEnumerable<string> canonicals, IActorDirectory actors, CancellationToken ct) =>
        ForAsync(db, canonicals, actors, null, ct);

    /// <summary>As <see cref="ForAsync(HatchContext, IEnumerable{string}, IActorDirectory, CancellationToken)"/>, for a caller that holds a tree.</summary>
    public static Task<IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>> ForAsync(
        HatchContext db, IEnumerable<string> canonicals, PriorityTree tree, CancellationToken ct) =>
        ForAsync(db, canonicals, null, tree, ct);

    private static async Task<IReadOnlyDictionary<(string Canonical, string Trunk), TrunkOutage>> ForAsync(
        HatchContext db, IEnumerable<string> canonicals, IActorDirectory? actors, PriorityTree? tree, CancellationToken ct)
    {
        var wanted = canonicals.Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0) return new Dictionary<(string Canonical, string Trunk), TrunkOutage>();

        var rows = await db.TrunkBuilds.AsNoTracking()
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .Where(t => wanted.Contains(t.Canonical))
            .ToListAsync(ct);

        var parked = await ParkedAsync(
            db, actors, tree, rows.Where(r => r.FixIssueId is not null).Select(r => r.FixIssueId!.Value).Distinct().ToList(), ct);

        return rows.ToDictionary(
            r => (r.Canonical, r.Trunk),
            r => r.FixIssueId is { } id && parked.Contains(id) ? Of(r) with { FixIssueId = null, FixIssueKey = null } : Of(r));
    }

    /// <summary>
    /// Which of <paramref name="fixIds"/> a person has parked, read from
    /// <paramref name="tree"/> where the caller holds one and otherwise from the
    /// fixes and their ancestors alone. Nothing is read where no fix is named.
    /// </summary>
    internal static async Task<HashSet<long>> ParkedAsync(
        HatchContext db, IActorDirectory? actors, PriorityTree? tree, IReadOnlyCollection<long> fixIds, CancellationToken ct)
    {
        if (fixIds.Count == 0) return [];
        if (tree is not null) return fixIds.Where(tree.IsParked).ToHashSet();

        var statuses = await db.Statuses.AsNoTracking().ToListAsync(ct);
        var chains = await AncestorChains.ForAsync(db, actors!, fixIds, statuses, ct);
        return fixIds.Where(chains.IsParked).ToHashSet();
    }

    /// <summary>
    /// Every failing trunk of the repositories <paramref name="projectId"/> binds,
    /// whoever fixes it, ordered by repository then trunk. Rows are tracked where
    /// <paramref name="tracked"/> is set, for a caller that changes them, and then
    /// the fix issue and its project are loaded, so <see cref="FixKey"/> reads. An
    /// untracked read loads neither: the issue's read that takes it never names
    /// the fix, and a join to the fix's row would carry its description along.
    /// </summary>
    public static async Task<List<EfHatchTrunkBuild>> FailingAsync(
        HatchContext db, int projectId, bool tracked, CancellationToken ct)
    {
        var canonicals = db.ProjectRepositories.Where(r => r.ProjectId == projectId).Select(r => r.Canonical);

        var query = db.TrunkBuilds.AsQueryable();
        query = tracked
            ? query.Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            : query.AsNoTracking();

        return await query
            .Where(t => canonicals.Contains(t.Canonical))
            .Where(TrunkBuildFailing.Where)
            .OrderBy(t => t.Canonical).ThenBy(t => t.Trunk)
            .ToListAsync(ct);
    }

    /// <summary>The trunk an issue's read carries for one stored row.</summary>
    public static TrunkFixDto FixDto(EfHatchTrunkBuild row) => new(
        row.Canonical, row.Trunk, row.Sha, row.FailingSince, EfHatchTrunkBuild.ReadOutageChecks(row.OutageChecks));

    /// <summary>
    /// The trunks each of <paramref name="issueIds"/> is fixing, in one query.
    /// An issue that fixes none has no entry.
    /// </summary>
    public static async Task<Dictionary<long, IReadOnlyList<TrunkFixDto>>> FixesAsync(
        HatchContext db, IReadOnlyCollection<long> issueIds, CancellationToken ct)
    {
        if (issueIds.Count == 0) return [];

        var rows = await db.TrunkBuilds.AsNoTracking()
            .Where(t => t.FixIssueId != null && issueIds.Contains(t.FixIssueId.Value))
            .OrderBy(t => t.Canonical).ThenBy(t => t.Trunk)
            .Select(t => new { IssueId = t.FixIssueId!.Value, t.Canonical, t.Trunk, t.Sha, t.FailingSince, t.OutageChecks })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.IssueId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<TrunkFixDto>)g
                    .Select(r => new TrunkFixDto(
                        r.Canonical, r.Trunk, r.Sha, r.FailingSince, EfHatchTrunkBuild.ReadOutageChecks(r.OutageChecks)))
                    .ToList());
    }
}

/// <summary>
/// Naming and letting go of the issue fixing a trunk, with the history each
/// change writes. Events are staged, not saved: they join the save the change
/// is part of.
/// </summary>
public static class TrunkFixes
{
    /// <summary>The actor of a change a verdict made.</summary>
    public const string HatchActor = "Hatch";

    /// <summary>
    /// Lets go of every trunk that names one of <paramref name="issueIds"/>,
    /// staging the event on each issue let go. Answers how many trunks it let go
    /// of. Not saved.
    /// </summary>
    public static async Task<int> LetGoAsync(
        HatchContext db, IReadOnlyCollection<long> issueIds, string why, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (issueIds.Count == 0) return 0;

        var rows = await db.TrunkBuilds
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .Where(t => t.FixIssueId != null && issueIds.Contains(t.FixIssueId.Value))
            .ToListAsync(ct);

        foreach (var row in rows) LetGo(db, row, why, actor, now);
        return rows.Count;
    }

    /// <summary>
    /// Lets go of the issue <paramref name="row"/> names, if it names one, and
    /// stages the event on it. <see cref="EfHatchTrunkBuild.FixIssue"/> and its
    /// project must be loaded. Not saved.
    /// </summary>
    public static void LetGo(HatchContext db, EfHatchTrunkBuild row, string why, string actor, DateTimeOffset now)
    {
        if (row.FixIssue is not { } issue) return;

        Stage(db, issue.Id, row, TrunkOutages.FixKey(row), null, why, actor, now);
        row.FixIssueId = null;
        row.FixIssue = null;
        row.FixWhy = null;
        row.FixNamedAt = null;
        row.FixQuietToldAt = null;
    }

    /// <summary>Names <paramref name="issue"/> as the fix for <paramref name="row"/> and stages the event on it. Not saved.</summary>
    public static void Name(HatchContext db, EfHatchTrunkBuild row, EfHatchIssue issue, string projectKey, string why, string actor, DateTimeOffset now)
    {
        row.FixIssueId = issue.Id;
        row.FixWhy = why;
        row.FixNamedAt = now;
        row.FixQuietToldAt = null;
        Stage(db, issue.Id, row, null, IssueKey.Format(projectKey, issue.Number), why, actor, now);
    }

    private static void Stage(
        HatchContext db, long issueId, EfHatchTrunkBuild row, string? from, string? to, string why, string actor, DateTimeOffset now) =>
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issueId,
            Actor = actor,
            Kind = EfHatchIssueEvent.TrunkFixChanged,
            Payload = JsonSerializer.Serialize(IssueEventPayload.TrunkFixChanged(row.Trunk, row.Canonical, row.Sha, from, to, why)),
            At = now,
        });
}

/// <summary>
/// How long a named fix may go without a runner before the board acts on it (<see cref="TrunkFixSweepJob"/>).
/// </summary>
public static class TrunkFixQuiet
{
    /// <summary>How long no runner may have worked the named issue.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);

    /// <summary>
    /// When a runner last worked <paramref name="issue"/> as the named fix: the later of its last heartbeat and the
    /// moment it was named, so a fix is given the whole window from the day it is named. A fix named before the name's
    /// time was kept counts from when the trunk began failing, else from the sha's first sighting.
    /// </summary>
    public static DateTimeOffset LastWorked(EfHatchTrunkBuild row, EfHatchIssue issue)
    {
        var named = row.FixNamedAt ?? row.FailingSince ?? row.ShaSince;
        return issue.ClaimHeartbeatAt is { } beat && beat > named ? beat : named;
    }

    /// <summary>Whether no runner has worked the named issue for <see cref="Window"/>.</summary>
    public static bool IsQuiet(EfHatchTrunkBuild row, EfHatchIssue issue, DateTimeOffset now) =>
        now - LastWorked(row, issue) >= Window;
}
