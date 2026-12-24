using Hatch.Api.Common;
using Hatch.Api.Ef;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where a running Hatch spends its time (HA-3215), and what it is short of
/// (HA-3216), read from the process that answers. It runs no statement, and
/// nothing from the settings, a connection string or a person goes in the
/// answer.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
[RequireRole(PersonRole.Admin, AcceptKey = true)]
public class DiagnosticsController(RequestTable table, ProcessPressure pressure) : ControllerBase
{
    /// <summary>
    /// Every route this process has served since it started, the largest total
    /// time first. With more than one process the answer is for the one that
    /// gave it, which <c>startedAt</c> and <c>machine</c> name.
    /// Each row says how much of its time went to the database (<c>dbMs</c>) and
    /// to waiting for a pooled connection (<c>connectionWaitMs</c>), how many
    /// database rows its requests read (<c>rows</c>), and how many were answered
    /// 400 to 499 (<c>errors4xx</c>) as against 500 and up (<c>errors5xx</c>).
    /// Next to the routes, <c>keys</c> has one row for each API key name that sent
    /// requests, the largest total time first: its count, total time, statements,
    /// rows and 4xx and 5xx answers. A request with no key, and every browser
    /// request, counts under <c>no key</c>; past 256 names, under <c>other</c>.
    /// Only the key's name is ever given.
    /// </summary>
    /// <param name="top">The most rows to answer in each of <c>rows</c> and <c>keys</c>; one or more. Omit for all of them.</param>
    [HttpGet("requests")]
    public IActionResult GetRequests([FromQuery] int? top = null)
    {
        if (top is < 1) return BadRequest(new { error = "top must be 1 or more" });

        return Ok(new
        {
            startedAt = table.StartedAt,
            machine = RequestTable.Machine,
            keys = table.KeySnapshot(top).Select(k => new
            {
                key = k.Key,
                count = k.Count,
                totalMs = k.TotalMs,
                statements = k.Statements,
                rows = k.Rows,
                errors4xx = k.Errors4xx,
                errors5xx = k.Errors5xx,
            }),
            rows = table.Snapshot(top).Select(r => new
            {
                method = r.Method,
                route = r.Route,
                count = r.Count,
                totalMs = r.TotalMs,
                dbMs = r.DbMs,
                connectionWaitMs = r.ConnectionWaitMs,
                maxMs = r.MaxMs,
                p50Ms = r.P50Ms,
                p95Ms = r.P95Ms,
                statements = r.Statements,
                bytes = r.Bytes,
                errors5xx = r.Errors5xx,
                scans = r.Scans,
                loads = r.Loads,
                rows = r.Rows,
                errors4xx = r.Errors4xx,
            }),
        });
    }

    /// <summary>
    /// Whether this process is short of CPU, memory, threads or database
    /// connections. Limits are the control group's, on Linux under control
    /// groups v2, and null elsewhere; a pool's counts are null until it has
    /// been opened, and a pool with no connection string is null.
    /// </summary>
    [HttpGet("process")]
    public IActionResult GetProcess()
    {
        var r = pressure.Read();

        return Ok(new
        {
            machine = RequestTable.Machine,
            process = new
            {
                startedAt = r.Process.StartedAt,
                cpuSeconds = r.Process.CpuSeconds,
                processors = r.Process.Processors,
            },
            limits = new
            {
                cpuLimit = r.Limits.CpuLimit,
                periods = r.Limits.Periods,
                periodsThrottled = r.Limits.PeriodsThrottled,
                throttledSeconds = r.Limits.ThrottledSeconds,
                memoryLimitBytes = r.Limits.MemoryLimitBytes,
                memoryBytes = r.Limits.MemoryBytes,
            },
            gc = new
            {
                heapBytes = r.Gc.HeapBytes,
                pausedSeconds = r.Gc.PausedSeconds,
                pausedShare = r.Gc.PausedShare,
                fullCollections = r.Gc.FullCollections,
                server = r.Gc.Server,
            },
            threadPool = new
            {
                threads = r.ThreadPool.Threads,
                queued = r.ThreadPool.Queued,
            },
            pools = new
            {
                hatch = Pool(r.Hatch, withWaiting: true),
                quartz = Pool(r.Quartz, withWaiting: false),
            },
            answered503 = r.Answered503,
        });
    }

    // Waiting is counted for the Hatch pool alone: Quartz opens its own connections, so its object has none.
    private static object? Pool(PoolFigures? pool, bool withWaiting) =>
        pool is null ? null
        : withWaiting ? new { size = pool.Size, inUse = pool.InUse, idle = pool.Idle, waiting = pool.Waiting }
        : new { size = pool.Size, inUse = pool.InUse, idle = pool.Idle };
}
