using System.Globalization;
using System.Text.RegularExpressions;

namespace Hatch.Api.Services.Chat;

/// <summary>
/// Reads how long a person says they have, from a message that says only that - "I have five minutes",
/// "10 min", "half an hour", "got an hour?" - and reads "stop". Code, not a model: a message that says
/// anything more is somebody's own words and goes where it always went.
/// </summary>
/// <remarks>
/// The whole message or nothing. "I have five minutes of downtime on the login page" is a report and reads
/// as no time at all. From 1 to <see cref="MaxMinutes"/> minutes; a number outside that is no run either,
/// so "500 minutes" files a ticket as it did before.
/// </remarks>
public static partial class ChatMinutesReader
{
    /// <summary>The most a run is given, in minutes.</summary>
    public const int MaxMinutes = 120;

    /// <summary>What may stand before the time, longest first so "i have got" is not cut at "i have".</summary>
    private static readonly string[] Leads = ["i have got", "i've got", "i have", "i got", "got"];

    /// <summary>What may stand after it, one at a time and in any order.</summary>
    private static readonly string[] Tails = ["?", ".", "!", "please"];

    private static readonly Dictionary<string, int> Numbers = new(StringComparer.Ordinal)
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14,
        ["fifteen"] = 15, ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19, ["twenty"] = 20,
        ["thirty"] = 30, ["forty-five"] = 45, ["sixty"] = 60,
    };

    private static readonly Dictionary<string, int> Phrases = new(StringComparer.Ordinal)
    {
        ["half an hour"] = 30, ["an hour"] = 60, ["a quarter of an hour"] = 15,
    };

    private static readonly string[] Stops = ["stop", "stop it", "that's all", "enough"];

    private static readonly string[] Nexts = ["next", "next one"];

    // A number, then a unit, with nothing else on either side.
    [GeneratedRegex(@"^(?<n>[0-9]{1,4}|[a-z]+(?:-[a-z]+)?)\s*(?<u>min|mins|minute|minutes|hr|hour|hours)$", RegexOptions.CultureInvariant)]
    private static partial Regex Counted();

    /// <summary>True, with the minutes, where the whole of <paramref name="text"/> says a length of time from 1 to 120 minutes.</summary>
    public static bool TryRead(string? text, out int minutes)
    {
        minutes = 0;
        if (Normalised(text) is not { } said) return false;

        said = StripLead(said);
        said = StripTails(said);

        if (Phrases.TryGetValue(said, out var phrase)) return Within(phrase, out minutes);

        var match = Counted().Match(said);
        if (!match.Success) return false;

        var word = match.Groups["n"].Value;
        int count;
        if (char.IsAsciiDigit(word[0]))
        {
            if (!int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out count)) return false;
        }
        else if (!Numbers.TryGetValue(word, out count))
        {
            return false;
        }

        var hours = match.Groups["u"].Value is "hr" or "hour" or "hours";
        return Within(hours ? count * 60 : count, out minutes);
    }

    /// <summary>True where the whole of <paramref name="text"/> asks a run to end: "stop", "stop it", "that's all", "enough".</summary>
    public static bool IsStop(string? text)
    {
        if (Normalised(text) is not { } said) return false;

        said = said.TrimEnd('.', '!', ' ');
        return Stops.Contains(said, StringComparer.Ordinal);
    }

    /// <summary>True where the whole of <paramref name="text"/> asks a run to pass over its item: "next", "next one".</summary>
    public static bool IsNext(string? text)
    {
        if (Normalised(text) is not { } said) return false;

        said = said.TrimEnd('.', '!', ' ');
        return Nexts.Contains(said, StringComparer.Ordinal);
    }

    private static string? Normalised(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        // Slack's own apostrophe is the curly one.
        return text.Trim().ToLowerInvariant().Replace('’', '\'');
    }

    private static string StripLead(string said)
    {
        foreach (var lead in Leads)
        {
            if (said.Length > lead.Length && said.StartsWith(lead, StringComparison.Ordinal) && said[lead.Length] == ' ')
                return said[(lead.Length + 1)..].TrimStart();
        }

        return said;
    }

    private static string StripTails(string said)
    {
        for (var again = true; again;)
        {
            again = false;
            foreach (var tail in Tails)
            {
                if (said.Length > tail.Length && said.EndsWith(tail, StringComparison.Ordinal))
                {
                    said = said[..^tail.Length].TrimEnd(' ', ',');
                    again = true;
                }
            }
        }

        return said;
    }

    private static bool Within(int value, out int minutes)
    {
        minutes = value;
        if (value is >= 1 and <= MaxMinutes) return true;

        minutes = 0;
        return false;
    }
}
