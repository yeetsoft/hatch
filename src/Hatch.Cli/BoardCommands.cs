namespace Hatch.Cli;

/// <summary>
/// The three reads of the board itself: what the columns hold, what is at the
/// top of one, and what a dispatch pass would look at.
/// </summary>
public sealed class BoardCommands(Cli cli)
{
    public static readonly string[] BoardUsage =
    [
        "usage: hatch board",
        "",
        "  The columns, and how many cards in each. A live column counts without",
        "  its parked cards (paused by their own level, an ancestor's or their",
        "  project's); one \"Parking Lot:\" line follows the columns, by column, and",
        "  is left out when nothing is parked. A done or deferred column keeps its",
        "  paused cards and its \"(n paused)\" marks.",
        "  Then how full each WIP slice is, where a limit is set.",
    ];

    public static readonly string[] NextUsage =
    [
        "usage: hatch next [<column>]",
        "",
        "  The top workable card of a column, \"todo\" by default. A column is found",
        "  by its name on the letters and digits alone, so \"todo\" reaches \"To Do\".",
        "  Cards whose ready date has not arrived are folded past, as the board",
        "  folds them.",
    ];

    public static readonly string[] QueueUsage =
    [
        "usage: hatch queue [--mine] [<ancestor key>]",
        "",
        "  Every issue a dispatch pass would look at, in the order it looks, each",
        "  with the reason it would be folded past - or the transition it is clear",
        "  for. It spawns nothing and writes nothing.",
        "",
        "  --mine   what a --mine pass would take - only the caller's own tickets.",
        "           Everything else is folded, naming whose it is: \"assigned to Ada,",
        "           not to you\", or \"assigned to nobody - a --mine pass takes only",
        "           your own\"",
        "",
        "  A row marked \"!!\" is emergency and a row marked \"! \" is expedited:",
        "  somebody said this one first, and the pass considers every emergency",
        "  row before every expedited row before anything else, whatever column",
        "  each sits in. A row marked \"- \" is low: the pass considers it after",
        "  every normal row. A row marked \"~ \" is economy: the pass considers",
        "  it last, after every other row.",
        "",
        "  A row marked \"-p\" sits in a low project: the pass considers it after",
        "  every normal project's rows, whatever level the ticket itself is.",
        "",
        "  A row marked \"||\" is paused: a person set it aside, and nothing picks",
        "  it up until they set it back.",
        "",
        "  A row marked \"(express, no session)\", \"(parent pulled, no session)\",",
        "  \"(epic, no session)\", \"(under <epic>, no session)\" or \"(pre-approved,",
        "  no session)\" is a hop: the loop carries it on itself with no session,",
        "  rather than spawning one.",
        "",
        "  A row that ends \"(only <runner> can take this)\" has one live runner",
        "  that can take its next step, and no other. A row that ends \"(no live",
        "  runner can take this: <runner>: <reason>; ...)\" has none, and says",
        "  what rules each live runner out. A row with two or more says nothing.",
        "",
        "  The queue opens with one line per distinct thing no live runner",
        "  offers or has, among the issues it prints - a server too old to",
        "  say so prints nothing extra.",
        "",
        "  Without --mine or an ancestor, one line per project whose feed is on",
        "  then says where it stands - the ideas waiting against its floor, how",
        "  many of them are pitches waiting under Proposals, and what the",
        "  feed will do about it. A project with its feed off prints none, and a",
        "  server too old to say so prints nothing extra.",
        "",
        "  Run inside a checkout of a bound repository, and without --mine or an",
        "  ancestor, it then lists each open pull request there that no issue",
        "  records and that the project's driver would pass over rather than file",
        "  as an issue in review, and why - too young, a draft, a fork, from a",
        "  branch named for an issue, into another base, or by an author who is",
        "  not a member, owner or collaborator. A forge it cannot read prints",
        "  nothing.",
    ];

    /// <summary>
    /// Every column, and how many cards are on it.
    ///
    /// <para>The board's own columns first, in board order, then any deferred
    /// ones. The board page cannot draw a deferred column at all - it is a
    /// drop target, and nothing may be dropped into a siding - but a printed
    /// count is not a drop target, and a shelf holding nine tickets is worth
    /// one line rather than silence.</para>
    /// </summary>
    public async Task<int> BoardAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, BoardUsage);
        if (args.Length > 0) return Usage.Refuse(cli.Say, "board takes nothing", BoardUsage);
        if (await NoScope.SaidAsync(cli, ct)) return 0;

        var board = await cli.Board.BoardAsync(ct);
        if (board is null) return 1;

        var columns = board.Statuses
            .OrderBy(s => s.IsDeferred)
            .ToList();

        var levels = await cli.Board.ProjectLevelsAsync(ct);

        // Parked: paused by its own level, an ancestor's, or its project's, and
        // standing in a live column. A ticket paused twice is counted once.
        bool Parked(IssueCardDto i) =>
            i.Priority == PriorityLevels.PausedName
            || i.ProjectPriority == ProjectPriorities.Paused
            || levels.GetValueOrDefault(i.ProjectKey) == ProjectPriorities.Paused;

        var lot = new List<(string Name, int Count)>();

        foreach (var status in columns)
        {
            var terminal = status.IsDeferred ? " (deferred)" : status.IsTerminal ? " (terminal)" : "";
            var column = board.Issues.Where(i => i.StatusId == status.Id).ToList();
            if (!status.IsDeferred && !status.IsTerminal)
            {
                var parked = column.Count(Parked);
                if (parked > 0) lot.Add((status.Name, parked));
                column = column.Where(i => !Parked(i)).ToList();
            }

            // What this command draws is a count, so this is where the levels
            // off normal are marked: how many of the column are going first,
            // most severe first, and how many are going last. Said only where
            // there are any, because a stock board has none and "(0
            // expedited)" on every row would be five lines of nothing.
            var urgent = column.Count(i => i.Priority == PriorityLevels.EmergencyName);
            var emergency = urgent > 0 ? $"  ({urgent} emergency)" : "";

            var hurried = column.Count(i => i.Priority == PriorityLevels.ExpeditedName);
            var first = hurried > 0 ? $"  ({hurried} expedited)" : "";

            var unhurried = column.Count(i => i.Priority == PriorityLevels.LowName);
            var low = unhurried > 0 ? $"  ({unhurried} low)" : "";

            var thrifty = column.Count(i => i.Priority == PriorityLevels.EconomyName);
            var economy = thrifty > 0 ? $"  ({thrifty} economy)" : "";

            var asideCount = column.Count(i => i.Priority == PriorityLevels.PausedName);
            var aside = asideCount > 0 ? $"  ({asideCount} paused)" : "";

            var express = column.Count(i => i.PreApproval == PreApprovalLevels.ExpressName);
            var carried = express > 0 ? $"  ({express} express)" : "";

            var approved = column.Count(i => i.PreApproval == PreApprovalLevels.PreApprovedName);
            var preapproved = approved > 0 ? $"  ({approved} pre-approved)" : "";

            // The same two off-normal levels for the project a card sits in,
            // which the card carries only as a key.
            var inExpedited = column.Count(i => levels.GetValueOrDefault(i.ProjectKey) == ProjectPriorities.Expedited);
            var hurriedProjects = inExpedited > 0 ? $"  ({inExpedited} in expedited projects)" : "";

            var inLow = column.Count(i => levels.GetValueOrDefault(i.ProjectKey) == ProjectPriorities.Low);
            var lowProjects = inLow > 0 ? $"  ({inLow} in low projects)" : "";

            var inPaused = column.Count(i => levels.GetValueOrDefault(i.ProjectKey) == ProjectPriorities.Paused);
            var pausedProjects = inPaused > 0 ? $"  ({inPaused} in paused projects)" : "";

            cli.Say.Line($"{status.Name}{terminal}: {column.Count}{emergency}{first}{low}{economy}{aside}{hurriedProjects}{lowProjects}{pausedProjects}{carried}{preapproved}");
        }

        if (lot.Count > 0)
        {
            cli.Say.Line($"Parking Lot: {lot.Sum(l => l.Count)} parked - {string.Join(", ", lot.Select(l => $"{l.Name} {l.Count}"))}");
        }

        if (board.Wip is { } wip)
        {
            foreach (var line in WipLines(board, wip)) cli.Say.Line(line);
        }

        return 0;
    }

    /// <summary>
    /// One line per slice with a limit, in the same order the browser's band
    /// says the parts (HA-91): the count, then, in one pair of parentheses, how a
    /// multiple of runners was reached and how much of the count is only claimed
    /// and not yet in, then which columns, then whether it is full or over. A
    /// slice with no limit prints nothing, and a board where no slice has a
    /// limit prints no WIP line at all. Where work is exempt, the line ends in
    /// the count (" · 8 exempt") and the issues follow it, one indented line
    /// each with its key and why; the list can be shorter than the count. After them, one line per project at or
    /// over its decisions limit, naming what it owes; a project under its limit
    /// prints nothing.
    /// </summary>
    public static IReadOnlyList<string> WipLines(BoardDto board, WipDto wip)
    {
        var names = string.Join(", ", board.Statuses
            .Where(s => wip.StatusIds.Contains(s.Id))
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => s.Name));

        var lines = wip.Slices
            .Where(s => s.Limit is not null)
            .SelectMany(slice =>
            {
                var limit = slice.Limit!.Value;
                // The asides share one pair of parentheses: how a multiple was reached, then the claim.
                var asides = new List<string>();
                if (slice.PerRunner is { } multiple && slice.Runners is { } runners)
                    asides.Add($"{multiple} × {runners} {(runners == 1 ? "runner" : "runners")}");
                if (slice.ClaimedInbound > 0)
                    asides.Add($"{slice.ClaimedInbound} claimed on the way in");
                var claimed = asides.Count > 0 ? $" ({string.Join(", ", asides)})" : "";
                var state = slice.Load > limit ? " - over the limit" : slice.Load == limit ? " - full" : "";
                var parked = slice.Parked > 0 ? $" · {slice.Parked} exempt" : "";
                var line = $"WIP: {slice.Load} of {limit} {TypeWords.Slice(slice.Types)}{claimed} across {names}{state}{parked}";
                return (slice.ParkedIssues ?? []).Select(p => $"  {p.Key}  {p.Why}").Prepend(line);
            })
            .ToList();

        foreach (var project in wip.Projects ?? [])
        {
            if (project.Owed < project.Limit) continue;

            var asks = new List<string>();
            if (project.Questions.Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } questions)
                asks.Add($"answer {string.Join(", ", questions)}");
            if (project.PullRequests.Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } pullRequests)
                asks.Add($"approve {string.Join(", ", pullRequests)}");

            lines.Add($"DECISIONS: {project.ProjectKey} owes {project.Owed} of {project.Limit}"
                + (asks.Count > 0 ? $" - {string.Join("; ", asks)}" : ""));
        }

        return lines;
    }

    /// <summary>
    /// The top workable card of a column.
    /// </summary>
    /// <remarks>
    /// The board arrives ordered by (status, priority desc, rank, id), so "the
    /// top card" is the first survivor of the filter and no sorting happens
    /// here - which is also how an emergency or expedited card comes back from
    /// this without a line of code about it. A client with its own opinion
    /// about which ticket is next is the drift the server's ordering exists to
    /// rule out.
    /// </remarks>
    public async Task<int> NextAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, NextUsage);
        if (args.Length > 1) return Usage.Refuse(cli.Say, "next takes one column", NextUsage);

        var want = args.Length == 1 ? args[0] : "todo";
        if (await NoScope.SaidAsync(cli, ct)) return 0;

        var board = await cli.Board.BoardAsync(ct);
        if (board is null) return 1;

        if (Columns.Find(board.Statuses, want) is not { } column)
        {
            cli.Say.Complain($"hatch: {Columns.Missing(board.Statuses, want)}");
            return 1;
        }

        var levels = await cli.Board.ProjectLevelsAsync(ct);

        var card = board.Issues.FirstOrDefault(i =>
            i.StatusId == column.Id && Columns.Ready(i.ReadyAt, cli.Now) && i.Priority != PriorityLevels.PausedName
            && levels.GetValueOrDefault(i.ProjectKey) != ProjectPriorities.Paused);
        if (card is null)
        {
            cli.Say.Complain($"hatch: nothing workable in \"{want}\"");
            return 2;
        }

        var due = card.DueAt is { Length: > 0 } by ? $"  (due {by})" : "";
        var first = card.Priority switch
        {
            PriorityLevels.EmergencyName => "  (emergency)",
            PriorityLevels.ExpeditedName => "  (expedited)",
            PriorityLevels.LowName => "  (low)",
            PriorityLevels.EconomyName => "  (economy)",
            _ => "",
        };
        var inProject = levels.GetValueOrDefault(card.ProjectKey) switch
        {
            ProjectPriorities.Expedited => "  (project expedited)",
            ProjectPriorities.Low => "  (project low)",
            _ => "",
        };
        var carried = card.PreApproval switch
        {
            PreApprovalLevels.ExpressName => "  (express)",
            PreApprovalLevels.PreApprovedName => "  (pre-approved)",
            _ => "",
        };
        cli.Say.Line($"{card.Key}  [{card.Type}]  {card.Title}{first}{inProject}{carried}{due}");
        return 0;
    }

    /// <summary>
    /// Everything a pass would look at, and what it would decide about each.
    /// </summary>
    /// <remarks>
    /// <para><c>next</c> and <c>work</c> fold past what they cannot do in
    /// silence, which is right when somebody is watching - "nothing to do" is
    /// the useful answer. Nobody is watching an unattended loop, and then the
    /// reasons are the whole point: a column and type nobody has written a
    /// playbook for reads as a finished board from the outside, and this is
    /// where it stops reading that way.</para>
    ///
    /// <para>The order is the dispatcher's, and nothing here re-sorts it. A
    /// card's line is its place on the board.</para>
    /// </remarks>
    public async Task<int> QueueAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, QueueUsage);

        string? under = null;
        var mine = false;
        foreach (var arg in args)
        {
            if (arg == "--mine") mine = true;
            else if (under is null && !arg.StartsWith('-')) under = arg;
            else return Usage.Refuse(cli.Say, "queue takes [--mine] and one ancestor key", QueueUsage);
        }

        if (await NoScope.SaidAsync(cli, ct)) return 0;

        var queue = await cli.Board.QueueAsync(cli.Checkouts, under, cli.OffsetMinutes, ct, cli.Clones, mine, cli.RunnerName, takers: true, descriptions: false);

        // Best-effort, as Idle.cs reads it: the rows below are the answer this
        // command exists to give, and a line that did not arrive must not turn
        // a printed queue into an error. It leads them because a project no
        // live runner can build for is the thing to know before reading what
        // else is queued.
        AttentionDto? attention = null;
        try
        {
            attention = await cli.Board.AttentionAsync(ct);
        }
        catch (HatchException)
        {
        }

        var narrowed = mine || under is { Length: > 0 };
        if (attention?.WaitingOnARunner is { Count: > 0 } waiting)
        {
            if (narrowed)
            {
                var shown = queue.Select(q => q.Issue.Key).ToHashSet();
                waiting = waiting.Where(w => shown.Contains(w.Key)).ToList();
            }

            if (waiting.Count > 0) cli.Say.Lines(Waiting(waiting));
        }

        // Where each project's feed and screening stand, whole-board only: a
        // --mine or an ancestor-key queue is about some tickets, not about a
        // project's feed or screening. Best-effort like the attention read
        // above - the rows are the answer, and an older server with no such
        // route must not spoil them.
        if (!narrowed)
        {
            try
            {
                foreach (var standing in await cli.Board.FeedStandingsAsync(ct) ?? [])
                    if (standing.Floor is not null) cli.Say.Line(standing.Sentence);
            }
            catch (HatchException)
            {
            }

            try
            {
                foreach (var standing in await cli.Board.ScreeningStandingsAsync(ct) ?? [])
                    if (standing.Unread > 0) cli.Say.Line(standing.Sentence);
            }
            catch (HatchException)
            {
            }
        }

        // An empty board is a sentence and not a blank line: "there is nothing"
        // and "something went wrong and printed nothing" look identical
        // otherwise, which is the one thing a run nobody watched cannot afford
        // to be unsure about.
        if (queue.Count == 0)
        {
            cli.Say.Line(mine
                ? under is { Length: > 0 }
                    ? $"hatch: nothing of yours under {under} is on the dispatcher's path"
                    : "hatch: nothing of yours is on the dispatcher's path"
                : under is { Length: > 0 }
                    ? $"hatch: nothing under {under} is on the dispatcher's path"
                    : "hatch: nothing on the board is on the dispatcher's path");
            return await SayPassedOverAsync(narrowed, ct);
        }

        foreach (var line in Draw(queue)) cli.Say.Line(line);

        return await SayPassedOverAsync(narrowed, ct);
    }

    /// <summary>
    /// After the board's rows: each open pull request in the checkout's repository that the runner driving
    /// its project would pass over rather than file, and why. Said for the whole board only - an outside pull
    /// request belongs to nobody's tickets and to no epic, so <c>--mine</c> and an ancestor narrow it away.
    /// </summary>
    private async Task<int> SayPassedOverAsync(bool narrowed, CancellationToken ct)
    {
        if (narrowed) return 0;

        foreach (var line in await OutsidePullRequests.PassedOverAsync(cli, ct)) cli.Say.Line(line);
        return 0;
    }

    /// <summary>
    /// One line per distinct <see cref="WaitingOnARunnerDto.Missing"/> sentence,
    /// commonest first and then alphabetically - <see cref="Digest.Of"/>'s own
    /// order, over a different field.
    /// </summary>
    public static IReadOnlyList<string> Waiting(IReadOnlyList<WaitingOnARunnerDto> waiting)
    {
        var groups = waiting
            .GroupBy(w => w.Missing)
            .Select(g => (Count: g.Count(), Missing: g.Key))
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Missing, StringComparer.Ordinal)
            .ToList();

        return groups.Select(g => WaitingLine(g.Count, g.Missing)).ToList();
    }

    private const string NoLiveRunnerPrefix = "no live runner ";

    private static string WaitingLine(int n, string missing)
    {
        var noun = n == 1 ? "issue" : "issues";
        var verb = n == 1 ? "waits" : "wait";

        return missing.StartsWith(NoLiveRunnerPrefix, StringComparison.Ordinal) && !missing.Contains("; ")
            ? $"{n} {noun} {verb} for a runner that {missing[NoLiveRunnerPrefix.Length..]}"
            : $"{n} {noun} {verb}: {missing}";
    }

    /// <summary>
    /// The rows, padded to the widest value in the answer rather than to a
    /// guessed width - status names are rows the operator renames.
    /// </summary>
    /// <remarks>
    /// The <c>!!</c> or <c>! </c> in front of an emergency or expedited row is
    /// the same idea one step further, and distinct from the singular
    /// <c>!</c> the expedited-only board used - both two characters, so column
    /// alignment is unaffected. <c>- </c> marks a low row the same way, one
    /// step the other side of normal, <c>~ </c> marks an economy row further
    /// still, and <c>||</c> marks a paused one. The column appears only when
    /// the answer holds one, so a board with nothing off normal prints
    /// exactly what it printed before, and a queue whose order has been
    /// reordered by somebody says which rows did it.
    ///
    /// <para>A conflict dispatch starts and ends in the same column, so an arrow
    /// to it would read <c>In Review  -&gt; In Review</c>. It says what it is
    /// instead: <c>In Review  resolving conflicts with main</c>. So does a build
    /// dispatch: <c>In Review  fixing its failing build (api, CI)</c>.</para>
    ///
    /// <para>Whichever of those a row says, it ends with <see cref="TakersWords"/>
    /// when the board named who could take it - and only then, so a row two or
    /// more runners could take prints exactly what it always did.</para>
    ///
    /// <para>A merge-column row the board says the merge train is not acting on
    /// from here ends with <c>(merge train: …)</c> and the board's reason - no
    /// checkout, not driven, or the merged route's refusal.</para>
    /// </remarks>
    public static IReadOnlyList<string> Draw(IReadOnlyList<QueueEntryDto> queue)
    {
        var keyWidth = queue.Max(q => q.Issue.Key.Length);
        var typeWidth = queue.Max(q => q.Issue.Type.Length) + 2;
        var columnWidth = queue.Max(q => q.FromStatus.Name.Length);
        var anyFirst = queue.Any(q => q.Issue.Priority != PriorityLevels.NormalName
            || q.ProjectPriority is ProjectPriorities.Expedited or ProjectPriorities.Low or ProjectPriorities.Paused);

        return queue.Select(q =>
            {
                // A marked issue whose design is done takes its ordinary row,
                // and says so after the move it would make.
                var designed = q.Design == DesignStages.Designed ? " (designed)" : "";
                var words = q.Blocked is { Length: > 0 } why
                    ? why
                    : q.Issue.SplitWaiting is { Length: > 0 } split ? split
                    : q.Kind == WorkKinds.Change && q.Changing is { Length: > 0 } changing ? changing
                    : q.Kind == WorkKinds.Answer && q.Answering is { Length: > 0 } answering ? answering
                    : q.Design == DesignStages.Designing ? $"designs it first, then stays in \"{q.FromStatus.Name}\""
                    : q.ClearNote is { Length: > 0 } note
                    ? $"clear for {q.FromStatus.Name} -> {q.ToStatus?.Name ?? "?"} - {note}"
                    : q.Kind == WorkKinds.Conflicts ? Conflicts.Words(q.Issue)
                    : q.Kind == WorkKinds.Build ? Builds.Words(q.Issue)
                    : q.Hop ? $"-> {q.ToStatus?.Name ?? "?"}  ({Picker.HopReason(q.HopKind, q.HopUnder)}){designed}"
                    : $"-> {q.ToStatus?.Name ?? "?"}{designed}";
                var taken = TakersWords(q);

                return (anyFirst
                        ? Marker(q)
                        : "")
                    + q.Issue.Key.PadRight(keyWidth) + "  "
                    + $"[{q.Issue.Type}]".PadRight(typeWidth) + "  "
                    + q.FromStatus.Name.PadRight(columnWidth) + "  "
                    + words
                    + (taken.Length > 0 ? $"  ({taken})" : "")
                    + (q.TrainNote is { Length: > 0 } train ? $"  (merge train: {train})" : "");
            })
            .ToList();
    }

    /// <summary>
    /// The two characters that open a row, most to least specific, as the
    /// dispatcher folds it: a paused project <c>|p</c> beats everything, since
    /// the walk sets its rows aside before it looks at their own level; then
    /// an emergency, a paused issue, an expedited project <c>!p</c>, a low
    /// project <c>-p</c>, and otherwise the issue's own level.
    /// </summary>
    private static string Marker(QueueEntryDto q) =>
        q.ProjectPriority == ProjectPriorities.Paused ? "|p"
        : q.Issue.Priority == PriorityLevels.EmergencyName ? "!!"
        : q.Issue.Priority == PriorityLevels.PausedName ? "||"
        : q.ProjectPriority == ProjectPriorities.Expedited ? "!p"
        : q.ProjectPriority == ProjectPriorities.Low ? "-p"
        : q.Issue.Priority switch
        {
            PriorityLevels.ExpeditedName => "! ",
            PriorityLevels.LowName => "- ",
            PriorityLevels.EconomyName => "~ ",
            _ => "  ",
        };

    /// <summary>
    /// What a row says about who could take its next step: nothing when the
    /// board did not say or two or more live runners could, the one runner's
    /// name when only one could, and what rules each live runner out when none
    /// could. A none with no reasons to name stays silent too - there is nothing
    /// to print after it.
    /// </summary>
    public static string TakersWords(QueueEntryDto q) =>
        q.Takers is { Count: 1 } one ? $"only {one[0]} can take this"
        : q.Takers is { Count: 0 } && q.Untaken is { Count: > 0 } ruled
            ? "no live runner can take this: " + string.Join("; ", ruled.Select(r => $"{r.Runner}: {r.Reason}"))
        : "";
}
