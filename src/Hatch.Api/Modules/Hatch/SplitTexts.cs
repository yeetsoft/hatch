using System.Globalization;
using System.Text;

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
