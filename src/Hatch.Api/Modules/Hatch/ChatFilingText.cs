using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A message that mentions the app, read as a ticket.
/// <list type="bullet">
/// <item>Its first words may name the type - a word, <c>bug</c> or <c>bug:</c>, or the type's emoji -
/// and the project, by its key, in either order.</item>
/// <item>A request around the ticket is taken off: "create a new DEMO ticket for", "new issue to",
/// "please file a bug:", "file this as a bug". It is only taken off where it names a ticket or a
/// type, so "Add dark mode" keeps its first word.</item>
/// <item>A title the message gives - <c>title: ...</c>, <c>title - "..."</c> - is the title.
/// Otherwise the first line left is the title, and every line beneath it is the description. A first
/// line too long for a title gives its first sentence, and the rest goes to the description.</item>
/// <item>The title loses the asking around it: "can we", "we need to", "please", "thanks", a
/// question mark.</item>
/// <item>A type not named is a bug where the title or the line it came from says something is
/// broken, else <see cref="DefaultType"/>.</item>
/// <item>A project not named is the workspace's one project, where it has one.</item>
/// </list>
/// Mentioned in a thread, a message whose own title only points at the thread - "the OP", "this",
/// or nothing at all - takes its title and description from the thread's first message; the type and
/// project it names still win. The thread's other replies are quoted under the description, so
/// whoever reads the ticket sees what was said. A title that points somewhere it cannot follow is
/// kept but marked as a guess (<see cref="ChatFiling.TitleIsGuess"/>). Slack's bullets become a
/// Markdown list.
/// </summary>
public static class ChatFilingText
{
    /// <summary>The type of a ticket whose message names none and says nothing is broken.</summary>
    public const string DefaultType = "epic";

    /// <summary>The most thread replies quoted under a description; the earlier ones are counted, not quoted.</summary>
    public const int MaxQuotedReplies = 20;

    /// <summary>The most characters of thread quoted under a description.</summary>
    public const int MaxQuotedLength = 6000;

    /// <summary>The longest first line that is a title whole; a longer one gives its first sentence.</summary>
    public const int LongTitle = 100;

    /// <summary>The types a message may name. A todo is not a ticket on a board.</summary>
    public static IReadOnlyList<string> Types => EfHatchIssue.BoardTypes;

    /// <summary>
    /// Other words for a type. Read as the type only inside a request - "a regression:", "new feature
    /// for", "an idea about" - since at the front of the work they are just words: "Feature flags are slow".
    /// </summary>
    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["defect"] = "bug", ["regression"] = "bug", ["bugfix"] = "bug",
        ["chore"] = "task", ["subtask"] = "task",
        ["feature"] = "epic", ["enhancement"] = "epic",
        ["idea"] = "brainstorm",
    };

    private static readonly char[] Spaces = [' ', '\t'];

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    /// <summary>Words a request opens with that say nothing about the work: taken off before the ticket word.</summary>
    private static readonly HashSet<string> Asking = new(StringComparer.OrdinalIgnoreCase)
    {
        "please", "pls", "plz", "kindly", "hey", "hi", "can", "could", "would", "will", "you", "u", "me", "us",
        "create", "make", "file", "open", "add", "log", "raise", "write", "start", "put", "up", "in", "turn",
        "new", "another", "a", "an", "the", "quick", "small", "this", "that", "it", "into",
    };

    /// <summary>Words that name a ticket without naming its type. One of these, or a type, makes the front a request.</summary>
    private static readonly HashSet<string> TicketWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ticket", "tickets", "issue", "issues", "card", "item",
    };

    /// <summary>Words that follow a type and add nothing to it: "bug report", "feature request".</summary>
    private static readonly HashSet<string> TypeTails = new(StringComparer.OrdinalIgnoreCase)
    {
        "report", "request", "ticket", "issue", "card",
    };

    /// <summary>Words that end a request: what follows is the work.</summary>
    private static readonly HashSet<string> Joins = new(StringComparer.OrdinalIgnoreCase)
    {
        "for", "to", "about", "on", "re", "regarding", "that", "which", "where", "so", "with",
    };

    /// <summary>A key-like word the workspace does not carry: read as part of the request only before a ticket word.</summary>
    private static readonly Regex KeyLike = new(@"^[A-Z][A-Z0-9]{1,5}$", RegexOptions.CultureInvariant, Limit);

    /// <summary>A message that asks the app what it does rather than asking for a ticket.</summary>
    private static readonly Regex Help = new(
        @"^(?:help|usage|commands?|hi|hello|hey|\?+|what\s+(?:can|do)\s+you\s+do|how\s+(?:do\s+(?:i|you)\s+use\s+(?:you|this|it)|does\s+(?:this|it)\s+work))\W*$",
        Options, Limit);

    /// <summary>A line that gives the title: <c>title: X</c>, <c>title - "X"</c>, <c>title is X</c>.</summary>
    private static readonly Regex TitleLine = new(@"^\s*[-–—•]?\s*title\s*(?:[:=\-–—]|is\b)\s*(?<rest>.+)$", Options, Limit);

    /// <summary>A line that names the type or the project alone: <c>type: bug</c>, <c>project: DEMO</c>.</summary>
    private static readonly Regex FieldLine = new(@"^\s*[-–—•]?\s*(?<field>type|kind|project)\s*[:=]\s*(?<value>[\w:-]+)\s*$", Options, Limit);

    /// <summary>A label before the description: <c>details:</c>, <c>description -</c>.</summary>
    private static readonly Regex DescriptionLabel = new(
        @"^\s*[-–—•]?\s*(?:description|desc|details?|notes?|body|context|more)\s*(?:[:=\-–—]\s*|$)", Options, Limit);

    /// <summary>"file this as a bug", "- as an epic": the type, said at the end of the first line.</summary>
    private static readonly Regex AsAType = new(
        @"(?:(?:^|\s+)(?:please\s+)?(?:file|log|make|open|add|create|put|raise)\s+(?:it|this|that)\s+" +
        @"|\s*[,;(\-–—]\s*(?:(?:please\s+)?(?:file|log|make|open|add|create|put|raise)\s+(?:it|this|that)?\s*)?)" +
        @"as\s+(?:an?\s+)?(?<type>[\w-]+)(?:\s+(?:report|request|ticket|issue))?[\s.!)]*$",
        Options, Limit);

    /// <summary>"the X project - the work": the work after the project it is for.</summary>
    private static readonly Regex ForAProject = new(@"^.{1,80}?\bproject\s*[-–—:]\s+(?<work>.+)$", Options, Limit);

    /// <summary>A title that points at something else rather than naming the work.</summary>
    private static readonly Regex Pointing = new(
        @"^(?:the\s+)?(?:op|o\.p\.|original\s+post|first\s+post|(?:post|message|messages|thread)\s+above|details?\s+in\s+(?:the\s+|this\s+)?thread|everything\s+above)\b" +
        @"|\b(?:in|from|of)\s+(?:this|the)\s+thread\b" +
        @"|^(?:this|that|it|these|those|this\s+one|that\s+one|the\s+above|above|all\s+(?:of\s+)?(?:this|that)|\^+)$",
        Options, Limit);

    /// <summary>The asking in front of the work: "can we", "we need to", "please".</summary>
    private static readonly Regex AskingFront = new(
        @"^(?:(?:(?:we|i|you|u|they|someone)\s+(?:really\s+)?(?:need|needs|should|must|want|have|gotta|ought)\s+to" +
        @"|(?:can|could|would|should|will)\s+(?:we|you|u|someone)(?:\s+please)?" +
        @"|it\s+would\s+be\s+(?:nice|great|good|cool)\s+to" +
        @"|let'?s|please|pls|plz|kindly)\b[\s,]*)+",
        Options, Limit);

    /// <summary>The asking after the work: "please", "thanks", "asap", a question mark.</summary>
    private static readonly Regex AskingBack = new(
        @"(?:[\s,;]*(?:please|pls|plz|thanks|thank\s+you|thx|ty|asap|!+|\?+))+\s*$", Options, Limit);

    /// <summary>Words that say something is broken: a bug, where no type is named.</summary>
    private static readonly Regex Broken = new(
        @"\b(?:bugs?|buggy|broken|breaks|crash\w*|fail\w*|throws|exception|regression|wrong|incorrect(?:ly)?|not\s+working|isn'?t\s+working|doesn'?t\s+work|does\s+not\s+work|stopped\s+working|won'?t\s+(?:load|open|save|start)|will\s+not\s+(?:load|open|save|start)|500)\b" +
        @"|(?<!\b(?:add|adding|handle|handling|show|better|clearer|friendlier|nicer|custom)\s+)\berrors?\b",
        Options, Limit);

    /// <summary>A sentence's end inside a line, where a long first line is split.</summary>
    private static readonly Regex SentenceEnd = new(@"(?<=[.!?])\s+(?=\S)", RegexOptions.CultureInvariant, Limit);

    /// <summary>Slack's emphasis around a whole title: <c>*bold*</c>, <c>_italic_</c>, <c>`code`</c>, <c>~struck~</c>.</summary>
    private static readonly Regex Emphasis = new(@"^([*_`~])(?<inner>.+)\1$", RegexOptions.CultureInvariant, Limit);

    private static readonly Regex Bullet = new(@"^(?<indent>[ \t]*)(?<mark>[•▪◦‣∙])[ \t]*", RegexOptions.Multiline | RegexOptions.CultureInvariant, Limit);

    private static readonly char[] Quotes = ['"', '“', '”', '\'', '‘', '’'];

    /// <summary>
    /// What the message says, as a ticket. <paramref name="projectKeys"/> are the projects a message
    /// may be filed in; <paramref name="typeEmoji"/> is the workspace's pattern, or null.
    /// <paramref name="thread"/> is the thread the message was posted in, where it was posted in one
    /// and the thread could be read.
    /// </summary>
    public static ChatFiling Read(string text, IReadOnlyList<string> projectKeys, string? typeEmoji, ChatThreadContext? thread = null)
    {
        var plain = (text ?? "").Replace("\r\n", "\n").Trim();
        if (plain.Length == 0 || Help.IsMatch(plain))
            return new ChatFiling(DefaultType, null, "", "", IsHelp: true);

        var own = Parse(plain, projectKeys, typeEmoji);

        string? type = own.Type;
        var key = own.Key;
        var title = own.Title;
        var description = own.Description;
        var guess = own.Guess;
        var said = own.Said;
        var quoted = thread?.Replies ?? [];

        // A message that only points at the thread takes the thread's first message as the work.
        if (thread is not null && (title.Length == 0 || guess) && thread.Parent.Text.Trim().Length > 0)
        {
            var parent = Parse(thread.Parent.Text.Replace("\r\n", "\n").Trim(), projectKeys, typeEmoji);
            type ??= parent.Type;
            key ??= parent.Key;
            title = parent.Title;
            guess = parent.Guess;
            said = parent.Said;
            description = string.Join("\n\n", new[] { parent.Description, description }.Where(d => d.Length > 0));
        }
        else if (thread is not null)
            quoted = [thread.Parent, .. thread.Replies];
        else if (guess)
        {
            // Pointing at a thread that could not be read: better to ask than to file the pointing.
            title = "";
            guess = false;
        }

        if (key is null && projectKeys.Count == 1) key = projectKeys[0];
        type ??= Broken.IsMatch(said) || Broken.IsMatch(title) ? "bug" : DefaultType;

        description = Bullets(description);
        if (quoted.Count > 0) description = WithThread(description, quoted);

        return new ChatFiling(type, key, title, description, guess);
    }

    /// <summary>One message's own type, project, title and description, before any thread is read.</summary>
    private static Parsed Parse(string rest, IReadOnlyList<string> projectKeys, string? typeEmoji)
    {
        string? type = null;
        string? key = null;

        // At most one type and one project, from the front, in either order.
        for (var i = 0; i < 2; i++)
        {
            var end = rest.IndexOfAny([' ', '\t', '\n']);
            var word = end < 0 ? rest : rest[..end];
            var bare = word.TrimEnd(':', ',', '.');

            // An emoji's name ends in a colon of its own, so it is read whole.
            if (type is null && (TypeWord(bare) ?? ChatTypeEmoji.TypeOf(word.TrimEnd(',', '.'), typeEmoji) ?? ChatTypeEmoji.TypeOf(bare, typeEmoji)) is { } named)
                type = named;
            else if (key is null && projectKeys.FirstOrDefault(k => string.Equals(k, bare, StringComparison.OrdinalIgnoreCase)) is { } found)
                key = found;
            else
                break;

            rest = (end < 0 ? "" : rest[end..]).TrimStart(Spaces).TrimStart(':', '-', '–', '—').Trim();

            // "bug report:", "task ticket": the word after a type adds nothing to it.
            if (type is not null && !word.EndsWith(':') && Regex.Match(rest, @"^(?<tail>\w+)(?=[\s:,.\-]|$)", RegexOptions.None, Limit) is { Success: true } tail
                && TypeTails.Contains(tail.Groups["tail"].Value))
                rest = rest[tail.Length..].TrimStart(Spaces).TrimStart(':', '-', '–', '—').Trim();
        }

        // "MAP task for this", "bug about login": after a type or project, a join only leads into the work.
        if ((type ?? key) is not null && Regex.Match(rest, @"^(?:for|to|about|on|re|regarding|with)\s+", Options, Limit) is { Success: true } join)
            rest = rest[join.Length..];

        var lines = rest.Split('\n').ToList();

        // Lines that name the type or the project alone are read and dropped.
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (FieldLine.Match(lines[i]) is not { Success: true } field) continue;
            var value = field.Groups["value"].Value.Trim(':');
            if (field.Groups["field"].Value.Equals("project", StringComparison.OrdinalIgnoreCase))
            {
                if (projectKeys.FirstOrDefault(k => string.Equals(k, value, StringComparison.OrdinalIgnoreCase)) is not { } found) continue;
                key ??= found;
            }
            else
            {
                if ((TypeWord(value) ?? Synonym(value) ?? ChatTypeEmoji.TypeOf(field.Groups["value"].Value, typeEmoji)) is not { } named) continue;
                type ??= named;
            }

            lines.RemoveAt(i);
        }

        if (lines.Count == 0) lines.Add("");

        // "file this as a bug": the type said at the end of the first line.
        var asType = (string?)null;
        if (AsAType.Match(lines[0]) is { Success: true } asA && (TypeWord(asA.Groups["type"].Value) ?? Synonym(asA.Groups["type"].Value)) is { } said)
        {
            asType = said;
            lines[0] = lines[0][..asA.Index];
        }

        // The request on the first line, taken off where it names a ticket or a type.
        var asked = Unask(lines[0], projectKeys, typeEmoji, asType is not null);
        lines[0] = asked.Line;
        type ??= asked.Type ?? asType;
        key ??= asked.Key;

        string title;
        string description;
        string line;

        var given = lines.FindIndex(l => TitleLine.IsMatch(l));
        if (given >= 0)
        {
            // A title the person gave. What else they wrote stays, in their own words.
            var (named, tail) = GivenTitle(TitleLine.Match(lines[given]).Groups["rest"].Value);
            title = named;
            line = lines[given];
            description = Describe(lines.Select((l, i) => i == given ? tail : l));
        }
        else
        {
            var first = lines[0].Trim();
            if (asked.Taken && ForAProject.Match(first) is { Success: true } forAProject) first = forAProject.Groups["work"].Value.Trim();

            // Nothing left on the first line: the next line is the title.
            var at = 0;
            while (first.Length == 0 && ++at < lines.Count) first = lines[at].Trim();

            // A label is no title: "details:" opens the description.
            if (DescriptionLabel.IsMatch(first) && at + 1 < lines.Count)
            {
                first = "";
                at--;
            }

            line = first;
            var below = lines.Skip(at + 1).ToList();

            // A first line too long for a title gives its first sentence, and the rest of it leads the description.
            var (head, more) = FirstSentence(first);
            if (more.Length > 0) below.Insert(0, more);

            title = head;
            description = Describe(below);
        }

        title = Tidy(title);
        var guess = title.Length > 0 && Pointing.IsMatch(title);

        // A title too long for one is cut, and the whole of it goes in the description, so nothing is lost.
        if (title.Length > EfHatchIssue.MaxTitleLength)
        {
            description = Describe([line, description]);
            title = Cut(title, EfHatchIssue.MaxTitleLength);
        }

        if (title.Length > 0) title = char.ToUpperInvariant(title[0]) + title[1..];

        return new Parsed(type, key, title, description, guess, line);
    }

    private sealed record Parsed(string? Type, string? Key, string Title, string Description, bool Guess, string Said);

    /// <summary>
    /// The first line with the request taken off its front - "create a new DEMO ticket for" - and the
    /// type and project the request named. The line is left whole where the front names neither a
    /// ticket nor a type, since then the first words are the work. <paramref name="typed"/> says the
    /// line's end already named the type ("file this as a bug"), which makes its front a request too.
    /// </summary>
    private static Unasked Unask(string line, IReadOnlyList<string> projectKeys, string? typeEmoji, bool typed)
    {
        var words = Regex.Matches(line, @"\S+", RegexOptions.None, Limit);
        string? type = null;
        string? key = null;
        var asked = false;
        var end = 0;

        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i].Value;
            var bare = Bare(word);
            var next = i + 1 < words.Count ? Bare(words[i + 1].Value) : "";
            var leads = word.EndsWith(':') || next.Length == 0 && i + 1 < words.Count
                || TicketWords.Contains(next) || TypeTails.Contains(next) || Joins.Contains(next);

            if (bare.Length == 0)
            {
                // A dash or a colon on its own: after the ticket word, it ends the request.
                end = words[i].Index + word.Length;
                if (asked) break;
                continue;
            }

            if ((TypeWord(bare) ?? ChatTypeEmoji.TypeOf(bare, typeEmoji)) is { } named)
            {
                type ??= named;
                asked = true;
            }
            else if (Synonym(bare) is { } like && leads && (asked || i > 0 || word.EndsWith(':') || TypeTails.Contains(next)))
            {
                type ??= like;
                asked = true;
            }
            else if (TicketWords.Contains(bare) || asked && TypeTails.Contains(bare))
                asked = true;
            else if (projectKeys.FirstOrDefault(k => string.Equals(k, bare, StringComparison.Ordinal)) is { } found)
                key ??= found;
            else if (KeyLike.IsMatch(bare) && (TicketWords.Contains(next) || TypeWord(next) is not null || Synonym(next) is not null))
            {
                // A key the workspace does not carry: part of the request, never the project.
            }
            else if (!asked && Asking.Contains(bare))
            {
            }
            else if (asked && Joins.Contains(bare))
            {
                end = words[i].Index + word.Length;
                break;
            }
            else
                break;

            end = words[i].Index + word.Length;
            if (asked && (word.EndsWith(':') || word.EndsWith('-'))) break;
        }

        return asked || typed
            ? new Unasked(line[end..].TrimStart(Spaces).TrimStart(':', '-', '–', '—').Trim(), type, key, asked)
            : new Unasked(line, null, null, false);
    }

    private sealed record Unasked(string Line, string? Type, string? Key, bool Taken);

    private static string Bare(string word) => word.Trim('-', '–', '—', ':', ',', '.', '!', '?', ';');

    /// <summary>
    /// The title a <c>title</c> line gives, and what follows it. A quoted title ends at its closing
    /// quote; what follows is kept, unless it only leads into what comes next ("with these requirements:").
    /// </summary>
    private static (string Title, string Tail) GivenTitle(string rest)
    {
        rest = rest.Trim();
        if (rest.Length > 0 && Quotes.Contains(rest[0]))
        {
            var close = rest.IndexOfAny(Quotes, 1);
            if (close > 1)
            {
                var tail = rest[(close + 1)..].Trim();
                return (rest[1..close].Trim(), tail.EndsWith(':') ? "" : tail);
            }
        }

        return (rest, "");
    }

    /// <summary>
    /// A line too long to be a title whole, split after its first sentence where that sentence is a
    /// title's length; else after its first " - ". A line short enough is all title.
    /// </summary>
    private static (string Head, string More) FirstSentence(string line)
    {
        if (line.Length <= LongTitle) return (line, "");

        foreach (Match end in SentenceEnd.Matches(line))
        {
            if (end.Index > LongTitle) break;
            if (end.Index >= 12) return (line[..end.Index], line[(end.Index + end.Length)..].Trim());
        }

        var dash = Regex.Match(line, @"\s[-–—]\s", RegexOptions.None, Limit);
        if (dash.Success && dash.Index is >= 12 and <= LongTitle)
            return (line[..dash.Index], line[(dash.Index + dash.Length)..].Trim());

        return (line, "");
    }

    /// <summary>The lines beneath a title, as a description: a leading label goes, and the blank lines around it.</summary>
    private static string Describe(IEnumerable<string> lines)
    {
        var list = lines.ToList();
        var first = list.FindIndex(l => l.Trim().Length > 0);
        if (first >= 0 && DescriptionLabel.Match(list[first]) is { Success: true } label)
            list[first] = list[first][label.Length..];

        return string.Join('\n', list).Trim();
    }

    /// <summary>A title without the asking around it, the quotes or emphasis around it, or the full stop after it.</summary>
    private static string Tidy(string title)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            title = title.Trim();
            if (title.Length > 1 && Quotes.Contains(title[0]) && Quotes.Contains(title[^1])) title = title[1..^1].Trim();
            if (Emphasis.Match(title) is { Success: true } emphasis) title = emphasis.Groups["inner"].Value.Trim();

            var front = AskingFront.Match(title);
            if (front.Success && front.Length < title.Length) title = title[front.Length..];

            var back = AskingBack.Match(title);
            if (back.Success && back.Index > 0) title = title[..back.Index];

            title = title.Trim().TrimEnd(',', ';', ':');
            if (title.EndsWith('.') && !title.EndsWith("..", StringComparison.Ordinal)) title = title[..^1].TrimEnd();
        }

        return title;
    }

    /// <summary>
    /// The description with the thread quoted under it: each message as its author and their words. The
    /// latest <see cref="MaxQuotedReplies"/> are quoted, within <see cref="MaxQuotedLength"/> characters;
    /// the earlier ones are counted.
    /// </summary>
    private static string WithThread(string description, IReadOnlyList<ChatThreadMessage> messages)
    {
        var said = messages.Where(m => m.Text.Trim().Length > 0).ToList();
        if (said.Count == 0) return description;

        var quotes = new List<string>();
        var length = 0;
        for (var i = said.Count - 1; i >= 0 && quotes.Count < MaxQuotedReplies; i--)
        {
            var quote = Quote(said[i]);
            if (length + quote.Length > MaxQuotedLength && quotes.Count > 0) break;
            quotes.Insert(0, quote);
            length += quote.Length;
        }

        var text = new StringBuilder(description);
        if (text.Length > 0) text.Append("\n\n");
        text.Append("From the thread:\n\n");
        var left = said.Count - quotes.Count;
        if (left > 0) text.Append($"_{left} earlier {(left == 1 ? "message" : "messages")} not shown._\n\n");
        text.Append(string.Join("\n\n", quotes));
        return text.ToString();
    }

    private static string Quote(ChatThreadMessage message)
    {
        var lines = Bullets(message.Text.Replace("\r\n", "\n").Trim()).Split('\n');
        lines[0] = $"**{message.Author}:** {lines[0]}";
        return string.Join('\n', lines.Select(l => l.Length == 0 ? ">" : "> " + l));
    }

    /// <summary>Slack's bullets as a Markdown list: <c>•</c> and its kind at the top, <c>◦</c> one level in.</summary>
    private static string Bullets(string description) =>
        Bullet.Replace(description, m => m.Groups["indent"].Value + (m.Groups["mark"].Value == "◦" ? "  - " : "- "));

    private static string? TypeWord(string word) =>
        Types.FirstOrDefault(t => string.Equals(t, word, StringComparison.OrdinalIgnoreCase));

    private static string? Synonym(string word) => Synonyms.GetValueOrDefault(word);

    /// <summary>At most <paramref name="max"/> characters, at a space where there is one, ending in an ellipsis.</summary>
    private static string Cut(string text, int max)
    {
        var room = text[..(max - 1)];
        var space = room.LastIndexOf(' ');
        return (space > max / 2 ? room[..space] : room).TrimEnd() + "…";
    }
}

/// <summary>
/// A message read as a ticket. <see cref="ProjectKey"/> is null where the workspace has several
/// projects and the message's request named none of them. <see cref="Title"/> is empty where it said
/// nothing but a request. <see cref="TitleIsGuess"/> is set where the title points at something else -
/// "the OP in this thread" - rather than naming the work. <see cref="IsHelp"/> is set where the
/// message asks what the app does, or says nothing at all.
/// </summary>
public record ChatFiling(string Type, string? ProjectKey, string Title, string Description, bool TitleIsGuess = false, bool IsHelp = false);

/// <summary>The thread a message was posted in: its first message, and the replies before the message.</summary>
public sealed record ChatThreadContext(ChatThreadMessage Parent, IReadOnlyList<ChatThreadMessage> Replies);

/// <summary>One message of a thread: who said it, by the name a reader knows them by, and what they said.</summary>
public sealed record ChatThreadMessage(string Author, string Text);
