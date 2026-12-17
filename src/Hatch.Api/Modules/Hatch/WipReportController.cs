using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How full each WIP slice was across a window, as a program reads it: wires
/// <see cref="WipReport.Fold"/> to the database and says nothing of its own.
/// </summary>
/// <remarks>
/// House-wide, as the limit is: no project narrows it, and the caller's own
/// project scope is ignored, since only counts leave (<see cref="WipReportRead"/>).
/// Refused with a 400 for a bound that will not parse, an inverted range, or a
/// range of more than <see cref="WorkLogController.MaxBuckets"/> steps.
/// </remarks>
[ApiController]
[Route("api/reports/wip")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class WipReportController(
    HatchContext db, IActorDirectory actors, Dispatch dispatch, RunnerStateLog stateLog, IAuthService keys, TimeProvider time)
    : ControllerBase
{
    /// <summary>The range when a caller names neither bound: the seven days ending now.</summary>
    private static readonly TimeSpan DefaultRange = TimeSpan.FromDays(7);

    /// <summary>
    /// For each step of a window, each slice's load, parked count and limit, and
    /// how many runners were idle: hourly up to forty-eight hours, daily past it.
    /// </summary>
    /// <param name="from">The start of the window; seven days before <paramref name="to"/> when absent.</param>
    /// <param name="to">The end of the window; now when absent.</param>
    [HttpGet]
    public async Task<ActionResult<WipReportDto>> GetWipReport(
        [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
    {
        var now = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, now, DefaultRange, out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        var steps = DecisionsReport.StepCount(start, end);
        if (steps > WorkLogController.MaxBuckets)
            return BadRequest(
                $"{steps} steps is more than the {WorkLogController.MaxBuckets} this answers in " +
                "- ask for a shorter range");

        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var result = await WipReportRead.ReadAsync(db, actors, dispatch, stateLog, keys, statuses, now, start, end, ct);

        return new WipReportDto(
            result.From, result.To, result.StepMinutes,
            result.Steps.Select(s => new WipReportStepDto(s.Start, s.End, s.IdleRunners)).ToList(),
            result.Slices.Select(s => new WipReportSliceDto(
                s.Types,
                s.Steps.Select(x => new WipReportSliceStepDto(x.Load, x.Parked, x.Limit, x.PerRunner, x.Runners, x.AtLimit)).ToList())).ToList());
    }
}
