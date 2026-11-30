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

    public const string First = "first";
    public const string Steady = "steady";
    public const string Sooner = "sooner";
    public const string Later = "later";

    /// <summary>How many days the middle of the range may move and still be called steady.</summary>
    public const double SteadyDays = 3;

    /// <summary>
    /// How far the middle of the likely range moved from <paramref name="atStart"/> to <paramref name="now"/>;
    /// null where <paramref name="now"/> has no range, so there is no slip to report.
    /// </summary>
    public static AmbitionMovedDto? Moved(AmbitionNowDto atStart, AmbitionNowDto now)
    {
        if (now.Likely is not { } after) return null;
        if (atStart.Likely is not { } before) return new AmbitionMovedDto(First, 0);

        var days = (Middle(after) - Middle(before)).TotalDays;
        var whole = (int)Math.Round(days, MidpointRounding.AwayFromZero);

        if (Math.Abs(days) <= SteadyDays) return new AmbitionMovedDto(Steady, whole);

        return new AmbitionMovedDto(days > 0 ? Later : Sooner, whole);
    }

    /// <summary>The instant halfway between the ends of a range.</summary>
    private static DateTimeOffset Middle(AmbitionLikelyDto range) => range.From + (range.To - range.From) / 2;

    /// <summary>
    /// Every change of scope after <paramref name="from"/> and at or before <paramref name="to"/>, one entry per
    /// day in the reader's offset with a change, oldest first. A judgment is not a change of scope.
    /// </summary>
    public static IReadOnlyList<AmbitionScopeChangeDto> Because(
        IReadOnlyList<ProgressEvent> events, DateTimeOffset from, DateTimeOffset to, int offsetMinutes)
    {
        return events
            .Where(e => e.At > from && e.At <= to
                && e.Kind is EfHatchIssueEvent.CapabilityAdded or EfHatchIssueEvent.CapabilityRemoved
                && TryRead(e.Payload, out _, out _))
            .GroupBy(e => DayOf(e.At, offsetMinutes))
            .OrderBy(g => g.Key)
            .Select(g => new AmbitionScopeChangeDto(
                g.Key,
                g.Count(e => e.Kind == EfHatchIssueEvent.CapabilityAdded),
                g.Count(e => e.Kind == EfHatchIssueEvent.CapabilityRemoved)))
            .ToList();
    }

    /// <summary>The ambition's figures at <paramref name="instant"/>.</summary>
    public static AmbitionNowDto At(IReadOnlyList<ProgressEvent> events, DateTimeOffset? startedAt, DateTimeOffset instant)
    {
        var (scope, runs) = Replay(events, instant);
        var delivered = Delivered(scope, runs).Select(r => r.Since).ToList();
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
        var (scope, runs) = Replay(events, instant);

        return Delivered(scope, runs).ToDictionary(r => r.CapabilityId, r => r.Since);
    }

    /// <summary>
    /// Each capability in scope and delivered at <paramref name="instant"/>, with the instant
    /// its unbroken run of holds began. In no particular order.
    /// </summary>
    public static IReadOnlyList<(long CapabilityId, DateTimeOffset Since)> Runs(
        IReadOnlyList<ProgressEvent> events, DateTimeOffset instant)
    {
        var (scope, runs) = Replay(events, instant);

        return Delivered(scope, runs).ToList();
    }

    /// <summary>
    /// One step for each instant, up to <paramref name="instant"/>, at which the number of
    /// capabilities in scope changed, oldest first. Events at one instant make one step with
    /// the count they leave, and no step where they leave the count as it was.
    /// </summary>
    public static IReadOnlyList<AmbitionScopeStepDto> ScopeSteps(IReadOnlyList<ProgressEvent> events, DateTimeOffset instant)
    {
        var scope = new HashSet<long>();
        var steps = new List<AmbitionScopeStepDto>();
        var count = 0;

        foreach (var together in InOrder(events, instant).GroupBy(e => e.At))
        {
            foreach (var e in together)
            {
                if (TryRead(e.Payload, out var id, out _)) ChangeScope(scope, e.Kind, id);
            }

            if (scope.Count == count) continue;

            count = scope.Count;
            steps.Add(new AmbitionScopeStepDto(together.Key, count));
        }

        return steps;
    }

    /// <summary>The day <paramref name="at"/> falls on for a reader <paramref name="offsetMinutes"/> east of UTC.</summary>
    public static DateOnly DayOf(DateTimeOffset at, int offsetMinutes) =>
        DateOnly.FromDateTime(at.UtcDateTime.AddMinutes(offsetMinutes));

    /// <summary>
    /// The start of the day <paramref name="at"/> falls on for a reader <paramref name="offsetMinutes"/>
    /// east of UTC: the reader's midnight, said in UTC, since Postgres takes no other offset.
    /// </summary>
    public static DateTimeOffset StartOfDay(DateTimeOffset at, int offsetMinutes) =>
        new(DayOf(at, offsetMinutes).ToDateTime(TimeOnly.MinValue).AddMinutes(-offsetMinutes), TimeSpan.Zero);

    /// <summary>The events up to the instant, in the order they happened.</summary>
    private static IEnumerable<ProgressEvent> InOrder(IReadOnlyList<ProgressEvent> events, DateTimeOffset instant) =>
        events.Where(e => e.At <= instant).OrderBy(e => e.At).ThenBy(e => e.Id);

    /// <summary>
    /// What the events leave at the instant: the capabilities in scope, and for each one judged,
    /// when the run of holds still open began, or null where none is.
    /// </summary>
    private static (HashSet<long> Scope, Dictionary<long, DateTimeOffset?> Runs) Replay(
        IReadOnlyList<ProgressEvent> events, DateTimeOffset instant)
    {
        var scope = new HashSet<long>();
        var runs = new Dictionary<long, DateTimeOffset?>();

        foreach (var e in InOrder(events, instant))
        {
            if (!TryRead(e.Payload, out var id, out var verdict)) continue;

            ChangeScope(scope, e.Kind, id);

            if (e.Kind != EfHatchIssueEvent.CapabilityJudged || verdict is null) continue;

            // A holds opens a run if none is open; anything else closes it.
            if (verdict == EfHatchCapabilityVerdict.Holds) runs[id] = runs.GetValueOrDefault(id) ?? e.At;
            else runs[id] = null;
        }

        return (scope, runs);
    }

    /// <summary>An add puts the capability in scope and a removal takes it out; any other kind changes nothing.</summary>
    private static void ChangeScope(HashSet<long> scope, string kind, long id)
    {
        if (kind == EfHatchIssueEvent.CapabilityAdded) scope.Add(id);
        else if (kind == EfHatchIssueEvent.CapabilityRemoved) scope.Remove(id);
    }

    /// <summary>The runs that count: open, and of a capability in scope. A removed capability's verdicts stay in the events but count for nothing.</summary>
    private static IEnumerable<(long CapabilityId, DateTimeOffset Since)> Delivered(
        HashSet<long> scope, Dictionary<long, DateTimeOffset?> runs) =>
        runs.Where(r => scope.Contains(r.Key) && r.Value is not null).Select(r => (r.Key, r.Value!.Value));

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
