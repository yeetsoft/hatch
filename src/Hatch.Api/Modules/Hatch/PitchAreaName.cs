using System.Globalization;
using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The name of the area a yes makes from a pitch - see docs/hatch.md, "Pitch". Pure, so a test reads it without
/// a database. An area's name is one line of at most <see cref="EfHatchArea.MaxNameLength"/> characters, and a
/// pitch's title is longer than that and may hold anything.
/// </summary>
internal static partial class PitchAreaName
{
    /// <summary>The title as one line, cut at a word to fit.</summary>
    internal static string Of(string title) => Cut(OneLine(title), EfHatchArea.MaxNameLength);

    /// <summary>
    /// The name where <see cref="Of"/> is taken: the title cut shorter and ended with <c> #</c> and the pitch's id,
    /// the whole still within the limit.
    /// </summary>
    internal static string Numbered(string title, long pitchId)
    {
        var suffix = string.Create(CultureInfo.InvariantCulture, $" #{pitchId}");
        return Cut(OneLine(title), EfHatchArea.MaxNameLength - suffix.Length) + suffix;
    }

    private static string OneLine(string title) => WhitespaceRun().Replace(title, " ").Trim();

    /// <summary>
    /// At most <paramref name="limit"/> characters: up to the last space that leaves a whole word, or, where one word
    /// is longer than that, cut inside it and never between the two halves of a surrogate pair.
    /// </summary>
    private static string Cut(string line, int limit)
    {
        if (line.Length <= limit) return line;

        // A space just past the limit means the words before it fit exactly.
        var space = line.LastIndexOf(' ', limit);
        if (space > 0) return line[..space];

        return line[..(char.IsHighSurrogate(line[limit - 1]) ? limit - 1 : limit)];
    }

    [GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WhitespaceRun();
}
