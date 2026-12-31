namespace Hatch.Contracts;

/// <summary>
/// How a set of issue types reads in a sentence - "stories and bugs", "epics",
/// "stories, bugs, and tasks". The one place that spells a type's plural, so a
/// slice's wording is the same whether it is built by the server
/// (<c>Wip.Sentence</c>) or by the CLI (<c>BoardCommands</c>). A WIP slice
/// reads through <see cref="Slice"/>, which also names the work tickets it
/// counts - "stories, bugs, and work tickets".
/// </summary>
public static class TypeWords
{
    public static string Plural(IReadOnlyList<string> types) => Join(types.Select(PluralOne).ToList());

    /// <summary>
    /// How a WIP slice reads: its types' plurals, then "work tickets" where it
    /// counts stories and "work tickets with children" where it counts epics.
    /// </summary>
    public static string Slice(IReadOnlyList<string> types)
    {
        var words = types.Select(PluralOne).ToList();
        if (types.Contains("story")) words.Add("work tickets");
        if (types.Contains("epic")) words.Add("work tickets with children");
        return Join(words);
    }

    private static string Join(IReadOnlyList<string> words) =>
        words.Count switch
        {
            0 => "issues",
            1 => words[0],
            2 => $"{words[0]} and {words[1]}",
            _ => $"{string.Join(", ", words.Take(words.Count - 1))}, and {words[^1]}",
        };

    private static string PluralOne(string type) =>
        type.EndsWith('y') ? $"{type[..^1]}ies" : $"{type}s";
}
