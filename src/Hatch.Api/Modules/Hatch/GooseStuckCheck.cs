using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A person is told which tickets the board has marked stuck, and since when -
/// HA-3549's own summary of a run. It opens no finding, since it names no one
/// bug to fix: a ticket is stuck for as many reasons as there are checks above,
/// and a person reading the run wants the list and the clock, not a room
/// message per ticket. Each ticket is told once, to its project's only owner or its blockers channel: see <see cref="StuckOwnerMessages"/>.
/// </summary>
/// <remarks>
/// <para><b>What counts, by issue id.</b> Three sources, unioned:</para>
/// <list type="bullet">
/// <item>Every <see cref="ScanRow.Stuck"/> row - the board's own mark - less a
/// paused ticket (<see cref="ProjectPriorities.Paused"/> or
/// <see cref="PriorityLevels.Paused"/>), and less a merge-column row
/// (<see cref="WorkKinds.Merge"/>, <see cref="WorkKinds.Update"/>,
/// <see cref="WorkKinds.Pending"/>) when no runner is live to have driven it.</item>
/// <item>A ready step no live runner can take at all - <see cref="ReadyWork"/>'s
/// own reading, not the mark.</item>
/// <item><see cref="Deadlocks.Find"/>'s rows, trimmed by <see cref="RingsAndChains"/>:
/// a dead end counts; a row that can reach one does not, since the dead end
/// already stands for it; a row in a ring with no dead end counts, since
/// nothing there stands for anything else.</item>
/// </list>
/// <para><b>The clock</b> is a <see cref="EfHatchGooseSighting"/> row, one per
/// issue key, with a constant token: the condition this check watches is always
/// "stuck", whichever of the three sources said so, so a ticket that swaps
/// reasons keeps its clock and only dropping out of every source resets it.
/// Reconciled the way <see cref="FindingCheck.RunAsync"/> reconciles its own
/// sightings, minus the findings half - this check opens none.</para>
/// <para>It never calls <c>SaveChangesAsync</c> itself (the roster may, to drop a link whose person is gone): <see cref="GooseJob"/> does,
/// once, after every check has run.</para>
/// </remarks>
public sealed class GooseStuckCheck(
    HatchContext db, ReadyWork work, IOptions<HatchOptions> options, TimeProvider time, StuckOwnerMessages owners) : IGooseCheck
{
    /// <summary>The check's name.</summary>
    public const string CheckName = "stuck";

    /// <summary>The sighting's token: the condition is "stuck", not which of the three sources said so.</summary>
    private const string Token = "stuck";

    /// <summary>The most tickets the sentence names before it says how many more.</summary>
    private const int MostListed = 10;

    public string Name => CheckName;

    public async Task<GooseObservation> RunAsync(CancellationToken ct)
    {
        var bound = GooseSettings.StuckBound(options.Value);
        if (bound == TimeSpan.Zero)
        {
            db.GooseSightings.RemoveRange(await db.GooseSightings.Where(s => s.Check == CheckName).ToListAsync(ct));
            return new GooseObservation("turned off", "nothing standing");
        }

        var snapshot = await work.ReadAsync(ct);
        if (snapshot.Board is not { } scan) return new GooseObservation("the board could not be read", "left as it stood");

        var now = time.GetUtcNow();
        var steps = snapshot.ByProject.Values.SelectMany(p => p.Steps).ToList();

        // Every id this sweep can name, with its key and project - the mark
        // and the rings-and-chains walk both carry a ScanRow; a ready step
        // carries its own, so it needs no row lookup (TryAdd keeps the row's
        // own entry where both have one).
        var info = new Dictionary<long, (string Key, int ProjectId)>();
        foreach (var row in scan.Rows)
            info[row.Issue.Id] = (IssueKey.Format(row.Issue.Project!.Key, row.Issue.Number), row.Issue.ProjectId);
        foreach (var step in steps)
            info.TryAdd(step.IssueId, (step.Key, step.ProjectId));

        var ids = new HashSet<long>();
        foreach (var row in MarkedRows(scan.Rows, snapshot.LiveRunnerCount)) ids.Add(row.Issue.Id);
        foreach (var id in UntakenSteps(steps, snapshot.LiveRunnerCount)) ids.Add(id);
        foreach (var id in RingsAndChains(scan.Rows)) ids.Add(id);

        var candidates = ids.Where(info.ContainsKey)
            .Select(id => new FindingCandidate(info[id].Key, Token, info[id].ProjectId))
            .ToList();

        // ---- Read everything, with no mutation in between - see FindingCheck.RunAsync. ----

        var sightings = await db.GooseSightings.Where(s => s.Check == CheckName).ToListAsync(ct);
        var began = candidates.ToDictionary(
            c => c.Subject,
            c => sightings.FirstOrDefault(s => s.Subject == c.Subject)?.BeganAt ?? now,
            StringComparer.Ordinal);

        // A project's only owner hears of each ticket past the bound, once. Tickets
        // under it are not passed, so a new sighting never needs the unsaved row.
        var rowsById = scan.Rows.ToDictionary(r => r.Issue.Id);
        var stepsById = steps.GroupBy(s => s.IssueId).ToDictionary(g => g.Key, g => g.First());
        var past = ids.Where(info.ContainsKey)
            .Where(id => now - began[info[id].Key] >= bound)
            .OrderBy(id => id)
            .Select(id =>
            {
                var row = rowsById.GetValueOrDefault(id);
                var (key, projectId) = info[id];
                return new StuckOwnerMessages.StuckTicket(
                    id, key, projectId, row?.Issue.Title,
                    StuckOwnerMessages.ReasonOf(row, stepsById.GetValueOrDefault(id), snapshot.LiveRunnerCount), began[key]);
            })
            .ToList();
        var plan = await owners.PlanAsync(past, ct);

        // ---- Mutate. ----

        var activeSubjects = candidates.Select(c => c.Subject).ToHashSet(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var sighting = sightings.FirstOrDefault(s => s.Subject == candidate.Subject);
            if (sighting is null)
                db.GooseSightings.Add(new EfHatchGooseSighting
                {
                    Check = CheckName, Subject = candidate.Subject, Token = Token,
                    ProjectId = candidate.ProjectId, BeganAt = now,
                });
            else
                sighting.ProjectId = candidate.ProjectId;
        }

        foreach (var stale in sightings.Where(s => !activeSubjects.Contains(s.Subject)))
            db.GooseSightings.Remove(stale);

        // Queued after the sighting changes, so the roster's own save never lands mid-change.
        var told = await owners.QueueAsync(plan, ct);
        var heard = told == 0 && plan.NowhereToGo == 0 ? "" : $"; {told} told, {plan.NowhereToGo} with nowhere to go";

        return new GooseObservation(Looked(candidates, began, now, bound) + heard, Concluded(candidates, began, now, bound));
    }

    /// <summary>
    /// The board's own mark, less a paused ticket - paused is the operator's
    /// own choice to set this project or priority aside, not a failure to
    /// drive it - and less a merge-column row with no live runner to have
    /// driven it at all (<see cref="Dispatch.BlockedWithKind"/> marks that row
    /// stuck unconditionally). A review row waiting on a driver is marked the
    /// same way and carries <see cref="WorkKinds.Conflicts"/>, so it is not told
    /// apart here and stays counted - a known limit, not a bug.
    /// </summary>
    private static IEnumerable<ScanRow> MarkedRows(IReadOnlyList<ScanRow> rows, int liveRunnerCount) =>
        rows.Where(r => r.Stuck
            && r.ProjectLevel != ProjectPriorities.Paused
            && r.EffectivePriority != PriorityLevels.Paused
            && (liveRunnerCount > 0 || r.Kind is not (WorkKinds.Merge or WorkKinds.Update or WorkKinds.Pending)));

    /// <summary>
    /// A ready step no live runner can take at all - <see cref="ReadyWork"/>'s
    /// own reading, not the mark. Empty where no runner is live at all: with
    /// nobody watching the board, "nobody can take this one" says nothing a
    /// person does not already know.
    /// </summary>
    internal static IEnumerable<long> UntakenSteps(IEnumerable<Dispatch.ReadyStep> steps, int liveRunnerCount) =>
        liveRunnerCount > 0 ? steps.Where(s => s.Takers.Count == 0).Select(s => s.IssueId) : [];

    /// <summary>
    /// <see cref="Deadlocks.Find"/>'s ids, trimmed to what a person should be
    /// told about: a dead end counts on its own; a row that can reach one
    /// through <see cref="ScanRow.WaitsOn"/> does not, since the dead end
    /// already names the reason; a row that reaches none - a ring with no dead
    /// end anywhere in it, or waiting on one - counts, since nothing stands in
    /// for it. <see cref="ScanRow.AnyOf"/> is read as an ordinary edge here:
    /// this asks only whether a dead end is reachable, never whether the row
    /// itself would actually clear.
    /// </summary>
    internal static IReadOnlySet<long> RingsAndChains(IReadOnlyList<ScanRow> rows)
    {
        var deadlocked = Deadlocks.Find(rows);
        if (deadlocked.Count == 0) return deadlocked;

        var byId = rows.ToDictionary(r => r.Issue.Id);
        var result = new HashSet<long>();

        foreach (var id in deadlocked)
        {
            var row = byId[id];
            if (row.DeadEnd)
            {
                result.Add(id);
                continue;
            }

            var visited = new HashSet<long> { id };
            if (!ReachesDeadEnd(row.WaitsOn, byId, visited))
                result.Add(id);
        }

        return result;
    }

    /// <summary>Whether walking <paramref name="waitsOn"/> and onward ever reaches a <see cref="ScanRow.DeadEnd"/> row. <paramref name="visited"/> ends a cycle.</summary>
    private static bool ReachesDeadEnd(IReadOnlyList<long>? waitsOn, IReadOnlyDictionary<long, ScanRow> byId, HashSet<long> visited)
    {
        if (waitsOn is null) return false;

        foreach (var next in waitsOn)
        {
            if (!visited.Add(next)) continue;
            if (!byId.TryGetValue(next, out var row)) continue;
            if (row.DeadEnd || ReachesDeadEnd(row.WaitsOn, byId, visited)) return true;
        }

        return false;
    }

    /// <summary>The keys whose clock has stood <paramref name="bound"/>, sorted and comma-joined, or "none" - never a time, so two sweeps with the same stuck set fold into one run.</summary>
    private static string Concluded(
        IReadOnlyList<FindingCandidate> candidates, IReadOnlyDictionary<string, DateTimeOffset> began, DateTimeOffset now, TimeSpan bound)
    {
        var over = candidates.Where(c => now - began[c.Subject] >= bound)
            .Select(c => c.Subject)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        return over.Count == 0 ? "none" : string.Join(", ", over);
    }

    /// <summary>What this sweep saw, for a person reading the run - counts and times, never read back to decide whether two sweeps agree.</summary>
    private static string Looked(
        IReadOnlyList<FindingCandidate> candidates, IReadOnlyDictionary<string, DateTimeOffset> began, DateTimeOffset now, TimeSpan bound)
    {
        if (candidates.Count == 0) return "0 stuck";

        var over = candidates.Where(c => now - began[c.Subject] >= bound)
            .OrderByDescending(c => now - began[c.Subject])
            .ToList();
        var under = candidates.Count - over.Count;

        if (over.Count == 0) return $"{candidates.Count} stuck, none past the bound";

        var named = string.Join(", ", over.Take(MostListed).Select(c => $"{c.Subject} ({Elapsed(now - began[c.Subject])})"));
        var more = over.Count > MostListed ? $"; {over.Count - MostListed} more past the bound" : "";
        var rest = under > 0 ? $"; {under} more under the bound" : "";

        return $"{candidates.Count} stuck: {named}{more}{rest}";
    }

    private static string Elapsed(TimeSpan span)
    {
        var hours = (int)span.TotalHours;
        return hours > 0 ? $"{hours}h{span.Minutes}m" : $"{span.Minutes}m";
    }
}
