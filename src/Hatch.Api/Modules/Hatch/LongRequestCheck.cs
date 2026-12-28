using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Writes one Warning line for a request still running past
/// <see cref="HatchOptions.LongRequestMs"/>, while it runs. The slow-request line
/// of <see cref="RequestTableMiddleware"/> is written at the end, so a request
/// that never ends writes none; this one names it. Once per request.
/// </summary>
/// <remarks>
/// A route marked <see cref="HeldOpenAttribute"/> gets its wait on top of the
/// bound. The line names the route pattern and never the path, and the name of the API key
/// the request came with (HA-3896), or <c>no key</c>.
/// </remarks>
public sealed class LongRequestCheck(
    RequestsInFlight inFlight, IOptions<HatchOptions> options, ILogger<LongRequestCheck> logger) : IRequestWatchCheck
{
    /// <summary>
    /// The threshold for the line. Zero turns it off, as
    /// <see cref="RequestTable.SlowBound"/>'s zero does; only a negative falls
    /// back to the default.
    /// </summary>
    public static int Bound(HatchOptions options) =>
        options.LongRequestMs >= 0 ? options.LongRequestMs : new HatchOptions().LongRequestMs;

    public void Tick()
    {
        var bound = Bound(options.Value);
        if (bound == 0) return;

        foreach (var request in inFlight.Entries)
        {
            if (request.LongLogged) continue;

            var elapsed = inFlight.Elapsed(request);
            if (elapsed <= request.Allowance + TimeSpan.FromMilliseconds(bound)) continue;

            request.LongLogged = true;
            logger.LogWarning(
                "Request still running {Route}: {Method}, {ElapsedMs} ms so far, {Statements} statements, {Rows} rows read, key {Key}",
                request.Route, request.Method, (long)elapsed.TotalMilliseconds,
                request.Tally?.Statements ?? 0, request.Tally?.RowsRead ?? 0, request.Key);
        }
    }
}
