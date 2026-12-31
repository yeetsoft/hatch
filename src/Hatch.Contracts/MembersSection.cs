namespace Hatch.Contracts;

/// <summary>
/// The section of a pull request's body headed <c>## What members will see</c>,
/// which a merge leaves on its ticket as a comment. One heading for every
/// project: a repository opts in by using it.
/// </summary>
/// <remarks>
/// Read line by line, and never throws: it runs on the way to recording a
/// merge, which the section must not be able to stop.
/// </remarks>
public static class MembersSection
{
    /// <summary>What the level 2 heading reads, in any case.</summary>
    public const string Title = "What members will see";

    /// <summary>The most of a section a comment holds.</summary>
    public const int CommentLimit = 4000;

    /// <summary>The line that follows a section <see cref="Cut"/> shortened.</summary>
    public const string CutNote = "(The rest is in the pull request.)";

    private const string Footer = "🤖 Generated with";

    /// <summary>
    /// The whole section, heading excluded, with LF line endings. Null where
    /// <paramref name="body"/> has none, where it holds only HTML comments (a
    /// template left unfilled), and where the body is longer than a forge takes.
    /// </summary>
    public static string? Read(string? body)
    {
        if (body is null || body.Length > PullRequestEnvelopeWriter.GitHubBodyLimit) return null;

        // Postgres refuses a NUL, which would fail the save the merge is in.
        var lines = Lines(body.Replace("\0", ""));

        var fence = default(Fence);
        var taken = new List<string>();
        var inside = false;

        foreach (var line in lines)
        {
            if (inside)
            {
                // Before the fence is asked: a fence left open must not take the footer and the envelope with it.
                var start = line.TrimStart();
                if (start.StartsWith(PullRequestEnvelopeMarkers.Start, StringComparison.Ordinal)
                    || start.StartsWith(Footer, StringComparison.Ordinal))
                    break;
            }

            var text = "";
            var level = fence.Take(line) ? 0 : HeadingLevel(line, out text);
            if (level is 1 or 2)
            {
                if (inside) break;

                if (level == 2 && string.Equals(text, Title, StringComparison.OrdinalIgnoreCase))
                {
                    inside = true;
                    continue;
                }
            }

            if (inside) taken.Add(line);
        }

        var section = string.Join('\n', taken).Trim();
        return HasWords(section) ? section : null;
    }

    /// <summary>
    /// <paramref name="section"/> as a comment holds it: whole up to
    /// <see cref="CommentLimit"/> characters, and past that cut short, with a
    /// line saying where the rest is.
    /// </summary>
    public static string Cut(string section)
    {
        if (section.Length <= CommentLimit) return section;

        // Half of a surrogate pair is not text, and the database refuses it.
        var length = char.IsHighSurrogate(section[CommentLimit - 1]) ? CommentLimit - 1 : CommentLimit;
        var kept = section[..length].TrimEnd();

        // A fence the cut left open would show the note as code.
        var fence = default(Fence);
        foreach (var line in Lines(kept)) fence.Take(line);
        if (fence.Closing is { } closing) kept += "\n" + closing;

        return kept + "\n\n" + CutNote;
    }

    /// <summary>
    /// Whether <paramref name="text"/> already holds <paramref name="section"/>
    /// word for word. Line endings and the spaces that end a line do not count.
    /// </summary>
    public static bool IsIn(string section, string? text) =>
        text is not null && Plain(text).Contains(Plain(section), StringComparison.Ordinal);

    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static string Plain(string text) => string.Join('\n', Lines(text).Select(line => line.TrimEnd()));

    /// <summary>The level of the heading <paramref name="line"/> is, or 0 where it is none.</summary>
    private static int HeadingLevel(string line, out string text)
    {
        text = "";

        var at = 0;
        while (at < 3 && at < line.Length && line[at] == ' ') at++;

        var level = 0;
        while (at < line.Length && line[at] == '#') { at++; level++; }

        if (level == 0 || (at < line.Length && line[at] is not (' ' or '\t'))) return 0;

        text = line[at..].Trim();
        return level;
    }

    private static bool HasWords(string section)
    {
        var at = 0;
        while (at < section.Length)
        {
            var open = section.IndexOf("<!--", at, StringComparison.Ordinal);
            if (open < 0) return !section.AsSpan(at).IsWhiteSpace();
            if (!section.AsSpan(at, open - at).IsWhiteSpace()) return true;

            var close = section.IndexOf("-->", open + 4, StringComparison.Ordinal);
            if (close < 0) return false;
            at = close + 3;
        }

        return false;
    }

    /// <summary>The ``` or ~~~ block a run of lines is inside, if any.</summary>
    private struct Fence
    {
        private char _mark;
        private int _length;

        /// <summary>The line that would close the open block, or null outside one.</summary>
        public readonly string? Closing => _length == 0 ? null : new string(_mark, _length);

        /// <summary>Reads one line. True where it opens, closes or sits inside a block.</summary>
        public bool Take(string line)
        {
            var start = line.AsSpan().TrimStart();
            var mark = start.Length > 0 && start[0] is '`' or '~' ? start[0] : '\0';
            var run = 0;
            while (mark != '\0' && run < start.Length && start[run] == mark) run++;

            if (_length > 0)
            {
                if (mark == _mark && run >= _length && start[run..].IsWhiteSpace()) _length = 0;
                return true;
            }

            // Backticks after a backtick run make the line inline code, not a fence.
            if (run < 3 || (mark == '`' && start[run..].Contains('`'))) return false;

            _mark = mark;
            _length = run;
            return true;
        }
    }
}
