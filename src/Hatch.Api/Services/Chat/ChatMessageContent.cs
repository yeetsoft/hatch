using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// What a queued message says, as plain text: no Slack syntax and no escaping.
/// The provider formats it when it sends.
/// </summary>
/// <param name="Title">One line naming the thing.</param>
/// <param name="Body">A short paragraph, or null for none.</param>
/// <param name="Lines">Short facts, one per line, in order.</param>
/// <param name="Links">Where to go next. A link with no <see cref="ChatLink.Url"/> shows its label as text.</param>
/// <param name="Actions">Buttons under the message, in order. Null - never an empty list - means none, so a message with none stores the JSON it always had.</param>
/// <param name="Rich">Lines after the body, each made of spans that may be bold, italic or a link. Null - the default - means none, so a message with none stores the JSON it always had.</param>
/// <param name="InPlaceOfActions">Lines shown before <paramref name="Rich"/> only where the message goes without its buttons - a workspace with no app-level token - so what a button offered is still read. Null means none.</param>
/// <param name="TitlePrefix">Plain text before the title, on its line but not in its weight - "shipped task:" before a bold "HA-12 Title". Null - the default - means none, so a message with none stores the JSON it always had.</param>
/// <param name="TitleType">An issue type named after <paramref name="TitlePrefix"/> as an emoji, chosen when the message is sent by the workspace it goes to - see <see cref="ChatTypeEmoji"/>. Null means none.</param>
/// <param name="Reaction">A reaction the app keeps on the message, or takes off it. Null leaves reactions alone.</param>
/// <param name="TitleLink">A link inside the title: the first place its label appears in <paramref name="Title"/> is shown as the link. Null - the default - links nothing, so a message with none stores the JSON it always had. A title that does not hold the label shows as plain text.</param>
public sealed record ChatMessageContent(
    string Title,
    string? Body,
    IReadOnlyList<string> Lines,
    IReadOnlyList<ChatLink> Links,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ChatAction>? Actions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChatLink? TitleLink = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<ChatSpan>>? Rich = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<ChatSpan>>? InPlaceOfActions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChatReaction? Reaction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TitlePrefix = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TitleType = null)
{
    /// <summary>The JSON stored in <c>ChatMessages.Content</c>. The same content always gives the same text.</summary>
    public string Write() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    /// <summary>The content a stored row holds, or null if the text is not one.</summary>
    public static ChatMessageContent? Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ChatMessageContent>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// A piece of a <see cref="ChatMessageContent.Rich"/> line: plain text, never markup, shown bold, italic
/// or as a link to <paramref name="Url"/>. A null or unsafe URL shows the text alone.
/// </summary>
/// <param name="MemberId">A Slack member to tag in place of <paramref name="Text"/>. An id of the wrong shape is not a tag: the text is shown instead.</param>
public sealed record ChatSpan(
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Bold = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Italic = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MemberId = null);

/// <summary>
/// A reaction the app puts on its own message, by the service's name for it, or takes off when
/// <paramref name="On"/> is false. Best effort: a refused reaction never fails the message.
/// </summary>
public sealed record ChatReaction(string Name, bool On);

/// <summary>What a service said to a reaction put on a message.</summary>
public enum ChatReactOutcome
{
    /// <summary>It is on the message, or was already.</summary>
    Done,

    /// <summary>The service has no emoji by that name.</summary>
    UnknownName,

    /// <summary>Any other refusal: a missing scope, a message gone.</summary>
    Refused,
}

/// <summary>What a service said to cards drawn under the links in a message somebody else posted.</summary>
public enum ChatUnfurlOutcome
{
    /// <summary>The cards were drawn, or there were none to draw.</summary>
    Drawn,

    /// <summary>The service would not draw them because it never told the app about these links, as for another app's message. Slack's <c>cannot_unfurl_url</c>.</summary>
    NotShared,

    /// <summary>Any other refusal, a throttle or a failed call included.</summary>
    Refused,
}

/// <summary>A label and where it goes. A null <paramref name="Url"/> is shown as the label alone.</summary>
public sealed record ChatLink(string Label, string? Url);

/// <summary>A button: the text on it, and the id a press of it comes back with. <paramref name="Label"/> is plain text, never markup.</summary>
/// <param name="Url">Where the button goes when pressed, or null for a button that answers in chat. Written to the stored JSON only when set, so a button with none stores what it always did.</param>
public sealed record ChatAction(
    string Id, string Label, bool Primary = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url = null);
