using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Something a pass says a person should be told.</summary>
public record PartSay(string Text, string? Ticket = null);

/// <summary>Something a pass says a person could do. <c>Ticket</c> is the subject in the form its kind takes: a ticket's key, or <c>project:KEY</c>, <c>finding:ID</c> or <c>runner:NAME:SESSIONID</c>.</summary>
/// <param name="With">The kind's arguments, a JSON object, where it takes any. <see cref="PartAction.CheckWith"/> reads it.</param>
public record PartProposal(
    string Kind, string Ticket, string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? With = null);

/// <summary>
/// What a model answered a pass with: one JSON object holding exactly four
/// arrays (see <see cref="PartTexts.Purpose"/>). Pure: it reads and checks the
/// shape, and leaves the notebook's own rules to <see cref="PartNotebook"/>.
/// </summary>
public record PartAnswer(
    IReadOnlyList<PartOp> Notebook, IReadOnlyList<PartSay> Say, IReadOnlyList<PartProposal> Propose,
    IReadOnlyList<string> Read)
{
    /// <summary>The most things it may say, propose or ask to read.</summary>
    public const int MaxEach = 10;

    public const int MaxTextLength = 1_000;

    private const string Fence = "```";

    // A read key becomes a block's "from", so it is held to more than IssueKey.TryParse asks.
    private static readonly Regex ReadKey = new(@"^[A-Z][A-Z0-9]*-[0-9]+\z", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>The answer, or a sentence saying why it is refused. Never both.</summary>
    public static (PartAnswer? Answer, string? Refusal) Parse(string text)
    {
        PartAnswer? answer;
        try
        {
            answer = JsonSerializer.Deserialize<PartAnswer>(Unfenced(text), Json);
        }
        catch (JsonException e)
        {
            return (null, $"the answer is not the JSON it was asked for: {e.Message}");
        }

        if (answer is null) return (null, "the answer is not a JSON object");

        var refusal = Check(answer);
        return refusal is null ? (answer, null) : (null, refusal);
    }

    private static string? Check(PartAnswer answer)
    {
        // The serializer refuses a null array, but not a null inside one.
        if (answer.Notebook.Any(o => o is null) || answer.Say.Any(s => s is null)
            || answer.Propose.Any(p => p is null) || answer.Read.Any(r => r is null))
            return "an array holds a null";

        if (answer.Say.Count > MaxEach) return $"say holds at most {MaxEach}";
        if (answer.Propose.Count > MaxEach) return $"propose holds at most {MaxEach}";
        if (answer.Read.Count > MaxEach) return $"read holds at most {MaxEach}";

        foreach (var say in answer.Say)
        {
            if (Required("say.text", say.Text) is { } text) return text;
            if (Fits("say.ticket", say.Ticket) is { } ticket) return ticket;
        }

        foreach (var proposal in answer.Propose)
        {
            var refusal = Required("propose.kind", proposal.Kind)
                ?? Required("propose.ticket", proposal.Ticket)
                ?? Required("propose.reason", proposal.Reason);
            if (refusal is not null) return refusal;

            if (PartActions.Find(proposal.Kind) is not { } action)
                return $"propose.kind is one of {string.Join(", ", PartActions.All.Select(k => k.Kind))}";
            if (action.CheckSubject(proposal.Ticket) is { } subject) return $"propose.ticket: {subject}";
            if (action.CheckWith(proposal.With) is { } with) return $"propose.with: {with}";
        }

        foreach (var op in answer.Notebook)
        {
            var refusal = Storable("notebook.ticket", op.Ticket) ?? Storable("notebook.thing", op.Thing)
                ?? Storable("notebook.watching", op.Watching) ?? Storable("notebook.expects", op.Expects);
            if (refusal is not null) return refusal;
        }

        foreach (var key in answer.Read)
        {
            if (!ReadKey.IsMatch(key) || !IssueKey.TryParse(key, out _, out _)) return "read holds only ticket keys";
        }

        return null;
    }

    private static string? Required(string name, string value) =>
        string.IsNullOrWhiteSpace(value) ? $"{name} is required" : Fits(name, value);

    private static string? Fits(string name, string? value) =>
        value?.Length > MaxTextLength ? $"{name} is at most {MaxTextLength} characters" : Storable(name, value);

    // Postgres keeps no zero character in a text.
    private static string? Storable(string name, string? value) =>
        value?.Contains('\0') == true ? $"{name} holds a zero character" : null;

    /// <summary>The text with the one code fence around it taken off, where it has one.</summary>
    private static string Unfenced(string text)
    {
        var body = text.Trim();
        var firstLine = body.IndexOf('\n');

        return firstLine >= 0 && body.StartsWith(Fence, StringComparison.Ordinal) && body.EndsWith(Fence, StringComparison.Ordinal)
            ? body[(firstLine + 1)..^Fence.Length]
            : body;
    }
}
