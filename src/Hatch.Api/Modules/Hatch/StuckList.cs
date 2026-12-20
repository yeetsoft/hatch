using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One stuck ticket: which, why, and since when.</summary>
public sealed record StuckRow(long IssueId, string Key, int ProjectId, string? Title, string Reason, DateTimeOffset Began);

/// <summary>Every stuck ticket the board reads, the clock the goose keeps for each, and the instant of the read.</summary>
public sealed record StuckRead(DateTimeOffset Now, IReadOnlyList<StuckRow> Rows, IReadOnlyList<EfHatchGooseSighting> Sightings);

/// <summary>
/// The list of stuck tickets, read once for both the goose (<see cref="GooseStuckCheck"/>)
/// and a room's flow report. Three sources, unioned by issue id - the board's
/// own mark, a ready step no live runner can take, and the rings and chains of
/// <see cref="Deadlocks.Find"/> - each ticket with its reason and the instant
/// the goose first saw it stuck (the read's own instant where it has not).
/// Rows are every stuck ticket, under the bound or past it: the caller applies
/// the bound. Saves nothing and adds no row. A ticket in the board's first
/// column is left out, since it is still being written.
/// </summary>
public sealed class StuckList(HatchContext db, ReadyWork work, TimeProvider time)
{
    /// <summary>The stuck tickets, or null where the board could not be read.</summary>
    public async Task<StuckRead?> ReadAsync(CancellationToken ct)
    {
        var snapshot = await work.ReadAsync(ct);
        if (snapshot.Board is not { } scan) return null;

        var now = time.GetUtcNow();
        var steps = snapshot.ByProject.Values.SelectMany(p => p.Steps).ToList();

        // Every id this read can name, with its key and project - the mark
        // and the rings-and-chains walk both carry a ScanRow; a ready step
        // carries its own, so it needs no row lookup (TryAdd keeps the row's
        // own entry where both have one).
        var info = new Dictionary<long, (string Key, int ProjectId)>();
        foreach (var row in scan.Rows)
            info[row.Issue.Id] = (IssueKey.Format(row.Issue.Project!.Key, row.Issue.Number), row.Issue.ProjectId);
        foreach (var step in steps)
            info.TryAdd(step.IssueId, (step.Key, step.ProjectId));

        // Insertion order is marked, then untaken, then rings: the goose's sentence ties print in it.
        var ids = new HashSet<long>();
        foreach (var row in GooseStuckCheck.MarkedRows(scan.Rows, snapshot.LiveRunnerCount)) ids.Add(row.Issue.Id);
        foreach (var id in GooseStuckCheck.UntakenSteps(steps, snapshot.LiveRunnerCount)) ids.Add(id);
        foreach (var id in GooseStuckCheck.RingsAndChains(scan.Rows)) ids.Add(id);

        var sightings = await db.GooseSightings.Where(s => s.Check == GooseStuckCheck.CheckName).ToListAsync(ct);
        var rowsById = scan.Rows.ToDictionary(r => r.Issue.Id);
        var stepsById = steps.GroupBy(s => s.IssueId).ToDictionary(g => g.Key, g => g.First());

        // The board's first column is still being written: a ticket there is
        // never stuck, whatever mark or ready step put it in ids.
        var firstColumnId = Columns.Board(scan.Statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList())
            .FirstOrDefault()?.Id;
        if (firstColumnId is { } firstId)
            ids.RemoveWhere(id => rowsById.TryGetValue(id, out var r) && r.Issue.StatusId == firstId);

        var rows = ids.Where(info.ContainsKey)
            .Select(id =>
            {
                var row = rowsById.GetValueOrDefault(id);
                var (key, projectId) = info[id];
                var sighting = sightings.FirstOrDefault(s => s.Subject == key);
                return new StuckRow(
                    id, key, projectId, row?.Issue.Title,
                    StuckOwnerMessages.ReasonOf(row, stepsById.GetValueOrDefault(id), snapshot.LiveRunnerCount),
                    sighting?.BeganAt ?? now);
            })
            .ToList();

        return new StuckRead(now, rows, sightings);
    }
}
