using System.Text.Json;
using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>board</c>, <c>next</c> and <c>queue</c> - the three reads of the board
/// itself, and the two rules they share: a column is found by its name on the
/// letters and digits alone, and a card whose ready date has not arrived is
/// folded past.
/// </summary>
public sealed class BoardCommandsTests
{
    private static BoardDto ABoard(params IssueCardDto[] cards) =>
        new(
            [
                Fixtures.Status(1, "Backlog"),
                Fixtures.Status(2, "To Do"),
                Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "Done", terminal: true),
            ],
            cards);

    private static IssueCardDto Card(
        string key, int statusId, string type = "task", string? readyAt = null, string? dueAt = null,
        bool expedited = false, bool express = false, string? priority = null,
        string? preApproval = null, string? preApprovalFrom = null, string project = "AER", string? projectPriority = null) =>
        new(
            key, project, type, $"{key}'s title", statusId, 1000, null, readyAt, dueAt,
            Expedited: expedited, Express: express,
            Priority: priority ?? (expedited ? PriorityLevels.ExpeditedName : PriorityLevels.NormalName),
            PreApproval: preApproval ?? (express ? PreApprovalLevels.ExpressName : PreApprovalLevels.NoneName),
            PreApprovalFrom: preApprovalFrom,
            ProjectPriority: projectPriority ?? ProjectPriorities.Normal);

    [Fact]
    public async Task The_board_is_every_column_and_what_is_on_it_with_the_terminal_one_marked()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2), Card("AER-2", 2), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            To Do: 2
            In Progress: 1
            Done (terminal): 0
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    private static WipDto WipBoard(
        int? storyLimit, int storyLoad, int storyClaimed, int? epicLimit = null, int epicLoad = 0, int epicClaimed = 0,
        int storyParked = 0, IReadOnlyList<ParkedIssueDto>? storyParkedIssues = null,
        int epicParked = 0, IReadOnlyList<ParkedIssueDto>? epicParkedIssues = null,
        int? storyPerRunner = null, int? storyRunners = null) =>
        new(
            [3, 4],
            [
                new WipSliceLoadDto(["story", "bug"], storyLimit, storyLoad, storyClaimed, storyParked, storyParkedIssues, storyPerRunner, storyRunners),
                new WipSliceLoadDto(["epic"], epicLimit, epicLoad, epicClaimed, epicParked, epicParkedIssues),
            ]);

    private static BoardDto WithWip(WipDto wip) =>
        new(
            [
                Fixtures.Status(1, "Backlog"),
                Fixtures.Status(2, "To Do"),
                Fixtures.Status(3, "In Progress", wip: true),
                Fixtures.Status(4, "In Review", wip: true),
                Fixtures.Status(5, "Done", terminal: true),
            ],
            [],
            wip);

    /// <summary>
    /// The WIP line, in each of the four wordings HA-88 names, printed after
    /// every column line and in nobody else's order: the count, then how much
    /// of it is only claimed and not yet in, then the columns, then full or over.
    /// </summary>
    [Theory]
    [InlineData(3, 5, 0, "WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review")]
    [InlineData(4, 5, 1, "WIP: 4 of 5 stories, bugs, and work tickets (1 claimed on the way in) across In Progress, In Review")]
    [InlineData(5, 5, 0, "WIP: 5 of 5 stories, bugs, and work tickets across In Progress, In Review - full")]
    [InlineData(6, 5, 0, "WIP: 6 of 5 stories, bugs, and work tickets across In Progress, In Review - over the limit")]
    public async Task TheWipLine_PrintsAfterTheColumnsInEachWording(
        int load, int limit, int claimedInbound, string line)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(limit, load, claimedInbound)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(line, h.Said.Split('\n').Last());
    }

    /// <summary>
    /// A limit held as a multiple of runners says how it was reached, in the
    /// same parentheses as the claim and ahead of it; a plain number is untouched.
    /// </summary>
    [Theory]
    [InlineData(24, 30, 0, 3, 10, "WIP: 24 of 30 stories, bugs, and work tickets (3 × 10 runners) across In Progress, In Review")]
    [InlineData(24, 30, 2, 3, 10, "WIP: 24 of 30 stories, bugs, and work tickets (3 × 10 runners, 2 claimed on the way in) across In Progress, In Review")]
    [InlineData(1, 3, 0, 3, 1, "WIP: 1 of 3 stories, bugs, and work tickets (3 × 1 runner) across In Progress, In Review")]
    [InlineData(1, 3, 0, 3, 0, "WIP: 1 of 3 stories, bugs, and work tickets (3 × 0 runners) across In Progress, In Review")]
    public async Task TheWipLine_SaysHowAMultipleOfRunnersWasReached(
        int load, int limit, int claimedInbound, int perRunner, int runners, string line)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(limit, load, claimedInbound, storyPerRunner: perRunner, storyRunners: runners)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(line, h.Said.Split('\n').Last());
    }

    /// <summary>Both slices limited: one line each, the epic slice's line naming its own types.</summary>
    [Fact]
    public async Task TwoLimitedSlices_PrintTwoLines()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(5, 3, 0, epicLimit: 2, epicLoad: 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            [
                "WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review",
                "WIP: 2 of 2 epics and work tickets with children across In Progress, In Review - full",
            ],
            h.Said.Split('\n').TakeLast(2));
    }

    private static readonly ParkedIssueDto[] TwoParked =
    [
        new("HA-7", "Seven", "held for a person"),
        new("HA-9", "Nine", "no live runner can take it"),
    ];

    /// <summary>A count with no list ends the line in the count and prints nothing after it.</summary>
    [Fact]
    public async Task ParkedCountOnly_EndsTheWipLine()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(5, 3, 0, storyParked: 8)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal("WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review · 8 exempt", h.Said.Split('\n').Last());
    }

    /// <summary>Each listed issue follows the line, indented, in the order given.</summary>
    [Fact]
    public async Task ParkedIssues_FollowTheWipLineInOrder()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(5, 3, 0, storyParked: 2, storyParkedIssues: TwoParked)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            [
                "WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review · 2 exempt",
                "  HA-7  held for a person",
                "  HA-9  no live runner can take it",
            ],
            h.Said.Split('\n').TakeLast(3));
    }

    /// <summary>The exempt count comes after the full or over wording.</summary>
    [Theory]
    [InlineData(5, "WIP: 5 of 5 stories, bugs, and work tickets across In Progress, In Review - full · 2 exempt")]
    [InlineData(6, "WIP: 6 of 5 stories, bugs, and work tickets across In Progress, In Review - over the limit · 2 exempt")]
    public async Task ParkedCount_ComesLastOnTheLine(int load, string line)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(5, load, 0, storyParked: 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(line, h.Said.Split('\n').Last());
    }

    /// <summary>A list shorter than the count is printed as it is.</summary>
    [Fact]
    public async Task AListShorterThanTheCount_IsPrintedAsItIs()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(5, 3, 0, storyParked: 8, storyParkedIssues: TwoParked.Take(1).ToArray())));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            [
                "WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review · 8 exempt",
                "  HA-7  held for a person",
            ],
            h.Said.Split('\n').TakeLast(2));
    }

    /// <summary>A slice with no limit prints no line at all, whatever it has exempt.</summary>
    [Fact]
    public async Task AnUnlimitedSliceWithParkedWork_PrintsNothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(null, 3, 0, storyParked: 2, storyParkedIssues: TwoParked)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.DoesNotContain("WIP", h.Said);
        Assert.DoesNotContain("HA-7", h.Said);
        Assert.DoesNotContain("exempt", h.Said);
    }

    /// <summary>The epic slice's exempt lines follow its own line and come before any DECISIONS line.</summary>
    [Fact]
    public async Task EpicParkedLines_FollowTheEpicLineBeforeDecisions()
    {
        using var h = new CliHarness();
        var wip = WipBoard(5, 3, 0, epicLimit: 2, epicLoad: 1, epicParked: 1,
            epicParkedIssues: [new("HA-1", "One", "every open child is exempt")])
            with { Projects = [new WipProjectDto("HA", 3, 2, ["HA-1", "HA-2", "HA-3"], [])] };
        h.Wire.Json("GET", "/api/board", WithWip(wip));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            [
                "WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review",
                "WIP: 1 of 2 epics and work tickets with children across In Progress, In Review · 1 exempt",
                "  HA-1  every open child is exempt",
                "DECISIONS: HA owes 3 of 2 - answer HA-1, HA-2, HA-3",
            ],
            h.Said.Split('\n').TakeLast(4));
    }

    /// <summary>Neither slice limited: no WIP line at all, not even a blank one.</summary>
    [Fact]
    public async Task NoLimitedSlices_PrintsNoWipLine()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WipBoard(null, 3, 0, epicLimit: null, epicLoad: 1)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.DoesNotContain("WIP", h.Said);
    }

    private static WipDto WithDecisions(params WipProjectDto[] projects) =>
        new([], [new WipSliceLoadDto(["story", "bug"], null, 0, 0), new WipSliceLoadDto(["epic"], null, 0, 0)], projects);

    /// <summary>A project at its limit says what it owes and what answers it; a repeated issue is named once.</summary>
    [Fact]
    public async Task AProjectAtItsDecisionsLimit_PrintsWhatItOwes()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WithDecisions(
            new WipProjectDto("HA", 6, 6, ["HA-12", "HA-12", "HA-30", "HA-31", "HA-32"], ["HA-40"]))));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal("DECISIONS: HA owes 6 of 6 - answer HA-12, HA-30, HA-31, HA-32; approve HA-40", h.Said.Split('\n').Last());
    }

    /// <summary>Over the limit prints the same line, with the real count.</summary>
    [Fact]
    public async Task AProjectOverItsDecisionsLimit_PrintsTheLine()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WithDecisions(new WipProjectDto("HA", 3, 2, ["HA-1", "HA-2", "HA-3"], []))));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal("DECISIONS: HA owes 3 of 2 - answer HA-1, HA-2, HA-3", h.Said.Split('\n').Last());
    }

    /// <summary>A project under its limit prints nothing, and no slice limit means no WIP line either.</summary>
    [Fact]
    public async Task AProjectUnderItsDecisionsLimit_PrintsNothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", WithWip(WithDecisions(new WipProjectDto("HA", 1, 2, ["HA-1"], []))));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.DoesNotContain("DECISIONS", h.Said);
        Assert.DoesNotContain("WIP", h.Said);
    }

    /// <summary>The slice lines come first, then one decisions line for each project at its limit, in the order served.</summary>
    [Fact]
    public async Task DecisionsLines_FollowTheSliceLines()
    {
        using var h = new CliHarness();
        var wip = WipBoard(5, 3, 0) with
        {
            Projects =
            [
                new WipProjectDto("AA", 1, 1, [], ["AA-2"]),
                new WipProjectDto("BB", 0, 4, [], []),
                new WipProjectDto("CC", 2, 2, ["CC-1", "CC-5"], []),
            ],
        };
        h.Wire.Json("GET", "/api/board", WithWip(wip));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            [
                "WIP: 3 of 5 stories, bugs, and work tickets across In Progress, In Review",
                "DECISIONS: AA owes 1 of 1 - approve AA-2",
                "DECISIONS: CC owes 2 of 2 - answer CC-1, CC-5",
            ],
            h.Said.Split('\n').TakeLast(3));
    }

    /// <summary>
    /// The whole point of matching on letters and digits: statuses are rows and
    /// the operator renames them, so "todo" has to reach a column called
    /// "To Do" without anybody editing a script.
    /// </summary>
    [Theory]
    [InlineData("todo")]
    [InlineData("To Do")]
    [InlineData("TODO")]
    [InlineData("to-do")]
    [InlineData("  to do  ")]
    public async Task A_column_is_found_by_its_letters_and_digits_however_it_is_typed(string typed)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([typed], default));
        Assert.Contains("AER-1", h.Said);
    }

    [Fact]
    public async Task Next_with_no_column_named_means_todo()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-9", 3), Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title", h.Said);
    }

    [Fact]
    public async Task A_due_date_is_printed_beside_the_card()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, dueAt: "2026-10-01")));

        await new BoardCommands(h.Cli).NextAsync([], default);
        Assert.Equal("AER-1  [task]  AER-1's title  (due 2026-10-01)", h.Said);
    }

    [Fact]
    public async Task A_column_nobody_has_is_refused_by_naming_the_ones_there_are()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard());

        Assert.Equal(1, await new BoardCommands(h.Cli).NextAsync(["nonsense"], default));
        Assert.Contains("no column called \"nonsense\"", h.Complained);
        Assert.Contains("Backlog, To Do, In Progress, Done", h.Complained);
    }

    /// <summary>
    /// Two exit codes, because they are two different answers. A column that
    /// does not exist is a mistake; a column with nothing workable in it is the
    /// board saying so, and a shell asking "is there anything" wants to tell
    /// them apart.
    /// </summary>
    [Fact]
    public async Task An_empty_column_is_two_rather_than_one()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 3)));

        Assert.Equal(2, await new BoardCommands(h.Cli).NextAsync(["todo"], default));
        Assert.Contains("nothing workable in \"todo\"", h.Complained);
    }

    /// <summary>
    /// A ready date is a question about calendar days in the reader's zone, and
    /// not about elapsed hours: an issue is workable from the start of the day
    /// it names, whatever hour it was set to.
    /// </summary>
    [Fact]
    public async Task A_card_whose_ready_date_has_not_arrived_is_folded_past()
    {
        var clock = new FrozenClock(new DateTimeOffset(2026, 9, 8, 11, 0, 0, TimeSpan.FromHours(-5)));
        using var h = new CliHarness(clock: clock);

        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, readyAt: "2026-09-09"),
            Card("AER-2", 2, readyAt: "2026-09-08"),
            Card("AER-3", 2)));

        await new BoardCommands(h.Cli).NextAsync([], default);
        Assert.Equal("AER-2  [task]  AER-2's title", h.Said);
    }

    [Fact]
    public async Task A_ready_date_that_is_today_in_the_readers_zone_is_ready_whatever_hour_it_names()
    {
        // Late in the evening, five hours behind UTC: the same instant is
        // already tomorrow in UTC, and the card is still today's here.
        var clock = new FrozenClock(new DateTimeOffset(2026, 9, 8, 22, 0, 0, TimeSpan.FromHours(-5)));
        using var h = new CliHarness(clock: clock);

        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, readyAt: "2026-09-08T23:30:00-05:00")));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Contains("AER-1", h.Said);
    }

    [Fact]
    public async Task A_dispatch_with_no_link_gets_one_from_the_origin_the_runner_reached()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", noLink: true));

        var work = await h.Board.WorkAsync([], "AER-1", null, default);

        Assert.Equal("https://hatch.example/issues/AER-1", work!.IssueUrl);
    }

    [Fact]
    public async Task A_link_the_server_wrote_is_passed_through_untouched()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", issueUrl: "https://home.example.com/issues/AER-1"));

        var work = await h.Board.WorkAsync([], "AER-1", null, default);

        Assert.Equal("https://home.example.com/issues/AER-1", work!.IssueUrl);
    }

    /// <summary>
    /// "There is nothing" and "something went wrong and printed nothing" look
    /// identical as a blank line, which is the one thing a run nobody watched
    /// cannot afford to be unsure about.
    /// </summary>
    [Fact]
    public async Task An_empty_queue_is_a_sentence_and_not_a_blank_line()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        Assert.Equal(0, await new BoardCommands(h.Cli).QueueAsync([], default));
        Assert.Equal("hatch: nothing on the board is on the dispatcher's path", h.Said);
    }

    [Fact]
    public async Task An_empty_queue_under_an_epic_says_which_epic()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync(["AER-1"], default);
        Assert.Equal("hatch: nothing under AER-1 is on the dispatcher's path", h.Said);
        Assert.Contains("ancestorKey=AER-1", h.Wire.To("GET", "/api/work/queue").Single().Query);
    }

    [Fact]
    public async Task Mine_is_sent_on_the_queue_read()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync(["--mine"], default);

        Assert.Equal("hatch: nothing of yours is on the dispatcher's path", h.Said);
        Assert.Contains("mine=true", h.Wire.To("GET", "/api/work/queue").Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_queue_read_names_the_runner_with_its_characters_escaped()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Contains("runner=test%3A%2Fcheckout", h.Wire.To("GET", "/api/work/queue").Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_runner_name_neither_read_sends_one()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));

        await h.Board.QueueAsync([], null, 0, default);
        await h.Board.NextAsync([], null, 0, default);
        await h.Board.QueueAsync([], null, 0, default, runner: "");
        await h.Board.NextAsync([], null, 0, default, runner: "");

        Assert.All(h.Wire.To("GET", "/api/work/queue"), c => Assert.DoesNotContain("runner=", c.Query, StringComparison.Ordinal));
        Assert.All(h.Wire.To("GET", "/api/work/next"), c => Assert.DoesNotContain("runner=", c.Query, StringComparison.Ordinal));
        Assert.Equal(4, h.Wire.Calls.Count(c => c.Path.StartsWith("/api/work/", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The runner can be sent a ticket marked to be split, so it says so on every read that can hand it one: the
    /// next work, a named issue and the queue. Without it the board holds the marked ticket back.
    /// </summary>
    [Fact]
    public async Task The_next_the_named_and_the_queue_reads_all_declare_splits()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/work/next", Fixtures.Work("AER-1"));
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));

        await h.Board.QueueAsync([], null, 0, default);
        await h.Board.NextAsync([], null, 0, default);
        await h.Board.WorkAsync([], "AER-1", null, default);

        Assert.Contains("splits=true", h.Wire.To("GET", "/api/work/queue").Single().Query, StringComparison.Ordinal);
        Assert.Contains("splits=true", h.Wire.To("GET", "/api/work/next").Single().Query, StringComparison.Ordinal);
        Assert.Contains("splits=true", h.Wire.To("GET", "/api/work/AER-1").Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_queue_asks_for_descriptions_unless_the_caller_says_it_has_no_use_for_them()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await h.Board.QueueAsync([], null, 0, default);
        await h.Board.QueueAsync([], null, 0, default, descriptions: false);

        var calls = h.Wire.To("GET", "/api/work/queue");
        Assert.DoesNotContain("descriptions", calls[0].Query, StringComparison.Ordinal);
        Assert.Contains("&descriptions=false", calls[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_idle_queue_read_sends_the_flag_and_a_plain_one_does_not()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await h.Board.QueueAsync([], null, 0, default, descriptions: false);
        await h.Board.QueueAsync([], null, 0, default, descriptions: false, idle: true);

        var calls = h.Wire.To("GET", "/api/work/queue");
        Assert.DoesNotContain("idle", calls[0].Query, StringComparison.Ordinal);
        Assert.Contains("&idle=true", calls[1].Query, StringComparison.Ordinal);
    }

    /// <summary>The digest and the tier walk read the stub a folded row becomes exactly as they read the whole row.</summary>
    [Fact]
    public async Task An_idle_queue_read_prints_the_same_digest_lines_as_a_full_one()
    {
        using var h = new CliHarness();
        var rows = new[]
        {
            Fixtures.Row("AER-1", "assigned to a person", projectPriority: ProjectPriorities.Expedited) with { BlockedKind = "assigned" },
            Fixtures.Row("AER-2"),
            Fixtures.Row("AER-3", "waiting on AER-1", priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-4", "assigned to a person") with { BlockedKind = "assigned" },
        };
        h.Wire.Json("GET", "/api/work/queue", rows);

        var full = await h.Board.QueueAsync([], null, 0, default, descriptions: false);
        var idle = await h.Board.QueueAsync([], null, 0, default, descriptions: false, idle: true);

        Assert.Equal(full.Select(q => q.Issue.Key), idle.Select(q => q.Issue.Key));
        Assert.Equal(Digest.Of(full), Digest.Of(idle));
        foreach (var spawned in new[] { PriorityLevels.NormalName, PriorityLevels.ExpeditedName, PriorityLevels.EmergencyName })
        foreach (var project in new string?[] { null, ProjectPriorities.Expedited })
            Assert.Equal(
                Digest.Above(full, spawned, project).Select(q => q.Issue.Key),
                Digest.Above(idle, spawned, project).Select(q => q.Issue.Key));
        Assert.Equal(
            JsonSerializer.Serialize(rows[1], Fixtures.Json),
            JsonSerializer.Serialize(idle.Single(q => q.Blocked is null), Fixtures.Json));
    }

    [Fact]
    public void A_clear_row_waiting_to_be_split_says_so()
    {
        const string waiting = "waiting to be split at: where does it come apart?";
        var marked = Fixtures.Row("AER-1");
        marked = marked with { Issue = marked.Issue with { SplitWaiting = waiting } };

        var lines = BoardCommands.Draw([marked, Fixtures.Row("AER-2")]);

        Assert.Contains(waiting, Assert.Single(lines, l => l.Contains("AER-1", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.DoesNotContain("split", Assert.Single(lines, l => l.Contains("AER-2", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public void Saving_is_the_first_usage_rows_sentence_and_nothing_else()
    {
        Assert.Null(Digest.Saving(null));
        Assert.Null(Digest.Saving([]));
        Assert.Null(Digest.Saving([
            Fixtures.Row("AER-1", "saving usage: by its words only", blockedKind: BlockedKinds.Other),
            Fixtures.Row("AER-2")]));
        Assert.Null(Digest.Saving([Fixtures.Row("AER-1", blockedKind: BlockedKinds.Usage)]));
        Assert.Equal("first", Digest.Saving([
            Fixtures.Row("AER-1", "other", blockedKind: BlockedKinds.Person),
            Fixtures.Row("AER-2", "first", blockedKind: BlockedKinds.Usage),
            Fixtures.Row("AER-3", "second", blockedKind: BlockedKinds.Usage)]));
    }

    /// <summary>Nothing the idle report, the queue command or the pick prints or reads is a queue entry's description.</summary>
    [Fact]
    public async Task The_queue_command_and_the_idle_report_send_descriptions_false()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync([], default);
        await new Idle(h.Board, h.Cli.Say, []).ReportAsync(null, null, 0, default);

        Assert.All(
            h.Wire.To("GET", "/api/work/queue"),
            c => Assert.Contains("descriptions=false", c.Query, StringComparison.Ordinal));
        Assert.Equal(2, h.Wire.To("GET", "/api/work/queue").Count);
    }

    [Fact]
    public async Task The_idle_report_sends_idle_and_the_queue_command_does_not()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync([], default);
        await new Idle(h.Board, h.Cli.Say, []).ReportAsync(null, null, 0, default);

        var calls = h.Wire.To("GET", "/api/work/queue");
        Assert.DoesNotContain("idle=true", calls[0].Query, StringComparison.Ordinal);
        Assert.Contains("idle=true", calls[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mine_and_an_ancestor_key_combine()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync(["--mine", "AER-1"], default);

        Assert.Equal("hatch: nothing of yours under AER-1 is on the dispatcher's path", h.Said);
        var query = h.Wire.To("GET", "/api/work/queue").Single().Query;
        Assert.Contains("mine=true", query, StringComparison.Ordinal);
        Assert.Contains("ancestorKey=AER-1", query, StringComparison.Ordinal);
    }

    /// <summary>
    /// Padded to the widest value in the answer rather than to a guessed width,
    /// since status names are rows the operator renames.
    /// </summary>
    [Fact]
    public async Task The_queue_pads_its_columns_to_what_is_actually_in_them()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
            new QueueEntryDto(
                Fixtures.Issue("AER-1000", type: "story"), Fixtures.Status(2, "To Do"), null, "it waits on AER-1"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            AER-1     [task]   In Progress  -> In Review
            AER-1000  [story]  To Do        it waits on AER-1
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    private static AttentionDto Attention(IReadOnlyList<WaitingOnARunnerDto>? waiting = null) =>
        new([], 0, [], [], WaitingOnARunner: waiting);

    [Theory]
    [InlineData("works", null, "signing=works")]
    [InlineData("off", null, "signing=off")]
    [InlineData("fails", "no key & more", "signing=fails&signingWhy=no%20key%20%26%20more")]
    public async Task The_queue_read_carries_the_signing_answer(string state, string? why, string expected)
    {
        using var h = new CliHarness();
        h.Board.Signing = () => (state, why);
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/attention", Attention([]));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        var query = h.Wire.To("GET", "/api/work/queue")[0].Query;
        Assert.Contains(expected, query);
        if (state != "fails") Assert.DoesNotContain("signingWhy=", query);
    }

    [Fact]
    public async Task The_queue_read_with_no_signing_answer_carries_no_parameter()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/attention", Attention([]));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.DoesNotContain("signing", h.Wire.To("GET", "/api/work/queue")[0].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_issue_waiting_for_a_runner_that_signs_reads_as_a_sentence()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-2", "AER-2's title", "task", "In Progress", "no live runner signs its commits"),
        ]));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            1 issue waits for a runner that signs its commits
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>
    /// The leading lines count and group the same way <see cref="Digest.Of"/> does,
    /// over <see cref="WaitingOnARunnerDto.Missing"/> rather than a fold reason -
    /// and the rows below them print exactly as they did before.
    /// </summary>
    [Fact]
    public async Task The_queue_opens_with_one_line_per_distinct_missing_thing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-2", "AER-2's title", "task", "In Progress", "no live runner offers fable"),
            new WaitingOnARunnerDto("AER-3", "AER-3's title", "task", "In Progress", "no live runner offers fable"),
        ]));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            2 issues wait for a runner that offers fable
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task A_single_missing_thing_is_singular()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-2", "AER-2's title", "task", "In Progress", "no live runner has pwsh 7"),
        ]));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            1 issue waits for a runner that has pwsh 7
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_waiting_entries_prints_the_rows_only(bool fieldOmitted)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });
        h.Wire.Json("GET", "/api/attention", Attention(fieldOmitted ? null : []));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review", h.Said);
    }

    private static ProjectFeedStandingDto Standing(string key, int? floor, string sentence) =>
        new(1, key, floor, 4, floor is null ? "off" : "due", sentence, null, null);

    private static ProjectScreeningStandingDto Screening(string key, int unread, string sentence) =>
        new(1, key, unread > 0, unread, unread > 0 ? "open" : "off", sentence, null, null);

    private static void OneRow(CliHarness h) =>
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });

    [Fact]
    public async Task A_feed_line_prints_between_the_waiting_lines_and_the_rows()
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-2", "AER-2's title", "task", "In Progress", "no live runner offers fable"),
        ]));
        h.Wire.Json("GET", "/api/projects/feeds", new[]
        {
            Standing("AER", 6, "AER: 4 ideas waiting against a floor of 6. AER-9 is brainstorming."),
            Standing("HA", 3, "HA: 3 ideas waiting against a floor of 3."),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            1 issue waits for a runner that offers fable
            AER: 4 ideas waiting against a floor of 6. AER-9 is brainstorming.
            HA: 3 ideas waiting against a floor of 3.
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task A_project_whose_feed_is_off_prints_no_line()
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/feeds", new[]
        {
            Standing("AER", null, "AER: the feed is off."),
            Standing("HA", 3, "HA: 3 ideas waiting against a floor of 3."),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            HA: 3 ideas waiting against a floor of 3.
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Theory]
    [InlineData("--mine")]
    [InlineData("AER-1")]
    public async Task A_narrowed_queue_prints_no_feed_line_and_asks_for_none(string arg)
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/feeds", new[] { Standing("HA", 3, "HA: 3 ideas waiting against a floor of 3.") });

        await new BoardCommands(h.Cli).QueueAsync([arg], default);

        Assert.DoesNotContain("floor", h.Said);
        Assert.Equal(0, h.Wire.Count("GET", "/api/projects/feeds"));
    }

    [Fact]
    public async Task A_feeds_route_too_old_to_answer_prints_the_rows_only()
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        // /api/projects/feeds is left unscripted: the wire answers 404.

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review", h.Said);
    }

    [Fact]
    public async Task A_feed_line_prints_over_an_empty_queue()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/feeds", new[] { Standing("HA", 3, "HA: 3 ideas waiting against a floor of 3.") });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            HA: 3 ideas waiting against a floor of 3.
            hatch: nothing on the board is on the dispatcher's path
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task An_attention_route_too_old_to_answer_prints_the_rows_only()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });
        // /api/attention is left unscripted: the wire answers 404, as an
        // older Hatch or a transient failure would too.

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review", h.Said);
    }

    [Fact]
    public async Task A_screening_line_prints_between_the_feed_lines_and_the_rows()
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/feeds", new[] { Standing("AER", 3, "AER: 3 ideas waiting against a floor of 3.") });
        h.Wire.Json("GET", "/api/projects/screenings", new[]
        {
            Screening("AER", 12, "AER: 12 pitches from outside unread. AER-40 is reading 25."),
            Screening("HA", 0, "HA: nothing from outside unread."),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            AER: 3 ideas waiting against a floor of 3.
            AER: 12 pitches from outside unread. AER-40 is reading 25.
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task A_project_with_nothing_unread_prints_no_screening_line()
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/screenings", new[] { Screening("AER", 0, "AER: nothing from outside unread.") });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review", h.Said);
    }

    [Theory]
    [InlineData("--mine")]
    [InlineData("AER-1")]
    public async Task A_narrowed_queue_prints_no_screening_line_and_asks_for_none(string arg)
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/screenings", new[] { Screening("AER", 12, "AER: 12 pitches from outside unread. AER-40 is reading 25.") });

        await new BoardCommands(h.Cli).QueueAsync([arg], default);

        Assert.DoesNotContain("pitches", h.Said);
        Assert.Equal(0, h.Wire.Count("GET", "/api/projects/screenings"));
    }

    [Fact]
    public async Task A_screenings_route_too_old_to_answer_prints_the_rows_only()
    {
        using var h = new CliHarness();
        OneRow(h);
        h.Wire.Json("GET", "/api/attention", Attention([]));
        // /api/projects/screenings is left unscripted: the wire answers 404.

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review", h.Said);
    }

    [Fact]
    public async Task A_screening_line_prints_over_an_empty_queue()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/attention", Attention([]));
        h.Wire.Json("GET", "/api/projects/screenings", new[] { Screening("AER", 12, "AER: 12 pitches from outside unread. AER-40 is reading 25.") });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            AER: 12 pitches from outside unread. AER-40 is reading 25.
            hatch: nothing on the board is on the dispatcher's path
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task Narrowed_by_an_ancestor_key_the_waiting_lines_count_only_what_the_rows_show()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
        });
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-1", "AER-1's title", "task", "In Progress", "no live runner offers fable"),
            new WaitingOnARunnerDto("AER-9", "AER-9's title", "task", "In Progress", "no live runner offers fable"),
        ]));

        await new BoardCommands(h.Cli).QueueAsync(["AER-1"], default);

        Assert.Equal(
            """
            1 issue waits for a runner that offers fable
            AER-1  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>
    /// A project locked out of every runner can have an empty queue because of it, so
    /// the sentence that says why cannot wait for a row to hang off.
    /// </summary>
    [Fact]
    public async Task An_empty_queue_still_opens_with_the_waiting_lines()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-2", "AER-2's title", "task", "In Progress", "no live runner has postgres 18 or newer"),
        ]));

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            1 issue waits for a runner that has postgres 18 or newer
            hatch: nothing on the board is on the dispatcher's path
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task An_empty_queue_narrowed_to_mine_prints_no_waiting_lines()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());
        h.Wire.Json("GET", "/api/attention", Attention(
        [
            new WaitingOnARunnerDto("AER-2", "AER-2's title", "task", "In Progress", "no live runner has postgres 18 or newer"),
        ]));

        await new BoardCommands(h.Cli).QueueAsync(["--mine"], default);

        Assert.Equal("hatch: nothing of yours is on the dispatcher's path", h.Said);
    }
    /// <summary>
    /// The tag fold is a sentence the server writes; the queue prints it as it
    /// prints any other, in the column a blocked row's reason always takes.
    /// </summary>
    [Fact]
    public async Task A_row_folded_for_its_tag_prints_the_servers_sentence_unchanged()
    {
        using var h = new CliHarness();
        const string sentence = "AER-7 is worked only by a runner advertising macos and xcode - this runner advertises linux";
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-1", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), null),
            new QueueEntryDto(
                Fixtures.Issue("AER-7", type: "story"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), sentence, BlockedKind: BlockedKinds.Other),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            $"""
            AER-1  [task]   In Progress  -> In Review
            AER-7  [story]  In Progress  {sentence}
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>
    /// The dependency fold is a sentence the server writes too; the queue prints
    /// it on the row's own line, never folded into a count with another row's.
    /// </summary>
    [Fact]
    public async Task A_row_folded_for_a_dependency_prints_the_servers_sentence_unchanged()
    {
        using var h = new CliHarness();
        const string sentence = "AER-5 needs dotnet 10 (acme/repo's .hatch/dependencies.json) - this runner has dotnet 8";
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-5", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), sentence, BlockedKind: BlockedKinds.Other),
            new QueueEntryDto(
                Fixtures.Issue("AER-6", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), sentence.Replace("AER-5", "AER-6"), BlockedKind: BlockedKinds.Other),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            $"""
            AER-5  [task]  In Progress  {sentence}
            AER-6  [task]  In Progress  {sentence.Replace("AER-5", "AER-6")}
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>
    /// The model fold is a sentence the server writes too, and prints the same way.
    /// </summary>
    [Fact]
    public async Task A_row_folded_for_its_model_prints_the_servers_sentence_unchanged()
    {
        using var h = new CliHarness();
        const string sentence = "AER-4 in Todo runs on fable - this runner's claude does not offer it";
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-4", type: "task"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), sentence, BlockedKind: BlockedKinds.Other),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal($"AER-4  [task]  In Progress  {sentence}", h.Said);
    }

    /// <summary>
    /// A bare board declares nothing, and one given a source sends a
    /// <c>model=</c> each, read afresh on every call, then its agent.
    /// </summary>
    [Fact]
    public async Task The_board_declares_models_and_agent_only_where_given_them_and_reads_them_afresh()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await h.Board.QueueAsync([], null, 0, default);
        IReadOnlyList<string> offered = ["haiku", "sonnet"];
        h.Board.Models = () => offered;
        h.Board.Agent = "claude";
        await h.Board.QueueAsync([], null, 0, default);
        offered = ["haiku"];
        await h.Board.QueueAsync([], null, 0, default);

        var reads = h.Wire.To("GET", "/api/work/queue");
        Assert.DoesNotContain("model=", reads[0].Query, StringComparison.Ordinal);
        Assert.DoesNotContain("agent=", reads[0].Query, StringComparison.Ordinal);
        Assert.Contains("model=haiku&model=sonnet&agent=claude", reads[1].Query, StringComparison.Ordinal);
        Assert.Contains("model=haiku&agent=claude", reads[2].Query, StringComparison.Ordinal);
        Assert.DoesNotContain("model=sonnet", reads[2].Query, StringComparison.Ordinal);
    }

    /// <summary>
    /// The project fold is a sentence the server writes too, and prints the same way.
    /// </summary>
    [Fact]
    public async Task A_row_folded_for_its_project_prints_the_servers_sentence_unchanged()
    {
        using var h = new CliHarness();
        const string sentence = "AER-3 is in project AER - this runner is bound to FIL";
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-3", type: "story"), Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "In Review"), sentence, BlockedKind: BlockedKinds.Other),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal($"AER-3  [story]  In Progress  {sentence}", h.Said);
    }

    /// <summary>
    /// The review column's move ends in the review column, so an arrow to it
    /// would say nothing. The row says what the increment does instead, and
    /// names the trunk from the verdict that conflicted.
    /// </summary>
    [Fact]
    public async Task A_conflict_row_says_it_is_resolving_conflicts_rather_than_drawing_an_arrow()
    {
        using var h = new CliHarness();
        var conflicted = new MergeCheckDto(
            "git@example.com:o/r.git", "example.com/o/r", "develop", new string('a', 40), MergeVerdicts.Conflicted,
            "aer-7", new string('b', 40), ["src/A.cs"], false, DateTimeOffset.UnixEpoch, "host:/checkout", "somebody");
        var review = Fixtures.Status(4, "In Review");
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(
                Fixtures.Issue("AER-7") with { MergeChecks = [conflicted with { Verdict = MergeVerdicts.Clean }, conflicted] },
                review, review, null, WorkKinds.Conflicts),
            new QueueEntryDto(
                Fixtures.Issue("AER-8"), Fixtures.Status(3, "In Progress"), review, null),
            new QueueEntryDto(
                Fixtures.Issue("AER-9"), review, review, "its branch merges cleanly with develop - nothing for an agent to do; it waits for an owner or approver to approve it",
                WorkKinds.Conflicts),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            AER-7  [task]  In Review    resolving conflicts with develop
            AER-8  [task]  In Progress  -> In Review
            AER-9  [task]  In Review    its branch merges cleanly with develop - nothing for an agent to do; it waits for an owner or approver to approve it
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>
    /// A deferred column is not a lane, so it is printed after every column
    /// that is - including one the operator has sorted into the middle of the
    /// board. The board page cannot draw it at all; a printed count can, and a
    /// shelf holding two tickets is worth a line rather than silence.
    /// </summary>
    [Fact]
    public async Task The_board_prints_the_deferred_columns_after_the_lanes()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", new BoardDto(
            [
                Fixtures.Status(1, "Backlog"),
                Fixtures.Status(5, "Shelved", deferred: true),
                Fixtures.Status(3, "In Progress"),
                Fixtures.Status(4, "Done", terminal: true),
            ],
            [Card("AER-1", 5), Card("AER-2", 5), Card("AER-3", 3)]));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            In Progress: 1
            Done (terminal): 0
            Shelved (deferred): 2
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    // ---- What goes first ----

    [Fact]
    public async Task The_board_says_how_many_of_a_column_are_expedited()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, expedited: true), Card("AER-2", 2), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        // Only where there are any: a stock board has none, and "(0 expedited)"
        // on every row would be five lines of nothing.
        Assert.Equal(
            """
            Backlog: 0
            To Do: 2  (1 expedited)
            In Progress: 1
            Done (terminal): 0
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_board_says_how_many_of_a_column_are_emergency()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, priority: PriorityLevels.EmergencyName), Card("AER-2", 2), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        // Most severe first, and both said when a column has one of each.
        Assert.Equal(
            """
            Backlog: 0
            To Do: 2  (1 emergency)
            In Progress: 1
            Done (terminal): 0
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_board_says_how_many_of_a_column_are_economy()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, priority: PriorityLevels.EconomyName), Card("AER-2", 2), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        // Said last of the three, the other end of the scale from emergency.
        Assert.Equal(
            """
            Backlog: 0
            To Do: 2  (1 economy)
            In Progress: 1
            Done (terminal): 0
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_board_says_how_many_of_a_column_are_low()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, priority: PriorityLevels.LowName), Card("AER-2", 2), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        // Said between expedited and economy, the way the walk reaches it.
        Assert.Equal(
            """
            Backlog: 0
            To Do: 2  (1 low)
            In Progress: 1
            Done (terminal): 0
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_board_says_how_many_of_a_column_are_paused()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, priority: PriorityLevels.PausedName), Card("AER-2", 2), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            To Do: 1
            In Progress: 1
            Done (terminal): 0
            Parking Lot: 1 parked - To Do 1
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_parking_lot_counts_each_pause_once_in_board_order_and_leaves_empty_columns_out()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new[] { AProjectAt("OTH", ProjectPriorities.Paused) });
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 3, priority: PriorityLevels.PausedName, projectPriority: ProjectPriorities.Paused),
            Card("AER-2", 3, projectPriority: ProjectPriorities.Paused),
            Card("OTH-1", 2, project: "OTH"),
            Card("OTH-2", 2, project: "OTH", priority: PriorityLevels.PausedName),
            Card("AER-3", 2),
            Card("AER-4", 4, priority: PriorityLevels.PausedName)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            To Do: 1
            In Progress: 0
            Done (terminal): 1  (1 paused)
            Parking Lot: 4 parked - To Do 2, In Progress 2
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    private static ProjectDto AProjectAt(string key, string level) =>
        new(1, key, key, 0, DateTimeOffset.UnixEpoch, null, null, [], null, [], false, false, Priority: level);

    [Fact]
    public async Task The_board_says_how_many_of_a_column_sit_in_expedited_and_paused_projects()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new[] { AProjectAt("AER", ProjectPriorities.Expedited), AProjectAt("OTH", ProjectPriorities.Paused) });
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2), Card("AER-2", 2), Card("OTH-1", 2, project: "OTH"), Card("AER-3", 3), Card("OTH-2", 4, project: "OTH")));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            To Do: 2  (2 in expedited projects)
            In Progress: 1  (1 in expedited projects)
            Done (terminal): 1  (1 in paused projects)
            Parking Lot: 1 parked - To Do 1
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_board_says_how_many_of_a_column_sit_in_low_projects_between_the_other_two()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new[]
        {
            AProjectAt("AER", ProjectPriorities.Expedited), AProjectAt("LOW", ProjectPriorities.Low), AProjectAt("OTH", ProjectPriorities.Paused),
        });
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2), Card("LOW-1", 2, project: "LOW"), Card("LOW-2", 2, project: "LOW"), Card("OTH-1", 2, project: "OTH"), Card("AER-2", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            To Do: 3  (1 in expedited projects)  (2 in low projects)
            In Progress: 1  (1 in expedited projects)
            Done (terminal): 0
            Parking Lot: 1 parked - To Do 1
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_board_prints_what_it_always_did_when_the_projects_cannot_be_read()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.DoesNotContain("projects", h.Said);
    }

    [Fact]
    public async Task Next_skipsACardInAPausedProject()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new[] { AProjectAt("OTH", ProjectPriorities.Paused) });
        h.Wire.Json("GET", "/api/board", ABoard(Card("OTH-1", 2, project: "OTH"), Card("AER-2", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-2  [task]  AER-2's title", h.Said);
    }

    [Fact]
    public async Task Next_endsAnExpeditedProjectsCardWithItsLevel()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new[] { AProjectAt("AER", ProjectPriorities.Expedited) });
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (project expedited)", h.Said);
    }

    [Fact]
    public async Task Next_endsALowProjectsCardWithItsLevel()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new[] { AProjectAt("AER", ProjectPriorities.Low) });
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (project low)", h.Said);
    }

    [Fact]
    public void The_queue_marks_a_low_projects_row_where_an_expedited_projects_stands()
    {
        var lines = BoardCommands.Draw(
        [
            Fixtures.Row("AER-1", projectPriority: ProjectPriorities.Low),
            Fixtures.Row("AER-2", projectPriority: ProjectPriorities.Low, priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-3", projectPriority: ProjectPriorities.Low, priority: PriorityLevels.PausedName),
            Fixtures.Row("AER-4", projectPriority: ProjectPriorities.Low, priority: PriorityLevels.ExpeditedName),
            Fixtures.Row("AER-5", projectPriority: ProjectPriorities.Low, priority: PriorityLevels.LowName),
        ]);

        Assert.Equal(["-p", "!!", "||", "-p", "-p"], lines.Select(l => l[..2]));
    }

    [Fact]
    public void The_marker_column_switches_on_for_a_low_project_alone()
    {
        var lines = BoardCommands.Draw([Fixtures.Row("AER-1", projectPriority: ProjectPriorities.Low), Fixtures.Row("AER-2")]);
        Assert.StartsWith("-pAER-1", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("  AER-2", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_queue_marks_a_row_by_its_projects_level()
    {
        var lines = BoardCommands.Draw(
        [
            Fixtures.Row("AER-1", projectPriority: ProjectPriorities.Paused, priority: PriorityLevels.EmergencyName, blocked: "paused"),
            Fixtures.Row("AER-2", priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-3", projectPriority: ProjectPriorities.Expedited),
            Fixtures.Row("AER-4", projectPriority: ProjectPriorities.Expedited, priority: PriorityLevels.PausedName),
            Fixtures.Row("AER-5", projectPriority: ProjectPriorities.Normal),
        ]);

        Assert.Equal(["|p", "!!", "!p", "||", "  "], lines.Select(l => l[..2]));
    }

    [Fact]
    public void The_queue_draws_an_answering_row_as_the_sentence_naming_the_issue_and_the_question()
    {
        var row = Fixtures.Row("AER-1", selfMove: true) with
        {
            Kind = WorkKinds.Answer,
            Answering = "answers the question on AER-7: Which way should it go?",
        };

        Assert.EndsWith("In Progress  answers the question on AER-7: Which way should it go?", BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void The_queue_draws_a_change_row_as_the_sentence_saying_what_it_works_out()
    {
        var row = Fixtures.Row("AER-1", selfMove: true) with
        {
            Kind = WorkKinds.Change,
            Changing = "works out what a change does to 3 epics",
        };

        Assert.EndsWith("In Progress  works out what a change does to 3 epics", BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void The_queue_draws_a_clear_marked_row_as_designing_first_and_staying_in_its_column()
    {
        var row = Fixtures.Row("AER-1") with { Design = DesignStages.Designing };

        Assert.EndsWith("In Progress  designs it first, then stays in \"In Progress\"", BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void The_queue_draws_a_designed_row_as_its_ordinary_move_with_designed_after_it()
    {
        var plain = Fixtures.Row("AER-1") with { Design = DesignStages.Designed };
        var hop = Fixtures.Row("AER-2", hop: true) with { Design = DesignStages.Designed };

        Assert.EndsWith("In Progress  -> In Review (designed)", BoardCommands.Draw([plain]).Single());
        Assert.EndsWith("(designed)", BoardCommands.Draw([hop]).Single());
        Assert.Contains("-> In Review  (", BoardCommands.Draw([hop]).Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_queue_draws_a_row_with_no_design_exactly_as_it_always_did()
    {
        var lines = BoardCommands.Draw([Fixtures.Row("AER-1")]);

        Assert.EndsWith("In Progress  -> In Review", lines.Single());
        Assert.DoesNotContain("design", lines.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_blocked_marked_row_keeps_the_boards_sentence_untouched()
    {
        var row = Fixtures.Row("AER-1", blocked: "folded into AER-9's design") with { Design = DesignStages.Designing };

        Assert.EndsWith("In Progress  folded into AER-9's design", BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void The_queue_draws_a_pass_as_a_move_to_its_own_column()
    {
        var lines = BoardCommands.Draw([Fixtures.Row("AER-1", selfMove: true)]);

        Assert.EndsWith("In Progress  -> In Progress", lines.Single());
    }

    [Fact]
    public void The_marker_column_switches_on_for_a_project_level_alone()
    {
        var lines = BoardCommands.Draw([Fixtures.Row("AER-1", projectPriority: ProjectPriorities.Expedited), Fixtures.Row("AER-2")]);
        Assert.StartsWith("!pAER-1", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("  AER-2", lines[1], StringComparison.Ordinal);

        Assert.StartsWith("AER-1", BoardCommands.Draw([Fixtures.Row("AER-1", projectPriority: ProjectPriorities.Normal)])[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Next_skipsAColumnWhoseOnlyReadyCardIsPaused()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, priority: PriorityLevels.PausedName)));

        Assert.Equal(2, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Contains("nothing workable in \"todo\"", h.Complained);
    }

    [Fact]
    public async Task Next_marks_the_card_it_prints_when_somebody_expedited_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, expedited: true)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (expedited)", h.Said);
    }

    [Fact]
    public async Task Next_marks_the_card_it_prints_when_it_is_emergency()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, priority: PriorityLevels.EmergencyName)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (emergency)", h.Said);
    }

    [Fact]
    public async Task Next_marks_the_card_it_prints_when_it_is_low()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, priority: PriorityLevels.LowName)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (low)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_its_expedited_rows_and_keeps_the_rest_in_line()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.Row("AER-7", expedited: true),
            Fixtures.Row("AER-1", blocked: "it waits on AER-7"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            ! AER-7  [task]  In Progress  -> In Review
              AER-1  [task]  In Progress  it waits on AER-7
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_queue_marks_emergency_above_expedited_with_its_own_doubled_marker()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.Row("AER-9", priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-7", expedited: true),
            Fixtures.Row("AER-1", blocked: "it waits on AER-7"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            !!AER-9  [task]  In Progress  -> In Review
            ! AER-7  [task]  In Progress  -> In Review
              AER-1  [task]  In Progress  it waits on AER-7
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_queue_marks_a_paused_row_with_its_own_doubled_marker()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.Row("AER-9", priority: PriorityLevels.PausedName, blocked: "paused - a person set it aside, and nothing picks it up until they set it back"),
            Fixtures.Row("AER-7", expedited: true),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            ||AER-9  [task]  In Progress  paused - a person set it aside, and nothing picks it up until they set it back
            ! AER-7  [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>
    /// The marker is a column that appears, not two spaces that are always
    /// there: a board with nothing expedited prints exactly what it printed
    /// before the flag existed.
    /// </summary>
    [Fact]
    public async Task The_queue_draws_no_marker_column_when_nothing_is_expedited()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1") });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.StartsWith("AER-1", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_an_economy_row_with_its_own_marker()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.Row("AER-9", priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-5", priority: PriorityLevels.EconomyName),
            Fixtures.Row("AER-1", blocked: "it waits on AER-9"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            !!AER-9  [task]  In Progress  -> In Review
            ~ AER-5  [task]  In Progress  -> In Review
              AER-1  [task]  In Progress  it waits on AER-9
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task The_queue_marks_a_low_row_with_its_own_marker()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.Row("AER-9", priority: PriorityLevels.EmergencyName),
            Fixtures.Row("AER-5", priority: PriorityLevels.LowName),
            Fixtures.Row("AER-1", blocked: "it waits on AER-9"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            !!AER-9  [task]  In Progress  -> In Review
            - AER-5  [task]  In Progress  -> In Review
              AER-1  [task]  In Progress  it waits on AER-9
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    // ---- Express, the hop ----

    [Fact]
    public async Task The_board_says_how_many_of_a_column_are_express()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(
            Card("AER-1", 2, express: true), Card("AER-2", 2),
            Card("AER-4", 2, preApproval: PreApprovalLevels.PreApprovedName), Card("AER-3", 3)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Equal(
            """
            Backlog: 0
            To Do: 3  (1 express)  (1 pre-approved)
            In Progress: 1
            Done (terminal): 0
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task Next_marks_the_card_it_prints_when_it_is_express()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, express: true)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (express)", h.Said);
    }

    [Fact]
    public async Task Next_marks_the_card_it_prints_when_it_is_preapproved()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2, preApproval: PreApprovalLevels.PreApprovedName)));

        Assert.Equal(0, await new BoardCommands(h.Cli).NextAsync([], default));
        Assert.Equal("AER-1  [task]  AER-1's title  (pre-approved)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_a_hop_row_with_no_session()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", hop: true) });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (express, no session)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_a_pulled_row_with_no_session()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Parent) });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (parent pulled, no session)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_an_epic_row_with_no_session()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Epic) });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (epic, no session)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_an_under_row_naming_the_epic_with_no_session()
    {
        using var h = new CliHarness();
        h.Wire.Json(
            "GET", "/api/work/queue",
            new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Under, hopUnder: "HA-86") });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (under HA-86, no session)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_an_approve_row_with_no_session()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Approve) });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (pre-approved, no session)", h.Said);
    }

    [Fact]
    public async Task The_queue_marks_a_close_row_with_no_session()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", hop: true, hopKind: HopKinds.Close) });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (pre-approved, no session)", h.Said);
    }

    [Fact]
    public async Task The_queue_falls_back_to_the_raw_kind_rather_than_express()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", hop: true, hopKind: "some-future-kind") });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (some-future-kind, no session)", h.Said);
    }

    /// <summary>
    /// A conflict dispatch starts and ends in one column, so an arrow would read
    /// <c>In Review  -> In Review</c>. It says what it is instead, and names the
    /// trunk the board's own verdict was taken against.
    /// </summary>
    [Fact]
    public async Task A_conflict_row_says_it_is_resolving_conflicts_with_the_trunk_and_draws_no_arrow()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.ConflictRow("AER-14", trunk: "develop", "a.txt"),
            Fixtures.Row("AER-2"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            AER-14  [task]  In Review    resolving conflicts with develop
            AER-2   [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    /// <summary>The build row names the distinct failing checks across repositories, in the board's order.</summary>
    [Fact]
    public async Task A_build_row_says_what_it_is_and_names_the_failing_checks_and_draws_no_arrow()
    {
        using var h = new CliHarness();
        var row = Fixtures.BuildRow("AER-15", "api", "CI");
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            row with
            {
                Issue = row.Issue with
                {
                    BuildChecks =
                    [
                        Fixtures.Build(BuildVerdicts.Failed, "example.test/one", failing: ["api", "CI"]),
                        Fixtures.Build(BuildVerdicts.Passed, "example.test/two"),
                        Fixtures.Build(BuildVerdicts.Failed, "example.test/three", failing: ["CI"]),
                    ],
                },
            },
            Fixtures.Row("AER-2"),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Equal(
            """
            AER-15  [task]  In Review    fixing its failing build (api, CI)
            AER-2   [task]  In Progress  -> In Review
            """.ReplaceLineEndings("\n"),
            h.Said);
    }

    [Fact]
    public async Task A_folded_row_in_review_prints_the_reason_and_not_the_conflict_words()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            Fixtures.ConflictRow("AER-14") with { Blocked = "its branch merges cleanly with main - nothing for an agent to do; it waits for an owner or approver to approve it" },
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.EndsWith("its branch merges cleanly with main - nothing for an agent to do; it waits for an owner or approver to approve it", h.Said);
        Assert.DoesNotContain("resolving", h.Said);
    }

    /// <summary>A row with no next column still says something rather than nothing.</summary>
    [Fact]
    public async Task A_row_with_nowhere_to_go_prints_a_question_mark_rather_than_an_empty_arrow()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[]
        {
            new QueueEntryDto(Fixtures.Issue("AER-1"), Fixtures.Status(3, "In Progress"), null, null),
        });

        await new BoardCommands(h.Cli).QueueAsync([], default);
        Assert.EndsWith("-> ?", h.Said);
    }

    /// <summary>
    /// Three groups of counts 2, 1 and 1 pin the order: count descending, then
    /// <c>Missing</c> itself ordinal, the same two keys <see cref="Digest.Of"/>
    /// sorts folded rows by.
    /// </summary>
    [Fact]
    public void Waiting_orders_by_count_descending_then_missing_ordinal()
    {
        var waiting = new[]
        {
            new WaitingOnARunnerDto("AER-1", "t", "task", "In Progress", "no live runner has pwsh 7"),
            new WaitingOnARunnerDto("AER-2", "t", "task", "In Progress", "no live runner offers fable"),
            new WaitingOnARunnerDto("AER-3", "t", "task", "In Progress", "no live runner offers fable"),
            new WaitingOnARunnerDto("AER-4", "t", "task", "In Progress", "no live runner offers grok"),
        };

        Assert.Equal(
            [
                "2 issues wait for a runner that offers fable",
                "1 issue waits for a runner that has pwsh 7",
                "1 issue waits for a runner that offers grok",
            ],
            BoardCommands.Waiting(waiting));
    }

    [Fact]
    public void Waiting_prints_a_shape_other_than_the_plain_prefix_verbatim()
    {
        var waiting = new[]
        {
            new WaitingOnARunnerDto(
                "AER-1", "t", "task", "In Progress", "pinned to opus - no live runner's agent is codex"),
            new WaitingOnARunnerDto(
                "AER-2", "t", "task", "In Progress",
                "no live runner offers fable; no live runner has pwsh 7"),
        };

        Assert.Equal(
            [
                "1 issue waits: no live runner offers fable; no live runner has pwsh 7",
                "1 issue waits: pinned to opus - no live runner's agent is codex",
            ],
            BoardCommands.Waiting(waiting));
    }

    [Fact]
    public void Waiting_prints_a_required_local_model_no_runner_lists_verbatim()
    {
        var waiting = new[]
        {
            new WaitingOnARunnerDto(
                "AER-1", "t", "task", "In Progress", "requires alpha:1b locally - no live runner lists it"),
        };

        Assert.Equal(
            ["1 issue waits: requires alpha:1b locally - no live runner lists it"],
            BoardCommands.Waiting(waiting));
    }

    [Fact]
    public async Task A_refusal_from_the_origin_is_the_sentence_the_origin_wrote()
    {
        using var h = new CliHarness();
        h.Wire.Reply("GET", "/api/board", HttpStatusCode.BadRequest, "\"AER-1 is in another project\"");

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.Contains("AER-1 is in another project", thrown.Message);
    }

    [Theory]
    [InlineData("board")]
    [InlineData("next")]
    [InlineData("queue")]
    public async Task Each_of_them_prints_its_own_usage_for_dash_h(string command)
    {
        using var h = new CliHarness();
        var commands = new BoardCommands(h.Cli);

        var code = command switch
        {
            "board" => await commands.BoardAsync(["-h"], default),
            "next" => await commands.NextAsync(["--help"], default),
            _ => await commands.QueueAsync(["-h"], default),
        };

        Assert.Equal(0, code);
        Assert.StartsWith($"usage: hatch {command}", h.Said);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Too_many_arguments_is_the_mistake_and_then_the_usage_block()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new BoardCommands(h.Cli).NextAsync(["a", "b"], default));
        Assert.Contains("next takes one column", h.Complained);
        Assert.Contains("usage: hatch next", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public void A_row_one_runner_alone_can_take_says_which()
    {
        var row = Fixtures.Row("AER-1", takers: ["host:/a"]);

        Assert.Equal(
            "AER-1  [task]  In Progress  -> In Review  (only host:/a can take this)",
            BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void A_merge_column_row_the_train_is_not_acting_on_says_why()
    {
        var row = Fixtures.Row(
            "AER-3", trainNote: "this runner does not drive AER's merge train, so it only reports a merge made by hand");

        Assert.Equal(
            "AER-3  [task]  In Progress  -> In Review  (merge train: this runner does not drive AER's merge train, so it only reports a merge made by hand)",
            BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void A_row_with_no_train_note_prints_exactly_what_it_did_before()
    {
        Assert.Equal("AER-4  [task]  In Progress  -> In Review", BoardCommands.Draw([Fixtures.Row("AER-4")]).Single());
    }

    [Fact]
    public void A_row_no_runner_can_take_names_each_runner_and_its_reason()
    {
        var row = Fixtures.Row(
            "AER-2", takers: [],
            untaken: [new RunnerReasonDto("host:/a", "it waits on AER-1"), new RunnerReasonDto("host:/b", "outside its scope: AER-9")]);

        Assert.Equal(
            "AER-2  [task]  In Progress  -> In Review  (no live runner can take this: host:/a: it waits on AER-1; host:/b: outside its scope: AER-9)",
            BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public void A_row_with_no_takers_to_name_or_two_or_more_is_silent()
    {
        var unsaid = Fixtures.Row("AER-3");
        var two = Fixtures.Row("AER-4", takers: ["host:/a", "host:/b"]);
        var noneAndNoReasons = Fixtures.Row("AER-5", takers: []);

        Assert.Equal(
            [
                "AER-3  [task]  In Progress  -> In Review",
                "AER-4  [task]  In Progress  -> In Review",
                "AER-5  [task]  In Progress  -> In Review",
            ],
            BoardCommands.Draw([unsaid, two, noneAndNoReasons]));
    }

    [Fact]
    public void A_folded_row_carries_the_takers_words_too()
    {
        var row = Fixtures.Row("AER-1", blocked: "it waits on AER-7", takers: ["host:/a"]);

        Assert.Equal(
            "AER-1  [task]  In Progress  it waits on AER-7  (only host:/a can take this)",
            BoardCommands.Draw([row]).Single());
    }

    [Fact]
    public async Task The_queue_command_asks_for_the_takers()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", new[] { Fixtures.Row("AER-1", takers: ["host:/a"]) });

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Contains("takers=true", h.Wire.To("GET", "/api/work/queue").Single().Query, StringComparison.Ordinal);
        Assert.Equal("AER-1  [task]  In Progress  -> In Review  (only host:/a can take this)", h.Said);
    }

    [Fact]
    public async Task A_queue_read_that_is_not_the_queue_command_does_not_ask_for_the_takers()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await h.Board.QueueAsync([], null, 0, default);

        Assert.DoesNotContain("takers=", h.Wire.To("GET", "/api/work/queue").Single().Query, StringComparison.Ordinal);
    }

    // ---- The outside pull requests a queue read says are passed over ----

    private const string OutsideUrl = "https://example.test/repo/pull/50";

    private static PullRequestAnswer Draft(long number = 50) =>
        new(PullRequestStates.Open, null, new string('b', 40), number, MergeStates.Draft, ReviewDecisions.None, "main", null,
            "feature/x", "octocat", false, "Fix", "Body", new DateTimeOffset(2026, 9, 27, 0, 0, 0, TimeSpan.Zero));

    /// <summary>A checkout of a bound repository, a forge that lists one draft pull request in it, and the board's side of that.</summary>
    private static (CliHarness H, FakeForge Forge, Cli Cli) InACheckout(params QueueEntryDto[] queue) =>
        InACheckout(true, queue);

    /// <summary>A checkout of a bound repository, a forge that lists one draft pull request in it, and the board's side of that.</summary>
    private static (CliHarness H, FakeForge Forge, Cli Cli) InACheckout(bool filesContributions, params QueueEntryDto[] queue)
    {
        var h = new CliHarness(clock: new FrozenClock(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero)));
        var forge = new FakeForge
        {
            PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [OutsideUrl] = Draft() }, null),
        };

        h.Wire.Json("GET", "/api/work/queue", queue);
        h.Wire.Json("GET", "/api/trunk-builds", new[] { Fixtures.TrunkBuild() });
        h.Wire.Json("GET", "/api/projects", new[]
        {
            new ProjectDto(
                1, "AER", "Aerie", 0, DateTimeOffset.UnixEpoch, null, null,
                [new ProjectRepositoryDto("https://example.test/repo.git", Fixtures.MergeCanonical, null)], null, [], false, false,
                FilesContributions: filesContributions),
        });
        h.Wire.Json("GET", "/api/issues", Array.Empty<IssueCardDto>());

        var cli = h.Cli with
        {
            Checkouts = [new CheckoutEntry("/checkout", "https://example.test/repo.git", Standing: true)],
            Forge = forge.For,
        };
        return (h, forge, cli);
    }

    [Fact]
    public async Task A_queue_run_in_a_checkout_lists_each_pull_request_the_driver_would_pass_over_after_the_rows()
    {
        var (h, forge, cli) = InACheckout(
            new QueueEntryDto(Fixtures.Issue("AER-1"), Fixtures.Status(3, "In Progress"), Fixtures.Status(4, "In Review"), null));
        using var _ = h;

        Assert.Equal(0, await new BoardCommands(cli).QueueAsync([], default));

        Assert.Equal(
            $"AER-1  [task]  In Progress  -> In Review\nhatch: pull request #50 ({OutsideUrl}) is not filed - it is a draft",
            h.Said);
        Assert.Empty(forge.AssociationReads);
    }

    [Fact]
    public async Task A_queue_run_for_a_project_with_files_contributions_off_says_so_once_and_reads_no_pull_request()
    {
        var (h, forge, cli) = InACheckout(
            false, new QueueEntryDto(Fixtures.Issue("AER-1"), Fixtures.Status(3, "In Progress"), Fixtures.Status(4, "In Review"), null));
        using var _ = h;

        Assert.Equal(0, await new BoardCommands(cli).QueueAsync([], default));

        Assert.Equal(
            "AER-1  [task]  In Progress  -> In Review\nhatch: AER does not file outside pull requests",
            h.Said);
        Assert.Empty(forge.PullRequestListReads);
    }

    [Fact]
    public async Task The_passed_over_lines_follow_the_empty_sentence_too()
    {
        var (h, _, cli) = InACheckout();
        using var _ = h;

        await new BoardCommands(cli).QueueAsync([], default);

        Assert.Equal(
            $"hatch: nothing on the board is on the dispatcher's path\nhatch: pull request #50 ({OutsideUrl}) is not filed - it is a draft",
            h.Said);
    }

    [Fact]
    public async Task A_pull_request_an_issue_records_is_not_listed()
    {
        var (h, _, cli) = InACheckout();
        using var _ = h;
        h.Wire.Replace("GET", "/api/issues", HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new[] { Fixtures.Card("AER-9") }, Fixtures.Json));

        await new BoardCommands(cli).QueueAsync([], default);

        Assert.Equal("hatch: nothing on the board is on the dispatcher's path", h.Said);
    }

    [Fact]
    public async Task A_pull_request_the_driver_would_file_is_not_listed_and_is_not_filed_by_a_queue_read()
    {
        var (h, forge, cli) = InACheckout();
        using var _ = h;
        forge.PullRequestList = new(new Dictionary<string, PullRequestAnswer> { [OutsideUrl] = Draft() with { MergeState = MergeStates.Clean } }, null);

        await new BoardCommands(cli).QueueAsync([], default);

        Assert.Equal("hatch: nothing on the board is on the dispatcher's path", h.Said);
        Assert.Equal(["/checkout 50"], forge.AssociationReads);
        Assert.Empty(h.Wire.Calls.Where(c => c.Method != "GET"));
    }

    [Theory]
    [InlineData("--mine")]
    [InlineData("AER-1")]
    public async Task A_narrowed_queue_lists_none_and_asks_the_forge_nothing(string arg)
    {
        var (h, forge, cli) = InACheckout();
        using var _ = h;

        await new BoardCommands(cli).QueueAsync([arg], default);

        Assert.DoesNotContain("not filed", h.Said, StringComparison.Ordinal);
        Assert.Empty(forge.PullRequestListReads);
    }

    [Fact]
    public async Task A_board_that_will_not_say_prints_nothing_extra_and_is_not_an_error()
    {
        var (h, _, cli) = InACheckout();
        using var _ = h;
        h.Wire.Replace("GET", "/api/trunk-builds", HttpStatusCode.InternalServerError, "boom");

        Assert.Equal(0, await new BoardCommands(cli).QueueAsync([], default));
        Assert.Equal("hatch: nothing on the board is on the dispatcher's path", h.Said);
    }

    [Fact]
    public async Task A_forge_that_will_not_say_prints_nothing_extra_and_is_not_an_error()
    {
        var (h, forge, cli) = InACheckout();
        using var _ = h;
        forge.PullRequestList = new(null, "gh is not installed");

        Assert.Equal(0, await new BoardCommands(cli).QueueAsync([], default));
        Assert.Equal("hatch: nothing on the board is on the dispatcher's path", h.Said);
    }

    [Fact]
    public async Task A_queue_run_outside_any_checkout_asks_nothing_about_pull_requests()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/work/queue", Array.Empty<QueueEntryDto>());

        await new BoardCommands(h.Cli).QueueAsync([], default);

        Assert.Empty(h.Wire.To("GET", "/api/trunk-builds"));
        Assert.Empty(h.Wire.To("GET", "/api/projects"));
    }

    private static MeDto AKey(string mode, params int[] ids) =>
        new("key", "Riker", null, true, false, false, null, new MeScopeDto(mode, ids));

    [Fact]
    public async Task A_key_whose_scope_reaches_no_project_says_so_on_board_next_and_queue_and_reads_nothing()
    {
        foreach (var run in new Func<CliHarness, Task<int>>[]
        {
            h => new BoardCommands(h.Cli).BoardAsync([], default),
            h => new BoardCommands(h.Cli).NextAsync([], default),
            h => new BoardCommands(h.Cli).QueueAsync([], default),
        })
        {
            using var h = new CliHarness();
            h.Wire.Json("GET", "/api/me", AKey("none"));

            Assert.Equal(0, await run(h));

            Assert.Equal(NoScope.Sentence, h.Complained);
            Assert.Equal("", h.Said);
            Assert.Equal(["GET /api/me"], h.Wire.Calls.Select(c => c.Route));
        }
    }

    [Theory]
    [InlineData("all")]
    [InlineData("some")]
    public async Task A_key_with_projects_in_scope_reads_the_board_as_before(string mode)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/me", AKey(mode, 3));
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.StartsWith("Backlog: 0", h.Said);
        Assert.DoesNotContain(NoScope.Sentence, h.Complained);
    }

    [Fact]
    public async Task A_me_that_cannot_be_read_carries_on_as_before()
    {
        using var h = new CliHarness();
        h.Wire.Reply("GET", "/api/me", HttpStatusCode.InternalServerError, "boom");
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.StartsWith("Backlog: 0", h.Said);
    }

    [Fact]
    public async Task A_server_that_predates_scope_carries_on_as_before()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/me", new MeDto("key", "Riker", null, true, false, false));
        h.Wire.Json("GET", "/api/board", ABoard(Card("AER-1", 2)));

        Assert.Equal(0, await new BoardCommands(h.Cli).BoardAsync([], default));

        Assert.StartsWith("Backlog: 0", h.Said);
    }
}
