using System.Text;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The words <see cref="SecondTriesController"/> puts on a ticket. A test's name, branch and error come from CI, so
/// each is written where markdown cannot read it as anything but text.
/// </summary>
public static class SecondTries
{
    /// <summary>The most runs one Specification or comment lists, newest first.</summary>
    public const int MaxRunsListed = 10;

    /// <summary>
    /// The last two dot-separated parts of a test's name, which is usually its class and method, or the whole name.
    /// Dots inside a parameter list are not parts.
    /// </summary>
    public static string ShortName(string name)
    {
        var parameters = name.IndexOf('(');
        var head = parameters < 0 ? name : name[..parameters];
        var parts = head.Split('.');
        if (parts.Length < 3 || parts[^1].Length == 0 || parts[^2].Length == 0) return name;

        return $"{parts[^2]}.{parts[^1]}{name[head.Length..]}";
    }

    /// <summary>Whether <paramref name="text"/> holds <paramref name="name"/> as a whole name: <c>Case</c> is not in <c>CaseTwice</c>.</summary>
    public static bool Names(string text, string name)
    {
        for (var at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            var end = at + name.Length;
            if (end < text.Length && IsNamePart(text[end])) continue;
            if (at > 0 && IsNamePart(text[at - 1]) && IsNamePart(name[0])) continue;
            return true;
        }

        return false;

        static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    /// <summary>The bug's title, within a title's length.</summary>
    public static string Title(string name) => Cut($"Flaky test: {ShortName(name)}", EfHatchIssue.MaxTitleLength);

    /// <summary>The Specification of a bug filed for <paramref name="name"/>.</summary>
    public static string Specification(string name, IReadOnlyList<EfHatchSecondTry> runs) => string.Join("\n\n",
        $"The test {Inline(name)} needed a second try {HowOften(runs.Count)} in 7 days.",
        "## Done means",
        "It passes on the first try, with no test skipped, removed or weakened.",
        "## Runs",
        Runs(runs));

    /// <summary>The comment on a ticket that was already open.</summary>
    public static string Comment(string name, IReadOnlyList<EfHatchSecondTry> runs) => string.Join("\n\n",
        runs.Count == 1
            ? $"{Inline(name)} needed a second try again."
            : $"{Inline(name)} needed a second try {HowOften(runs.Count)} in 7 days.",
        Runs(runs));

    /// <summary>At most <paramref name="max"/> characters, never splitting a surrogate pair.</summary>
    public static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        return text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    private static string HowOften(int runs) => runs == 2 ? "twice" : $"in {runs} runs";

    private static string Runs(IReadOnlyList<EfHatchSecondTry> runs)
    {
        var newest = runs.OrderByDescending(r => r.RanAt).ThenByDescending(r => r.Id).ToList();
        var blocks = newest.Take(MaxRunsListed).Select(Run).ToList();

        var left = newest.Count - MaxRunsListed;
        if (left > 0) blocks.Add(left == 1 ? "1 older run is not listed." : $"{left} older runs are not listed.");

        return string.Join("\n\n", blocks);
    }

    private static string Run(EfHatchSecondTry run)
    {
        // Parentheses would end a markdown link early; AbsoluteUri has already encoded spaces.
        var link = new Uri(run.RunUrl).AbsoluteUri.Replace("(", "%28").Replace(")", "%29");

        var line = new StringBuilder($"[Run {run.RunId}]({link})");
        if (run.Branch is { } branch) line.Append($" on {Inline(branch)}");
        line.Append($", {run.RanAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC");

        if (run.Error is not { } error) return $"{line}\n\nNo error was reported.";

        var fence = new string('`', Math.Max(3, LongestBackticks(error) + 1));
        return $"{line}\n\n{fence}text\n{error}\n{fence}";
    }

    /// <summary>Inline code its own backticks cannot close.</summary>
    private static string Inline(string text)
    {
        var ticks = new string('`', LongestBackticks(text) + 1);
        // One space each side is stripped again by markdown, and keeps an edge backtick off the delimiter.
        var pad = text.StartsWith('`') || text.EndsWith('`') ? " " : "";
        return $"{ticks}{pad}{text}{pad}{ticks}";
    }

    private static int LongestBackticks(string text)
    {
        var longest = 0;
        var run = 0;
        foreach (var c in text)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }
}
