using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// The four things a working session does to one ticket: read it, move it,
/// write on it, and say where it is being reviewed.
/// </summary>
public sealed class IssueCommands(Cli cli)
{
    public static readonly string[] ShowUsage =
    [
        "usage: hatch show AER-12 [--brief]",
        "",
        "  The brief, its edges and where it is, plus every comment on it. The",
        "  description is markdown and goes to the terminal as it was written.",
        "",
        "  --brief prints the header alone - everything above the blank line",
        "  that precedes the description - and stops there, with no fetch of",
        "  the comments. It may come before or after the key.",
        "",
        "  A ticket a live runner holds says so: who holds it, since when, how",
        "  recently it was heard from, and what it is doing, drawn from the",
        "  ticket itself - absent once the lease has lapsed.",
        "",
        "  An expedited or emergency ticket says so: somebody marked it \"this one",
        "  first\", and the board and the dispatcher both reach for it before",
        "  anything else, emergency before expedited before the rest. A low",
        "  ticket says so too, at the other end: the dispatcher reaches for it",
        "  only after every normal ticket. An economy ticket says so too,",
        "  further still: the dispatcher reaches for it last. A level an issue",
        "  only holds because an ancestor carries it names that ancestor:",
        "  \"expedited - this one goes first (inherited from AER-12)\".",
        "  A paused ticket says so too: a person set it aside, and nothing picks",
        "  it up until they set it back. A ticket in an expedited, low or paused",
        "  project says so on a line of its own after those.",
        "  An express ticket says so too: standing in a column marked to skip, it is",
        "  carried on with no session. A pre-approved ticket says so too, further",
        "  still: once its pull request is green and current, or once every child is",
        "  done, the loop carries it on itself. There is no verb here that sets any",
        "  of them - the CLI holds a key, and every one is a person's write.",
    ];

    public static readonly string[] StartUsage =
    [
        "usage: hatch start AER-12",
        "",
        "  Work a ticket yourself: mark it local, so no runner takes it, then move",
        "  it into the column where code gets written (the one the board marks as",
        "  its implementation column). A ticket a person or you already marked",
        "  human or local is only moved. If a runner holds the ticket it is not",
        "  marked and not moved, and the holder is named.",
        "",
        "  Inside a loop session (HATCH_SESSION_ISSUE is set, which only the loop",
        "  does) start only moves: the runner already holds the ticket.",
        "",
        "  Hand it back to the runners with: hatch local AER-12 --clear",
    ];

    public static readonly string[] LocalUsage =
    [
        "usage: hatch local AER-12 [--clear]",
        "",
        "  Mark the ticket local: human work that no runner takes, because the",
        "  person (or their agent) is working it on their own machine.",
        "  --clear lifts the mark, so the ticket follows its parent again and the",
        "  runners may take it. Refused while a runner holds the ticket.",
        "",
        "  `hatch start` marks local for you; this is the way to do it alone, or",
        "  to undo it.",
    ];

    public static readonly string[] MoveUsage =
    [
        "usage: hatch move AER-12 <column> [--contribution]",
        "",
        "  Into any non-terminal, non-protected column, found by its name on the",
        "  letters and digits alone. A terminal column is refused: only the",
        "  operator decides that something shipped. A protected column is",
        "  refused too: only its approvers move work there, in the browser",
        "  (CLAUDE.md).",
        "",
        "  A contribution - an issue with a record that it came from outside -",
        "  is refused a column that merges pull requests, because that merges",
        "  someone else's branch. --contribution says that is meant.",
        "",
        "  Outside a loop session, a move into the implementation column of a",
        "  ticket that is not human or local work still moves it, then says that",
        "  runners will take it. `hatch start` is how to work it yourself.",
    ];

    public static readonly string[] CommentUsage =
    [
        "usage: hatch comment AER-12 \"the body\" [--draft]",
        "",
        "  The ticket is where somebody looks in six months, and a comment naming",
        "  a commit is what makes that search short.",
        "",
        "  The body may be \"-\", read from standard input to its end, with or",
        "  without --draft.",
        "",
        "  --draft is a todo's own answer: an agent's draft, handed back to the",
        "  person who gave the todo. Refused on anything but a todo the calling",
        "  key has.",
    ];

    public static readonly string[] VerdictUsage =
    [
        "usage: hatch verdict AER-12 pass|fail [\"findings\"]",
        "",
        "  A check session's own verdict. Refused locally - before any request -",
        "  if the word is anything but \"pass\" or \"fail\".",
    ];

    public static readonly string[] PrUsage =
    [
        "usage: hatch pr AER-12 [<url>|--clear|--none \"reason\"]",
        "       hatch pr AER-12 --title \"AER-12 Area: what changed\" --body-file <path|-> [--repo <path>]",
        "",
        "  hatch pr AER-12                 where it is being reviewed, and nothing else",
        "  hatch pr AER-12 https://...     ...or say where, having opened one",
        "  hatch pr AER-12 --clear         ...or take it off the one it has",
        "  hatch pr AER-12 --none \"why\"   ...or declare it finished with no code",
        "  hatch pr AER-12 --title ... --body-file ...",
        "                                  ...or open the pull request from the branch pushed here",
        "",
        "  --title and --body-file open the pull request and record it. The title starts",
        "  with the key and a space, then the subject. The body is read from the file, or",
        "  from standard input for \"-\", and gets the link to the ticket put in front of it",
        "  when its first line is not already that. The branch must be pushed. --repo is the",
        "  checkout, where the working directory is not. They do not mix with a url,",
        "  --clear or --none.",
        "",
        "  Where the forge cannot open it - gh is signed out, say - the pull request is",
        "  written onto the ticket instead, waiting for a runner that can, and this exits 0:",
        "  carry on. A pull request already open on the branch is recorded, not duplicated.",
        "",
        "  Recording a url also writes the ticket's chain into the pull request's",
        "  body, as an envelope; a failure to is one line, and the url is still",
        "  recorded. The read, --clear and --none do not touch the forge.",
        "",
        "  The read prints the URL alone, so `open \"$(hatch pr AER-12)\"` is the",
        "  whole of \"show me the review\". An issue that declared no code prints the",
        "  declaration instead. The reason is at most 200 characters.",
    ];

    public static readonly string[] LandedUsage =
    [
        "usage: hatch landed AER-12 [<sha>] [--repo <path>]",
        "",
        "  Records that AER-12's work reached the trunk, in this checkout's origin",
        "  remote, at <sha> or HEAD. A sha not on the trunk here is refused before",
        "  anything is sent.",
    ];

    public static readonly string[] DesignedUsage =
    [
        "usage: hatch designed AER-12",
        "",
        "  Says AER-12's design is done: the design is on the ticket and no question",
        "  about it is open. Run it once, at the end of a design session. The ticket",
        "  stays in its column; the next pass reads it as designed and takes its",
        "  ordinary row. A second call prints the same line and changes nothing.",
        "",
        "  An issue that is not marked for design is refused with the board's own",
        "  sentence, and the exit code is 1.",
    ];

    /// <summary>The ticket, rendered plainly rather than cleverly.</summary>
    public async Task<int> ShowAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, ShowUsage);

        string? key = null;
        var brief = false;
        foreach (var arg in args)
        {
            if (arg == "--brief") brief = true;
            else if (key is null && !arg.StartsWith('-')) key = arg;
            else return Usage.Refuse(cli.Say, "show takes one issue key, and optionally --brief", ShowUsage);
        }
        if (key is null) return Usage.Refuse(cli.Say, "show takes one issue key, and optionally --brief", ShowUsage);

        var issue = await cli.Board.IssueAsync(key, ct);
        if (issue is null)
        {
            cli.Say.Complain($"hatch: {key} - there is nothing there");
            return 1;
        }

        if (issue.Type == "todo") return await ShowTodoAsync(issue, brief, ct);

        var statuses = await cli.Board.StatusesAsync(ct);

        var column = statuses.FirstOrDefault(s => s.Id == issue.StatusId)?.Name
                     ?? issue.StatusId.ToString();

        cli.Say.Line($"{issue.Key}  [{issue.Type}]  {issue.Title}");
        cli.Say.Line($"status:   {column}");
        if (issue.Claim is { } claim) cli.Say.Line(RunnerLine(claim, cli.Clock.GetUtcNow()));
        if (issue.SplitWaiting is { Length: > 0 } split) cli.Say.Line($"split:        {split}");

        // Said only where it is set, the way the parent, the dates and the
        // edges below are. Nearly every ticket is normal, and a line saying so
        // on every read of every one of them is a line nobody reads.
        var inherited = issue.PriorityFrom is { Length: > 0 } from ? $" (inherited from {from})" : "";
        if (issue.Priority == PriorityLevels.EmergencyName)
            cli.Say.Line($"priority:  emergency - top of the walk, before anything else{inherited}");
        else if (issue.Priority == PriorityLevels.ExpeditedName)
            cli.Say.Line($"priority:  expedited - this one goes first{inherited}");
        else if (issue.Priority == PriorityLevels.LowName)
            cli.Say.Line($"priority:  low - reached after everything normal, and only while the session window is on pace{inherited}");
        else if (issue.Priority == PriorityLevels.EconomyName)
            cli.Say.Line($"priority:  economy - worked only with usage that would otherwise go spare{inherited}");
        else if (issue.Priority == PriorityLevels.PausedName)
            cli.Say.Line($"priority:  paused - set aside; the loop leaves it where it stands{inherited}");

        // The project's own level, which the issue carries only as a key. Read
        // after the issue's lines so a Hatch without the route prints nothing.
        var projectLevel = (await cli.Board.ProjectLevelsAsync(ct)).GetValueOrDefault(issue.ProjectKey);
        if (projectLevel == ProjectPriorities.Expedited)
            cli.Say.Line($"priority:  project {issue.ProjectKey} expedited - its tickets are taken before other projects'");
        else if (projectLevel == ProjectPriorities.Low)
            cli.Say.Line($"priority:  project {issue.ProjectKey} low - its tickets are taken after other projects'");
        else if (projectLevel == ProjectPriorities.Paused)
            cli.Say.Line($"priority:  project {issue.ProjectKey} paused - set aside; the loop leaves it where it stands");
        var preApprovalFrom = issue.PreApprovalFrom is { Length: > 0 } preApprovalAncestor ? $" (inherited from {preApprovalAncestor})" : "";
        if (issue.PreApproval == PreApprovalLevels.ExpressName)
            cli.Say.Line($"pre-approval:  express - carried past a column marked to skip, with no session{preApprovalFrom}");
        else if (issue.PreApproval == PreApprovalLevels.PreApprovedName)
            cli.Say.Line($"pre-approval:  preapproved - approved and closed by the loop once green{preApprovalFrom}");

        // Nothing for none, as the lines above say nothing for theirs.
        if (issue.LocalModel != LocalModelLevels.NoneName)
        {
            var localModelFrom = issue.LocalModelFrom is { Length: > 0 } localModelAncestor ? $" (inherited from {localModelAncestor})" : "";
            cli.Say.Line($"local model:  {issue.LocalModel}{localModelFrom}");
        }

        // Only a side somebody set; most issues hold neither.
        var (planningPick, codingPick) = PickCommand.Draw(issue);
        if (planningPick is not null) cli.Say.Line(planningPick);
        if (codingPick is not null) cli.Say.Line(codingPick);

        // Said for every level, tidy too, since tidy is a setting a person may
        // want to see and not merely an absence. Said only where the board sent
        // a level: a board older than this command sends none, and a line for
        // a level nobody can read would be a guess. The title level is the
        // issue's own, so there is no ancestor to name.
        if (issue.TitleLevel is { Length: > 0 } titleLevel)
            cli.Say.Line($"title level:  {titleLevel} - {TitleLevelAllows(titleLevel)}");

        // Said for none too, so a reader sees the ticket has one to set. Said
        // only where the board sent it: an older board sends none.
        if (issue.Category is { Length: > 0 } category)
            cli.Say.Line($"category:     {category}");

        // Said only where the board sent true: false is the ordinary issue and
        // a board older than this command sends nothing, and neither needs a
        // line. The mark is no level, so it sits beside the level's line and
        // does not change it.
        if (issue.TitleStandIn == true)
            cli.Say.Line("stand-in:     the title is one the board made up - a session may replace it");

        // Said only where the board sent a reason: null is the ordinary issue
        // and a board older than this command sends nothing, and neither needs
        // a line. A reason this command does not know, from a board newer than
        // it, is given as the word it came as.
        if (issue.LeftWholeReason is { Length: > 0 } leftWhole)
            cli.Say.Line($"left whole:   {LeftWholeSentence(leftWhole, issue.LeftWholeName)}");

        // Said only where the ticket requires a tag, and naming where each tag
        // beyond its own came from, the way the levels above name an ancestor.
        if (issue.RunnerTags.Count > 0)
        {
            var needs = issue.RunnerTags.Count == 1 ? "it" : "all of them";
            var sources = issue.RunnerTagsFrom.Count > 0
                ? $" ({string.Join("; ", issue.RunnerTagsFrom.Select(f => $"{Listed(f.Tags)} from {(f.Kind == RunnerTagSourceKinds.Project ? "the project" : f.Key)}"))})"
                : "";
            cli.Say.Line($"runner tags:  {Listed(issue.RunnerTags)} - only a runner advertising {needs} is handed this ticket{sources}");
        }

        // Said only where the issue is flagged, by itself or by an ancestor,
        // like the lines above it.
        if (DangerousCommand.Draw(issue) is { } dangerous) cli.Say.Line(dangerous);

        // Said only where a runner is omitted, by the issue or an ancestor,
        // the way the flags above it are; an empty list says nothing here.
        if (issue.OmittedRunners.Count > 0) cli.Say.Lines(OmitCommand.Draw(issue, cli.Clock.GetUtcNow()));

        // Said only where the issue declared it finished with no code.
        if (issue.NoCode is { Length: > 0 } noCode) cli.Say.Line($"no code:      {noCode}");

        // Said only where the issue is marked a stopgap.
        if (StopgapCommand.Draw(issue) is { } stopgap) cli.Say.Line(stopgap);

        // Said only where a failing trunk names the issue as its fix, one line a trunk.
        foreach (var fix in issue.TrunkFix ?? [])
        {
            var sha = fix.Sha.Length <= 7 ? fix.Sha : fix.Sha[..7];
            var failing = fix.Checks.Count > 0 ? $" - failing: {string.Join(", ", fix.Checks)}" : "";
            cli.Say.Line($"trunk fix:    {fix.Trunk} at {sha}{failing}");
        }

        // Said only where the issue came from outside, each clause left out
        // where the record holds none of it.
        if (issue.Contribution is { } contribution) cli.Say.Line(Contribution(contribution));

        // Said only where it is on, or where a story has been told one way or
        // the other, or where the project enforces it; a project that never
        // turned it on has nothing to report.
        if (issue.OnePr || issue.OnePrOwn is not null || (issue.OnePrEnforced && issue.Type is "story" or "bug")) cli.Say.Line(OnePrCommand.Draw(issue));
        if (IssueTypeKinds.RunsChildren(issue.Type, issue.ChildKeys.Count > 0 || issue.ChildBeyondScope))
        {
            var noun = issue.Type == "work" ? "children" : "stories";
            cli.Say.Line(issue.WipLimit is { } limit
                ? $"{noun} at once: {limit}"
                : $"{noun} at once: no limit");
        }
        // A link with a hidden side is told as a sentence and never as a key:
        // the reader's scope does not hold that project.
        if (issue.ParentKey is { Length: > 0 } parent) cli.Say.Line($"parent:   {parent}");
        else if (issue.ParentBeyondScope) cli.Say.Line("parent:   in a project outside your scope");
        if (issue.ChildKeys.Count > 0) cli.Say.Line($"children: {string.Join(", ", issue.ChildKeys)}");
        if (issue.ChildBeyondScope) cli.Say.Line("children: some are in a project outside your scope");
        await PrintCapabilitiesAsync(issue, ct);
        if (issue.FiledFromKey is { Length: > 0 } filedFrom) cli.Say.Line($"filed from: {filedFrom}");
        if (issue.ClimbLevel is { } climb)
            cli.Say.Line($"filed for: {climb.AreaName.ReplaceLineEndings(" ")}, TRL {climb.Level} ({climb.LevelName.ReplaceLineEndings(" ")})");
        if (issue.FiledKeys.Count > 0) cli.Say.Line($"filed:    {string.Join(", ", issue.FiledKeys)}");
        if (issue.DependsOnKeys.Count > 0) cli.Say.Line($"depends:  {string.Join(", ", issue.DependsOnKeys)}");
        if (issue.DependsOnBeyondScope) cli.Say.Line("depends:  some are in a project outside your scope");
        if (issue.DependentKeys.Count > 0) cli.Say.Line($"blocks:   {string.Join(", ", issue.DependentKeys)}");
        // Todos is empty on every read but the single issue read, and for a reader outside every list, so a key never prints this.
        if (issue.Todos.Count > 0)
            cli.Say.Line($"todos:    {string.Join(", ", issue.Todos.Select(t => $"{t.Key} ({string.Join(", ", t.Links.Select(l => l.Replace('-', ' ')))})"))}");
        if (issue.ReadyAt is { Length: > 0 } ready) cli.Say.Line($"ready:    {ready}");
        if (issue.DueAt is { Length: > 0 } due) cli.Say.Line($"due:      {due}");
        foreach (var landing in issue.Landings ?? [])
        {
            var seen = landing.ContainedBy is { Length: > 0 } containedBy
                ? $", seen on {landing.Trunk} at {containedBy[..7]}"
                : "";
            cli.Say.Line($"landed:   {landing.Trunk} at {landing.Sha[..7]} ({landing.Canonical}){seen}");
        }
        if (brief) return 0;

        var comments = await cli.Board.CommentsAsync(key, ct);

        cli.Say.Line("");
        if (string.IsNullOrWhiteSpace(issue.Specification))
        {
            cli.Say.Lines(issue.Description.ReplaceLineEndings("\n").Split('\n'));
            cli.Say.Line("");
        }
        else
        {
            // Two texts, read apart: each under a heading that says who wrote
            // it, so a reader can tell a person's words from Hatch's.
            if (string.IsNullOrWhiteSpace(issue.Description))
            {
                // No words, so no writer: a person may once have cleared it, and
                // "written by a person" over nothing says they wrote what they did not.
                cli.Say.Line("description: (none)");
            }
            else
            {
                cli.Say.Line(DescriptionHeading(issue.DescriptionWrittenByKind));
                cli.Say.Lines(issue.Description.ReplaceLineEndings("\n").Split('\n'));
            }
            cli.Say.Line("");
            cli.Say.Line(SpecificationHeading(issue.SpecificationWrittenByKind));
            cli.Say.Lines(issue.Specification.ReplaceLineEndings("\n").Split('\n'));
            cli.Say.Line("");
        }

        PrintComments(cli.Say, comments);
        return 0;
    }

    /// <summary>
    /// A todo, read as a todo rather than as board work: its state in place of
    /// a column, who asked and from where, who has it and who gave it, its
    /// notes, and its comments - none of a runner, a pre-approval, a priority,
    /// a pull request, a parent, children, depends or a local model, since a
    /// todo carries none of them.
    /// </summary>
    private async Task<int> ShowTodoAsync(IssueDto issue, bool brief, CancellationToken ct)
    {
        cli.Say.Line($"{issue.Key}  [{issue.Type}]  {issue.Title}");
        if (issue.State is { Length: > 0 } state) cli.Say.Line($"state:    {state}");
        if (issue.AskedBy?.Name is { Length: > 0 } askedBy) cli.Say.Line($"asked by: {askedBy}");
        if (issue.Source is { } source) cli.Say.Line(Source(source));
        if (issue.DueAt is { Length: > 0 } due) cli.Say.Line($"due:      {due}");
        cli.Say.Line($"has it:   {issue.Assignee?.Name ?? "nobody"}");
        if (issue.Given is { } given)
            cli.Say.Line($"given:    {given.By.Name}, {Format.Ago(cli.Clock.GetUtcNow() - given.At)}");

        if (brief) return 0;

        cli.Say.Line("");
        cli.Say.Line("notes:");
        cli.Say.Line(string.IsNullOrWhiteSpace(issue.Description) ? "(none)" : issue.Description.ReplaceLineEndings("\n"));
        cli.Say.Line("");

        try
        {
            var comments = await cli.Board.CommentsAsync(issue.Key, ct);
            PrintComments(cli.Say, comments);
        }
        catch (HatchException e)
        {
            cli.Say.Complain($"hatch: {issue.Key} - its comments could not be read - {e.Message}");
        }

        return 0;
    }

    /// <summary>
    /// The <c>source:</c> line for a todo: where it came from, built the way
    /// <see cref="Contribution"/> is - each clause left out where the record
    /// holds nothing for it.
    /// </summary>
    private static string Source(SourceDto source)
    {
        var clauses = new List<string> { source.Kind };
        if (source.Name is { Length: > 0 } name) clauses.Add($"({name})");
        if (source.Quote is { Length: > 0 } quote) clauses.Add($"\"{quote}\"");
        if (source.Link is { Length: > 0 } link) clauses.Add(link);
        return $"source:   {string.Join(" ", clauses)}";
    }

    /// <summary>
    /// The description's heading. It names a writer only where a person wrote it;
    /// a lower-case label ending in a colon, like the header lines, so a text's
    /// own markdown headings cannot be mistaken for it.
    /// </summary>
    internal static string DescriptionHeading(string? writtenByKind) =>
        writtenByKind == "person" ? "description (written by a person):" : "description:";

    /// <summary>
    /// The Specification's heading: Hatch wrote it where a key did, a person
    /// edited it where a person did last, and nobody is named where the read
    /// names no writer.
    /// </summary>
    internal static string SpecificationHeading(string? writtenByKind) => writtenByKind switch
    {
        "key" => "specification (written by Hatch):",
        "person" => "specification (edited by a person):",
        _ => "specification:",
    };

    /// <summary>
    /// What an ambition needs to be true, or what an epic serves. A read that
    /// is refused says nothing, as the project's level does: a Hatch too old
    /// to have the route, or a key it will not answer, still shows the ticket.
    /// </summary>
    private async Task PrintCapabilitiesAsync(IssueDto issue, CancellationToken ct)
    {
        try
        {
            if (issue.Type == "ambition")
            {
                var capabilities = await cli.Board.CapabilitiesAsync(issue.Key, ct);
                if (capabilities.Count == 0) return;

                cli.Say.Line("capabilities:");
                foreach (var capability in capabilities)
                {
                    cli.Say.Line($"  {CapabilityCommands.DrawLine(capability)}");
                    foreach (var detail in CapabilityCommands.DrawDetail(capability)) cli.Say.Line(detail);
                }
            }
            else if (issue.Type == "epic")
            {
                var serves = await cli.Board.ServesAsync(issue.Key, ct);
                if (serves.Count > 0) cli.Say.Line(CapabilityCommands.ServesLine(serves));
            }
        }
        catch (HatchException)
        {
        }
    }

    public static readonly string[] CommentsUsage =
    [
        "usage: hatch comments AER-12",
        "",
        "  The comments on it, and nothing else - no header, no status, no",
        "  description. A session that already has the brief in its prompt reads",
        "  the thread with this instead of re-reading the ticket with `show`.",
    ];

    /// <summary>The thread alone, for a session that already has the brief.</summary>
    public async Task<int> CommentsAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, CommentsUsage);
        if (args.Length != 1) return Usage.Refuse(cli.Say, "comments takes one issue key", CommentsUsage);

        var comments = await cli.Board.CommentsAsync(args[0], ct);
        PrintComments(cli.Say, comments);
        return 0;
    }

    /// <summary>
    /// The <c>contribution:</c> line: where it came from, who by, which branch,
    /// and when and by which runner it was filed. A clause is left out where
    /// the record holds nothing for it.
    /// </summary>
    private static string Contribution(ContributionDto c)
    {
        var clauses = new List<string>();
        if (c.OriginInstance is { Length: > 0 } instance)
            clauses.Add($"from {instance} {c.OriginKey}".TrimEnd());
        clauses.Add($"by {c.AuthorLogin} ({c.AuthorAssociation})");
        if (c.HeadBranch is { Length: > 0 } branch) clauses.Add($"branch {branch}");
        clauses.Add($"filed {c.FiledAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC by {c.FiledBy}");
        if (c.PreApprovedFor is { Length: > 0 } member) clauses.Add($"pre-approved for {member}");
        return $"contribution: {string.Join(", ", clauses)}";
    }

    /// <summary>
    /// A few words on what a title level lets a session do. Plain about what the
    /// level is for, and silent on whether anything keeps to it yet. A level this
    /// command does not know, from a board newer than it, is given as it came.
    /// </summary>
    private static string TitleLevelAllows(string level) => level switch
    {
        TitleLevels.TidyName => "a session may fix its wording, not change what it says",
        TitleLevels.RewriteName => "a session may reword it freely",
        TitleLevels.LockedName => "a session may not change it",
        _ => "set by a person",
    };

    /// <summary>
    /// The sentence for a left-whole reason. They are fixed here - one for each of
    /// the four, and one for the name Hatch gives a caller it cannot identify - and
    /// the issue page says the same ones. A reason this command does not know is
    /// given as it came, so a newer board's reason is not hidden.
    /// </summary>
    private static string LeftWholeSentence(string reason, string? name) => reason switch
    {
        LeftWholeReasons.UnknownWriter when name == LeftWholeReasons.UnattributedName =>
            $"part of its history was written under \"{name}\", the name Hatch gives a caller it cannot identify",
        LeftWholeReasons.UnknownWriter => $"the name \"{name}\" in its history is no person's and no key's today",
        LeftWholeReasons.SharedName => $"the name \"{name}\" in its history is both a person's and a key's",
        LeftWholeReasons.PersonAfterSession => "a person edited the description after a session rewrote it",
        LeftWholeReasons.BrokenHistory => "its history does not join up",
        _ => reason,
    };

    private static string Listed(IReadOnlyList<string> items) =>
        items.Count == 1
            ? items[0]
            : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    /// <summary>
    /// The holder in the words the claim trail already uses
    /// (<c>IssueClaimController.Holder</c>), since when and how recently heard
    /// from both as <see cref="Format.Ago"/> against one <paramref name="now"/>.
    /// No liveness word here: the server already dropped an expired claim from
    /// the wire, so this line only reports what it has.
    /// </summary>
    private static string RunnerLine(IssueClaimDto claim, DateTimeOffset now)
    {
        var chatter = !string.IsNullOrWhiteSpace(claim.Chatter) ? $" - {claim.Chatter.Trim()}" : "";
        return $"runner:   {claim.ClaimedBy} on {claim.Runner}, since {Format.Ago(now - claim.ClaimedAt)}, heard {Format.Ago(now - claim.HeartbeatAt)}{chatter}";
    }

    private static void PrintComments(Terminal say, IReadOnlyList<CommentDto> comments)
    {
        if (comments.Count == 0) return;

        say.Line($"--- {comments.Count} comment(s) ---");
        foreach (var comment in comments)
        {
            say.Line($"[{Format.Stamp(comment.CreatedAt)}] {comment.Author}{Delivery(comment)}:");
            say.Lines(comment.Body.ReplaceLineEndings("\n").Split('\n'));
            say.Line("");
        }
    }

    /// <summary>
    /// What a message to the agent has come to, in the header of its comment -
    /// and nothing for every other kind, so an ordinary note reads as it always
    /// did.
    /// </summary>
    private static string Delivery(CommentDto comment) => comment.Kind switch
    {
        "draft" => " (draft)",
        "message" => comment.DeliveredAt is { } at
            ? $" (to the agent, read {Format.Stamp(at)}{(comment.DeliveredTo is { Length: > 0 } to ? $" by {to}" : "")})"
            : " (to the agent, not read yet)",
        _ => "",
    };

    /// <summary>
    /// <c>start</c>: work a ticket yourself. Outside a loop session it marks the
    /// ticket local first, so no runner takes it, then moves it into the
    /// implementation column. Inside a session it only moves. Inside a conversation that holds the
    /// machine (HA-3605) it only moves too, and says the key to the loop, which takes the claim
    /// that keeps every other runner off it; a ticket someone else's live claim holds is refused.
    /// </summary>
    public async Task<int> StartAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, StartUsage);
        if (args.Length != 1) return Usage.Refuse(cli.Say, "start takes one issue key", StartUsage);

        var key = args[0];
        var board = await cli.Board.BoardAsync(ct);
        if (board is null) return 1;

        var column = board.Statuses.FirstOrDefault(s => s.IsImplementation && !s.IsTerminal && !s.IsDeferred);
        if (column is null)
        {
            cli.Say.Complain("hatch: this board has no implementation column to start work in");
            return 1;
        }

        if (RefuseColumn(board, key, column, column.Name, contribution: false) is { } refused) return refused;

        if (cli.Conversation is { } conversation)
        {
            var held = (await cli.Board.IssueAsync(key, ct))?.Claim;
            if (held is not null && held.ClaimedBy != cli.RunnerName)
            {
                cli.Say.Complain($"hatch: {key} is held by {held.ClaimedBy} - it was not moved");
                return 1;
            }

            var moving = await cli.Board.MoveAsync(key, column.Id, ct);
            cli.Say.Line($"{moving?.Key ?? key} -> {column.Name}");
            ConversationTickets.Add(cli.TempDirectory, conversation, moving?.Key ?? key);
            return 0;
        }

        if (cli.SessionIssue is null)
        {
            try
            {
                var issue = await cli.Board.IssueAsync(key, ct);
                if (issue is not null
                    && issue.HumanWorkOwn is not (HumanWorkValues.Human or HumanWorkValues.Local))
                {
                    await cli.Board.HumanWorkAsync(key, HumanWorkValues.Local, ct);
                    cli.Say.Line($"{issue.Key} marked local");
                }
            }
            catch (HatchException e) when (e.Status is System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.Forbidden)
            {
                cli.Say.Complain(e.Message);
                cli.Say.Complain($"hatch: {key} was not moved");
                return 1;
            }
        }

        var moved = await cli.Board.MoveAsync(key, column.Id, ct);
        cli.Say.Line($"{moved?.Key ?? key} -> {column.Name}");
        return 0;
    }

    /// <summary>
    /// <c>local</c>: mark a ticket local, or with <c>--clear</c> lift the mark.
    /// </summary>
    public async Task<int> LocalAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, LocalUsage);

        // In any position, like --contribution on move: it is not a key.
        var positional = args.Where(a => a != "--clear").ToArray();
        var clear = positional.Length != args.Length;
        if (positional.Length != 1) return Usage.Refuse(cli.Say, "local takes one issue key", LocalUsage);

        var key = positional[0];
        try
        {
            var issue = await cli.Board.HumanWorkAsync(key, clear ? HumanWorkValues.Inherit : HumanWorkValues.Local, ct);
            cli.Say.Line(clear ? $"{issue?.Key ?? key} local mark lifted" : $"{issue?.Key ?? key} marked local");
            return 0;
        }
        catch (HatchException e)
        {
            cli.Say.Complain(e.Message);
            return 1;
        }
    }

    /// <summary>
    /// Into a column, by name.
    /// </summary>
    /// <remarks>
    /// A terminal column is refused here rather than left to a careful prompt,
    /// because the rule is about the tool and not about who is holding it. A
    /// deferred one is refused for the same reason and on the same footing:
    /// shelving a ticket is a decision about whether the work is worth doing,
    /// which is the operator's to make and not a session's to make on the way
    /// past.
    /// </remarks>
    public async Task<int> MoveAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, MoveUsage);

        // In any position, like the other commands' flags: it is not a key or a column.
        var positional = args.Where(a => a != "--contribution").ToArray();
        var contribution = positional.Length != args.Length;
        if (positional.Length != 2) return Usage.Refuse(cli.Say, "move takes one issue key and one column", MoveUsage);

        var (key, want) = (positional[0], positional[1]);

        var board = await cli.Board.BoardAsync(ct);
        if (board is null) return 1;

        if (Columns.Find(board.Statuses, want) is not { } column)
        {
            cli.Say.Complain($"hatch: {Columns.Missing(board.Statuses, want)}");
            return 1;
        }

        if (RefuseColumn(board, key, column, want, contribution) is { } refused) return refused;

        var moved = await cli.Board.MoveAsync(key, column.Id, ct);
        cli.Say.Line($"{moved?.Key ?? key} -> {want}");

        // A person's shell moving work into the column where code gets written, on a
        // ticket the runners may take: say so once, and say how to keep it.
        if (cli.SessionIssue is null && column.IsImplementation
            && moved is { HumanWork: not (HumanWorkValues.Human or HumanWorkValues.Local) })
        {
            cli.Say.Line(
                $"runners will take {moved.Key} - to work it yourself, use `hatch start {moved.Key}`");
        }

        return 0;
    }

    /// <summary>
    /// The refusals a column carries - terminal, deferred, protected, and a
    /// contribution into a merging column - shared by <c>move</c> and <c>start</c>.
    /// Null when the move may go ahead; otherwise the exit code, already complained.
    /// </summary>
    private int? RefuseColumn(BoardDto board, string key, StatusDto column, string want, bool contribution)
    {
        if (column.IsTerminal)
        {
            cli.Say.Complain(
                $"hatch: \"{want}\" is a terminal column - only the operator moves a ticket there (CLAUDE.md)");
            return 1;
        }

        if (column.IsDeferred)
        {
            cli.Say.Complain(
                $"hatch: \"{want}\" is a deferred column - only the operator shelves a ticket (CLAUDE.md)");
            return 1;
        }

        if (column.IsProtected)
        {
            cli.Say.Complain(
                $"hatch: \"{want}\" is a protected column - only its approvers move a ticket there (CLAUDE.md)");
            return 1;
        }

        // After the refusals above, so a protected column is refused exactly as it was. The
        // browser asks this question as a confirm; there is no one here to ask, so the flag is the answer.
        if (column.MergesPullRequest && !contribution
            && board.Issues.FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase))
                is { Contribution: not null })
        {
            cli.Say.Complain(
                $"hatch: {key} is a contribution, and \"{want}\" merges its pull request - pass --contribution to move it anyway");
            return 1;
        }

        return null;
    }

    public async Task<int> CommentAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, CommentUsage);

        // In any position, like --contribution on move: it is not a key or a body.
        var positional = args.Where(a => a != "--draft").ToArray();
        var draft = positional.Length != args.Length;
        if (positional.Length != 2)
            return Usage.Refuse(cli.Say, "comment takes one issue key and one body, and optionally --draft", CommentUsage);

        var key = positional[0];
        var body = positional[1] == "-" ? cli.In.ReadAll() : positional[1];

        var written = await cli.Board.CommentAsync(key, body, ct, draft ? "draft" : null);
        cli.Say.Line(draft
            ? $"commented on {key} as {written?.Author ?? "somebody"} - it went back to its person"
            : $"commented on {key} as {written?.Author ?? "somebody"}");
        return 0;
    }

    public async Task<int> VerdictAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, VerdictUsage);
        if (args.Length is < 2 or > 3)
            return Usage.Refuse(cli.Say, "verdict takes one issue key, pass or fail, and an optional findings body", VerdictUsage);

        var verdict = args[1].Trim();
        if (!CheckVerdicts.All.Contains(verdict))
        {
            cli.Say.Complain($"hatch: \"{verdict}\" is not a verdict - it is \"pass\" or \"fail\"");
            return 1;
        }

        await cli.Board.RecordVerdictAsync(args[0], verdict, args.Length == 3 ? args[2] : null, ct);
        cli.Say.Line($"recorded {verdict} on {args[0]}");
        return 0;
    }

    /// <summary>
    /// Where an issue is being reviewed: read it, set it, or take it off.
    /// </summary>
    /// <remarks>
    /// The setting half is what a session that has just opened a pull request
    /// runs, so that the URL lands on the ticket instead of in a comment
    /// somebody has to find later.
    /// </remarks>
    public async Task<int> PrAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, PrUsage);
        if (args.Length is 0) return Usage.Refuse(cli.Say, "pr takes one issue key and one url", PrUsage);

        // The reason after --none is free text, so it is never read as a flag.
        var opening = args.Where((a, i) => OpenFlags.Contains(a) && !(i == 2 && args[1] == "--none")).Any();
        if (opening) return await OpenPullRequestAsync(args, ct);

        if (args.Length > 3) return Usage.Refuse(cli.Say, "pr takes one issue key and one url", PrUsage);

        var key = args[0];

        // The one form with a third argument: the declaration, and its reason.
        // A refusal from the server (a branch or a pull request already
        // exists) is a HatchException, which the program prints and exits 1 on.
        if (args.Length == 3 || args[^1] == "--none")
        {
            if (args.Length != 3 || args[1] != "--none")
                return Usage.Refuse(cli.Say, "pr --none takes one issue key and one reason", PrUsage);

            var reason = args[2].Trim();
            if (reason.Length == 0)
            {
                cli.Say.Complain("hatch: --none needs a reason - say what this increment produced instead of code");
                return 1;
            }
            if (reason.Length > NoCodeRequest.MaxLength)
            {
                cli.Say.Complain($"hatch: the reason is {reason.Length} characters; the limit is {NoCodeRequest.MaxLength}");
                return 1;
            }

            var declared = await cli.Board.SetNoCodeAsync(key, reason, ct);
            cli.Say.Line($"{declared?.Key ?? key}: finished with no code - {declared?.NoCode ?? reason}");
            return 0;
        }

        // No second argument is a read. Distinguished by the count rather than
        // by the value, so that an empty one is the mistake below and not a
        // silent clear.
        if (args.Length == 1)
        {
            var issue = await cli.Board.IssueAsync(key, ct);
            if (issue?.PullRequestUrl is not { Length: > 0 } found)
            {
                if (issue?.NoCode is { Length: > 0 } declaration)
                {
                    cli.Say.Line($"{key}: finished with no code - {declaration}");
                    return 0;
                }

                cli.Say.Complain($"hatch: {key} points at no pull request");
                return 2;
            }

            cli.Say.Line(found);
            return 0;
        }

        // "" is what the API reads as the clear, and an empty argument at a
        // prompt is easy to pass by accident and impossible to see afterwards.
        // So the clear is spelled out loud and an empty string is refused.
        var url = args[1];
        if (url == "--clear")
        {
            url = "";
        }
        else if (url.Length == 0)
        {
            cli.Say.Complain($"hatch: give a url, or --clear to take {key} off the one it has");
            return 1;
        }

        await RecordPullRequestAsync(key, url, Directory.GetCurrentDirectory(), ct);
        return 0;
    }

    /// <summary>
    /// Records a url as the issue's pull request - or clears it, for an empty one - and prints the
    /// result. Recording also writes the envelope, in the forge of <paramref name="root"/>.
    /// </summary>
    private async Task RecordPullRequestAsync(string key, string url, string root, CancellationToken ct)
    {
        var patched = await cli.Board.PatchAsync(key, new IssuePatchRequest(
            Title: null, Description: null, Type: null, StatusId: null, ParentKey: null,
            ReadyAt: null, DueAt: null, PullRequestUrl: url, ProjectId: null, MoveDescendants: null), ct);

        cli.Say.Line(patched?.PullRequestUrl is { Length: > 0 } now
            ? now
            : $"{patched?.Key ?? key} points at no pull request");

        if (patched?.PullRequestUrl is { Length: > 0 } recorded) await WriteEnvelopeAsync(key, recorded, patched, root, ct);
    }

    private static readonly string[] OpenFlags = ["--title", "--body-file", "--repo"];

    /// <summary>
    /// <c>hatch pr KEY --title T --body-file F</c>: opens the pull request from the branch checked out
    /// here and records it, or - where the forge cannot - stores it on the ticket, waiting, and
    /// still exits 0, since the session carries on either way.
    /// </summary>
    private async Task<int> OpenPullRequestAsync(string[] args, CancellationToken ct)
    {
        var positional = new List<string>();
        string? title = null, bodyFile = null, repo = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (!OpenFlags.Contains(args[i])) { positional.Add(args[i]); continue; }

            if (i + 1 >= args.Length) return Usage.Refuse(cli.Say, $"pr {args[i]} takes a value", PrUsage);
            var flag = args[i];
            var value = args[++i];
            switch (flag)
            {
                case "--title": title = value; break;
                case "--body-file": bodyFile = value; break;
                default: repo = value; break;
            }
        }

        if (positional.Count != 1)
            return Usage.Refuse(cli.Say, "pr --title and --body-file take the issue key alone, not a url, --clear or --none", PrUsage);
        if (title is null) return Usage.Refuse(cli.Say, "pr --body-file needs a --title", PrUsage);
        if (bodyFile is null) return Usage.Refuse(cli.Say, "pr --title needs a --body-file, or - for standard input", PrUsage);

        var key = positional[0];
        var root = repo ?? Directory.GetCurrentDirectory();

        var issue = await cli.Board.IssueAsync(key, ct);
        if (issue is null)
        {
            cli.Say.Complain($"hatch: {key} is not an issue here");
            return 1;
        }

        if (issue.PullRequestUrl is { Length: > 0 } recorded)
        {
            cli.Say.Complain($"hatch: {key} already points at {recorded} - hatch pr {key} --clear first");
            return 1;
        }

        var project = (await cli.Board.ProjectsAsync(ct)).FirstOrDefault(p => p.Key == issue.ProjectKey);
        if (project?.Landing == Landings.Trunk)
        {
            cli.Say.Complain($"hatch: This project lands on the trunk, so there is no pull request to open for {key}.");
            return 1;
        }

        if (issue.Type == "task" && issue.OnePr)
        {
            var story = await StoryOfAsync(issue, ct);
            cli.Say.Complain(
                $"hatch: {key} is on {story}'s branch, which carries every task's work, and one pull request - "
                + "titled with the story's key, not this ticket's - is opened for it once its tasks are all pushed. "
                + $"Do not open one for {key}.");
            return 1;
        }

        title = title.Trim();
        if (!title.StartsWith(key + " ", StringComparison.Ordinal) || title[(key.Length + 1)..].Trim().Length == 0)
        {
            cli.Say.Complain($"hatch: the title starts with the key, a space and then the subject - \"{key} Area: what changed\"");
            return 1;
        }
        if (title.Length > WaitingPullRequestRequest.MaxTitleLength)
        {
            cli.Say.Complain($"hatch: the title is {title.Length} characters; the limit is {WaitingPullRequestRequest.MaxTitleLength}");
            return 1;
        }

        string body;
        try
        {
            body = bodyFile == "-" ? cli.In.ReadAll() : await File.ReadAllTextAsync(bodyFile, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            cli.Say.Complain($"hatch: the body could not be read - {e.Message}");
            return 1;
        }

        var link = $"[{key}]({cli.Board.Client.Origin}/issues/{key})";
        var first = body.Split('\n', 2)[0].TrimEnd('\r');
        if (first != link) body = $"{link}\n\n{body}";
        if (body.Length > PullRequestEnvelopeWriter.GitHubBodyLimit)
        {
            cli.Say.Complain($"hatch: the body is {body.Length} characters; the limit is {PullRequestEnvelopeWriter.GitHubBodyLimit}");
            return 1;
        }

        var workspace = new Workspace(root, null, cli.Say.Line, cli.Say.Complain);
        if (Checkouts.Origin(root) is not { Length: > 0 } remote)
        {
            cli.Say.Complain($"hatch: {root} - has no origin remote, so there is nowhere to open a pull request");
            return 1;
        }
        if (workspace.BaseBranch() is not { Length: > 0 } trunk)
        {
            cli.Say.Complain("hatch: cannot tell which branch is the trunk here - name it in HATCH_BASE_BRANCH");
            return 1;
        }
        if (workspace.CurrentBranch() is not { Length: > 0 } branch)
        {
            cli.Say.Complain("hatch: HEAD is detached, so there is no branch to open a pull request from");
            return 1;
        }
        if (branch == trunk)
        {
            cli.Say.Complain($"hatch: this is {trunk}, the trunk - a pull request is opened from the branch the work is on");
            return 1;
        }
        if (workspace.Head() is not { Length: > 0 } sha)
        {
            cli.Say.Complain("hatch: nothing is committed here");
            return 1;
        }

        workspace.Fetch();
        if (workspace.OriginBranchSha(branch) != sha)
        {
            cli.Say.Complain($"hatch: push {branch} first - origin does not hold it at {sha[..7]}");
            return 1;
        }

        var opened = await cli.Forge(root, null).OpenPullRequestAsync(branch, trunk, title, body, ct);
        if (opened.Url is { Length: > 0 } url)
        {
            await RecordPullRequestAsync(key, url, root, ct);
            return 0;
        }

        var why = opened.Why?.Trim() is { Length: > 0 } said ? said : "the pull request could not be opened";
        if (why.Length > WaitingPullRequestRequest.MaxWhyLength) why = why[..WaitingPullRequestRequest.MaxWhyLength];

        await cli.Board.PutWaitingPullRequestAsync(key, new WaitingPullRequestRequest(title, body, branch, sha, remote, why), ct);
        cli.Say.Line($"{key}: the pull request is written and waits for a runner that can open it ({why})");
        return 0;
    }

    /// <summary>The nearest story or bug above a task, by its key; the parent's, or a plain word, where the chain runs out.</summary>
    private async Task<string> StoryOfAsync(IssueDto task, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { task.Key };
        var at = task;
        while (at.ParentKey is { Length: > 0 } parent && seen.Add(parent) && seen.Count <= MaxChain)
        {
            var above = await cli.Board.IssueAsync(parent, ct);
            if (above is null) return parent;
            if (above.Type is "story" or "bug") return above.Key;
            at = above;
        }

        return task.ParentKey is { Length: > 0 } direct ? direct : "its story";
    }

    /// <summary>The most parents one envelope's chain climbs - a backstop to the cycle guard, far deeper than any tree.</summary>
    private const int MaxChain = PullRequestEnvelopes.MaxChain;

    /// <summary>
    /// Writes the ticket's chain into the pull request's body, for a board that receives the pull
    /// request. The record has already been made, so a failure here costs one line and nothing else.
    /// </summary>
    private async Task WriteEnvelopeAsync(string key, string url, IssueDto own, string root, CancellationToken ct)
    {
        string? why;
        try
        {
            why = await TryWriteEnvelopeAsync(url, own, root, ct);
        }
        catch (HatchException e)
        {
            why = e.Message;
        }

        if (why is not null)
            cli.Say.Complain($"hatch: {key} - its pull request's body was not updated with the envelope - {why}");
    }

    /// <summary>The reason the envelope was not written, or null where it was - or where it was already there.</summary>
    private async Task<string?> TryWriteEnvelopeAsync(string url, IssueDto own, string root, CancellationToken ct) =>
        await PullRequestEnvelopes.TryWriteAsync(cli.Board, cli.Forge(root, null), url, own, ct);

    /// <summary>
    /// Records that an issue's work reached the trunk, in this checkout's
    /// origin remote, at a sha confirmed to be on it before anything is sent.
    /// </summary>
    public async Task<int> LandedAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, LandedUsage);

        var positional = new List<string>();
        string? repo = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--repo")
            {
                if (i + 1 >= args.Length) return Usage.Refuse(cli.Say, "landed --repo takes a path", LandedUsage);
                repo = args[++i];
            }
            else positional.Add(args[i]);
        }
        if (positional.Count is 0 or > 2) return Usage.Refuse(cli.Say, "landed takes one issue key and an optional sha", LandedUsage);

        var key = positional[0];
        var sha = positional.Count == 2 ? positional[1] : "HEAD";
        var root = repo ?? Directory.GetCurrentDirectory();

        var workspace = new Workspace(root, null, cli.Say.Line, cli.Say.Complain);
        if (Checkouts.Origin(root) is not { Length: > 0 } remote)
        {
            cli.Say.Complain($"hatch: {root} - has no origin remote, so a project's binding could never match it");
            return 1;
        }

        if (workspace.BaseBranch() is not { Length: > 0 } trunk)
        {
            cli.Say.Complain("hatch: cannot tell which branch is the trunk here - name it in HATCH_BASE_BRANCH");
            return 1;
        }

        var (full, onTrunk) = workspace.ResolveOnTrunk(sha, trunk);
        if (full is null)
        {
            cli.Say.Complain($"hatch: {sha} does not resolve to a commit here");
            return 1;
        }
        if (!onTrunk)
        {
            cli.Say.Complain($"hatch: {sha} is not on {trunk} here - land it first");
            return 1;
        }

        await cli.Board.LandedAsync(key, new LandingWriteRequest(remote, full, trunk, ContainedBy: null, Runner: null), ct);
        cli.Say.Line($"{key}: landed on {trunk} at {full[..7]}");
        return 0;
    }

    /// <summary>
    /// Says a marked issue's design is done. The board answers the same on a
    /// second call and writes nothing; a refusal prints the board's sentence.
    /// </summary>
    public async Task<int> DesignedAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, DesignedUsage);
        if (args.Length != 1 || args[0].StartsWith('-'))
            return Usage.Refuse(cli.Say, "designed takes one issue key", DesignedUsage);

        var key = args[0];
        try
        {
            await cli.Board.DesignedAsync(key, ct);
        }
        catch (HatchException e)
        {
            cli.Say.Complain(e.Message);
            return 1;
        }

        cli.Say.Line($"{key}: designed");
        return 0;
    }
}
