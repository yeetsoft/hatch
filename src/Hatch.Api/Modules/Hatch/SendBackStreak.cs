using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How many times in a row a send-back hop has bounced this issue between the
/// implementation column and its feeder, uncounted by <see cref="LetGo"/>
/// because each bounce is a <c>status_changed</c>, not a release - see
/// <see cref="Dispatch.Blocked"/>'s own fold for what the count is for.
/// </summary>
public static class SendBackStreak
{
    /// <summary>
    /// A round trip writes two events, newest first: the send-back itself
    /// (<c>sendback: true</c>), and - further back - the ordinary advance that
    /// returned the issue to <paramref name="implementationName"/>, carrying no
    /// <c>sendback</c> flag. The walk skips that return trip rather than
    /// breaking on it - counted as neither a hit nor a stop - because breaking
    /// on any non-send-back <c>status_changed</c> would cap the streak at 1 and
    /// the condition this exists for could never fire. Any other
    /// <c>status_changed</c> - a real advance, not a round trip - breaks.
    /// </summary>
    public static int Count(IEnumerable<(string Kind, string? Payload)> eventsNewestFirst, string implementationName)
    {
        var streak = 0;
        foreach (var e in eventsNewestFirst)
        {
            if (e.Kind != EfHatchIssueEvent.StatusChanged) continue;

            if (IsSendBack(e.Payload)) { streak++; continue; }
            if (IsReturnToImplementation(e.Payload, implementationName)) continue;

            break;
        }

        return streak;
    }

    /// <summary>
    /// How many of an issue's newest <c>status_changed</c> events the two reads
    /// below take. A streak is only ever compared with the resume limit, and one
    /// round trip is two events, so this window holds
    /// <paramref name="limit"/> + 1 send-backs where the trail is long enough:
    /// a longer streak reads as <paramref name="limit"/> + 1.
    /// </summary>
    private static int Window(int limit) => 2 * limit + 2;

    /// <summary>
    /// The single-issue query <see cref="Count"/> is run against, for a named
    /// dispatch. It asks for <c>status_changed</c> events only: <see cref="Count"/>
    /// skips every other kind, so the answer is the same and the rest of the
    /// trail is not read.
    /// </summary>
    public static async Task<int> ForIssueAsync(
        HatchContext db, long issueId, string implementationName, int limit, CancellationToken ct)
    {
        var events = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issueId && e.Kind == EfHatchIssueEvent.StatusChanged)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new { e.Kind, e.Payload })
            .Take(Window(limit))
            .ToListAsync(ct);

        return Count(events.Select(e => (e.Kind, e.Payload)), implementationName);
    }

    /// <summary>
    /// The same count for however many issues a scan is judging at once - one
    /// query, with <see cref="Count"/> run once an issue. Ungated,
    /// unlike <see cref="LetGo.CountsAsync"/>: no <c>StalledAt</c>-shaped
    /// pre-filter exists for a send-back streak, so this runs over every id
    /// it is handed - but over each one's newest <c>status_changed</c> events
    /// alone, however long its trail.
    /// </summary>
    public static async Task<Dictionary<long, int>> CountsAsync(
        HatchContext db, IReadOnlyList<long> issueIds, string implementationName, int limit, CancellationToken ct)
    {
        var ids = issueIds.ToArray();

        // The in-memory provider the controller tests run on takes no raw SQL: every
        // status change, by LINQ, cut to the same window below.
        var events = db.Database.IsRelational()
            ? await db.IssueEvents.FromSqlRaw(NewestSql, ids, Window(limit)).AsNoTracking().ToListAsync(ct)
            : await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.StatusChanged)
                .ToListAsync(ct);

        return events
            .GroupBy(e => e.IssueId)
            .ToDictionary(
                g => g.Key,
                g => Count(
                    g.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(Window(limit))
                        .Select(e => (e.Kind, e.Payload)),
                    implementationName));
    }

    // One backward probe of (IssueId, Kind, At) for each issue. A ROW_NUMBER over the
    // trail, which is what EF sends for a Take inside a group, reads every row of it.
    // The kind is a literal, so the planner sees it. {0} is the ids, {1} the window.
    private const string NewestSql =
        "SELECT e.* FROM unnest({0}::bigint[]) AS n(id) " +
        "CROSS JOIN LATERAL (" +
        "SELECT x.* FROM " + HatchContext.Schema + "." + "\"IssueEvents\" AS x " +
        "WHERE x.\"IssueId\" = n.id AND x.\"Kind\" = '" + EfHatchIssueEvent.StatusChanged + "' " +
        "ORDER BY x.\"At\" DESC, x.\"Id\" DESC LIMIT {1}) e";

    /// <summary>Whether a <c>status_changed</c> event's payload marks it as a send-back hop.</summary>
    private static bool IsSendBack(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty("sendback", out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Whether a <c>status_changed</c> event's payload names the implementation column as its destination.</summary>
    private static bool IsReturnToImplementation(string? payload, string implementationName)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty("to", out var value) && value.ValueKind == JsonValueKind.String
                && value.GetString() == implementationName;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
