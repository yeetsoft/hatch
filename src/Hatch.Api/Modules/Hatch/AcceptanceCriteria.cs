using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A brief's acceptance criteria, read out of its text as a list - see docs/hatch.md,
/// "What a split would move". Pure: nothing is stored, and every read works it out again.
/// </summary>
/// <remarks>
/// A shape reader, in the spirit of <see cref="AmbitionSummary"/>: it knows a heading, a
/// fence, a list marker and a rule line, and treats everything else as prose. No markdown
/// library. The section read is the first under a heading that names the criteria, and
/// inside it each top-level list item is one criterion; with no list, each paragraph is.
/// A heading that says <c>Split off</c> ends the section at whatever level the criteria sit, and is
/// never searched for them, so the criteria a split quotes there are not read back as the ticket's own.
/// </remarks>
public static partial class AcceptanceCriteria
{
    /// <param name="Criteria">Each criterion, in the order written.</param>
    /// <param name="AlsoSaid">The paragraphs of the section beside its list; empty where it has none.</param>
    public sealed record Result(IReadOnlyList<string> Criteria, IReadOnlyList<string> AlsoSaid);

    private static readonly Result Nothing = new([], []);

    public static Result Read(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (Section(lines) is not { } section) return Nothing;

        var blocks = Blocks(lines, section.Start, section.Level);
        var items = Texts(blocks.Where(b => b.IsItem));
        var paragraphs = Texts(blocks.Where(b => !b.IsItem));

        return items.Count > 0 ? new Result(items, paragraphs) : new Result(paragraphs, []);
    }

    private static List<string> Texts(IEnumerable<Block> blocks) => blocks
        .Select(b => string.Join('\n', b.Lines).Trim('\n').TrimEnd())
        .Where(t => t.Length > 0)
        .ToList();

    /// <summary>
    /// Where the criteria start, and how deep their heading is: the number of its <c>#</c>s,
    /// or zero for a line of bold.
    /// </summary>
    private static (int Start, int Level)? Section(string[] lines)
    {
        Fenced? fence = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (fence is { } open)
            {
                if (open.ClosedBy(line)) fence = null;
                continue;
            }

            if (Indent(lines[i]) <= 3 && HeadingOf(line) is { } heading)
            {
                if (IsSplitOff(heading.Words))
                {
                    i = SplitOffEnd(lines, i, heading.Level);
                    continue;
                }

                if (Name().IsMatch(heading.Words)) return (i + 1, heading.Level);
            }

            fence = Fenced.OpenedBy(AfterMarker(line));
        }

        return null;
    }

    private static bool IsSplitOff(string words) => words.Equals("Split off", StringComparison.OrdinalIgnoreCase);

    /// <summary>The line before the next heading as high as the <c>Split off</c> one at <paramref name="at"/>, or the last line.</summary>
    private static int SplitOffEnd(string[] lines, int at, int level)
    {
        Fenced? fence = null;
        for (var i = at + 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (fence is { } open)
            {
                if (open.ClosedBy(line)) fence = null;
                continue;
            }

            // Only a heading at the margin ends it: a criterion quoted there is set in, whatever its own lines say.
            if (Indent(lines[i]) == 0 && HeadingOf(line) is { } heading && (level == 0 || (heading.Level > 0 && heading.Level <= level)))
                return i - 1;

            fence = Fenced.OpenedBy(AfterMarker(line));
        }

        return lines.Length - 1;
    }

    /// <summary>The words of a heading or of a whole line of bold, marks off, or null for any other line.</summary>
    private static (int Level, string Words)? HeadingOf(string line)
    {
        if (Hashes().Match(line) is { Success: true } hashes)
            return (hashes.Groups[1].Length, line[hashes.Length..].Trim('*', '_', ' ', '\t'));

        if (Bold().Match(line) is { Success: true } bold)
            return (0, bold.Groups[2].Value.Trim('*', '_', ' ', '\t'));

        return null;
    }

    private sealed class Block
    {
        public required bool IsItem { get; init; }

        /// <summary>How far in the item's marker stands, and where its text starts.</summary>
        public int Marker { get; init; }
        public int Content { get; init; }

        public List<string> Lines { get; } = [];
    }

    private static List<Block> Blocks(string[] lines, int start, int level)
    {
        var blocks = new List<Block>();
        Block? current = null;
        Fenced? fence = null;
        Block? fenceIn = null;
        var blanks = 0;

        void Add(Block block, string line)
        {
            // Blank lines are kept only where more of the same block follows them.
            for (; blanks > 0; blanks--) block.Lines.Add("");
            block.Lines.Add(line);
        }

        Block Open(Block block)
        {
            blocks.Add(block);
            blanks = 0;
            return block;
        }

        for (var i = start; i < lines.Length; i++)
        {
            var raw = lines[i];
            var line = raw.Trim();

            if (fence is { } open)
            {
                if (fenceIn is not null) Add(fenceIn, Dedent(raw, fenceIn.Content));
                if (open.ClosedBy(line)) fence = null;
                continue;
            }

            if (line.Length == 0)
            {
                blanks++;
                if (current is { IsItem: false }) current = null;
                continue;
            }

            var indent = Indent(raw);

            // Whatever is indented as far as an item's text is the item's, a list or a heading included.
            if (current is { IsItem: true } item && indent >= item.Content)
            {
                Add(item, Dedent(raw, item.Content));
                fence = Fenced.OpenedBy(AfterMarker(line));
                fenceIn = item;
                continue;
            }

            // Before a heading is looked for: a long line of stars would read as one in bold.
            if (indent <= 3 && RuleLine().IsMatch(line))
            {
                current = null;
                continue;
            }

            if (indent <= 3 && HeadingOf(line) is { } heading)
            {
                if (level == 0 || (heading.Level > 0 && heading.Level <= level) || IsSplitOff(heading.Words)) break;
                current = null;
                continue;
            }

            var marker = indent <= 3 ? ListMarker().Match(line) : Match.Empty;

            if (!marker.Success && Fenced.OpenedBy(line) is { } opened)
            {
                // Code inside no item goes with the words before it, so none are lost.
                fence = opened;
                fenceIn = blocks.Count > 0 ? blocks[^1] : null;
                if (fenceIn is not null) Add(fenceIn, Dedent(raw, fenceIn.Content));
                current = null;
                continue;
            }

            if (marker.Success)
            {
                var spaces = marker.Groups[2].Length;
                var rest = line[marker.Length..];
                var content = indent + marker.Groups[1].Length + (rest.Length == 0 || spaces > 4 ? 1 : spaces);
                current = Open(new Block { IsItem = true, Marker = indent, Content = content });
                current.Lines.Add(rest);
                fence = Fenced.OpenedBy(rest);
                fenceIn = current;
                continue;
            }

            // After a blank line an item goes on only with text set in from its marker.
            if (current is { IsItem: true } last && blanks > 0 && indent <= last.Marker) current = null;

            current ??= Open(new Block { IsItem = false });
            Add(current, line);
        }

        return blocks;
    }

    /// <summary>How many columns of space a line starts with, a tab reaching the next fourth.</summary>
    private static int Indent(string line)
    {
        var column = 0;
        foreach (var c in line)
        {
            if (c == ' ') column++;
            else if (c == '\t') column += 4 - column % 4;
            else break;
        }

        return column;
    }

    /// <summary>The line with up to <paramref name="columns"/> of its leading space taken off.</summary>
    private static string Dedent(string line, int columns) =>
        new string(' ', Math.Max(0, Indent(line) - columns)) + line.TrimStart(' ', '\t');

    private static string AfterMarker(string line) =>
        ListMarker().Match(line) is { Success: true } marker ? line[marker.Length..] : line;

    /// <summary>An open fence: what it is made of, and how long.</summary>
    private readonly record struct Fenced(char Mark, int Length)
    {
        public static Fenced? OpenedBy(string line) =>
            Fence().Match(line) is { Success: true } m ? new Fenced(m.Groups[1].Value[0], m.Groups[1].Length) : null;

        public bool ClosedBy(string line) =>
            Fence().Match(line) is { Success: true } m && m.Groups[1].Value[0] == Mark
            && m.Groups[1].Length >= Length && m.Groups[2].Value.Length == 0;
    }

    [GeneratedRegex(@"^(acceptance criteria|acceptance criterion|acceptance|done when|done means|what done means|what done looks like)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    [GeneratedRegex(@"^(#{1,6})([ \t]+|$)")]
    private static partial Regex Hashes();

    [GeneratedRegex(@"^(\*\*|__)((?:(?!\1).)+)\1[ \t]*:?$")]
    private static partial Regex Bold();

    /// <summary>An opening or closing fence: three or more backticks or tildes, then whatever follows.</summary>
    [GeneratedRegex(@"^(`{3,}|~{3,})(.*)$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^([-*_])([ \t]*\1){2,}[ \t]*$")]
    private static partial Regex RuleLine();

    [GeneratedRegex(@"^([-*+]|\d{1,9}[.)])([ \t]+|$)")]
    private static partial Regex ListMarker();
}
