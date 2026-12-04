namespace Hatch.Cli.Tests;

/// <summary>
/// <c>stopgap</c> - whether an issue's plan only buys time, and the issue that
/// fixes the cause: read, set, linked and cleared.
/// </summary>
public sealed class StopgapCommandTests
{
    private const string Route = "/api/issues/AER-5/stopgap";

    private static IssueDto Marked(string reason, string? cause = null) =>
        Fixtures.Issue("AER-5") with { Stopgap = reason, StopgapCauseKey = cause };

    [Fact]
    public async Task One_argument_reads_it_and_puts_nothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Marked("retry until it passes", "AER-6"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5"], default));

        Assert.Equal("stopgap:      retry until it passes (cause AER-6)", h.Said.Trim());
        Assert.Empty(h.Wire.To("PUT", Route));
    }

    [Fact]
    public async Task Reading_a_stopgap_with_no_cause_says_so()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Marked("retry until it passes"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5"], default));

        Assert.Equal("stopgap:      retry until it passes (no cause issue)", h.Said.Trim());
    }

    [Fact]
    public async Task Reading_an_unmarked_issue_says_so()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Fixtures.Issue("AER-5"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5"], default));

        Assert.Equal("stopgap:      not marked", h.Said.Trim());
    }

    [Fact]
    public async Task A_reason_is_put_with_no_cause()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", Route, Marked("retry until it passes"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "  retry until it passes  "], default));

        var sent = h.Wire.To("PUT", Route).Single().Read<StopgapRequest>();
        Assert.Equal("retry until it passes", sent.Reason);
        Assert.Null(sent.CauseKey);
        Assert.Contains("stopgap:      retry until it passes (no cause issue)", h.Said);
    }

    [Fact]
    public async Task A_reason_and_a_cause_are_put_together()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", Route, Marked("retry until it passes", "AER-6"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "retry until it passes", "--cause", "AER-6"], default));

        var sent = h.Wire.To("PUT", Route).Single().Read<StopgapRequest>();
        Assert.Equal("retry until it passes", sent.Reason);
        Assert.Equal("AER-6", sent.CauseKey);
        Assert.Contains("(cause AER-6)", h.Said);
    }

    [Fact]
    public async Task The_cause_may_come_before_the_reason()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", Route, Marked("retry until it passes", "AER-6"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "--cause", "AER-6", "retry until it passes"], default));

        var sent = h.Wire.To("PUT", Route).Single().Read<StopgapRequest>();
        Assert.Equal("retry until it passes", sent.Reason);
        Assert.Equal("AER-6", sent.CauseKey);
    }

    [Fact]
    public async Task A_cause_alone_keeps_the_reason_the_issue_already_carries()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Marked("retry until it passes"));
        h.Wire.Json("PUT", Route, Marked("retry until it passes", "AER-6"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "--cause", "AER-6"], default));

        var sent = h.Wire.To("PUT", Route).Single().Read<StopgapRequest>();
        Assert.Equal("retry until it passes", sent.Reason);
        Assert.Equal("AER-6", sent.CauseKey);
    }

    [Fact]
    public async Task A_cause_alone_on_an_unmarked_issue_is_refused_and_puts_nothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Fixtures.Issue("AER-5"));

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "--cause", "AER-6"], default));

        Assert.Contains("is not marked a stopgap", h.Complained);
        Assert.Empty(h.Wire.To("PUT", Route));
    }

    [Fact]
    public async Task Clear_puts_an_empty_reason_and_no_cause()
    {
        using var h = new CliHarness();
        h.Wire.Json("PUT", Route, Fixtures.Issue("AER-5"));

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "--clear"], default));

        var sent = h.Wire.To("PUT", Route).Single().Read<StopgapRequest>();
        Assert.Equal("", sent.Reason);
        Assert.Null(sent.CauseKey);
        Assert.Contains("not marked", h.Said);
    }

    [Fact]
    public async Task Clear_beside_a_reason_is_refused_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "--clear", "a reason"], default));

        Assert.Contains("--clear stands alone", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_reason_is_the_mistake_and_not_a_clear(string reason)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync(["AER-5", reason], default));

        Assert.Contains("--clear", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_reason_over_the_limit_is_refused_saying_the_limit_and_the_length()
    {
        using var h = new CliHarness();
        var reason = new string('x', StopgapRequest.MaxLength + 1);

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync(["AER-5", reason], default));

        Assert.Contains($"{StopgapRequest.MaxLength + 1} characters", h.Complained);
        Assert.Contains($"limit is {StopgapRequest.MaxLength}", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_cause_flag_with_no_key_is_refused()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "a reason", "--cause"], default));

        Assert.Contains("--cause needs an issue key", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task An_unknown_flag_is_refused_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync(["AER-5", "--remove"], default));

        Assert.Contains("\"--remove\" is not a stopgap option", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task No_key_at_all_is_the_usage_block()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new StopgapCommand(h.Cli).RunAsync([], default));
        Assert.Contains("usage: hatch stopgap", h.Complained);
    }

    [Fact]
    public async Task Dash_h_prints_its_own_usage_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await new StopgapCommand(h.Cli).RunAsync(["-h"], default));
        Assert.StartsWith("usage: hatch stopgap", h.Said);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public void It_names_the_cause_where_one_is_linked()
    {
        Assert.Equal("stopgap:      buys time (cause AER-6)", StopgapCommand.Draw(Marked("buys time", "AER-6")));
        Assert.Equal("stopgap:      buys time (no cause issue)", StopgapCommand.Draw(Marked("buys time")));
        Assert.Null(StopgapCommand.Draw(Fixtures.Issue("AER-7")));
    }
}
