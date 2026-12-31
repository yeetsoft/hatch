using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A message that mentions the app, read as a ticket.
/// <list type="bullet">
/// <item>Its first words may name the type - a word, <c>epic</c> or <c>epic:</c>, or the type's emoji -
/// or a category, <c>bug</c> or <c>bug:</c>, and the project, by its key, in either order.</item>
/// <item>A request around the ticket is taken off: "create a new DEMO ticket for", "new issue to",
/// "please file a bug:", "file this as a bug". It is only taken off where it names a ticket or a
/// type, so "Add dark mode" keeps its first word.</item>
/// <item>A title the message gives - <c>title: ...</c>, <c>title - "..."</c> - is the title.
/// Otherwise the first line left is the title, and every line beneath it is the description. A first
/// line too long for a title gives its first sentence, and the rest goes to the description.</item>
/// <item>The title loses the asking around it: "can we", "we need to", "please", "thanks", a
/// question mark.</item>
/// <item>A type is only ever named, never guessed from the words: a type not named is
/// <see cref="DefaultType"/>. "bug" names the bug category, not a type; "defect", "regression" and
/// "bugfix" do too, and "feature" and "enhancement" name the feature category, where those words are
/// read as a type's other words are.</item>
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
    /// <summary>
    /// The type of a ticket whose message names none. A work ticket: the one a session breaks down
    /// itself, into whatever it turns out to need.
    /// </summary>
    public const string DefaultType = "work";

    /// <summary>The most thread replies quoted under a description; the earlier ones are counted, not quoted.</summary>
    public const int MaxQuotedReplies = 20;

    /// <summary>The most characters of thread quoted under a description.</summary>
    public const int MaxQuotedLength = 6000;

    /// <summary>The longest first line that is a title whole; a longer one gives its first sentence.</summary>
    public const int LongTitle = 100;

    /// <summary>The types a message may name. A todo is not a ticket on a board.</summary>
    public static IReadOnlyList<string> Types => EfHatchIssue.BoardTypes;

    /// <summary>
    /// Other words for a type or a category. Read only inside a request - "a regression:", "new feature
    /// for", "an idea about" - since at the front of the work they are just words: "Feature flags are slow".
    /// </summary>
    private static readonly Dictionary<string, Said> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["defect"] = new(null, Categories.BugName), ["regression"] = new(null, Categories.BugName), ["bugfix"] = new(null, Categories.BugName),
        ["chore"] = new("task", null), ["subtask"] = new("task", null),
        ["feature"] = new(null, Categories.FeatureName), ["enhancement"] = new(null, Categories.FeatureName),
        ["idea"] = new("brainstorm", null),
    };

    /// <summary>What a word names: a type, a category, or neither of them (null).</summary>
    private sealed record Said(string? Type, string? Category);

    private static readonly char[] Spaces = [' ', '\t'];

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    /// <summary>Words of asking that say nothing about the work.</summary>
    private static readonly HashSet<string> Polite = new(StringComparer.OrdinalIgnoreCase)
    {
        "please", "pls", "plz", "kindly", "hey", "hi", "can", "could", "would", "will", "you", "u", "me", "us",
    };

    /// <summary>Verbs a request opens with.</summary>
    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "create", "make", "file", "open", "add", "log", "raise", "write", "start", "put", "turn",
    };

    /// <summary>Verbs that only ever ask for a ticket, so the work may follow the type directly: "create a bug the page is blank".</summary>
    private static readonly HashSet<string> StrongVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "create", "file", "raise",
    };

    /// <summary>Words before a type in a request. "new" and "another" also let the work follow the type directly.</summary>
    private static readonly HashSet<string> Articles = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "new", "another", "quick", "small",
    };

    /// <summary>Words that point at something said elsewhere: "ticket this", "make this a bug".</summary>
    private static readonly HashSet<string> Pointers = new(StringComparer.OrdinalIgnoreCase)
    {
        "this", "that", "it", "these", "those",
    };

    /// <summary>
    /// Words that, after a type or a ticket word, make it the first half of a noun: "a task list", "an
    /// issue template", "the bug report form". Then the front is the work, not a request.
    /// </summary>
    private static readonly HashSet<string> Compounds = new(StringComparer.OrdinalIgnoreCase)
    {
        "list", "lists", "template", "templates", "form", "forms", "bar", "bars", "picker", "pickers", "type", "types",
        "view", "views", "page", "pages", "board", "boards", "tracker", "trackers", "count", "counts", "label", "labels",
        "field", "fields", "filter", "filters", "button", "buttons", "column", "columns", "status", "title", "titles",
        "number", "numbers", "link", "links", "menu", "menus", "icon", "icons", "tab", "tabs", "panel", "panels",
        "badge", "badges", "card", "cards", "queue", "queues", "id", "ids", "key", "keys", "owner", "owners",
    };

    /// <summary>Words that name a ticket without naming its type. One of these, or a type, makes the front a request.</summary>
    private static readonly HashSet<string> TicketWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ticket", "tickets", "issue", "issues",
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

    /// <summary>A line that names the type, the category or the project alone: <c>type: bug</c>, <c>category: feature</c>, <c>project: DEMO</c>.</summary>
    private static readonly Regex FieldLine = new(@"^\s*[-–—•]?\s*(?<field>type|kind|project|category)\s*[:=]\s*(?<value>[\w:-]+)\s*$", Options, Limit);

    /// <summary>A label before the description: <c>details:</c>, <c>description -</c>.</summary>
    private static readonly Regex DescriptionLabel = new(
        @"^\s*[-–—•]?\s*(?:description|desc|details?|notes?|body|context|more)\s*(?:[:=\-–—]\s*|$)", Options, Limit);

    /// <summary>"file this as a bug", "- as an epic": the type, said at the end of the first line.</summary>
    private static readonly Regex AsAType = new(
        @"(?:^\s*(?:please\s+)?(?:file|log|make|open|add|create|put|raise)\s+(?:it|this|that)\s+" +
        @"|\s*[,;(\-–—]\s*(?:(?:please\s+)?(?:file|log|make|open|add|create|put|raise)\s+(?:it|this|that)?\s*)?)" +
        @"as\s+(?:an?\s+)?(?<type>[\w-]+)(?:\s+(?:report|request|ticket|issue))?[\s.!)]*$",
        Options, Limit);

    /// <summary>"(for) the X project - the work": the work after the project it is for. Read only after "for".</summary>
    private static readonly Regex ForAProject = new(@"^.{1,60}?\bproject\s*[-–—:]\s+(?<work>.+)$", Options, Limit);

    /// <summary>"(for) the X project": a line that only names the project it is for. Read only after "for".</summary>
    private static readonly Regex ProjectOnly = new(@"^.{1,60}?\bproject\W*$", Options, Limit);

    /// <summary>A list mark at the front of a line taken as a title.</summary>
    private static readonly Regex TitleBullet = new(@"^(?:[-–—•▪◦‣∙]|\*(?=\s))\s*", RegexOptions.CultureInvariant, Limit);

    /// <summary>A title that points at something else rather than naming the work.</summary>
    private static readonly Regex Pointing = new(
        @"^(?:the\s+)?(?:op|o\.p\.|original\s+post|first\s+post|(?:post|message|messages|thread)\s+above|details?\s+in\s+(?:the\s+|this\s+)?thread|everything\s+above)\b" +
        @"|\b(?:in|from|of)\s+(?:this|the)\s+thread\b" +
        @"|^(?:this|that|it|these|those|this\s+one|that\s+one|the\s+above|above|all\s+(?:of\s+)?(?:this|that)|\^+)$" +
        @"|^(?:file|log|ticket|track|make|open|create|raise|add)\s+(?:this|that|it)(?:\s+one)?$",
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
        string? category = own.Category;
        var key = own.Key;
        var title = own.Title;
        var description = own.Description;
        var guess = own.Guess;
        var given = own.Given;
        var quoted = thread?.Replies ?? [];

        // A message that only points at the thread takes the thread's first message as the work.
        if (thread is not null && (title.Length == 0 || guess) && thread.Parent.Text.Trim().Length > 0)
        {
            var parent = Parse(thread.Parent.Text.Replace("\r\n", "\n").Trim(), projectKeys, typeEmoji);
            type ??= parent.Type;
            category ??= parent.Category;
            key ??= parent.Key;
            title = parent.Title;
            guess = parent.Guess;
            given = parent.Given;
            description = string.Join("\n\n", new[] { parent.Description, description }.Where(d => d.Length > 0));
        }
        else
        {
            if (thread is not null) quoted = [thread.Parent, .. thread.Replies];

            if (guess)
            {
                // Pointing at a thread that could not be read, or whose first message has no words. What the
                // message says beneath is the best title there is, marked as a guess; with nothing beneath,
                // better to ask than to file the pointing.
                var lines = description.Split('\n').ToList();
                var at = lines.FindIndex(l => l.Trim().Length > 0);
                title = at < 0 ? "" : Capital(Tidy(lines[at]));
                guess = title.Length > 0;
                given = false;
                description = at < 0 ? "" : string.Join('\n', lines.Skip(at + 1)).Trim();
            }
        }

        if (key is null && projectKeys.Count == 1) key = projectKeys[0];

        description = Bullets(description);
        if (quoted.Count > 0) description = WithThread(description, quoted);

        return new ChatFiling(type ?? DefaultType, key, title, description, guess, TitleGiven: given && !guess, Category: category);
    }

    /// <summary>One message's own type, project, title and description, before any thread is read.</summary>
    private static Parsed Parse(string rest, IReadOnlyList<string> projectKeys, string? typeEmoji)
    {
        string? type = null;
        string? category = null;
        string? key = null;

        // At most one type or category and one project, from the front, in either order: two words.
        for (var i = 0; i < 2; i++)
        {
            var end = rest.IndexOfAny([' ', '\t', '\n']);
            var word = end < 0 ? rest : rest[..end];
            var bare = word.TrimEnd(':', ',', '.');
            var after = end < 0 ? "" : rest[end..].TrimStart(Spaces);
            var nextRaw = Regex.Match(after, @"^\S*", RegexOptions.None, Limit).Value;
            var next = Bare(nextRaw);
            var nextAfter = Bare(Regex.Match(after[nextRaw.Length..].TrimStart(Spaces), @"^\S*", RegexOptions.None, Limit).Value);

            // An emoji's name ends in a colon of its own, so it is read whole.
            var said = Word(word, bare, next) ?? EmojiSaid(word.TrimEnd(',', '.'), typeEmoji) ?? EmojiSaid(bare, typeEmoji);
            if (said is not null && (said.Type is not null ? type is null : category is null))
            {
                type ??= said.Type;
                category ??= said.Category;
            }
            else if (key is null && FrontKey(bare, word, nextRaw, nextAfter, projectKeys, typeEmoji) is { } found)
                key = found;
            else
                break;

            rest = after.TrimStart(':', '-', '–', '—').Trim();

            // "bug report:", "task ticket": the word after a type adds nothing to it.
            if ((type ?? category) is not null && !word.EndsWith(':') && Regex.Match(rest, @"^(?<tail>\w+)(?=[\s:,.\-]|$)", RegexOptions.None, Limit) is { Success: true } tail
                && TypeTails.Contains(tail.Groups["tail"].Value))
                rest = rest[tail.Length..].TrimStart(Spaces).TrimStart(':', '-', '–', '—').Trim();
        }

        // "MAP task for this", "bug about login": after a type or project, a join only leads into the work.
        var leadJoin = (string?)null;
        if ((type ?? category ?? key) is not null && Regex.Match(rest, @"^(?<join>for|to|about|on|re|regarding|with)\s+", Options, Limit) is { Success: true } join)
        {
            leadJoin = join.Groups["join"].Value;
            rest = rest[join.Length..];
        }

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
            else if (field.Groups["field"].Value.Equals("category", StringComparison.OrdinalIgnoreCase))
            {
                // Only the two categories a message can name; anything else leaves the line alone.
                var said = value.ToLowerInvariant();
                if (said != Categories.FeatureName && said != Categories.BugName) continue;
                category ??= said;
            }
            else
            {
                if ((TypeSaid(value) ?? Synonym(value) ?? EmojiSaid(field.Groups["value"].Value, typeEmoji)) is not { } named) continue;
                type ??= named.Type;
                category ??= named.Category;
            }

            lines.RemoveAt(i);
        }

        if (lines.Count == 0) lines.Add("");

        // The request on the first line, taken off where it names a ticket or a type.
        var original = lines[0].Trim();
        var asked = Unask(lines[0], projectKeys, typeEmoji, typed: false);

        // "file this as a bug", "..., file it as a bug": the type or category said at the end, where nothing before named one.
        if (type is null && category is null && asked.Type is null && asked.Category is null && AsAType.Match(asked.Line) is { Success: true } asA
            && (AsWord(asA.Groups["type"].Value) ?? Synonym(asA.Groups["type"].Value)) is { } asSaid)
        {
            var cut = asked.Line[..asA.Index];
            asked = asked.Taken ? asked with { Line = cut.Trim() } : Unask(cut, projectKeys, typeEmoji, typed: true);
            type = asSaid.Type;
            category = asSaid.Category;
        }

        lines[0] = OnlyAsking(asked.Line) ? "" : asked.Line;
        type ??= asked.Type;
        category ??= asked.Category;
        key ??= asked.Key;
        var forJoin = string.Equals(asked.Join ?? leadJoin, "for", StringComparison.OrdinalIgnoreCase);

        // "a ticket for the X project": a line left naming only the project it is for says nothing more.
        if (forJoin && ProjectOnly.IsMatch(lines[0])) lines[0] = "";

        string title;
        string description;
        string line;

        var taken = false;
        var given = lines.FindIndex(l => TitleLine.IsMatch(l));
        if (given >= 0)
        {
            taken = true;
            // A title the person gave. What else they wrote stays, in their own words.
            var (named, tail) = GivenTitle(TitleLine.Match(lines[given]).Groups["rest"].Value);
            title = named;
            line = lines[given];
            description = Describe(lines.Select((l, i) => i == given ? tail : l));
        }
        else
        {
            var first = lines[0].Trim();
            if (forJoin && ForAProject.Match(first) is { Success: true } forAProject) first = forAProject.Groups["work"].Value.Trim();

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

            // A quoted title ends at its closing quote. A first line too long for a title gives its first
            // sentence. Either way, the rest of the line leads the description.
            var (head, more) = first.Length > 0 && Quotes.Contains(first[0]) && GivenTitle(first) is var (quoted, after) && quoted != first.Trim()
                ? (quoted, after.TrimStart('-', '–', '—', ':', ' ').Trim())
                : FirstSentence(first);
            if (more.Length > 0) below.Insert(0, more);

            title = head;
            description = Describe(below);
        }

        title = Tidy(title);
        if (OnlyAsking(title)) title = "";
        var guess = title.Length > 0 && Pointing.IsMatch(title);

        // A request read loosely - "new bug bounty page" - may have cut words that were the work. The
        // line as written leads the description, so a misreading never loses them.
        if (asked.Loose && title.Length > 0 && original.Length > 0 && !original.Equals(title, StringComparison.OrdinalIgnoreCase))
            description = Describe(["> " + original, description]);

        // A title too long for one is cut, and the whole of it goes in the description, so nothing is lost.
        if (title.Length > EfHatchIssue.MaxTitleLength)
        {
            description = Describe([line, description]);
            title = Cut(title, EfHatchIssue.MaxTitleLength);
        }

        return new Parsed(type, key, Capital(title), description, guess, taken && title.Length > 0, category);
    }

    private sealed record Parsed(string? Type, string? Key, string Title, string Description, bool Guess, bool Given, string? Category = null);

    /// <summary>
    /// The project a message's first word names. Written as the project writes it, a key always does;
    /// in another case only where a colon or a type follows it ("demo: ...", "demo bug ..."), since a
    /// short key in lower case is often just a word ("it crashes").
    /// </summary>
    private static string? FrontKey(string bare, string word, string nextRaw, string nextAfter, IReadOnlyList<string> projectKeys, string? typeEmoji)
    {
        if (projectKeys.FirstOrDefault(k => string.Equals(k, bare, StringComparison.Ordinal)) is { } exact) return exact;
        if (!word.EndsWith(':') && !NamesAType(nextRaw, nextAfter, typeEmoji) && !TicketWords.Contains(Bare(nextRaw))) return null;
        return projectKeys.FirstOrDefault(k => string.Equals(k, bare, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether <paramref name="raw"/>, as written and so with any colon, names a type, given the bare
    /// word after it. See <see cref="TypeWordHere"/> for "work".
    /// </summary>
    private static bool NamesAType(string raw, string following, string? typeEmoji) =>
        Bare(raw) is { Length: > 0 } word && (Word(raw, word, following) ?? Synonym(word) ?? EmojiSaid(word, typeEmoji)) is not null;

    /// <summary>
    /// The first line with the request taken off its front - "create a new DEMO ticket for" - and the
    /// type and project the request named. A front is a request only where it reads as one:
    /// <list type="bullet">
    /// <item>it holds only asking words (please, create, file, a, new, ...), keys, and then a type or
    /// a ticket word - never "the", so "Make the issue list sortable" is work;</item>
    /// <item>and after the type or ticket word comes a lead - a join ("for", "to", "about"), a colon or a
    /// dash, a project key, the end of the line, or "this" alone - or, after "new", "create" or
    /// "file", the work itself ("new task post empty commit"), unless the next word makes the type a
    /// noun's first half ("Add a new issue template", "a task list").</item>
    /// </list>
    /// The line is left whole otherwise, since then its first words are the work. <paramref name="typed"/>
    /// says the line's end already named the type ("file this as a bug"), which makes its front a request too.
    /// </summary>
    private static Unasked Unask(string line, IReadOnlyList<string> projectKeys, string? typeEmoji, bool typed)
    {
        var words = Regex.Matches(line, @"\S+", RegexOptions.None, Limit);
        string? type = null;
        string? category = null;
        string? key = null;
        string? joined = null;
        var asked = false;
        var led = false;
        var verb = false;
        var loose = false;
        var end = 0;

        string BareAt(int at) => at < words.Count ? Bare(words[at].Value) : "";
        string NextRaw(int at) => at + 1 < words.Count ? words[at + 1].Value : "";
        bool PunctuationAt(int at) => at < words.Count && BareAt(at).Length == 0;
        string? KeyAt(int at, bool anyCase) => at < words.Count
            ? projectKeys.FirstOrDefault(k => string.Equals(k, BareAt(at), anyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            : null;

        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i].Value;
            var bare = Bare(word);
            var after = words[i].Index + word.Length;

            if (bare.Length == 0)
            {
                // A dash or a colon on its own: at the very front it is nothing; after the ticket word, it ends the request.
                if (i > 0 && !asked) break;
                end = after;
                if (asked) break;
                continue;
            }

            var next = BareAt(i + 1);
            var ticket = TicketWords.Contains(bare);
            var named = Word(word, bare, next) ?? EmojiSaid(bare, typeEmoji)
                ?? (Synonym(bare) is { } like && (word.EndsWith(':') || PunctuationAt(i + 1) || Joins.Contains(next) || TypeTails.Contains(next)) ? like : null);

            if (!asked && (named is not null || ticket))
            {
                // "bug report", "chore ticket": the word after the type goes with it.
                var last = i;
                if (i + 1 < words.Count && TypeTails.Contains(next)) last = i + 1;

                var lastWord = words[last].Value;
                var following = BareAt(last + 1);
                var lead = lastWord.EndsWith(':') || lastWord.EndsWith('-')
                    || last + 1 >= words.Count
                    || PunctuationAt(last + 1)
                    || Joins.Contains(following)
                    || KeyAt(last + 1, anyCase: false) is not null
                    || Pointers.Contains(following) && last + 2 >= words.Count;
                var direct = led && !Compounds.Contains(following) && !Pointers.Contains(following);

                if (!lead && !direct) break;

                type ??= named?.Type;
                category ??= named?.Category;
                asked = true;
                i = last;
                end = words[last].Index + lastWord.Length;

                if (lastWord.EndsWith(':') || lastWord.EndsWith('-')) break;
                if (direct && !lead)
                {
                    loose = true;
                    break;
                }

                if (Joins.Contains(following))
                {
                    joined = following;
                    loose = following.Equals("with", StringComparison.OrdinalIgnoreCase);
                    end = words[last + 1].Index + words[last + 1].Value.Length;
                    break;
                }

                continue;
            }

            if (!asked && KeyAt(i, anyCase: false) is { } exact)
                key ??= exact;
            else if (!asked && (NamesAType(NextRaw(i), BareAt(i + 2), typeEmoji) || TicketWords.Contains(next)) && KeyAt(i, anyCase: true) is { } any)
                key ??= any;
            else if (!asked && KeyLike.IsMatch(bare) && (TicketWords.Contains(next) || NamesAType(NextRaw(i), BareAt(i + 2), typeEmoji)))
            {
                // A key the workspace does not carry: part of the request, never the project.
            }
            else if (!asked && Polite.Contains(bare))
            {
            }
            else if (!asked && Verbs.Contains(bare))
            {
                verb = true;
                led |= StrongVerbs.Contains(bare);
            }
            else if (!asked && Articles.Contains(bare))
                led |= bare.Equals("new", StringComparison.OrdinalIgnoreCase) || bare.Equals("another", StringComparison.OrdinalIgnoreCase);
            else if (!asked && verb && Pointers.Contains(bare))
            {
                // "make this a bug", "file it": what the verb points at.
            }
            else
                break;

            end = after;
        }

        return asked || typed
            ? new Unasked(line[end..].TrimStart(Spaces).TrimStart(':', '-', '–', '—').Trim(), type, key, asked, joined, loose, category)
            : new Unasked(line, null, null, false, null);
    }

    /// <summary>
    /// The first line without its request. <paramref name="Loose"/> says the request was taken with
    /// nothing to mark where it ended - the work straight after the type, or after "with" - so its last
    /// words may have been the work's.
    /// </summary>
    private sealed record Unasked(string Line, string? Type, string? Key, bool Taken, string? Join, bool Loose = false, string? Category = null);

    /// <summary>Words that ask and name nothing: "new", "please create a", "...". No title.</summary>
    private static bool OnlyAsking(string line) =>
        !line.Any(char.IsLetterOrDigit)
        || Regex.Matches(line, @"\S+", RegexOptions.None, Limit).All(w => Bare(w.Value) is var b
            && (b.Length == 0 || Verbs.Contains(b) || Articles.Contains(b) || Polite.Contains(b) || TicketWords.Contains(b)));

    /// <summary>A word that names a ticket: a type, a type in other words, or "ticket" or "issue".</summary>
    /// <param name="word">The word itself.</param>
    /// <param name="rest">What follows it on the line, where there is more: "work" names a ticket only before a ticket word or a colon.</param>
    internal static bool NamesATicket(string word, string rest = "")
    {
        var tail = rest.TrimStart(Spaces);
        var following = Bare(Regex.Match(tail, @"^\S*", RegexOptions.None, Limit).Value);
        var raw = rest.StartsWith(':') ? word + ":" : word;
        return TypeWordHere(raw, word, following) is not null || Synonym(word) is not null || TicketWords.Contains(word);
    }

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
            title = TitleBullet.Replace(title.Trim(), "");
            if (title.Length > 1 && Quotes.Contains(title[0]) && Quotes.Contains(title[^1])) title = title[1..^1].Trim();
            if (Emphasis.Match(title) is { Success: true } emphasis) title = emphasis.Groups["inner"].Value.Trim();

            // Asking and nothing else ("please", "thanks!") is no title.
            var front = AskingFront.Match(title);
            if (front.Success) title = title[front.Length..];

            var back = AskingBack.Match(title);
            if (back.Success) title = title[..back.Index];

            title = title.Trim().TrimEnd(',', ';', ':');
            if (title.EndsWith('.') && !title.EndsWith("..", StringComparison.Ordinal)) title = title[..^1].TrimEnd();
        }

        return title;
    }

    private static string Capital(string title) =>
        title.Length > 0 ? char.ToUpperInvariant(title[0]) + title[1..] : title;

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

    /// <summary>
    /// The type a word names where it stands in a sentence, not on a <c>type:</c> line or after "as",
    /// where it is plainly one. "work" is an ordinary word - "make this work on phones", "Work queue is
    /// slow" - so it names a type only before a colon ("work: ...") or a ticket word ("a work ticket
    /// for ..."). Every other type's word names it wherever it stands.
    /// </summary>
    /// <param name="raw">The word as written, so with a colon where it has one.</param>
    /// <param name="bare">The word as the caller reads it, without its punctuation.</param>
    /// <param name="following">The bare word after it.</param>
    private static string? TypeWordHere(string raw, string bare, string following)
    {
        var type = TypeWord(bare);
        if (type != "work") return type;
        return raw.EndsWith(':') || TicketWords.Contains(following) ? type : null;
    }

    private static Said? Synonym(string word) => Synonyms.GetValueOrDefault(word);

    /// <summary>What a type word names where it plainly names one - a <c>type:</c> line, after "as": a type, bug included.</summary>
    private static Said? TypeSaid(string word) => TypeWord(word) is { } type ? new Said(type, null) : null;

    /// <summary>What a word names after "as", where it is plainly a type: "as a task" is the type, "as a bug" the category.</summary>
    private static Said? AsWord(string word) => TypeWord(word) switch
    {
        null => null,
        "bug" => new Said(null, Categories.BugName),
        var type => new Said(type, null),
    };

    /// <summary>The type a type's emoji names, bug included, or null.</summary>
    private static Said? EmojiSaid(string word, string? typeEmoji) => ChatTypeEmoji.TypeOf(word, typeEmoji) is { } type ? new Said(type, null) : null;

    /// <summary>
    /// What a word names where a type word is read in a sentence (see <see cref="TypeWordHere"/>): the
    /// type it is, except "bug", which names the bug category and no type.
    /// </summary>
    private static Said? Word(string raw, string bare, string following) =>
        TypeWordHere(raw, bare, following) switch
        {
            null => null,
            "bug" => new Said(null, Categories.BugName),
            var type => new Said(type, null),
        };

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
/// message asks what the app does, or says nothing at all. <see cref="TitleGiven"/> is set where the
/// person wrote the title themselves, on a <c>title:</c> line, and it is never set for a guess.
/// </summary>
public record ChatFiling(
    string Type, string? ProjectKey, string Title, string Description, bool TitleIsGuess = false, bool IsHelp = false, bool TitleGiven = false,
    string? Category = null)
{
    /// <summary>The category the message named, as the category's number, or null where it named none.</summary>
    public int? CategoryNamed => Categories.TryParse(Category, out var named) ? named : null;

    /// <summary>The category the ticket is filed with: the one named, else bug for a bug-type ticket, else none.</summary>
    public int CategoryFiled => Categories.AtFiling(CategoryNamed, Type, null);
}

/// <summary>The thread a message was posted in: its first message, and the replies before the message.</summary>
public sealed record ChatThreadContext(ChatThreadMessage Parent, IReadOnlyList<ChatThreadMessage> Replies);

/// <summary>One message of a thread: who said it, by the name a reader knows them by, and what they said.</summary>
public sealed record ChatThreadMessage(string Author, string Text);
