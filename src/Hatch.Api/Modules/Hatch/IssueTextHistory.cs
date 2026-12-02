using System.Text.Json;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One <c>redescribed</c> event, as the reader needs it: who made it, and its payload as stored.</summary>
internal sealed record RedescribedEvent(string Actor, string? Payload);

/// <summary>What the issue holds: its description, the writer it names, and who filed it.</summary>
internal sealed record IssueHeldTexts(string Description, string? WrittenBy, string? WrittenByKind, string CreatedBy);

/// <summary>Who wrote an issue's description, read from its history.</summary>
internal abstract record TextWriting
{
    /// <summary>Every text a person wrote; the last was <paramref name="Person"/>'s.</summary>
    internal sealed record PersonsText(string Person) : TextWriting;

    /// <summary>Every text a key wrote; the last was <paramref name="Key"/>'s.</summary>
    internal sealed record KeysText(string Key) : TextWriting;

    /// <summary>The last text is a key's, and a person wrote an earlier one: both texts, and who wrote each.</summary>
    internal sealed record Split(string PersonText, string Person, string KeyText, string Key) : TextWriting;

    /// <summary>The last text is a person's and a key wrote an earlier one. The ticket is left whole.</summary>
    internal sealed record PersonAfterSession : TextWriting
    {
        internal const string Reason = "person_after_session";
    }

    /// <summary>The history does not say. <paramref name="Name"/> is the writer a name reason is about.</summary>
    internal sealed record CannotSay(string Reason, string? Name = null) : TextWriting
    {
        internal const string UnknownWriter = "unknown_writer";
        internal const string SharedName = "shared_name";
        internal const string BrokenHistory = "broken_history";
    }
}

/// <summary>
/// Reads one issue's description history and says who wrote it. A pure function
/// of the issue, its <c>redescribed</c> events oldest first, and the directory.
///
/// Writers are <c>CreatedBy</c>, who filed the first text, then each event's
/// actor, who wrote that event's <c>to</c>. A file a person attached and a
/// principle a person promoted are such events like any other.
/// </summary>
internal static class IssueTextHistory
{
    internal static TextWriting Read(
        IssueHeldTexts issue, IReadOnlyList<RedescribedEvent> events, IssueTextWriterDirectory directory)
    {
        var names = new List<string>(events.Count + 1) { issue.CreatedBy };
        names.AddRange(events.Select(e => e.Actor));

        // The issue's own naming settles the last writer, and is not looked up.
        var named = issue.WrittenBy is not null && ActorKind.IsKnown(issue.WrittenByKind);

        var kinds = new string[names.Count];
        for (var i = 0; i < names.Count; i++)
        {
            if (i == names.Count - 1 && named)
            {
                names[i] = issue.WrittenBy!;
                kinds[i] = issue.WrittenByKind!;
                continue;
            }

            switch (directory.KindOf(names[i]))
            {
                case WriterKind.Neither: return new TextWriting.CannotSay(TextWriting.CannotSay.UnknownWriter, names[i]);
                case WriterKind.Both: return new TextWriting.CannotSay(TextWriting.CannotSay.SharedName, names[i]);
                case WriterKind.Person: kinds[i] = ActorKind.Person; break;
                default: kinds[i] = ActorKind.Key; break;
            }
        }

        if (!TryTexts(issue, events, out var texts))
            return new TextWriting.CannotSay(TextWriting.CannotSay.BrokenHistory);

        var last = names.Count - 1;
        var lastPerson = Array.LastIndexOf(kinds, ActorKind.Person);
        var lastKey = Array.LastIndexOf(kinds, ActorKind.Key);

        if (lastKey < 0) return new TextWriting.PersonsText(names[lastPerson]);
        if (lastPerson < 0) return new TextWriting.KeysText(names[lastKey]);
        if (kinds[last] == ActorKind.Person) return new TextWriting.PersonAfterSession();

        // A person cleared the text before the key wrote: nothing of theirs is left to keep.
        if (string.IsNullOrWhiteSpace(texts[lastPerson])) return new TextWriting.KeysText(names[last]);

        return new TextWriting.Split(texts[lastPerson], names[lastPerson], texts[last], names[last]);
    }

    /// <summary>
    /// The text each writer left, oldest first, or false where the history does
    /// not join up: each event's <c>from</c> must be the <c>to</c> before it, and
    /// the last <c>to</c> the description held. Texts compare as stored.
    /// </summary>
    private static bool TryTexts(IssueHeldTexts issue, IReadOnlyList<RedescribedEvent> events, out string[] texts)
    {
        texts = [issue.Description];
        if (events.Count == 0) return true;

        var found = new string[events.Count + 1];
        for (var i = 0; i < events.Count; i++)
        {
            if (!TryFromTo(events[i].Payload, out var from, out var to)) return false;
            if (i > 0 && !string.Equals(from, found[i], StringComparison.Ordinal)) return false;

            if (i == 0) found[0] = from;
            found[i + 1] = to;
        }

        if (!string.Equals(found[^1], issue.Description, StringComparison.Ordinal)) return false;

        texts = found;
        return true;
    }

    private static bool TryFromTo(string? payload, out string from, out string to)
    {
        from = to = "";
        if (payload is null) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (!doc.RootElement.TryGetProperty("from", out var f) || f.ValueKind != JsonValueKind.String) return false;
            if (!doc.RootElement.TryGetProperty("to", out var t) || t.ValueKind != JsonValueKind.String) return false;

            from = f.GetString()!;
            to = t.GetString()!;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
