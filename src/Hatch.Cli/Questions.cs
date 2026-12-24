namespace Hatch.Cli;

/// <summary>A question the way it is read at a terminal.</summary>
public static class Questions
{
    /// <summary>
    /// What the asker said about undoing the recommendation, as one phrase: "easy to undo",
    /// "hard to undo", or null where nothing was said.
    /// </summary>
    public static string? UndoLine(string? undo) => undo switch
    {
        QuestionUndo.Easy => "easy to undo",
        QuestionUndo.Hard => "hard to undo",
        _ => null,
    };

    /// <summary>An option's label, then what the asker said of it: recommended, needs a person, goes on without one.</summary>
    public static string OptionLine(QuestionOptionDto option)
    {
        var marks = new List<string>();
        if (option.Recommended) marks.Add("recommended");
        if (option.NeedsPerson) marks.Add("needs a person");
        if (option.GoesOn) marks.Add("goes on without a person");
        return marks.Count == 0 ? option.Label : $"{option.Label}  ({string.Join(", ", marks)})";
    }

    /// <summary>
    /// The line that says which picture goes with an option, or null where it has none. The stored value is an
    /// image id; <paramref name="origin"/> is the board's base address, and where it is null the link is left relative.
    /// </summary>
    public static string? PictureLine(QuestionOptionDto option, string? origin) =>
        option.Picture is { Length: > 0 } id ? $"      picture: {origin?.TrimEnd('/')}/api/images/{id}" : null;

    /// <summary>
    /// Where it came from, who asked and how far work may go before it is
    /// answered, the body, and the answers it offers - numbered, because a number is what <c>hatch.sh answer</c> takes.
    /// </summary>
    public static IEnumerable<string> Draw(IEnumerable<QuestionDto> questions, string? origin = null)
    {
        foreach (var q in questions)
        {
            yield return $"{q.IssueKey}  #{q.Id}  {q.IssueTitle}";
            yield return $"  asked by {q.AskedBy}, {Format.Stamp(q.AskedAt)} - level {q.Level}";
            yield return "";

            foreach (var line in q.Body.ReplaceLineEndings("\n").Split('\n')) yield return $"  {line}";

            yield return "";

            if (UndoLine(q.Undo) is { } undo)
            {
                yield return $"  {undo}";
                yield return "";
            }

            var options = q.Options ?? [];
            for (var i = 0; i < options.Count; i++)
            {
                yield return $"  [{i + 1}] {OptionLine(options[i])}";

                if (options[i].Detail is { Length: > 0 } detail)
                    foreach (var line in detail.ReplaceLineEndings("\n").Split('\n')) yield return $"      {line}";

                if (PictureLine(options[i], origin) is { } picture) yield return picture;
            }

            yield return "";
        }
    }
}
