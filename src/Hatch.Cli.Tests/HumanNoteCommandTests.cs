namespace Hatch.Cli.Tests;

/// <summary>
/// <c>human-note</c> - what a person will do on a ticket, how long it takes, and what it is done with: read,
/// set, kept part by part, and cleared.
/// </summary>
public sealed class HumanNoteCommandTests
{
    private const string Route = "/api/issues/AER-5/human-note";

    private static IssueDto Noted(string? doing, int? minutes, string? with) =>
        Fixtures.Issue("AER-5") with { HumanNote = new HumanNoteDto(doing, minutes, with) };

    private static Task<int> Run(CliHarness h, params string[] args) => new HumanNoteCommand(h.Cli).RunAsync(args, default);

    [Fact]
    public async Task One_argument_reads_the_note_and_puts_nothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Noted("Write the letter.", 20, "Letters"));

        Assert.Equal(0, await Run(h, "AER-5"));

        Assert.Contains("human note:   Write the letter.", h.Said);
        Assert.Contains("minutes:    20", h.Said);
        Assert.Contains("done with:  Letters", h.Said);
        Assert.Empty(h.Wire.To("PUT", Route));
    }

    [Fact]
    public async Task Reading_a_ticket_with_no_note_says_so()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Fixtures.Issue("AER-5"));

        Assert.Equal(0, await Run(h, "AER-5"));

        Assert.Equal("human note:   none", h.Said.Trim());
    }

    [Fact]
    public async Task Reading_a_note_with_no_sentence_says_nobody_has_written_one()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Noted(null, 15, null));

        Assert.Equal(0, await Run(h, "AER-5"));

        Assert.Contains("(nobody has written what to do)", h.Said);
        Assert.Contains("minutes:    15", h.Said);
    }

    [Fact]
    public async Task All_three_flags_are_put_together()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Fixtures.Issue("AER-5"));
        h.Wire.Json("PUT", Route, Noted("Write the letter.", 20, "Letters"));

        Assert.Equal(0, await Run(h, "AER-5", "--do", "Write the letter.", "--minutes", "20", "--with", "Letters"));

        Assert.Equal(new HumanNoteDto("Write the letter.", 20, "Letters"), Assert.Single(h.Wire.To("PUT", Route)).Read<HumanNoteDto>());
        Assert.Contains("human note:   Write the letter.", h.Said);
    }

    [Fact]
    public async Task A_flag_given_is_laid_over_the_note_the_ticket_holds()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Noted("Write the letter.", 20, "Letters"));
        h.Wire.Json("PUT", Route, Noted("Write the letter.", 45, "Letters"));

        Assert.Equal(0, await Run(h, "AER-5", "--minutes", "45"));

        Assert.Equal(new HumanNoteDto("Write the letter.", 45, "Letters"), Assert.Single(h.Wire.To("PUT", Route)).Read<HumanNoteDto>());
    }

    [Fact]
    public async Task An_empty_value_empties_that_part_and_keeps_the_others()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Noted("Write the letter.", 20, "Letters"));
        h.Wire.Json("PUT", Route, Noted("Write the letter.", null, "Letters"));

        Assert.Equal(0, await Run(h, "AER-5", "--minutes", ""));

        Assert.Equal(new HumanNoteDto("Write the letter.", null, "Letters"), Assert.Single(h.Wire.To("PUT", Route)).Read<HumanNoteDto>());
    }

    [Fact]
    public async Task Clear_puts_an_empty_note()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", Route, Fixtures.Issue("AER-5"));

        Assert.Equal(0, await Run(h, "AER-5", "--clear"));

        Assert.Equal(new HumanNoteDto(null, null, null), Assert.Single(h.Wire.To("PUT", Route)).Read<HumanNoteDto>());
        Assert.Contains("human note:   none", h.Said);
    }

    [Fact]
    public async Task Clear_beside_a_flag_is_refused_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h, "AER-5", "--clear", "--do", "x"));

        Assert.Contains("--clear stands alone", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Minutes_that_are_not_a_whole_number_are_refused_and_call_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h, "AER-5", "--minutes", "soon"));

        Assert.Contains("--minutes is a whole number", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_flag_with_no_value_is_refused()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h, "AER-5", "--do"));

        Assert.Contains("--do needs a value", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_flag_given_twice_is_refused()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h, "AER-5", "--with", "a", "--with", "b"));

        Assert.Contains("--with is given once", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task An_unknown_flag_is_refused_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h, "AER-5", "--remove"));

        Assert.Contains("\"--remove\" is not a human-note option", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_ticket_that_is_not_there_is_refused_by_the_board_and_nothing_is_put()
    {
        using var h = new CliHarness();
        h.Wire.Reply("GET", "/api/issues/AER-5", System.Net.HttpStatusCode.NotFound);

        var refused = await Assert.ThrowsAsync<HatchException>(() => Run(h, "AER-5", "--do", "x"));

        Assert.Contains("404", refused.Message);
        Assert.Empty(h.Wire.To("PUT", Route));
    }

    [Fact]
    public async Task No_key_at_all_is_the_usage_block()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Run(h));
        Assert.Contains("usage: hatch human-note", h.Complained);
    }

    [Fact]
    public async Task Dash_h_prints_its_own_usage_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await Run(h, "-h"));

        Assert.Contains("usage: hatch human-note", h.Said);
        Assert.Empty(h.Wire.Calls);
    }
}
