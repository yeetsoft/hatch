namespace Hatch.Api.Modules.Hatch;

/// <summary>What a change to one field comes to, once what the sender saw is set beside what is there.</summary>
public enum FieldVerdict
{
    /// <summary>The field still holds what the sender saw: the new value is written.</summary>
    Write,

    /// <summary>The field already holds the new value: nothing is written, and nobody clashed.</summary>
    Same,

    /// <summary>The field holds something else: it is held back for a person to decide.</summary>
    Clash,
}

/// <summary>
/// The one rule for two people changing the same thing. It knows nothing of todos: it takes what the sender last saw, what is
/// there now and what the sender wants, so anything that holds a value - a todo's title, an issue's Specification - can use it.
/// </summary>
public static class FieldCheck
{
    /// <summary>
    /// The new value already there is <see cref="FieldVerdict.Same"/>, and is tested first: a sender whose view is stale, but who
    /// wants what is there, has no clash with anybody. Otherwise what was seen still there is <see cref="FieldVerdict.Write"/>, and
    /// anything else is <see cref="FieldVerdict.Clash"/>. <paramref name="same"/> says when two values are one value; the default
    /// is the type's own equality.
    /// </summary>
    public static FieldVerdict Judge<T>(T seen, T there, T wanted, IEqualityComparer<T>? same = null)
    {
        same ??= EqualityComparer<T>.Default;

        if (same.Equals(wanted, there)) return FieldVerdict.Same;
        return same.Equals(seen, there) ? FieldVerdict.Write : FieldVerdict.Clash;
    }
}
