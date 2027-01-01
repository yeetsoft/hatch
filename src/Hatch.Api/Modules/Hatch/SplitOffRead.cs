using System.Text.Json;
using System.Text.Json.Serialization;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The payload of a <see cref="EfHatchIssueEvent.SplitOff"/> event, as <see cref="IssueSplitWriteController"/>
/// writes it and <see cref="SplitOffRead"/> reads it. The last four are written only on a ticket work left - the
/// split ticket and each story cut in two - and are null everywhere else.
/// </summary>
/// <param name="Question">What the work that left waits for.</param>
/// <param name="Epic">The new epic's key.</param>
/// <param name="Moved">The keys that left this ticket, hidden ones included: who may see them is judged on the read.</param>
/// <param name="Shared">Those of <paramref name="Moved"/> that had begun on this ticket's branch.</param>
/// <param name="Kept">On the ticket a cut left: the criteria that stay, numbered, in their own words.</param>
/// <param name="Criteria">On the ticket a cut left: the criteria that moved to the new half, numbered, in their own words.</param>
/// <param name="Also">On the ticket a cut left: the keys of the other tickets that moved.</param>
/// <param name="StandsAlone">On the ticket a cut left: why what stays is worth landing on its own.</param>
/// <param name="LeftOnBranch">On the ticket a cut left: code already written that stays on its branch.</param>
internal sealed record SplitOffPayload(
    string Role, string From, string To,
    string? Question = null, string? Epic = null,
    IReadOnlyList<string>? Moved = null, IReadOnlyList<string>? Shared = null,
    IReadOnlyList<SplitCriterionDto>? Kept = null, IReadOnlyList<SplitCriterionDto>? Criteria = null,
    IReadOnlyList<string>? Also = null, string? StandsAlone = null, string? LeftOnBranch = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    /// <summary>The payload read back, or null where there is none or it is not one.</summary>
    public static SplitOffPayload? Parse(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;

        try
        {
            return JsonSerializer.Deserialize<SplitOffPayload>(payload, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// The work that left one ticket in a split, for the session sent to it - see <see cref="WorkDto.SplitOff"/>. Read
/// from the ticket's own events, which the dispatch has in hand already, so a ticket never split costs no statement.
/// </summary>
internal static class SplitOffRead
{
    /// <summary>
    /// One entry a split, oldest first, or null where nothing that left is still gone. A key that is one of
    /// <paramref name="childKeys"/> again is dropped, and a key in a project the reader cannot see is only counted.
    /// </summary>
    public static async Task<IReadOnlyList<WorkSplitOffDto>?> ForAsync(
        HatchContext db, IEnumerable<(string Kind, string? Payload, DateTimeOffset At)> eventsNewestFirst,
        IReadOnlySet<string> childKeys, CancellationToken ct)
    {
        var splits = eventsNewestFirst
            .Where(e => e.Kind == EfHatchIssueEvent.SplitOff)
            .Select(e => (Payload: SplitOffPayload.Parse(e.Payload), e.At))
            .Where(e => e.Payload?.Moved is not null)
            .Reverse()
            .ToList();
        if (splits.Count == 0) return null;

        var visible = (await db.Projects.AsNoTracking().Select(p => p.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        bool Seen(string key) => IssueKey.TryParse(key, out var project, out _) && visible.Contains(project);

        var read = new List<WorkSplitOffDto>(splits.Count);
        foreach (var (payload, at) in splits)
        {
            var gone = payload!.Moved!.Where(k => !childKeys.Contains(k)).ToList();
            if (gone.Count == 0) continue;

            var moved = gone.Where(Seen).ToList();
            read.Add(new WorkSplitOffDto(
                at, payload.Question ?? "", payload.Epic ?? payload.To, moved,
                (payload.Shared ?? []).Where(moved.Contains).ToList(), gone.Count - moved.Count,
                payload.Criteria, payload.LeftOnBranch));
        }

        return read.Count == 0 ? null : read;
    }
}
