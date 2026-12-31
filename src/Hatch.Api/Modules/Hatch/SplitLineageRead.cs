using System.Text.Json;
using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where the other half of a split is, read off the <c>split_off</c> events a split writes on every ticket it
/// touches. It reads history, not the pause, so a split ticket keeps its line after it closes. One statement
/// for the whole batch, and only the single issue read asks it.
/// </summary>
internal static class SplitLineageRead
{
    /// <summary>One split as read: the other half's key is still here, for <see cref="Shown"/> to hide from a reader who may not see it.</summary>
    internal sealed record Raw(string Kind, DateTimeOffset At, string OtherKey);

    /// <summary>
    /// The splits of each of <paramref name="ids"/>, oldest first. A ticket a split parked whole has no entry for
    /// that split - there is no other half - and neither has a ticket a split only moved.
    /// </summary>
    public static async Task<Dictionary<long, List<Raw>>> ForAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var rows = await db.IssueEvents.AsNoTracking()
            .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.SplitOff)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .Select(e => new { e.IssueId, e.At, e.Payload })
            .ToListAsync(ct);

        var result = new Dictionary<long, List<Raw>>();
        foreach (var row in rows)
        {
            if (Of(row.At, row.Payload) is not { } raw) continue;
            if (!result.TryGetValue(row.IssueId, out var list)) result[row.IssueId] = list = [];
            list.Add(raw);
        }

        return result;
    }

    private static Raw? Of(DateTimeOffset at, string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return null;

        string? Side(string name) =>
            json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var (role, from, to) = (Side("role"), Side("from"), Side("to"));
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to)) return null;

        return role switch
        {
            // This ticket stayed, and the rest went to another. A whole park names the same ticket twice.
            "original" or "cut" when to != from => new Raw(SplitLineageKinds.To, at, to),
            // This ticket is the rest.
            "new" or "second" => new Raw(SplitLineageKinds.From, at, from),
            _ => null,
        };
    }

    /// <summary>
    /// What this reader is told of each split. The other half the reader may not see is still a split, with no key.
    /// </summary>
    public static List<SplitLineageDto> Shown(IReadOnlyList<Raw>? raws, Disclosure disclosed) =>
        raws is null
            ? []
            : raws.Select(r => new SplitLineageDto(r.Kind, r.At, disclosed.Key(DisclosedValues.SplitLineage, r.OtherKey))).ToList();
}
