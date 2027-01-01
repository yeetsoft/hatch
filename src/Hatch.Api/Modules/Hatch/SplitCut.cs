using System.Globalization;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The checks a cut of one ticket in two makes on what it is sent - see docs/hatch.md, "What a split writes". Pure:
/// each answers with the sentence of a refusal, or null, and reads nothing.
/// </summary>
/// <remarks>
/// Two kinds, as the split's other refusals are. <see cref="Shape"/> is a <c>400</c>: the request is not a cut at all,
/// whatever the board looks like. The rest are <c>409</c>s, judged after the stamp, because they depend on the
/// criteria the ticket has now: a stale stamp is said first, so a caller who numbered a list that has since changed
/// is told to read it again and not that a number is wrong.
/// </remarks>
internal static class SplitCut
{
    /// <summary>The longest <c>standsAlone</c>: one sentence a reader takes in at a glance.</summary>
    public const int MaxStandsAloneLength = 300;

    /// <summary>A sentence for a request that is not a cut, or null.</summary>
    public static string? Shape(SplitCutRequest? cut)
    {
        if (cut is null) return "a cut needs `cut`";
        if (cut.Stays is null) return "a cut needs `cut.stays`: what the original keeps";
        if (cut.Moves is null) return "a cut needs `cut.moves`: what goes to the new half";

        foreach (var (name, side) in new[] { ("stays", cut.Stays), ("moves", cut.Moves) })
        {
            if (string.IsNullOrWhiteSpace(side.Specification))
                return $"`cut.{name}.specification` is the Specification the {(name == "stays" ? "original" : "new half")} is given: send it in full";
            if (side.Criteria is not { Length: > 0 })
                return $"`cut.{name}.criteria` needs at least one criterion: each side keeps one";
        }

        if (cut.Moves.Title is null || cut.Moves.Title.Trim().Length == 0)
            return "`cut.moves.title` is what the new half is called: send one";
        if (cut.Stays.Title is { } stays && stays.Trim().Length == 0) return "a title cannot be blank";

        foreach (var title in new[] { cut.Stays.Title, cut.Moves.Title })
            if (title?.Trim().Length > EfHatchIssue.MaxTitleLength)
                return $"a title is at most {EfHatchIssue.MaxTitleLength} characters";

        if (string.IsNullOrWhiteSpace(cut.StandsAlone))
            return "`cut.standsAlone` is one sentence on why what stays is worth landing on its own: send it";
        if (cut.StandsAlone.Trim().Length > MaxStandsAloneLength)
            return $"`cut.standsAlone` is at most {MaxStandsAloneLength} characters";
        if (cut.StandsAlone.Contains('\n') || cut.StandsAlone.Contains('\r'))
            return "`cut.standsAlone` is one sentence, with no line break";

        return null;
    }

    /// <summary>
    /// A sentence where a criterion is on neither side, each quoted, or a number is not one the ticket has, or null.
    /// A criterion may be on both sides, and a number repeated counts once.
    /// </summary>
    public static string? Placement(
        string key, IReadOnlyList<SplitCriterionDto> criteria, IEnumerable<int> stays, IEnumerable<int> moves)
    {
        var placed = stays.Concat(moves).ToHashSet();

        var unplaced = criteria.Where(c => !placed.Contains(c.Number)).ToList();
        if (unplaced.Count > 0)
        {
            return string.Join(
                "\n",
                unplaced.Select(c => $"criterion {c.Number.ToString(CultureInfo.InvariantCulture)} is on neither side: \"{c.Text}\""));
        }

        var unknown = placed.Where(n => n < 1 || n > criteria.Count).Order().ToList();
        if (unknown.Count > 0)
        {
            var numbers = string.Join(", ", unknown.Select(n => n.ToString(CultureInfo.InvariantCulture)));
            return $"{key} has no criterion {numbers}: it has {criteria.Count}";
        }

        return null;
    }

    /// <summary>
    /// A sentence where the Specification composed for a side holds fewer acceptance criteria than were placed on it,
    /// so one would be lost in the writing, or is too long to be saved; or null.
    /// </summary>
    public static string? Composed(string side, string text, int placed)
    {
        if (text.Length > EfHatchIssue.MaxSpecificationLength)
            return $"the Specification for {side} would be {text.Length} characters, and a Specification is at most {EfHatchIssue.MaxSpecificationLength}";

        var read = AcceptanceCriteria.Read(text).Criteria.Count;
        return read < placed
            ? $"the Specification sent for {side} holds {read} acceptance criteria, but {placed} were placed on it - write each under `## Acceptance criteria`"
            : null;
    }

    /// <summary>A sentence where the comment a cut leaves is too long to be saved, or null.</summary>
    public static string? Comment(string text) =>
        text.Length > EfHatchComment.MaxBodyLength
            ? $"the comment a cut leaves would be {text.Length} characters, and a comment is at most {EfHatchComment.MaxBodyLength}: shorten leftOnBranch or the criteria"
            : null;
}
