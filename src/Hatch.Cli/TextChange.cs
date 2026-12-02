using System.Text;

namespace Hatch.Cli;

/// <summary>
/// Compares two texts and says what changed, in the lines a person would read:
/// a removed word is written <c>[-removed-]</c> and an added one <c>{+added+}</c>,
/// the way <c>git diff --word-diff</c> writes them. Pure: no I/O, and nothing in
/// it knows what the texts are.
/// </summary>
/// <remarks>
/// Lines are compared first, and words only inside the lines that changed, so
/// two texts of a few hundred thousand characters stay fast: a table of every
/// word against every word would not. Both passes stop looking for the shortest
/// edit past <see cref="MaxEdits"/> and call the whole stretch removed and added
/// instead - a longer, blunter answer rather than a slow one.
/// Spacing carries no meaning here. <c>\r\n</c> and <c>\n</c> are the same, runs
/// of whitespace are one space, and a line with no words is not a line.
/// </remarks>
public static class TextChange
{
    /// <summary>How many unchanged lines are kept on each side of a change.</summary>
    public const int DefaultContext = 3;

    /// <summary>The most single-word or single-line edits looked for before a stretch is called wholly changed.</summary>
    private const int MaxEdits = 2000;

    /// <summary>
    /// The lines to print for the change from <paramref name="before"/> to
    /// <paramref name="after"/>, or <c>null</c> where there is no change - the
    /// two texts hold the same words in the same order, however they are spaced.
    /// </summary>
    public static IReadOnlyList<string>? Compare(string before, string after, int context = DefaultContext)
    {
        var words = new Interner();
        var was = Lines(before, words);
        var now = Lines(after, words);

        if (SameWords(was, now)) return null;

        var lineIds = new Interner();
        var ops = Diff(
            was.Select(l => lineIds.Id(l.Key)).ToArray(),
            now.Select(l => lineIds.Id(l.Key)).ToArray());

        var rows = new List<Row>();
        List<Line> removed = [], added = [];
        int i = 0, j = 0;

        void Flush()
        {
            var paired = Math.Min(removed.Count, added.Count);
            for (var p = 0; p < paired; p++) rows.Add(new Row(true, WordDiff(removed[p], added[p])));
            for (var p = paired; p < removed.Count; p++) rows.Add(new Row(true, $"[-{removed[p].Key}-]"));
            for (var p = paired; p < added.Count; p++) rows.Add(new Row(true, $"{{+{added[p].Key}+}}"));
            removed.Clear();
            added.Clear();
        }

        foreach (var op in ops)
        {
            switch (op)
            {
                case Op.Equal:
                    Flush();
                    rows.Add(new Row(false, now[j].Text));
                    i++;
                    j++;
                    break;
                case Op.Delete:
                    removed.Add(was[i++]);
                    break;
                default:
                    added.Add(now[j++]);
                    break;
            }
        }

        Flush();
        return Trim(rows, Math.Max(0, context));
    }

    // ---- lines and words ----

    /// <summary>A line with at least one word: its text, and its words as the comparison sees them.</summary>
    private sealed record Line(string Text, string[] Words, int[] Ids)
    {
        /// <summary>The words alone, one space apart: two lines spaced differently share a key.</summary>
        public string Key { get; } = string.Join(' ', Words);
    }

    private sealed record Row(bool Changed, string Text);

    private sealed class Interner
    {
        private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);

        public int Id(string text)
        {
            if (!_ids.TryGetValue(text, out var id)) _ids[text] = id = _ids.Count;
            return id;
        }
    }

    private static List<Line> Lines(string text, Interner words)
    {
        var lines = new List<Line>();
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var found = Words(raw);
            if (found.Length == 0) continue;
            lines.Add(new Line(raw.TrimEnd(), found, found.Select(words.Id).ToArray()));
        }

        return lines;
    }

    private static string[] Words(string line)
    {
        var found = new List<string>();
        var start = -1;
        for (var k = 0; k <= line.Length; k++)
        {
            var space = k == line.Length || char.IsWhiteSpace(line[k]);
            if (!space && start < 0) start = k;
            else if (space && start >= 0)
            {
                found.Add(line[start..k]);
                start = -1;
            }
        }

        return [.. found];
    }

    /// <summary>Whether the two texts hold the same words in the same order, whichever lines the words fall on.</summary>
    private static bool SameWords(List<Line> a, List<Line> b) =>
        a.SelectMany(l => l.Words).SequenceEqual(b.SelectMany(l => l.Words), StringComparer.Ordinal);

    private static string WordDiff(Line was, Line now)
    {
        var ops = Diff(was.Ids, now.Ids);
        var tokens = new List<string>();
        var run = new List<string>();
        var kind = Op.Equal;
        int i = 0, j = 0;

        void End()
        {
            if (run.Count == 0) return;
            var text = string.Join(' ', run);
            tokens.Add(kind == Op.Delete ? $"[-{text}-]" : $"{{+{text}+}}");
            run.Clear();
        }

        foreach (var op in ops)
        {
            if (op == Op.Equal)
            {
                End();
                tokens.Add(now.Words[j]);
                i++;
                j++;
                continue;
            }

            if (kind != op) End();
            kind = op;
            run.Add(op == Op.Delete ? was.Words[i++] : now.Words[j++]);
        }

        End();
        return string.Join(' ', tokens);
    }

    // ---- what to keep ----

    /// <summary>Keeps every changed row and <paramref name="context"/> unchanged rows beside it, and says how many it dropped.</summary>
    private static List<string> Trim(List<Row> rows, int context)
    {
        var keep = new bool[rows.Count];
        for (var r = 0; r < rows.Count; r++)
        {
            if (!rows[r].Changed) continue;
            for (var near = Math.Max(0, r - context); near <= Math.Min(rows.Count - 1, r + context); near++)
                keep[near] = true;
        }

        var lines = new List<string>();
        var left = 0;

        void SayLeftOut()
        {
            if (left > 0) lines.Add(left == 1 ? "... 1 unchanged line left out ..." : $"... {left} unchanged lines left out ...");
            left = 0;
        }

        for (var r = 0; r < rows.Count; r++)
        {
            if (keep[r])
            {
                SayLeftOut();
                lines.Add(rows[r].Text);
            }
            else left++;
        }

        SayLeftOut();
        return lines;
    }

    // ---- the comparison itself ----

    private enum Op : byte { Equal, Delete, Insert }

    /// <summary>
    /// The edits that turn <paramref name="a"/> into <paramref name="b"/>: what both
    /// ends share is trimmed off first, then Myers' shortest-edit-script finds the rest.
    /// Past <see cref="MaxEdits"/> in the middle, the middle is all removed and then all added.
    /// </summary>
    private static List<Op> Diff(int[] a, int[] b)
    {
        var head = 0;
        while (head < a.Length && head < b.Length && a[head] == b[head]) head++;

        var tail = 0;
        while (tail < a.Length - head && tail < b.Length - head && a[a.Length - 1 - tail] == b[b.Length - 1 - tail]) tail++;

        var middleA = a.Length - head - tail;
        var middleB = b.Length - head - tail;

        var ops = new List<Op>(Math.Max(a.Length, b.Length));
        ops.AddRange(Enumerable.Repeat(Op.Equal, head));
        ops.AddRange(Shortest(a, head, middleA, b, head, middleB) ?? Blunt(middleA, middleB));
        ops.AddRange(Enumerable.Repeat(Op.Equal, tail));
        return ops;
    }

    private static IEnumerable<Op> Blunt(int removed, int added) =>
        Enumerable.Repeat(Op.Delete, removed).Concat(Enumerable.Repeat(Op.Insert, added));

    /// <summary>Myers' O(ND) shortest edit script over a slice of each array; null past <see cref="MaxEdits"/>.</summary>
    private static List<Op>? Shortest(int[] a, int aStart, int n, int[] b, int bStart, int m)
    {
        if (n == 0 || m == 0) return [.. Blunt(n, m)];

        var max = Math.Min(n + m, MaxEdits);
        var offset = max + 1;
        var v = new int[2 * max + 3];
        var trace = new List<int[]>();

        for (var d = 0; d <= max; d++)
        {
            // What v held when this round began: the walk back needs it, one round at a time.
            var seen = new int[2 * d + 3];
            Array.Copy(v, offset - d - 1, seen, 0, seen.Length);
            trace.Add(seen);

            for (var k = -d; k <= d; k += 2)
            {
                var x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1]
                    : v[offset + k - 1] + 1;
                var y = x - k;

                while (x < n && y < m && a[aStart + x] == b[bStart + y])
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;
                if (x >= n && y >= m) return Walk(trace, d, n, m);
            }
        }

        return null;
    }

    private static List<Op> Walk(List<int[]> trace, int last, int n, int m)
    {
        var ops = new List<Op>();
        int x = n, y = m;

        for (var d = last; d > 0; d--)
        {
            var before = trace[d];
            var k = x - y;
            var fromAbove = k == -d || (k != d && before[k - 1 + d + 1] < before[k + 1 + d + 1]);
            var previousK = fromAbove ? k + 1 : k - 1;
            var previousX = before[previousK + d + 1];
            var previousY = previousX - previousK;

            while (x > previousX && y > previousY)
            {
                ops.Add(Op.Equal);
                x--;
                y--;
            }

            ops.Add(fromAbove ? Op.Insert : Op.Delete);
            x = previousX;
            y = previousY;
        }

        while (x > 0 && y > 0)
        {
            ops.Add(Op.Equal);
            x--;
            y--;
        }

        ops.Reverse();
        return ops;
    }
}
