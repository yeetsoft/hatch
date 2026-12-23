using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one parser for <see cref="EfHatchIssueEvent.Payload"/>, shared so a row
/// reads the same way whether it came back through
/// <see cref="IssueThreadController"/> or <see cref="ActivityController"/>.
/// </summary>
public static class IssueEventPayload
{
    /// <summary>
    /// The stored payload as JSON rather than as a string of JSON, so a client
    /// reads it without a second parse. A row that will not parse - hand-edited,
    /// or written by a shape this build does not know - reads as absent rather
    /// than throwing the whole trail away.
    /// </summary>
    public static JsonElement? Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;

        try
        {
            return JsonDocument.Parse(stored).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The payload of an edit with its long texts cut: the <c>from</c> and
    /// <c>to</c> of a <see cref="EfHatchIssueEvent.Redescribed"/> or
    /// <see cref="EfHatchIssueEvent.Respecified"/> row longer than
    /// <see cref="IssueThreadController.EditTextCut"/> characters keep their
    /// first that many, and <c>cut: true</c> is added last. Every key keeps the
    /// order it was written in. Any other kind, and a payload with nothing to
    /// cut, comes back as it was.
    /// </summary>
    public static JsonElement? Cut(string kind, JsonElement? payload)
    {
        if (kind is not (EfHatchIssueEvent.Redescribed or EfHatchIssueEvent.Respecified)
            || payload is not { ValueKind: JsonValueKind.Object } whole)
            return payload;

        var copy = new Dictionary<string, object?>();
        var cut = false;
        foreach (var property in whole.EnumerateObject())
        {
            if (property.Name is "from" or "to"
                && property.Value.ValueKind == JsonValueKind.String
                && property.Value.GetString() is { Length: > IssueThreadController.EditTextCut } text)
            {
                // One short rather than half a surrogate pair.
                var end = IssueThreadController.EditTextCut;
                if (char.IsHighSurrogate(text[end - 1])) end--;

                copy[property.Name] = text[..end];
                cut = true;
            }
            else
            {
                copy[property.Name] = property.Value;
            }
        }

        if (!cut) return payload;

        copy["cut"] = true;
        return JsonSerializer.SerializeToElement(copy);
    }

    /// <summary>
    /// The payload of a <see cref="EfHatchIssueEvent.StatusChanged"/> row, in
    /// one place so both writers say the same thing. The column is named and
    /// numbered: names because the trail is read long after an id means
    /// anything, ids because a name stops matching once the column is renamed.
    /// <paramref name="from"/> is null for an issue with no previous column,
    /// and then <c>from</c> and <c>fromId</c> are both JSON null. Each
    /// <paramref name="extra"/> pair lands after the four keys, in order.
    /// </summary>
    public static Dictionary<string, object?> StatusChanged(
        EfHatchStatus? from, EfHatchStatus to, params (string Key, object? Value)[] extra)
    {
        var payload = new Dictionary<string, object?>
        {
            ["from"] = from?.Name,
            ["to"] = to.Name,
            ["fromId"] = from?.Id,
            ["toId"] = to.Id,
        };
        foreach (var (key, value) in extra) payload[key] = value;
        return payload;
    }

    /// <summary>
    /// The payload of an <see cref="EfHatchIssueEvent.Answered"/> row: the
    /// question's id, and <c>via</c> only when the answer came from somewhere
    /// other than the Ballot or a key. Without <paramref name="via"/> it
    /// serialises to <c>{"questionId":N}</c>, as every row written before it did.
    /// </summary>
    public static Dictionary<string, object?> Answered(long questionId, string? via = null)
    {
        var payload = new Dictionary<string, object?> { ["questionId"] = questionId };
        if (!string.IsNullOrEmpty(via)) payload["via"] = via;
        return payload;
    }

    /// <summary>
    /// The payload of a <see cref="EfHatchIssueEvent.TrunkFixChanged"/> row. Every
    /// key is written, in this order: <paramref name="from"/> and
    /// <paramref name="to"/> are issue keys, JSON null on the side that has none.
    /// </summary>
    public static Dictionary<string, object?> TrunkFixChanged(
        string trunk, string repository, string sha, string? from, string? to, string why) => new()
    {
        ["trunk"] = trunk,
        ["repository"] = repository,
        ["sha"] = sha,
        ["from"] = from,
        ["to"] = to,
        ["why"] = why,
    };

    /// <summary>
    /// The payload of a <see cref="EfHatchIssueEvent.ContributionFiled"/> row.
    /// Every field is written, in this order, with JSON null where the record
    /// holds none, so a reader finds the same keys on every row.
    /// </summary>
    public static Dictionary<string, object?> ContributionFiled(EfHatchContribution c, string? preApprovedFor = null) => new()
    {
        ["pullRequestUrl"] = c.PullRequestUrl,
        ["headBranch"] = c.HeadBranch,
        ["authorLogin"] = c.AuthorLogin,
        ["authorAssociation"] = c.AuthorAssociation,
        ["originInstance"] = c.OriginInstance,
        ["originProjectKey"] = c.OriginProjectKey,
        ["originKey"] = c.OriginKey,
        ["preApprovedFor"] = preApprovedFor,
    };
}

/// <summary>Where an answer came from, when the answer is not the Ballot's or a key's. Stored as the <c>via</c> of an <c>answered</c> event.</summary>
public static class AnswerVia
{
    /// <summary>A press on the question's message in chat.</summary>
    public const string Slack = "slack";
}
