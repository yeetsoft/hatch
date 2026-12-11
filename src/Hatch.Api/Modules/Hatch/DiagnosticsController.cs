using Hatch.Api.Common;
using Hatch.Api.Ef;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where a running Hatch spends its time, read from the process that answers
/// (HA-3215). It reads memory only: no database, and nothing from the
/// settings, a connection string or a person goes in the answer.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
[RequireRole(PersonRole.Admin, AcceptKey = true)]
public class DiagnosticsController(RequestTable table) : ControllerBase
{
    /// <summary>
    /// Every route this process has served since it started, the largest total
    /// time first. With more than one process the answer is for the one that
    /// gave it, which <c>startedAt</c> and <c>machine</c> name.
    /// </summary>
    /// <param name="top">The most rows to answer; one or more. Omit for all of them.</param>
    [HttpGet("requests")]
    public IActionResult GetRequests([FromQuery] int? top = null)
    {
        if (top is < 1) return BadRequest(new { error = "top must be 1 or more" });

        return Ok(new
        {
            startedAt = table.StartedAt,
            machine = RequestTable.Machine,
            rows = table.Snapshot(top).Select(r => new
            {
                method = r.Method,
                route = r.Route,
                count = r.Count,
                totalMs = r.TotalMs,
                maxMs = r.MaxMs,
                p50Ms = r.P50Ms,
                p95Ms = r.P95Ms,
                statements = r.Statements,
                bytes = r.Bytes,
                errors5xx = r.Errors5xx,
                scans = r.Scans,
                loads = r.Loads,
            }),
        });
    }
}
