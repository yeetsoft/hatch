using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether a person, and not the board, moved an issue into the column it stands in
/// now - what <see cref="Questions.WaitingAsync"/> asks before it lets a look back
/// on a terminal issue stay owed. An operator who moves a ticket to Done has said
/// they are finished with it, so nobody is asked to look back on it.
/// </summary>
/// <remarks>
/// The actor on an event is only a name, and the board's own moves are written
/// under the name of the key that made them, so the name cannot tell a person from
/// the board. The payload can: every board-written <c>status_changed</c> adds a key
/// beyond the four <see cref="IssueEventPayload.StatusChanged"/> always writes
/// (<c>from</c>, <c>to</c>, <c>fromId</c>, <c>toId</c>) - <c>merged</c>,
/// <c>landed</c>, <c>pushback</c>, <c>verdict</c>, <c>approved</c>, <c>preapproved</c>,
/// <c>express</c>, <c>pulled</c>, <c>epic</c>, <c>under</c>, <c>sendback</c> - and a
/// person's move writes only the four. So a person closed an issue when its newest
/// <c>status_changed</c> targets the column it stands in and carries no other key.
/// Anything else - no event, another column, a payload that will not parse, any extra
/// key - is not a person's close, and the look back stays.
/// <para>
/// Known limit: a key that moves an issue with a plain <c>PUT</c> writes the same
/// four keys and so reads as a person. House rules forbid it and protected columns
/// refuse it.
/// </para>
/// <para>
/// Parsed in memory, as <see cref="LastVerdict"/> is: tests run on InMemory and
/// production on Postgres jsonb, and a JSON filter in SQL would not mean the same on both.
/// </para>
/// </remarks>
public static class PersonClosed
{
    private static readonly HashSet<string> PlainKeys = ["from", "to", "fromId", "toId"];

    /// <summary>
    /// Whether the newest <see cref="EfHatchIssueEvent.StatusChanged"/> in
    /// <paramref name="eventsNewestFirst"/> is a person's move into
    /// <paramref name="currentStatusId"/>.
    /// </summary>
    public static bool Is(long currentStatusId, IEnumerable<(string Kind, string? Payload)> eventsNewestFirst)
    {
        foreach (var e in eventsNewestFirst)
        {
            if (e.Kind != EfHatchIssueEvent.StatusChanged) continue;

            var payload = IssueEventPayload.Parse(e.Payload);
            if (payload is not { ValueKind: JsonValueKind.Object } root) return false;

            if (!root.TryGetProperty("toId", out var toId) || !toId.TryGetInt64(out var target) || target != currentStatusId)
                return false;

            return root.EnumerateObject().All(p => PlainKeys.Contains(p.Name));
        }

        return false;
    }

    /// <summary>
    /// The subset of <paramref name="issueIds"/> a person moved into the column they
    /// stand in, in two queries however many there are.
    /// </summary>
    public static async Task<HashSet<long>> IdsAsync(HatchContext db, IReadOnlyCollection<long> issueIds, CancellationToken ct, bool ignoreFilters = false)
    {
        if (issueIds.Count == 0) return [];

        var statuses = await (ignoreFilters ? db.Issues.IgnoreQueryFilters().BoardsOnly() : db.Issues).AsNoTracking()
            .Where(i => issueIds.Contains(i.Id))
            .Select(i => new { i.Id, i.StatusId })
            .ToListAsync(ct);

        var events = (await (ignoreFilters ? db.IssueEvents.IgnoreQueryFilters().BoardsOnly() : db.IssueEvents).AsNoTracking()
                .Where(e => issueIds.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.StatusChanged)
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .Select(e => new { e.IssueId, e.Kind, e.Payload })
                .ToListAsync(ct))
            .GroupBy(e => e.IssueId)
            .ToDictionary(g => g.Key, g => g.Select(e => (e.Kind, e.Payload)).ToList());

        return statuses
            .Where(s => events.TryGetValue(s.Id, out var own) && Is(s.StatusId, own))
            .Select(s => s.Id)
            .ToHashSet();
    }
}
