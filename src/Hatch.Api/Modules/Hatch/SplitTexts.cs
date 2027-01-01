using System.Globalization;
using System.Text;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The two texts a split writes: the section it adds to the original's
/// Specification, and the opening of the new epic's. Pure, so each is tested
/// on its own.
/// </summary>
/// <remarks>
/// The link to the original is relative, <c>[KEY](/issues/KEY)</c>: no domain
/// may be written into the repository, and this function has no configured
/// origin to read one from.
/// </remarks>
internal static class SplitTexts
{
    /// <summary>The heading of the section a split adds to the original.</summary>
    public const string SectionHeading = "## Split off";

    /// <summary>The longest part of the original's text the new epic carries.</summary>
    public const int MaxCarriedLength = 20_000;

    /// <summary>
    /// The original's Specification with its <c>## Split off</c> section. A
    /// second split adds a block to the same section, newest last, and never
    /// a second heading.
    /// </summary>
    public static string OriginalSection(
        string specification, DateTimeOffset on, string question, string newKey, IReadOnlyList<string> movedKeys)
    {
        var block = new StringBuilder();
        block.Append(on.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(": ");
        block.Append(question.Trim()).Append("\n\n");
        block.Append("Now ").Append(newKey).Append(".\n\n");
        block.Append("No longer part of this ticket:");
        foreach (var key in movedKeys)
            block.Append("\n- ").Append(key);

        return AppendBlock(specification, block.ToString());
    }

    private static string AppendBlock(string specification, string block)
    {
        var text = specification.TrimEnd();

        var at = HeadingAt(text);
        if (at < 0)
            return text.Length == 0
                ? SectionHeading + "\n\n" + block + "\n"
                : text + "\n\n" + SectionHeading + "\n\n" + block + "\n";

        // The section runs to the next heading of the same or a higher level,
        // or to the end. A new block goes at its end.
        var end = SectionEnd(text, at);
        var before = text[..end].TrimEnd();
        var after = text[end..];
        return after.Length == 0
            ? before + "\n\n" + block + "\n"
            : before + "\n\n" + block + "\n\n" + after.Trim('\n') + "\n";
    }

    /// <summary>
    /// What a cut says of itself, for <see cref="OriginalCut"/>, <see cref="CutComment"/> and the event: who the
    /// new half is and what went to it.
    /// </summary>
    /// <param name="On">When the cut was made.</param>
    /// <param name="Question">What the new half waits for.</param>
    /// <param name="Half">The key of the new half.</param>
    /// <param name="Under">The key of the parked epic or parent the half hangs under, or null where it is parked itself.</param>
    /// <param name="Kept">The criteria that stay, with their words as they were.</param>
    /// <param name="Moved">The criteria that went to the half, with their words as they were.</param>
    /// <param name="Also">The keys of the other tickets that moved.</param>
    /// <param name="StandsAlone">Why what stays is worth landing on its own.</param>
    /// <param name="LeftOnBranch">Code already written that stays on the original's branch, or null.</param>
    public sealed record Cut(
        DateTimeOffset On, string Question, string Half, string? Under,
        IReadOnlyList<SplitCriterionDto> Kept, IReadOnlyList<SplitCriterionDto> Moved,
        IReadOnlyList<string> Also, string StandsAlone, string? LeftOnBranch);

    /// <summary>
    /// The text a cut gives the original: <paramref name="sent"/>, and under <c>## Split off</c> a block saying what
    /// moved. Where <paramref name="sent"/> has no such section and <paramref name="before"/> had, the old blocks are
    /// carried over first, so an earlier split's record is not lost to a rewrite.
    /// </summary>
    public static string OriginalCut(string before, string sent, Cut cut)
    {
        var block = new StringBuilder();
        block.Append(cut.On.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(": ");
        block.Append(cut.Question.Trim()).Append("\n\n");
        block.Append("Now ").Append(cut.Half);
        if (cut.Under is not null) block.Append(", under ").Append(cut.Under);
        block.Append(".");

        if (cut.Moved.Count > 0)
            block.Append("\n\nCriteria that moved:\n").Append(Criteria(cut.Moved));

        if (cut.Also.Count > 0)
        {
            block.Append("\n\nAlso moved:");
            foreach (var key in cut.Also)
                block.Append("\n- ").Append(key);
        }

        if (!string.IsNullOrWhiteSpace(cut.LeftOnBranch))
            block.Append("\n\nLeft on the branch: ").Append(cut.LeftOnBranch.Trim());

        var text = sent.TrimEnd();
        var carried = before.TrimEnd();
        if (HeadingAt(text) < 0 && HeadingAt(carried) is var at and >= 0)
            text += "\n\n" + carried[at..SectionEnd(carried, at)].TrimEnd();

        return AppendBlock(text, block.ToString());
    }

    /// <summary>
    /// The new half's Specification: what it waits for, a link back to the original, then the text sent for it.
    /// </summary>
    public static string NewHalf(string waitsFor, string originalKey, string sent) =>
        waitsFor.Trim() + "\n\nSplit from " + Link(originalKey) + ".\n\n" + sent.Trim('\r', '\n').TrimEnd() + "\n";

    /// <summary>
    /// The one comment a cut leaves on the original: the question, what stays and what moved with the criteria as
    /// they were, what else moved, why what stays is worth landing, and the code left on the branch. A part with
    /// nothing in it is left out.
    /// </summary>
    public static string CutComment(Cut cut, string originalKey, string staysTitle, string halfTitle)
    {
        var text = new StringBuilder();
        text.Append("Split at: ").Append(cut.Question.Trim());
        text.Append("\n\nStays in ").Append(originalKey).Append(", ").Append(OneLine(staysTitle)).Append(':');
        if (cut.Kept.Count > 0) text.Append('\n').Append(Criteria(cut.Kept));
        text.Append("\n\nMoved to ").Append(cut.Half).Append(", ").Append(OneLine(halfTitle)).Append(" (parked):");
        if (cut.Moved.Count > 0) text.Append('\n').Append(Criteria(cut.Moved));

        if (cut.Also.Count > 0)
            text.Append("\n\nAlso moved: ").Append(string.Join(", ", cut.Also));

        if (!string.IsNullOrWhiteSpace(cut.StandsAlone))
            text.Append("\n\nWhat stays is worth landing alone: ").Append(cut.StandsAlone.Trim());

        if (!string.IsNullOrWhiteSpace(cut.LeftOnBranch))
            text.Append("\n\nLeft on the branch: ").Append(cut.LeftOnBranch.Trim());

        return text.ToString();
    }

    /// <summary>
    /// Criteria as <c>- **4** text</c>, each kept in its own words, a continuation line set in two so the
    /// list reads as one item, and an empty line left empty.
    /// </summary>
    public static string Criteria(IEnumerable<SplitCriterionDto> criteria) => string.Join(
        "\n",
        criteria.Select(c => "- **" + c.Number.ToString(CultureInfo.InvariantCulture) + "** "
            + string.Join("\n", c.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
                .Select((line, at) => at == 0 || line.Length == 0 ? line : "  " + line))));

    private static string OneLine(string title) => string.Join(' ', title.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The new epic's Specification: what it waits for and its tickets, then
    /// <c>## From KEY</c> and the original's text, cut at a line past
    /// <see cref="MaxCarriedLength"/> with a link back.
    /// </summary>
    public static string NewEpic(
        string waitsFor, IReadOnlyList<(string Key, string Title)> tickets, string originalKey, string originalText)
    {
        var link = Link(originalKey);
        var text = new StringBuilder();
        text.Append(waitsFor.Trim()).Append("\n\n");

        if (tickets.Count > 0)
        {
            text.Append("Tickets:");
            foreach (var (key, title) in tickets)
                text.Append("\n- ").Append(key).Append(' ').Append(title);
            text.Append("\n\n");
        }

        text.Append("## From ").Append(originalKey).Append("\n\n");

        var carried = originalText.TrimEnd();
        if (carried.Length > MaxCarriedLength)
        {
            var cut = carried.LastIndexOf('\n', MaxCarriedLength);
            carried = (cut > 0 ? carried[..cut] : carried[..MaxCarriedLength]).TrimEnd();
            text.Append(carried).Append("\n\nThe rest is in ").Append(link).Append(".\n");
        }
        else
        {
            text.Append(carried).Append('\n');
        }

        return text.ToString();
    }

    private static string Link(string key) => $"[{key}](/issues/{key})";

    // The offset of the "## Split off" heading line, or -1.
    private static int HeadingAt(string text)
    {
        var offset = 0;
        foreach (var line in text.Split('\n'))
        {
            if (line.TrimEnd() == SectionHeading)
                return offset;
            offset += line.Length + 1;
        }
        return -1;
    }

    private static int SectionEnd(string text, int headingAt)
    {
        var offset = headingAt;
        var first = true;
        foreach (var line in text[headingAt..].Split('\n'))
        {
            if (!first && (line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal)))
                return offset;
            first = false;
            offset += line.Length + 1;
        }
        return text.Length;
    }
}
