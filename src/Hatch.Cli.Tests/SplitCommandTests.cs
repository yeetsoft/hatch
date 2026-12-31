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

    [Fact]
    public async Task Help_prints_the_usage()
    {
        using var h = Harness();

        Assert.Equal(0, await Run(h, "--help"));

        Assert.Contains("usage: hatch split", h.Said);
        Assert.Empty(h.Wire.Calls);
    }
}
