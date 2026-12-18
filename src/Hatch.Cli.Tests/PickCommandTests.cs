namespace Hatch.Cli.Tests;

/// <summary>
/// <c>pick</c> - an issue's planning pick and coding pick: read and set.
/// </summary>
public sealed class PickCommandTests
{
    private const string Route = "/api/issues/AER-5/picks";

    private static IssueDto Picked() => Fixtures.Issue("AER-5") with
    {
        PlanningModel = "sonnet", PlanningEffort = "low", PlanningPickBy = "Ada",
        CodingModel = "haiku", CodingPickBy = "Claude",
    };

    [Fact]
    public async Task One_argument_reads_both_and_writes_nothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Picked());

        Assert.Equal(0, await new PickCommand(h.Cli).RunAsync(["AER-5"], default));

        Assert.Contains("planning pick:  sonnet, low effort (set by Ada)", h.Said);
        Assert.Contains("coding pick:    haiku (set by Claude)", h.Said);
        Assert.Empty(h.Wire.To("PATCH", Route));
    }

    [Fact]
    public async Task Reading_an_unpicked_issue_says_none_for_each()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-5", Fixtures.Issue("AER-5"));

        Assert.Equal(0, await new PickCommand(h.Cli).RunAsync(["AER-5"], default));

        Assert.Contains("planning pick:  none", h.Said);
        Assert.Contains("coding pick:    none", h.Said);
    }

    [Theory]
    [InlineData("sonnet", "sonnet", null)]
    [InlineData("sonnet:low", "sonnet", "low")]
    [InlineData(":low", null, "low")]
    public async Task A_value_is_sent_as_its_parts(string value, string? model, string? effort)
    {
        using var h = new CliHarness();
        h.Wire.Json("PATCH", Route, Picked());

        Assert.Equal(0, await new PickCommand(h.Cli).RunAsync(["AER-5", "--coding", value], default));

        var sent = h.Wire.To("PATCH", Route).Single().Read<IssuePicksRequest>();
        Assert.Equal(model, sent.CodingModel);
        Assert.Equal(effort, sent.CodingEffort);
        Assert.Null(sent.PlanningModel);
        Assert.Null(sent.PlanningEffort);
    }

    [Fact]
    public async Task Both_picks_are_sent_in_one_write()
    {
        using var h = new CliHarness();
        h.Wire.Json("PATCH", Route, Picked());

        Assert.Equal(0, await new PickCommand(h.Cli).RunAsync(["AER-5", "--planning", "sonnet:low", "--coding", "haiku"], default));

        Assert.Equal(
            new IssuePicksRequest("sonnet", "low", "haiku", null),
            h.Wire.To("PATCH", Route).Single().Read<IssuePicksRequest>());
        Assert.Contains("coding pick:    haiku (set by Claude)", h.Said);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("sonnet:")]
    [InlineData(":")]
    public async Task An_empty_value_or_part_is_refused_and_calls_nothing(string value)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new PickCommand(h.Cli).RunAsync(["AER-5", "--planning", value], default));

        Assert.Contains("usage: hatch pick", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("--clear")]
    [InlineData("sonnet")]
    public async Task Anything_else_is_refused_and_calls_nothing(string arg)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new PickCommand(h.Cli).RunAsync(["AER-5", arg], default));

        Assert.Contains("is not a pick option", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_flag_with_no_value_or_given_twice_is_refused()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new PickCommand(h.Cli).RunAsync(["AER-5", "--planning"], default));
        Assert.Equal(1, await new PickCommand(h.Cli).RunAsync(["AER-5", "--coding", "haiku", "--coding", "opus"], default));

        Assert.Contains("--coding is given once", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task No_key_at_all_is_the_usage_block()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new PickCommand(h.Cli).RunAsync([], default));
        Assert.Contains("usage: hatch pick", h.Complained);
    }

    [Fact]
    public async Task Dash_h_prints_its_own_usage_and_calls_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await new PickCommand(h.Cli).RunAsync(["-h"], default));
        Assert.StartsWith("usage: hatch pick", h.Said);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public void Only_the_parts_set_are_drawn()
    {
        var (planning, coding) = PickCommand.Draw(Fixtures.Issue("AER-7") with { CodingEffort = "max", CodingPickBy = "Ada" });

        Assert.Null(planning);
        Assert.Equal("coding pick:    max effort (set by Ada)", coding);
    }
}
