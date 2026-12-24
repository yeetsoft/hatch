using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>What a button of a run says: which item of the run it is on, and what it does.</summary>
/// <param name="ItemId">The run item's id. The row is the proof the message is Hatch's.</param>
/// <param name="Verb">What the button does, in lower-case letters and digits. A kind's finisher reads its own; <see cref="ChatRunAction.Later"/> is the run's.</param>
public sealed record ChatRunTarget(long ItemId, string Verb);

/// <summary>
/// The one place that writes and reads what a run's button carries, so the message that draws it and the
/// handler that answers its press cannot disagree. Form: <c>hatch.run:{itemId}:{verb}</c>. Anything else
/// reads as null: a button of another kind is not an error.
/// </summary>
public static class ChatRunAction
{
    public const string Prefix = "hatch.run:";

    /// <summary>The verb every item has: pass over it for the rest of the run.</summary>
    public const string Later = "later";

    /// <summary>The verb of the button on the message that quotes a reply: send those words as the person's answer or comment. It sits on the offer, not on the item's message.</summary>
    public const string Send = "send";

    /// <summary>The verb of the second button on the offer: ask the person's own runner about the item instead of answering it. It sits on the offer too.</summary>
    public const string Ask = "ask";

    /// <summary>The verb of a link button: Slack still posts a press of one, and the run lets it go by.</summary>
    public const string Link = "link";

    private const int MaxVerbLength = 16;

    public static string Write(long itemId, string verb)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemId);
        if (!IsVerb(verb)) throw new ArgumentException("A verb is lower-case letters and digits, up to 16.", nameof(verb));

        return $"{Prefix}{itemId.ToString(CultureInfo.InvariantCulture)}:{verb}";
    }

    /// <summary>What <paramref name="actionId"/> says, or null when it is not one of these.</summary>
    public static ChatRunTarget? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var parts = actionId[Prefix.Length..].Split(':');
        if (parts.Length != 2 || !IsVerb(parts[1])) return null;

        // The form is ASCII only: NumberStyles.None still lets some other digits through.
        if (parts[0].Length == 0 || !parts[0].All(c => c is >= '0' and <= '9')
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var itemId))
            return null;

        return new ChatRunTarget(itemId, parts[1]);
    }

    private static bool IsVerb(string? verb) =>
        verb is { Length: > 0 and <= MaxVerbLength } && verb.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9'));
}
