namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one place a capability's short name is made. A capability with a written
/// name is known by it; one without is known by the start of its statement.
/// Nothing else cuts a statement on its own.
/// </summary>
internal static class CapabilityShortName
{
    private const char Ellipsis = '…';

    /// <summary>The written <paramref name="name"/> trimmed, or null where it is blank: no statement stands in for it.</summary>
    internal static string? Written(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// The written <paramref name="name"/> when it is not blank, else the start
    /// of <paramref name="statement"/>: whole at 60 characters or fewer, else cut
    /// at the last word that fits and ended with an ellipsis, 60 characters at
    /// most in all. A first word too long to fit is cut hard.
    /// </summary>
    internal static string Of(string? name, string statement)
    {
        if (Written(name) is { } written) return written;

        var text = statement.Trim();
        if (text.Length <= EfHatchCapability.MaxNameLength) return text;

        // The ellipsis takes one of the 60, so at most 59 characters of the statement stay.
        var room = EfHatchCapability.MaxNameLength - 1;
        var cut = text[room] is var next && char.IsWhiteSpace(next) ? room : LastWhitespace(text, room);
        var head = (cut > 0 ? text[..cut] : text[..room]).TrimEnd();
        return head + Ellipsis;
    }

    private static int LastWhitespace(string text, int before)
    {
        for (var i = before - 1; i > 0; i--)
        {
            if (char.IsWhiteSpace(text[i])) return i;
        }

        return 0;
    }
}
