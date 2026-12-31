using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How finished tickets' time split between an agent working and each kind of
/// waiting, as a program reads it: wires <see cref="TimeSplitReport.Fold"/> to the
/// database and says nothing of its own.
/// </summary>
/// <remarks>
/// A ticket and a project row are the caller's own; what the fold reads beside
/// them is the house's (<see cref="TimeSplitRead"/>). Refused with a 400 for a
/// bound that will not parse, an inverted range, a type that is not a board
/// type, or a category that is not feature, bug or none. There is no cap on the range: the read is bounded by the tickets done in it.
/// </remarks>
[ApiController]
[Route("api/reports/time-split")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class TimeSplitController(
    HatchContext db, IActorDirectory actors, Dispatch dispatch, RunnerStateLog stateLog, IAuthService keys, TimeProvider time)
    : ControllerBase
{
    /// <summary>The range when a caller names neither bound: the seven days ending now.</summary>
    private static readonly TimeSpan DefaultRange = TimeSpan.FromDays(7);

    /// <summary>
    /// For every ticket finished in a window, how its time between entering a
    /// section column and finishing divided between an agent working and each
    /// kind of waiting, per project and for the board.
    /// </summary>
    /// <param name="from">The start of the window; seven days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the window; now when absent.</param>
    /// <param name="projectId">
    /// Narrows the answer to these projects, repeatable; every project the caller sees
    /// when absent or empty. An id naming no project contributes nothing and is not a refusal.
    /// </param>
    /// <param name="type">Narrows the answer to one issue type.</param>
    /// <param name="category"><c>feature</c>, <c>bug</c> or <c>none</c>: narrows the answer to the tickets that count as it (<see cref="ReportCategory"/>); every ticket when absent.</param>
    [HttpGet]
    public async Task<ActionResult<TimeSplitDto>> GetTimeSplit(
        [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] List<int>? projectId, [FromQuery] string? type, CancellationToken ct, [FromQuery] string? category = null)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        if (type is not null && !EfHatchIssue.IsBoardType(type))
            return BadRequest($"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{type}\"");

        var (asked, categoryRefusal) = ReportCategory.Parse(category);
        if (categoryRefusal is not null) return BadRequest(categoryRefusal);

        var ids = (projectId ?? []).Distinct().ToList();

        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var result = await TimeSplitRead.ReadAsync(
            db, actors, dispatch, stateLog, keys, statuses, now, start, end, ids.Count == 0 ? null : ids, type, withWip: true, ct, asked);
        var titles = await TimeSplitRead.TitlesAsync(db, result, ct);

        return new TimeSplitDto(
            start, end,
            result.Projects.Select(RowOf).ToList(),
            RowOf(result.Board),
            result.Tickets
                .Select(t => new TimeSplitTicketDto(
                    $"{t.ProjectKey}-{t.Number}", titles.GetValueOrDefault(t.IssueId, ""), t.SpanStart, t.SpanEnd, t.Seconds))
                .ToList());
    }

    /// <summary>
    /// The last twelve weeks, oldest first, the week that is not over last: for the
    /// tickets finished in each, how long they waited on a person. A week is Monday
    /// 00:00 UTC to the next, and agrees with the time split asked for that week.
    /// A finished week's figures are kept, and are not worked out again.
    /// </summary>
    /// <param name="projectId">
    /// Narrows the answer to these projects, repeatable; every project the caller sees
    /// when absent or empty. An id naming no project contributes nothing and is not a refusal.
    /// </param>
    [HttpGet("weeks")]
    public async Task<ActionResult<WaitWeeksDto>> GetWeeks([FromQuery] List<int>? projectId, CancellationToken ct)
    {
        var ids = (projectId ?? []).Distinct().ToList();

        return await TimeSplitWeeks.ReadAsync(
            db, actors, dispatch, stateLog, keys, time.GetUtcNow(), ids.Count == 0 ? null : ids, ct);
    }

    private static TimeSplitRowDto RowOf(TimeSplitReport.Row row) =>
        new(row.ProjectId, row.Key, row.Tickets,
            row.Totals.Select(t => new TimeSplitReasonDto(
                t.Reason, Hours(t.Seconds), t.Share,t.MedianSeconds is { } m ? Hours(m) : null)).ToList());

    /// <summary>Seconds as hours, to two places.</summary>
    private static double Hours(long seconds) => Math.Round(seconds / 3600.0, 2);
}
