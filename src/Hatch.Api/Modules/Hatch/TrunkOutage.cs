using System.Text.Json;
using Hatch.Api.Common;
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

    public static readonly IReadOnlyList<string> All = [Filed, Passed, ClosedBeforeSha, Deferred];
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
public sealed record TrunkOutage(
    bool Open, IReadOnlyList<string> Checks, string Sha, DateTimeOffset? Since, string? FixIssueKey);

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
        FixKey(row));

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
    /// Every trunk that names an issue as its fix, in one query. It reads the
    /// columns of the outage and the fix's key, never the fix issue's own row:
    /// a scan that loads no description must not load one here.
    /// </summary>
    public static async Task<TrunkOutageMap> OpenFixesAsync(HatchContext db, CancellationToken ct)
    {
        var rows = await db.TrunkBuilds.AsNoTracking()
            .Where(t => t.FixIssueId != null)
            .Select(t => new
            {
                t.Canonical, t.Trunk, t.Verdict, t.Failing, t.OutageChecks, t.Sha, t.FailingSince,
                ProjectKey = t.FixIssue!.Project!.Key,
                t.FixIssue.Number,
            })
            .ToListAsync(ct);

        return new TrunkOutageMap(rows.ToDictionary(
            r => (r.Canonical, r.Trunk),
            r => new TrunkOutage(
                TrunkBuildFailing.Is(r.Verdict, r.Failing),
                EfHatchTrunkBuild.ReadOutageChecks(r.OutageChecks),
                r.Sha,
                r.FailingSince,
                IssueKey.Format(r.ProjectKey, r.Number))));
    }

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
    /// staging the event on each issue let go. Not saved.
    /// </summary>
    public static async Task LetGoAsync(
        HatchContext db, IReadOnlyCollection<long> issueIds, string why, string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (issueIds.Count == 0) return;

        var rows = await db.TrunkBuilds
            .Include(t => t.FixIssue).ThenInclude(i => i!.Project)
            .Where(t => t.FixIssueId != null && issueIds.Contains(t.FixIssueId.Value))
            .ToListAsync(ct);

        foreach (var row in rows) LetGo(db, row, why, actor, now);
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
    }

    /// <summary>Names <paramref name="issue"/> as the fix for <paramref name="row"/> and stages the event on it. Not saved.</summary>
    public static void Name(HatchContext db, EfHatchTrunkBuild row, EfHatchIssue issue, string projectKey, string why, string actor, DateTimeOffset now)
    {
        row.FixIssueId = issue.Id;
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
