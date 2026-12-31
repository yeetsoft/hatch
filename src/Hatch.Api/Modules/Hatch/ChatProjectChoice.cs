using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>A project a message to the app may be filed in: one bound to the workspace.</summary>
public sealed record ChatProject(int Id, string Key, string Name);

/// <summary>
/// Which project a message that mentions the app is for, when its first words do not say. First
/// match wins: a key written in the message's first line as the project writes it, where it reads as
/// the project; else the channel's name; else the project's name, in any case; else the room's one project. Null is none of those,
/// and the app asks. Nothing here knows any project: every name comes from the installation's own.
/// </summary>
public static class ChatProjectChoice
{
    /// <summary>A name shorter than this is never read in a message: too many words would match it.</summary>
    public const int ShortestName = 3;

    /// <summary>
    /// The project <paramref name="text"/> is for. <paramref name="bound"/> are the workspace's
    /// projects, <paramref name="room"/> those the channel's room carries (empty where it is no room),
    /// and <paramref name="channelName"/> is asked for only when the message names no key. A key
    /// is written on purpose; a project's name may be just a word in the work ("tiles hatch too
    /// early"), so the channel the message was posted in comes before it.
    /// </summary>
    public static ChatProject? Choose(
        string text, IReadOnlyList<ChatProject> bound, IReadOnlyList<ChatProject> room, Func<string?> channelName) =>
        ByKey(text, bound) ?? FromChannel(channelName(), bound) ?? ByName(text, bound) ?? (room.Count == 1 ? room[0] : null);

    /// <summary>
    /// The project the message's first line names: the earliest key written as the project writes it,
    /// as a word of its own and not the front of an issue key like <c>HA-12</c>; else the earliest
    /// name, in any case. A key must match its case, so that a key that is also a word is not read in a
    /// sentence. Only the first line is read, where a request names its project, and a channel or a
    /// person mentioned there (<c>#hatch-ops</c>, <c>@sam</c>) names none: lower down, and in those,
    /// a project's name is just a word, and the channel the message was posted in says more.
    /// </summary>
    public static ChatProject? Named(string text, IReadOnlyList<ChatProject> projects) =>
        ByKey(text, projects) ?? ByName(text, projects);

    /// <summary>
    /// The project whose key the message's first line writes, as <see cref="Named"/> reads it. A key
    /// counts where it reads as the project: first on the line, before a colon, beside a type or a
    /// ticket word ("a DEMO bug"), or after "for", "in", "into", "to" or "under". Elsewhere a key is
    /// often an acronym in the work ("Fix the UI spacing"), and the channel says more.
    /// </summary>
    public static ChatProject? ByKey(string text, IReadOnlyList<ChatProject> projects) =>
        FirstLine(text) is { } line ? Earliest(line, projects, p => KeyPattern(p.Key), RegexOptions.None, AsAProject) : null;

    private static readonly HashSet<string> Leads = new(StringComparer.OrdinalIgnoreCase) { "for", "in", "into", "to", "under" };

    private static bool AsAProject(string line, Match key)
    {
        var before = line[..key.Index];
        var after = line[(key.Index + key.Length)..];
        if (!before.Any(char.IsLetterOrDigit) || after.StartsWith(':')) return true;

        var next = Regex.Match(after, @"^\s+(?<word>\p{L}+)(?<rest>.*)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (next.Success && ChatFilingText.NamesATicket(next.Groups["word"].Value, next.Groups["rest"].Value)) return true;

        var last = Regex.Match(before, @"(?<word>\p{L}+)\s+(?:the\s+)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        return last.Success && Leads.Contains(last.Groups["word"].Value);
    }

    /// <summary>The project whose name the message's first line holds, as <see cref="Named"/> reads it.</summary>
    public static ChatProject? ByName(string text, IReadOnlyList<ChatProject> projects) =>
        FirstLine(text) is { } line
            ? Earliest(line, projects.Where(p => p.Name.Trim().Length >= ShortestName).ToList(), p => NamePattern(p.Name), RegexOptions.IgnoreCase, (_, _) => true)
            : null;

    /// <summary>The message's first line, without the channels and people it mentions; null where it has no words.</summary>
    private static string? FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var first = text.Replace("\r\n", "\n").Trim().Split('\n')[0];
        return Regex.Replace(first, @"[#@][^\s]+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// The project a channel is named for. The name and each project's key and name are read as
    /// lower-case words joined by hyphens, and words are dropped from the end of the channel's name
    /// until exactly one project matches: <c>demo-bugs</c> tries <c>demo-bugs</c>, then <c>demo</c>.
    /// Two projects matching the same words is no match.
    /// </summary>
    public static ChatProject? FromChannel(string? channelName, IReadOnlyList<ChatProject> projects)
    {
        if (string.IsNullOrWhiteSpace(channelName)) return null;

        var words = Slug(channelName);
        while (words.Length > 0)
        {
            var matches = projects.Where(p => Slug(p.Key) == words || Slug(p.Name) == words).Distinct().ToList();
            if (matches.Count == 1) return matches[0];
            if (matches.Count > 1) return null;

            var cut = words.LastIndexOf('-');
            if (cut < 0) break;
            words = words[..cut];
        }

        return null;
    }

    private static ChatProject? Earliest(
        string text, IReadOnlyList<ChatProject> projects, Func<ChatProject, string> pattern, RegexOptions options,
        Func<string, Match, bool> counts)
    {
        ChatProject? found = null;
        var at = int.MaxValue;
        foreach (var project in projects)
        {
            foreach (Match match in Regex.Matches(text, pattern(project), options | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            {
                if (match.Index >= at) break;
                if (!counts(text, match)) continue;
                found = project;
                at = match.Index;
                break;
            }
        }

        return found;
    }

    /// <summary>The key as a word of its own, and not followed by a hyphen and a number.</summary>
    private static string KeyPattern(string key) =>
        $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(key.Trim())}(?![\p{{L}}\p{{N}}])(?!-\d)";

    /// <summary>The name's words in order, with spaces or hyphens between them, as words of their own.</summary>
    private static string NamePattern(string name)
    {
        var words = Regex.Split(name.Trim(), @"[\s\-_]+").Where(w => w.Length > 0).Select(Regex.Escape);
        return $@"(?<![\p{{L}}\p{{N}}]){string.Join(@"[\s\-_]+", words)}(?![\p{{L}}\p{{N}}])";
    }

    /// <summary>Lower case, every run of other characters one hyphen, none at either end.</summary>
    internal static string Slug(string text) =>
        Regex.Replace(text.Trim().TrimStart('#').ToLowerInvariant(), @"[^\p{L}\p{N}]+", "-").Trim('-');
}
