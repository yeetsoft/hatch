using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The decisions-owed report read for its window alone: the rows
/// <see cref="DecisionsReport.Fold"/> needs to answer what it would from every
/// event and comment there is. <see cref="ReportsController.GetDecisions"/> goes through here.
/// </summary>
/// <remarks>
/// <para>Every read goes through <c>db</c>, whose query filters already narrow
/// issues, events and comments to what the caller sees. The reads are the board
/// health bars' own (<see cref="BoardHealthTrail"/>), so the two cut an issue's
/// trail the same way: the issues, the status changes - one read serves both the
/// stretches and the approvals - the pre-approval changes, the pull request record
/// changes, and the questions as the flow report reads them.</para>
/// <para>The priority changes that say when an issue was paused are read only when
/// something may have waited (<see cref="BoardHealthReport.WaitNeeds"/>), with the
/// chains that reach those issues (<see cref="PriorityTree.ForChainsAsync"/>).</para>
/// <para><paramref name="scope"/> is the chosen projects' keys, null for all.</para>
/// </remarks>
internal static class DecisionsReportRead
{
    internal static async Task<DecisionsReport.Result> ReadAsync(
        HatchContext db, IActorDirectory actors, IReadOnlyList<EfHatchStatus> statuses,
        IReadOnlyList<DecisionsReport.Project> projects, HashSet<string>? scope,
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var rows = await BoardHealthTrail.IssuesAsync(db, ct);
        var moves = await BoardHealthTrail.MovesAsync(db, start, scope, ct);
        var levels = await BoardHealthTrail.LevelsAsync(db, start, ct);
        var records = await BoardHealthTrail.RecordsAsync(db, start, scope, ct);
        var questions = await QuestionTrail.ReadAsync(db, start, end, ct, laterAnswerBeatsLapse: true);

        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in await actors.LiveAsync(ct))
            kinds.TryAdd(a.Name, a.Kind == ActorKind.Key ? DecisionsReport.KeyKind : DecisionsReport.PersonKind);

        var needs = BoardHealthReport.WaitNeeds(rows, moves, records, questions, statuses, start, end, scope);
        var pauses = needs.Count == 0
            ? null
            : await PauseTrail.ForNeedsAsync(db, await PriorityTree.ForChainsAsync(db, actors, statuses, ct), needs, ct);

        return DecisionsReport.Fold(rows, projects, moves, levels, records, questions, statuses, kinds, start, end, pauses);
    }
}
