using System.Globalization;
using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a WIP limit field says: leave it alone, clear it, hold a fixed number,
/// or hold a whole multiple of the live runners - the one parse every slice
/// limit shares, the section's and the epics'.
/// </summary>
public static partial class WipLimitSpec
{
    /// <summary>The kinds of answer <see cref="Parse"/> gives.</summary>
    public enum Kind
    {
        /// <summary>The field was absent: leave the limit alone.</summary>
        Leave,

        /// <summary>The field was blank: remove the limit.</summary>
        Clear,

        /// <summary>A whole number of one or more.</summary>
        Plain,

        /// <summary>A whole multiple of the live runners, like <c>3x</c>.</summary>
        PerRunner,

        /// <summary>Anything else, refused with <see cref="Parsed.Error"/>.</summary>
        Error,
    }

    /// <summary>One parsed field. <see cref="Number"/> is the limit for <see cref="Kind.Plain"/> and the multiple for <see cref="Kind.PerRunner"/>.</summary>
    public readonly record struct Parsed(Kind Kind, int Number = 0, string? Error = null)
    {
        public bool Clearing => Kind == Kind.Clear;
        public bool Sets => Kind is Kind.Plain or Kind.PerRunner;
        public int? PerRunner => Kind == Kind.PerRunner ? Number : null;
    }

    /// <summary>
    /// The string rule every clearable WIP limit follows: absent leaves it
    /// alone, blank clears it, a whole number of one or more sets it, a whole
    /// multiple of runners (<c>3x</c>, <c>3 x</c>, <c>3×</c>, <c>3 x runners</c>;
    /// case and spaces ignored) sets that, anything else is refused with
    /// <paramref name="noun"/> naming which limit.
    /// </summary>
    public static Parsed Parse(string? field, string noun)
    {
        if (field is null) return new Parsed(Kind.Leave);

        var trimmed = field.Trim();
        if (trimmed.Length == 0) return new Parsed(Kind.Clear);

        var squeezed = new string(trimmed.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace('×', 'x');

        if (Multiple().Match(squeezed) is { Success: true } m
            && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var multiple)
            && multiple >= 1)
            return new Parsed(Kind.PerRunner, multiple);

        if (int.TryParse(squeezed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var plain) && plain >= 1)
            return new Parsed(Kind.Plain, plain);

        return new Parsed(Kind.Error, Error: $"{noun} is a whole number of one or more, or a whole multiple of runners like 3x - not \"{trimmed}\"");
    }

    [GeneratedRegex(@"^(\d+)x(runners?)?$")]
    private static partial Regex Multiple();
}
