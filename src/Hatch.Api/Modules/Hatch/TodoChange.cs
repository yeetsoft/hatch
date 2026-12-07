using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One change in a queue: the id its sender made, the kind, and everything else it carries as the raw JSON it came as.
/// The queue reads only the id and the kind; a kind reads its own fields, so a new kind adds fields without the queue
/// or the request changing shape.
/// </summary>
public sealed class TodoChange
{
    private TodoChange(Guid id, string? kind, JsonElement body)
    {
        Id = id;
        Kind = kind;
        Body = body;
    }

    /// <summary>What the sender calls this change, a UUID the sender made. The answer to it is under this id.</summary>
    public Guid Id { get; }

    /// <summary>The kind, as sent. Null where the change has none, or one that is not text.</summary>
    public string? Kind { get; }

    /// <summary>The whole change, a JSON object.</summary>
    public JsonElement Body { get; }

    /// <summary>
    /// Reads one element of a request as a change. A change that is not an object, or has no id of its own that is a UUID, cannot be
    /// answered, so it is <paramref name="problem"/>, a sentence for the request to be refused with.
    /// </summary>
    public static bool TryRead(JsonElement element, out TodoChange? change, out string? problem)
    {
        change = null;
        problem = null;

        if (element.ValueKind != JsonValueKind.Object)
        {
            problem = "is not an object - a change is { \"id\", \"kind\", ... }";
            return false;
        }

        if (!element.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || !Guid.TryParse(id.GetString(), out var guid))
        {
            problem = "has no id of its own - an id is a UUID the sender made, and the answer to the change is under it";
            return false;
        }

        string? kind = null;
        if (element.TryGetProperty("kind", out var kindValue) && kindValue.ValueKind == JsonValueKind.String) kind = kindValue.GetString();

        change = new TodoChange(guid, kind, element);
        return true;
    }

    /// <summary>Whether the change names the field at all, null or not.</summary>
    public bool Has(string name) => Body.TryGetProperty(name, out _);

    /// <summary>
    /// A text field. Absent or null reads as <paramref name="value"/> null; anything but text is <paramref name="problem"/>.
    /// </summary>
    public bool TryText(string name, out string? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!Body.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;
        if (found.ValueKind == JsonValueKind.String)
        {
            value = found.GetString();
            return true;
        }

        problem = $"{name} is text";
        return false;
    }

    /// <summary>A trailing <c>Z</c> or a <c>±hh:mm</c> UTC offset - what a string needs before it is read as a time at all.</summary>
    private static readonly Regex HasOffset = new(@"(Z|[+-]\d{2}:\d{2})$", RegexOptions.Compiled);

    /// <summary>
    /// A time field: a string ending in <c>Z</c> or a UTC offset, the shape <see cref="DateTimeOffset"/> itself writes and
    /// reads. Absent or null reads as <paramref name="value"/> null; a string that is not a time, or anything that is not a
    /// string, is <paramref name="problem"/>.
    /// </summary>
    public bool TryTime(string name, out DateTimeOffset? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!Body.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;

        if (found.ValueKind == JsonValueKind.String && HasOffset.IsMatch(found.GetString() ?? "") && found.TryGetDateTimeOffset(out var at))
        {
            value = at;
            return true;
        }

        problem = $"{name} is a time, written as it reads back - \"2026-03-05T14:00:00Z\" or with its own UTC offset";
        return false;
    }

    /// <summary>
    /// A whole number: a JSON integer that fits in 64 bits. Absent or null reads as <paramref name="value"/> null; anything else - text,
    /// a fraction, a number too large to hold - is <paramref name="problem"/>, so nothing the caller sends can overflow later.
    /// </summary>
    public bool TryWholeNumber(string name, out long? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!Body.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;

        if (found.ValueKind == JsonValueKind.Number && found.TryGetInt64(out var whole))
        {
            value = whole;
            return true;
        }

        problem = $"{name} is a whole number of seconds";
        return false;
    }

    /// <summary>
    /// A boolean field: JSON <c>true</c> or <c>false</c>. Absent or null reads as <paramref name="value"/> null; anything else - text, a
    /// number - is <paramref name="problem"/>, so a word that merely looks like a yes is never taken for one.
    /// </summary>
    public bool TryBool(string name, out bool? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!Body.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;

        if (found.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = found.ValueKind == JsonValueKind.True;
            return true;
        }

        problem = $"{name} is true or false";
        return false;
    }

    /// <summary>An object field. Absent or null reads as <paramref name="value"/> null; anything but an object is <paramref name="problem"/>.</summary>
    public bool TryObject(string name, out JsonElement? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!Body.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;
        if (found.ValueKind == JsonValueKind.Object)
        {
            value = found;
            return true;
        }

        problem = $"{name} is an object";
        return false;
    }

    /// <summary>A list of text. Absent or null reads as an empty list; anything but a list of text is <paramref name="problem"/>.</summary>
    public bool TryTextList(string name, out IReadOnlyList<string> values, out string? problem)
    {
        values = [];
        problem = null;
        if (!Body.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;
        if (found.ValueKind != JsonValueKind.Array)
        {
            problem = $"{name} is a list of todos";
            return false;
        }

        var read = new List<string>();
        foreach (var item in found.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                problem = $"{name} is a list of todos, each named by its key or the id of the change that made it";
                return false;
            }

            read.Add(item.GetString() ?? "");
        }

        values = read;
        return true;
    }
}

/// <summary>
/// What became of a change: written, with the key of what it was about, or refused, with a sentence. A refused change
/// has written nothing. A written change may have held some of its fields back, and says which: it counts as written, since the
/// rest of it was, and its record is saved with the answer.
/// </summary>
public readonly record struct TodoChangeOutcome(
    string? Key, string? Reason, IReadOnlyList<HeldField>? Held = null, JsonNode? Note = null, bool Again = false, long? KeptSeconds = null)
{
    public bool IsWritten => Reason is null;

    public static TodoChangeOutcome Wrote(string key) => new(key, null);

    /// <summary>Written, but for the fields in <paramref name="held"/>, which a person is left to decide. No held field is plain written.</summary>
    public static TodoChangeOutcome Wrote(string key, IReadOnlyList<HeldField> held) => new(key, null, held.Count == 0 ? null : held);

    /// <summary>Written: a stretch of time, of which <paramref name="seconds"/> were kept (0 where every second was already kept). The count is saved with the record so a resend reads it back.</summary>
    public static TodoChangeOutcome Kept(string key, long seconds) =>
        new(key, null, Note: new JsonObject { ["keptSeconds"] = seconds }, KeptSeconds: seconds);

    public static TodoChangeOutcome Refuse(string reason) => new(null, reason);

    /// <summary>Written: a side was kept, and <paramref name="note"/> is saved with the record so a later pick of the same field reads it.</summary>
    public static TodoChangeOutcome Picked(string key, JsonNode note) => new(key, null, Note: note);

    /// <summary>Written, but nothing changed: this field of this held change was already picked. Saved with no note of its own.</summary>
    public static TodoChangeOutcome AlreadyWritten(string key) => new(key, null, Again: true);
}
