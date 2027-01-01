using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>split</c> - the board's split of an epic at its blocker, looked at or made.
/// </summary>
public sealed class SplitCommandTests
{
    private const string Route = "/api/issues/AER-1/split";

    private static SplitPlanDto APlan(
        bool whole = false, string? refusal = null, IReadOnlyList<SplitTicketDto>? moves = null,
        IReadOnlyList<SplitStuckDto>? stuck = null) =>
        new(
            "AER-1",
            moves ?? [new SplitTicketDto("AER-3", "story", "The blocked one", "AER-1", "To Do", null)],
            [new SplitCutDto("AER-4", "Half and half", ["AER-5"], ["AER-6"])],
            [new SplitTicketDto("AER-2", "story", "The free one", "AER-1", "In Progress", null)],
            3,
            [new SplitWaiterDto("AER-20", "Elsewhere", "AER-3")],
            [new SplitWaiterDto("AER-21", "Waits on the epic", "AER-1")],
            stuck ?? [],
            2,
            whole,
            whole ? null : "The plan's title",
            "AER-1 can close once AER-2 is done.",
            refusal,
            "stamp-1");

    private static SplitResultDto AResult(string title = "The plan's title") =>
        new("AER-1", "AER-40", title, ["AER-3"], [new SplitSecondDto("AER-4", "AER-41")], 7, false);

    private static CliHarness Harness(SplitPlanDto? plan = null)
    {
        var h = new CliHarness();
        h.Wire.Json("GET", Route, plan ?? APlan());
        h.Wire.Json("POST", Route, AResult());
        return h;
    }

    private static Task<int> Run(CliHarness h, params string[] args) =>
        new SplitCommand(h.Cli).RunAsync(args, default);

    [Fact]
    public async Task Waits_for_splits_and_prints_the_new_epic_what_moved_and_what_stayed()
    {
        using var h = Harness();

        Assert.Equal(0, await Run(h, "AER-1", "--waits-for", "Which colour?"));

        var sent = h.Wire.To("POST", Route).Single().Read<SplitRequest>();
        Assert.Equal("Which colour?", sent.Question);
        Assert.Null(sent.QuestionId);
        Assert.Null(sent.Title);
        Assert.Equal("stamp-1", sent.Stamp);
        Assert.Null(sent.NotWaiting);
        Assert.False(sent.Whole);

        Assert.Contains("new epic: AER-40  \"The plan's title\"", h.Said);
        Assert.Contains("moved (1):\n  AER-3  story  The blocked one  [To Do]", h.Said);
        Assert.Contains("AER-4  Half and half  goes: AER-5; stays: AER-6  (second half AER-41)", h.Said);
        Assert.Contains("stayed (1 open, 3 done):\n  AER-2  story  The free one  [In Progress]", h.Said);
        Assert.Contains("AER-1 can close once AER-2 is done.", h.Said);
        Assert.Contains("AER-20, elsewhere, waits on AER-3.", h.Said);
        Assert.Contains("AER-21  Waits on the epic, waits for both halves", h.Said);
        Assert.Contains("2 more tickets are under it", h.Said);
    }

    [Fact]
    public async Task Question_title_also_and_stays_are_sent_to_the_read_and_the_write()
    {
        using var h = Harness();

        Assert.Equal(0, await Run(
            h, "AER-1", "--question", "412", "--title", "Colours", "--also", "AER-3", "--also", "AER-5",
            "--stays", "AER-2", "--stays", "AER-6"));

        var read = h.Wire.To("GET", Route).Single();
        Assert.Equal("?blocked=AER-3&blocked=AER-5&stays=AER-2&stays=AER-6", read.Query);

        var sent = h.Wire.To("POST", Route).Single().Read<SplitRequest>();
        Assert.Equal(412, sent.QuestionId);
        Assert.Null(sent.Question);
        Assert.Equal("Colours", sent.Title);
        Assert.Equal(["AER-3", "AER-5"], sent.Blocked!);
        Assert.Equal(["AER-2", "AER-6"], sent.Stays!);
    }

    [Fact]
    public async Task Plan_prints_the_same_and_writes_nothing()
    {
        using var h = Harness();

        Assert.Equal(0, await Run(h, "AER-1", "--plan", "--title", "Colours"));

        Assert.Empty(h.Wire.To("POST", Route));
        Assert.Contains("new epic: \"Colours\"", h.Said);
        Assert.Contains("would move (1):", h.Said);
        Assert.Contains("would stay (1 open, 3 done):", h.Said);
        Assert.DoesNotContain("AER-40", h.Said);
        Assert.DoesNotContain("second half", h.Said);
    }

    [Fact]
    public async Task A_whole_plan_says_to_ask_instead()
    {
        using var h = Harness(APlan(whole: true));

        Assert.Equal(0, await Run(h, "AER-1", "--plan"));

        Assert.Contains("nothing would stay on AER-1", h.Said);
        Assert.Contains("hatch ask AER-1", h.Said);
        Assert.Empty(h.Wire.To("POST", Route));
    }

    [Fact]
    public async Task A_whole_plan_is_still_sent_so_the_board_says_why_not()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, APlan(whole: true));
        h.Wire.Reply("POST", Route, HttpStatusCode.Conflict, "a key may not pause AER-1 whole - ask its question instead, with hatch ask");

        var refused = await Assert.ThrowsAsync<HatchException>(() => Run(h, "AER-1", "--waits-for", "Which?"));

        Assert.Contains("ask its question instead", refused.Message);
        Assert.Single(h.Wire.To("POST", Route));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "a key may split an epic only where it holds a live claim on it")]
    [InlineData(HttpStatusCode.Conflict, "AER-1 changed since the plan was read. Read it again.")]
    public async Task A_refused_write_carries_the_boards_sentence(HttpStatusCode code, string sentence)
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, APlan());
        h.Wire.Reply("POST", Route, code, sentence);

        var refused = await Assert.ThrowsAsync<HatchException>(() => Run(h, "AER-1", "--waits-for", "Which?"));

        Assert.Contains(sentence, refused.Message);
        Assert.DoesNotContain("moved (", h.Said);
    }

    [Fact]
    public async Task A_plan_the_board_refuses_is_said_and_nothing_is_written()
    {
        using var h = Harness(APlan(refusal: "AER-1 is already parked."));

        Assert.Equal(1, await Run(h, "AER-1", "--waits-for", "Which?"));

        Assert.Contains("AER-1 is already parked.", h.Complained);
        Assert.Empty(h.Wire.To("POST", Route));
    }

    [Fact]
    public async Task Where_nothing_would_move_the_stuck_tickets_are_listed_and_nothing_is_written()
    {
        using var h = Harness(APlan(moves: [], stuck: [new SplitStuckDto("AER-3", "Blocked", "it asks a question")]));

        Assert.Equal(1, await Run(h, "AER-1", "--waits-for", "Which?"));

        Assert.Contains("nothing would move - name a blocked ticket with --also", h.Complained);
        Assert.Contains("AER-3  it asks a question", h.Complained);
        Assert.Empty(h.Wire.To("POST", Route));
    }

    [Theory]
    [InlineData("AER-1", "--nonsense")]
    [InlineData("AER-1", "--waits-for")]
    [InlineData("AER-1", "--waits-for", "--plan")]
    [InlineData("AER-1", "--waits-for", "Which?", "--title", " ")]
    [InlineData("AER-1", "--waits-for", "Which?", "--question", "4")]
    [InlineData("AER-1", "--question", "four")]
    [InlineData("AER-1")]
    [InlineData("AER-1", "AER-2", "--plan")]
    [InlineData("--plan")]
    public async Task A_bad_line_is_refused_with_the_usage_and_asks_the_board_nothing(params string[] args)
    {
        using var h = Harness();

        Assert.Equal(1, await Run(h, args));

        Assert.Contains("usage: hatch split", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    // ---- Declining ----

    private const string DeclineRoute = "/api/issues/AER-1/split-request/declined";

    [Fact]
    public async Task Not_alone_posts_the_reason_to_the_decline_route_with_no_token_and_prints_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", DeclineRoute, Fixtures.Issue("AER-1"));

        Assert.Equal(0, await Run(h, "AER-1", "--not-alone", "It is one change."));

        var call = Assert.Single(h.Wire.To("POST", DeclineRoute));
        Assert.Equal("", call.Query);
        Assert.Equal("It is one change.", call.Read<SplitDeclinedRequest>().Reason);
        Assert.Contains("AER-1: declined to split it", h.Said);
        Assert.Contains("It is one change.", h.Said);
        Assert.Single(h.Wire.Calls);
    }

    [Fact]
    public async Task Not_alone_carries_the_boards_sentence_where_the_key_holds_no_claim()
    {
        using var h = new CliHarness();
        h.Wire.Reply("POST", DeclineRoute, HttpStatusCode.Conflict, "AER-1 holds no live claim, so there is nothing for this token to match");

        Assert.Equal(1, await Run(h, "AER-1", "--not-alone", "One change."));

        Assert.Contains("AER-1 holds no live claim", h.Complained);
        Assert.DoesNotContain("declined to split it", h.Said);
    }

    [Theory]
    [InlineData("AER-1", "--not-alone")]
    [InlineData("AER-1", "--not-alone", " ")]
    [InlineData("AER-1", "--not-alone", "why", "--plan")]
    [InlineData("AER-1", "--not-alone", "why", "--waits-for", "Which?")]
    [InlineData("AER-1", "--not-alone", "why", "--question", "4")]
    [InlineData("AER-1", "--not-alone", "why", "--also", "AER-3")]
    [InlineData("AER-1", "--not-alone", "why", "--keep", "1", "--park", "2")]
    [InlineData("--not-alone", "why")]
    public async Task A_decline_needs_a_key_and_a_reason_and_takes_no_split_flag(params string[] args)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h, args));

        Assert.Contains("usage: hatch split", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    // ---- The cut ----

    private static SplitPlanDto ACutPlan(
        SplitNewHalfDto? half = null, string? refusal = null, bool oldBoard = false) =>
        APlan(moves: [new SplitTicketDto("AER-3", "story", "Waits on it", "AER-9", "To Do", "AER-1")], refusal: refusal) with
        {
            Criteria =
            [
                new SplitCriterionDto(1, "first"), new SplitCriterionDto(2, "second\nwith more"),
                new SplitCriterionDto(3, "third"),
            ],
            AlsoSaid = oldBoard ? null : ["Nothing else changes."],
            NewHalf = oldBoard || refusal is not null ? null : half ?? new SplitNewHalfDto("epic", "To Do"),
        };

    private const string CommentsRoute = "/api/issues/AER-1/comments";
    private const string IssueRoute = "/api/issues/AER-1";

    private static CommentDto AComment(long id, string body) =>
        new(id, "a-session", body, "comment", null, null, DateTimeOffset.UnixEpoch);

    private static CliHarness CutHarness(SplitPlanDto? plan = null)
    {
        var h = new CliHarness();
        h.Wire.Json("GET", Route, plan ?? ACutPlan());
        h.Wire.Json("POST", Route, AResult() with { Half = "AER-52" });
        h.Wire.Json("GET", CommentsRoute, new[]
        {
            AComment(1, "Split at: an older cut"), AComment(2, "Split at: which terms?\n\nStays in AER-1"),
            AComment(3, "Something else."),
        });
        h.Wire.Json("GET", IssueRoute, Fixtures.Issue("AER-1", specification: "Kept.\n\n## Split off\n\nNow AER-52."));
        return h;
    }

    /// <summary>A folder holding the two texts of a cut, removed with it.</summary>
    private sealed class Texts : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("hatch-cut-").FullName;

        public Texts()
        {
            File.WriteAllText(Keep, "the kept text");
            File.WriteAllText(Park, "the parked text");
        }

        public string Keep => Path.Combine(_folder, "keep.md");
        public string Park => Path.Combine(_folder, "park.md");

        public void Dispose() => Directory.Delete(_folder, recursive: true);
    }

    private static string[] ACutLine(Texts texts, string keep = "1,2", string park = "3") =>
    [
        "AER-1", "--waits-for", "Which terms?", "--keep", keep, "--keep-file", texts.Keep,
        "--park", park, "--park-file", texts.Park, "--park-title", "Quotes, live terms",
        "--alone", "the page works with sample quotes",
    ];

    [Fact]
    public async Task A_plan_on_a_ticket_with_nothing_under_it_numbers_its_criteria_and_writes_nothing()
    {
        using var h = CutHarness();

        Assert.Equal(0, await Run(h, "AER-1", "--plan"));

        Assert.Equal(["", "?cut=true"], h.Wire.To("GET", Route).Select(c => c.Query));
        Assert.Empty(h.Wire.To("POST", Route));
        Assert.Contains("  1  first\n  2  second\n     with more\n  3  third", h.Said);
        Assert.Contains("Nothing else changes.", h.Said);
        Assert.Contains("new half: under a new parked epic, in \"To Do\"", h.Said);
        Assert.Contains("would move with it (1):\n  AER-3  story  Waits on it  [To Do]  waits on AER-1", h.Said);
        Assert.Contains("--needs-kept <key>", h.Said);
    }

    [Theory]
    [InlineData("ticket", "a ticket of its own, parked")]
    [InlineData("parent", "under a new parked parent")]
    public async Task The_plan_says_where_the_new_half_goes(string kind, string said)
    {
        using var h = CutHarness(ACutPlan(new SplitNewHalfDto(kind, "Backlog")));

        Assert.Equal(0, await Run(h, "AER-1", "--plan", "--needs-kept", "AER-7"));

        Assert.Equal("?cut=true&needsOnlyWhatStays=AER-7", h.Wire.To("GET", Route).Single().Query);
        Assert.Contains($"new half: {said}, in \"Backlog\"", h.Said);
    }

    [Fact]
    public async Task A_cut_sends_both_sides_with_the_stamp_and_prints_the_comment_then_the_specification()
    {
        using var texts = new Texts();
        using var h = CutHarness();

        Assert.Equal(0, await Run(
            h, [.. ACutLine(texts), "--keep-title", "Quotes", "--left-on-branch", "the form", "--needs-kept", "AER-7",
                "--needs-kept", "AER-8", "--also", "AER-5"]));

        Assert.Equal(
            "?blocked=AER-5&cut=true&needsOnlyWhatStays=AER-7&needsOnlyWhatStays=AER-8",
            h.Wire.To("GET", Route).Single().Query);

        var sent = h.Wire.To("POST", Route).Single().Read<SplitRequest>();
        Assert.Equal("Which terms?", sent.Question);
        Assert.Equal("stamp-1", sent.Stamp);
        Assert.False(sent.Whole);
        Assert.Equal(["AER-5"], sent.Blocked!);
        var cut = sent.Cut!;
        Assert.Equal(("Quotes", "the kept text"), (cut.Stays!.Title, cut.Stays.Specification));
        Assert.Equal([1, 2], cut.Stays.Criteria!);
        Assert.Equal(("Quotes, live terms", "the parked text"), (cut.Moves!.Title, cut.Moves.Specification));
        Assert.Equal([3], cut.Moves.Criteria!);
        Assert.Equal(("the page works with sample quotes", "the form"), (cut.StandsAlone, cut.LeftOnBranch));
        Assert.Equal(["AER-7", "AER-8"], cut.NeedsOnlyWhatStays!);

        Assert.Equal(
            "Split at: which terms?\n\nStays in AER-1\n\nAER-1's Specification now reads as follows. Work from it.\n\n"
            + "Kept.\n\n## Split off\n\nNow AER-52.",
            h.Said);
        Assert.All(h.Wire.Calls, c => Assert.StartsWith("/api/issues/AER-1", c.Path));
    }

    [Fact]
    public async Task Ranges_are_read_as_the_numbers_they_name()
    {
        using var texts = new Texts();
        using var h = CutHarness();

        Assert.Equal(0, await Run(h, ACutLine(texts, keep: "1-3, 5,2", park: "4")));

        var cut = h.Wire.To("POST", Route).Single().Read<SplitRequest>().Cut!;
        Assert.Equal([1, 2, 3, 5], cut.Stays!.Criteria!);
        Assert.Equal([4], cut.Moves!.Criteria!);
        Assert.Null(cut.Stays.Title);
    }

    [Fact]
    public async Task One_side_may_come_from_standard_input()
    {
        using var texts = new Texts();
        using var h = new CliHarness(replies: ["typed", "in"]);
        h.Wire.Json("GET", Route, ACutPlan());
        h.Wire.Json("POST", Route, AResult());
        h.Wire.Json("GET", CommentsRoute, Array.Empty<CommentDto>());
        h.Wire.Json("GET", IssueRoute, Fixtures.Issue("AER-1"));
        var line = ACutLine(texts);
        line[Array.IndexOf(line, texts.Park)] = "-";

        Assert.Equal(0, await Run(h, line));

        Assert.Equal("typed\nin", h.Wire.To("POST", Route).Single().Read<SplitRequest>().Cut!.Moves!.Specification);
    }

    [Theory]
    [InlineData("--keep", "1")]
    [InlineData("--park", "2", "--plan")]
    [InlineData("--keep", "0", "--park", "2")]
    [InlineData("--keep", "3-1", "--park", "2")]
    [InlineData("--keep", "1,,2", "--park", "3")]
    [InlineData("--keep", "1-1000", "--park", "2")]
    [InlineData("--keep", "1", "--park", "2", "--waits-for", "Which?")]
    [InlineData("--keep", "1", "--park", "2", "--keep-file", "-", "--park-file", "-")]
    [InlineData("--keep", "1", "--park", "2", "--keep-file", "a", "--park-file", "b", "--park-title", "t", "--alone", "a")]
    [InlineData("--keep", "1", "--park", "2", "--keep-file", "a", "--park-file", "b", "--alone", "a", "--waits-for", "w")]
    [InlineData("--keep-title", "t", "--waits-for", "w")]
    public async Task A_bad_cut_is_refused_with_the_usage_and_asks_the_board_nothing(params string[] args)
    {
        using var h = CutHarness();

        Assert.Equal(1, await Run(h, ["AER-1", .. args]));

        Assert.Contains("usage: hatch split", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_file_that_is_not_there_is_said_and_asks_the_board_nothing()
    {
        using var texts = new Texts();
        using var h = CutHarness();
        File.Delete(texts.Park);

        Assert.Equal(1, await Run(h, ACutLine(texts)));

        Assert.Contains("could not be read", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_ticket_that_changed_since_the_plan_is_said_and_not_tried_again()
    {
        const string sentence = "AER-1 changed since the plan was read. Read it again.";
        using var texts = new Texts();
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, ACutPlan());
        h.Wire.Reply("POST", Route, HttpStatusCode.Conflict, sentence);

        Assert.Equal(1, await Run(h, ACutLine(texts)));

        Assert.Contains(sentence, h.Complained);
        Assert.Contains("nothing was written", h.Complained);
        Assert.Contains("hatch split AER-1 --plan", h.Complained);
        Assert.Single(h.Wire.To("GET", Route));
        Assert.Single(h.Wire.To("POST", Route));
    }

    [Fact]
    public async Task A_refused_cut_plan_is_said_and_nothing_is_written()
    {
        using var texts = new Texts();
        using var h = CutHarness(ACutPlan(refusal: "AER-1 is finished, so there is nothing to cut."));

        Assert.Equal(1, await Run(h, ACutLine(texts)));

        Assert.Contains("AER-1 is finished", h.Complained);
        Assert.Empty(h.Wire.To("POST", Route));
    }

    [Fact]
    public async Task A_board_that_cannot_cut_is_sent_nothing()
    {
        using var texts = new Texts();
        using var h = CutHarness(ACutPlan(oldBoard: true));

        Assert.Equal(1, await Run(h, ACutLine(texts)));

        Assert.Contains("cannot cut", h.Complained);
        Assert.Empty(h.Wire.To("POST", Route));
    }

    [Fact]
    public async Task A_cut_that_cannot_be_read_back_says_it_was_made()
    {
        using var texts = new Texts();
        using var h = new CliHarness();
        h.Wire.Json("GET", Route, ACutPlan());
        h.Wire.Json("POST", Route, AResult());
        h.Wire.Reply("GET", CommentsRoute, HttpStatusCode.Forbidden, "no");

        Assert.Equal(0, await Run(h, ACutLine(texts)));

        Assert.Contains("AER-1 was cut", h.Said);
        Assert.Contains("hatch show AER-1", h.Said);
    }

    [Fact]
    public async Task Help_prints_the_usage()
    {
        using var h = Harness();

        Assert.Equal(0, await Run(h, "--help"));

        Assert.Contains("usage: hatch split", h.Said);
        Assert.Empty(h.Wire.Calls);
    }
}
