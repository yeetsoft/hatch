using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One event of an ambition's history, as the progress arithmetic reads it.</summary>
/// <param name="Id">The event's id, which breaks a tie between two events at the same instant.</param>
/// <param name="Kind"><c>capability_added</c>, <c>capability_removed</c> or <c>capability_judged</c>; any other is ignored.</param>
/// <param name="At">When it was written.</param>
/// <param name="Payload">The event's JSON, which names the capability by <c>id</c> and, for a judgment, the <c>verdict</c>.</param>
public record ProgressEvent(long Id, string Kind, DateTimeOffset At, string? Payload);

/// <summary>
/// How far along an ambition is at an instant, and when it is likely done at the pace
/// so far. Worked out from the ambition's own events, which are a complete history of
/// its capabilities: nothing else writes a capability or a verdict row, and a removed
/// capability's rows are deleted while its events stay.
/// </summary>
/// <remarks>
/// Pure: the events, <c>startedAt</c> and the instant are handed in, so it makes no
/// database call, the way <see cref="AmbitionStage"/> makes none. Nothing is rounded to
/// a day: <see cref="AmbitionLikelyDto"/> is a pair of instants and a client draws days
/// in the reader's own offset.
/// </remarks>
public static class AmbitionProgress
{
    /// <summary>How many capabilities must be delivered before a pace means anything.</summary>
    public const int EnoughDelivered = 3;

    /// <summary>How far back the recent pace looks, in days.</summary>
    public const int RecentDays = 21;

    public const string Both = "both";
    public const string SinceStart = "since-start";
    public const string Recent = "recent";

    public const string Complete = "complete";
    public const string TooEarly = "too-early";
    public const string NoPace = "no-pace";

    /// <summary>The ambition's figures at <paramref name="instant"/>.</summary>
    public static AmbitionNowDto At(IReadOnlyList<ProgressEvent> events, DateTimeOffset? startedAt, DateTimeOffset instant)
    {
        var (scope, runs) = Walk(events, instant);

        // A removed capability's verdicts stay in the events but count for nothing.
        var delivered = runs.Where(r => scope.Contains(r.Key) && r.Value is not null).Select(r => r.Value!.Value).ToList();
        var remaining = scope.Count - delivered.Count;

        double? sinceStart = startedAt is { } started
            ? delivered.Count / Math.Max(1.0, (instant - started).TotalDays)
            : null;
        var recentFrom = instant - TimeSpan.FromDays(RecentDays);
        var recent = delivered.Count(at => at >= recentFrom) / (double)RecentDays;

        var (likely, reason, needs) = Forecast(scope.Count, delivered.Count, remaining, sinceStart, recent, instant);

        return new AmbitionNowDto(scope.Count, delivered.Count, remaining, sinceStart, recent, likely, reason, needs);
    }

    /// <summary>
    /// The capabilities in scope and holding at <paramref name="instant"/>, each with the instant
    /// its unbroken run of holds began: capability id to run start. A capability that held,
    /// broke and held again is dated the second hold.
    /// </summary>
    public static Dictionary<long, DateTimeOffset> DeliveredRuns(IReadOnlyList<ProgressEvent> events, DateTimeOffset instant)
    {
        var (scope, runs) = Walk(events, instant);

        return runs
            .Where(r => scope.Contains(r.Key) && r.Value is not null)
            .ToDictionary(r => r.Key, r => r.Value!.Value);
    }

    /// <summary>Replays the events at or before the instant: the scope, and each capability's open run, if it has one.</summary>
    private static (HashSet<long> Scope, Dictionary<long, DateTimeOffset?> Runs) Walk(IReadOnlyList<ProgressEvent> events, DateTimeOffset instant)
    {
        var scope = new HashSet<long>();
        var runs = new Dictionary<long, DateTimeOffset?>();

        foreach (var e in events.Where(e => e.At <= instant).OrderBy(e => e.At).ThenBy(e => e.Id))
        {
            if (!TryRead(e.Payload, out var id, out var verdict)) continue;

            switch (e.Kind)
            {
                case EfHatchIssueEvent.CapabilityAdded:
                    scope.Add(id);
                    break;
                case EfHatchIssueEvent.CapabilityRemoved:
                    scope.Remove(id);
                    break;
                case EfHatchIssueEvent.CapabilityJudged when verdict is not null:
                    // A holds opens a run if none is open; anything else closes it.
                    if (verdict == EfHatchCapabilityVerdict.Holds) runs[id] = runs.GetValueOrDefault(id) ?? e.At;
                    else runs[id] = null;
                    break;
            }
        }

        return (scope, runs);
    }

    private static (AmbitionLikelyDto? Likely, string? Reason, int? Needs) Forecast(
        int scope, int delivered, int remaining, double? sinceStart, double recent, DateTimeOffset instant)
    {
        if (scope == 0) return (null, TooEarly, EnoughDelivered);
        if (remaining == 0) return (null, Complete, null);
        if (delivered < EnoughDelivered) return (null, TooEarly, EnoughDelivered - delivered);

        var paces = new List<(string Basis, DateTimeOffset Finish)>();
        if (sinceStart is > 0) paces.Add((SinceStart, Finish(instant, remaining, sinceStart.Value)));
        if (recent > 0) paces.Add((Recent, Finish(instant, remaining, recent)));

        if (paces.Count == 0) return (null, NoPace, null);
        if (paces.Count == 1) return (new AmbitionLikelyDto(paces[0].Finish, paces[0].Finish, paces[0].Basis), null, null);

        return (new AmbitionLikelyDto(paces.Min(p => p.Finish), paces.Max(p => p.Finish), Both), null, null);
    }

    /// <summary>The instant plus <paramref name="remaining"/> capabilities at <paramref name="pace"/> a day, held at the largest instant there is.</summary>
    private static DateTimeOffset Finish(DateTimeOffset instant, int remaining, double pace)
    {
        var days = remaining / pace;
        var left = (DateTimeOffset.MaxValue - instant).TotalDays;

        return double.IsInfinity(days) || double.IsNaN(days) || days >= left ? DateTimeOffset.MaxValue : instant.AddDays(days);
    }

    /// <summary>The capability id a payload names and the verdict, if it has one; false for a payload that will not parse.</summary>
    private static bool TryRead(string? payload, out long id, out string? verdict)
    {
        id = 0;
        verdict = null;
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.Number
                || !idElement.TryGetInt64(out id))
                return false;

            if (root.TryGetProperty("verdict", out var v) && v.ValueKind == JsonValueKind.String) verdict = v.GetString();

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
