using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rework report read for its two windows alone: the rows
/// <see cref="ReworkReport.Fold"/> needs to answer what it would from every event
/// and session there is. <see cref="ReportsController.GetRework"/> goes through here.
/// </summary>
/// <remarks>
/// <para>Three reads, all through <c>db</c>, whose query filters already narrow
/// issues, events and sessions to what the caller sees.</para>
/// <para>First, the <c>status_changed</c> events of every issue that moved in
/// <c>[previousFrom, to)</c> - the whole of their history before <c>to</c>, not
/// the window's cut of it, since a ticket reopened and done again must not count
/// as done now. Second, for the issues the fold would say merged in the two
/// windows, their build and merge checks. Third, sessions: every one of an issue
/// done or merged in them, and every errored one that ended in them.</para>
/// <para>Which issues are done or merged is <see cref="ReworkReport.MilestonesOf"/>'s
/// to say, so this read and the fold cannot disagree.</para>
/// </remarks>
internal static class ReworkRead
{
    internal static async Task<ReworkReport.Result> ReadAsync(
        HatchContext db, IReadOnlyList<TimelineReport.Row> rows, IReadOnlyList<ReworkReport.Project> projects,
        IReadOnlyList<EfHatchStatus> statuses, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var previousFrom = ReworkReport.PreviousFrom(rows, from, to);
        var projectIds = projects.Select(p => p.Id).ToList();
        var kept = rows.Where(r => projectIds.Contains(r.ProjectId)).ToList();

        var moved = await db.IssueEvents.AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && e.At >= previousFrom && e.At < to
                && projectIds.Contains(e.Issue!.ProjectId))
            .Select(e => e.IssueId)
            .Distinct()
            .ToListAsync(ct);

        var moves = await db.IssueEvents.AsNoTracking()
            .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged && e.At < to && moved.Contains(e.IssueId))
            .Select(e => new FlowReport.Event(e.IssueId, e.Id, e.Kind, e.At, e.Payload))
            .ToListAsync(ct);

        var milestones = ReworkReport.MilestonesOf(kept, moves, statuses);
        var doneIds = milestones.Done.Where(d => d.Value >= previousFrom && d.Value < to).Select(d => d.Key).ToList();
        var mergedIds = milestones.Merged.Where(m => m.Value.At >= previousFrom && m.Value.At < to).Select(m => m.Key).ToList();

        var checks = mergedIds.Count == 0
            ? []
            : await db.IssueEvents.AsNoTracking()
                .Where(e => (e.Kind == EfHatchIssueEvent.BuildCheckChanged || e.Kind == EfHatchIssueEvent.MergeCheckChanged)
                    && e.At < to && mergedIds.Contains(e.IssueId))
                .Select(e => new FlowReport.Event(e.IssueId, e.Id, e.Kind, e.At, e.Payload))
                .ToListAsync(ct);

        var wanted = doneIds.Concat(mergedIds).Distinct().ToList();
        var sessions = await db.WorkLog.AsNoTracking()
            .Where(w => wanted.Contains(w.IssueId)
                || (w.IsError && w.EndedAt >= previousFrom && w.EndedAt < to && projectIds.Contains(w.Issue!.ProjectId)))
            .Select(w => new ReworkReport.Session(
                w.IssueId, w.EndedAt, w.IsError,
                w.InputTokens + w.OutputTokens + w.CacheCreationTokens + w.CacheReadTokens,
                w.CostUsd, w.PlaybookFromStatusId))
            .ToListAsync(ct);

        return ReworkReport.Fold(rows, projects, [.. moves, .. checks], sessions, statuses, from, to);
    }
}
