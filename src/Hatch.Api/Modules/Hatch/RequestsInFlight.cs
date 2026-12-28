using System.Collections.Concurrent;
using Hatch.Api.Common;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One request that has begun and not yet ended, as <see cref="RequestsInFlight"/>
/// holds it for the checks of <see cref="RequestWatch"/>. Everything but
/// <see cref="LongLogged"/> is fixed when the request starts.
/// </summary>
public sealed class InFlightRequest
{
    private readonly RequestKeyName? key;

    internal InFlightRequest(string method, string route, long started, ScanTally? tally, TimeSpan allowance, RequestKeyName? key = null)
    {
        this.key = key;
        Method = method;
        Route = route;
        Started = started;
        Tally = tally;
        Allowance = allowance;
    }

    /// <summary>One of the standard verbs, or <see cref="RequestTable.OtherMethod"/>.</summary>
    public string Method { get; }

    /// <summary>The route pattern, never the path.</summary>
    public string Route { get; }

    /// <summary>When the request began, as <see cref="TimeProvider.GetTimestamp"/> read it.</summary>
    public long Started { get; }

    /// <summary>The request's tally, read live for statements and rows so far. Null when it has none.</summary>
    public ScanTally? Tally { get; }

    /// <summary>How long the route may wait on purpose, see <see cref="HeldOpenAttribute"/>. Zero for any other route.</summary>
    public TimeSpan Allowance { get; }

    /// <summary>
    /// The name of the API key the request came with, or <see cref="RequestTable.NoKey"/>.
    /// Read live: the wall finds the key after the request is listed. Never the secret,
    /// the prefix or the owner.
    /// </summary>
    public string Key => RequestTable.KeyLabel(key?.Name);

    /// <summary>Set once the long-request line is written. Only <see cref="LongRequestCheck"/> writes it.</summary>
    public bool LongLogged { get; set; }
}

/// <summary>
/// The requests running now, in this process: one entry from just before the
/// request's delegate to the end of it. In memory, no database, gone with the
/// process. Read once a second by <see cref="RequestWatch"/>.
/// </summary>
/// <remarks>
/// <see cref="Entries"/> goes through the dictionary's enumerator, which takes
/// no lock. <c>Keys</c> and <c>Count</c> take every one, and a request starting
/// would wait on a check reading.
/// </remarks>
public sealed class RequestsInFlight(TimeProvider time)
{
    private readonly ConcurrentDictionary<InFlightRequest, byte> entries = new();

    /// <summary>Registers a request that starts now. Hand the result to <see cref="Remove"/> when it ends.</summary>
    public InFlightRequest Add(string method, string route, ScanTally? tally, TimeSpan allowance, RequestKeyName? key = null)
    {
        var entry = new InFlightRequest(method, route, time.GetTimestamp(), tally, allowance, key);
        entries[entry] = 0;
        return entry;
    }

    public void Remove(InFlightRequest entry) => entries.TryRemove(entry, out _);

    /// <summary>How long the request has run, by this register's clock.</summary>
    public TimeSpan Elapsed(InFlightRequest entry) => time.GetElapsedTime(entry.Started);

    /// <summary>The requests running now. A request that starts or ends during a read may or may not be in it.</summary>
    public IEnumerable<InFlightRequest> Entries => entries.Select(p => p.Key);
}
