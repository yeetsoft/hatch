using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rule every move shares about a runner's recusal: it lasts as long as the
/// ticket stays in the column where it was made. A recusal is an omission the
/// runner made of itself - <see cref="EfHatchIssueRunnerOmission.By"/> equal to
/// <see cref="EfHatchIssueRunnerOmission.RunnerName"/>, the same test
/// <c>Dispatch.OmissionFold</c> reads as "it recused itself". An omission made by
/// another key or by a person stays until somebody lifts it.
/// </summary>
internal static class Recusals
{
    /// <summary>
    /// Ends every recusal on <paramref name="issue"/> when it changes column, and
    /// returns one <see cref="EfHatchIssueEvent.RunnerOmissionLifted"/> for each
    /// row removed, carrying <c>{ runner, moved }</c>; the caller adds them to
    /// the issue's events. Does nothing when <paramref name="from"/> and
    /// <paramref name="to"/> are the same column, so a reorder inside a column
    /// keeps a recusal whatever the caller guards. Applies to a move in either
    /// direction, into a terminal or deferred column included. Call it beside
    /// every write of <c>StatusId</c>, next to <see cref="NoCode.ClearOnMove"/>.
    /// The removal is staged on <paramref name="db"/>, not saved: it commits with
    /// the caller's own save, in the same transaction as the move.
    /// </summary>
    public static async Task<IReadOnlyList<EfHatchIssueEvent>> EndOnMoveAsync(
        HatchContext db, EfHatchIssue issue, EfHatchStatus? from, EfHatchStatus to,
        string actor, DateTimeOffset now, CancellationToken ct)
    {
        if (from?.Id == to.Id) return [];

        // Compared in memory and ordinally: the database's collation may fold case.
        var own = (await db.RunnerOmissions.Where(o => o.IssueId == issue.Id).ToListAsync(ct))
            .Where(o => string.Equals(o.By, o.RunnerName, StringComparison.Ordinal))
            .OrderBy(o => o.RunnerName, StringComparer.Ordinal)
            .ToList();
        if (own.Count == 0) return [];

        db.RunnerOmissions.RemoveRange(own);
        return own.Select(o => new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.RunnerOmissionLifted,
            Payload = JsonSerializer.Serialize(new { runner = o.RunnerName, moved = to.Name }),
            At = now,
        }).ToList();
    }
}
