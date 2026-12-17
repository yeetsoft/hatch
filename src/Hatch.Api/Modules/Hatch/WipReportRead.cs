using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The WIP report read for its window alone: the rows <see cref="WipReport.Fold"/>
/// needs to answer what it would from every event there is.
/// <see cref="WipReportController"/> goes through here.
/// </summary>
/// <remarks>
/// <para>Every read is the house's and not the caller's: the limit a slice is held
/// to is the house's (<see cref="Wip.LoadAsync"/> reads every project), so a scoped
/// caller sees the same counts, and only counts leave. Issues come off the
/// house-wide priority tree, the events through <see cref="BoardHealthTrail.ReadAsync"/>
/// with <c>everyProject</c>, and the questions through
/// <see cref="QuestionTrail.ReadAsync"/> with the same.</para>
/// <para><see cref="BoardHealthTrail.ReadAsync"/> keeps, for each issue, the newest event
/// before the window across the kinds it is asked for. So the kinds that must each
/// keep their own newest are read apart, and <c>held</c> with <c>resumed</c> are read
/// together, since the newest of the two is the state.</para>
/// </remarks>
internal static class WipReportRead
{
    private static readonly string[] ClaimKinds =
    [
        EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased, EfHatchIssueEvent.ClaimCleared, EfHatchIssueEvent.ClaimLapsed,
    ];

    internal static async Task<WipReport.Result> ReadAsync(
        HatchContext db, IActorDirectory actors, Dispatch dispatch, RunnerStateLog stateLog, IAuthService keys,
        IReadOnlyList<EfHatchStatus> statuses, DateTimeOffset now, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var tree = await PriorityTree.ForAsync(db, actors, ct, ignoreFilters: true);
        var rows = BoardHealthTrail.RowsFrom(tree);

        var dangerous = new HashSet<long>();
        foreach (var id in tree.OrderedIds)
        {
            if (tree.EffectiveDangerous(id).Reason is not null) dangerous.Add(id);
        }

        var moves = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.StatusChanged], start, null, null, ct, everyProject: true))
            .Select(e => new BoardHealthReport.Move(e.IssueId, e.Id, e.At, e.Actor, e.Payload))
            .ToList();

        var humanWork = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.HumanWorkChanged], start, null, null, ct, everyProject: true))
            .Select(e => new WipReport.HumanWorkChange(e.IssueId, e.Id, e.At, WipReport.HumanWorkOf(e.Payload)))
            .ToList();

        var holds = (await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.Held, EfHatchIssueEvent.Resumed], start, null, null, ct, everyProject: true))
            .Select(e => new WipReport.HoldChange(e.IssueId, e.Id, e.At, e.Kind == EfHatchIssueEvent.Held))
            .ToList();

        var levelChanges = new List<WipReport.QuestionLevelChange>();
        foreach (var e in await BoardHealthTrail.ReadAsync(db, [EfHatchIssueEvent.QuestionLevelChanged], start, null, null, ct, everyProject: true))
        {
            if (WipReport.LevelChangeOf(e.Payload) is not { } change || change.From is not { } from) continue;
            levelChanges.Add(new WipReport.QuestionLevelChange(change.QuestionId, e.Id, e.At, from));
        }

        var questions = await QuestionTrail.ReadAsync(db, start, end, ct, everyProject: true);
        var questionIds = questions.Select(q => q.Id).ToList();
        var levels = questionIds.Count == 0
            ? new Dictionary<long, string?>()
            : (await db.Comments.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                    .Where(c => questionIds.Contains(c.Id))
                    .Select(c => new { c.Id, c.Level })
                    .ToListAsync(ct))
                .ToDictionary(c => c.Id, c => c.Level);
        var leveled = questions
            .Select(q => new WipReport.LeveledQuestion(q, levels.GetValueOrDefault(q.Id)))
            .ToList();

        var limits = (await Wip.RowsAsync(db, ct))
            .ToDictionary(l => l.Key, l => new WipReport.Limit(l.Value.Limit, l.Value.PerRunner));

        var claims = (await BoardHealthTrail.ReadAsync(
                db, ClaimKinds, start, null, null, ct, olderOnlyIf: EfHatchIssueEvent.ClaimTaken, everyProject: true))
            .Select(e => new BoardHealthReport.ClaimEvent(e.IssueId, e.Id, e.Kind, e.At, e.Actor, e.Payload))
            .ToList();

        var runners = await RunnersAsync(db, stateLog, keys, start, now, ct);

        var reach = await Wip.FleetReach.ReadAsync(db, await dispatch.LiveFleetAsync(ct), statuses.ToList(), tree, ct);

        return WipReport.Fold(
            rows, statuses, moves, humanWork, holds, levelChanges, leveled, dangerous, limits, runners, claims,
            (candidates, among) => reach.CountRunners(candidates, among), start, end);
    }

    /// <summary>
    /// Every runner the board knows, whoever may see it, with its state timeline from
    /// the window's start: the recorded rows, then what the clock alone has changed since.
    /// </summary>
    private static async Task<List<WipReport.Runner>> RunnersAsync(
        HatchContext db, RunnerStateLog stateLog, IAuthService keys, DateTimeOffset start, DateTimeOffset now, CancellationToken ct)
    {
        var joined = await Runner.JoinAsync(db, keys, ct);
        if (joined.Count == 0) return [];

        var names = joined.Select(r => r.Name).ToList();
        var rows = (await BoardHealthTrail.RunnerStatesAsync(db, names, start, ct))
            .ToLookup(s => s.Runner, StringComparer.Ordinal);

        var runners = new List<WipReport.Runner>(joined.Count);
        foreach (var r in joined)
        {
            var recorded = rows[r.Name].Select(s => new RunnerStateRule.Change(s.At, s.State, s.Kind, s.ExhaustedUntil)).ToList();
            var tail = recorded.Count > 0
                ? stateLog.ClockTail(RunnerStateLog.SourcesOf(r), recorded[^1].At, now)
                : [];
            runners.Add(new WipReport.Runner(r.Name, RunnerStateRule.Timeline(recorded, tail)));
        }

        return runners;
    }
}
