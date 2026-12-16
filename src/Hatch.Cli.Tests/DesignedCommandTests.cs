using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>The <c>hatch designed</c> CLI verb. It needs no checkout: it only tells the board.</summary>
public sealed class DesignedCommandTests
{
    [Fact]
    public async Task Designing_an_issue_posts_to_its_route_and_prints_the_line()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", "/api/issues/AER-12/designed", Fixtures.Issue("AER-12"));

        var code = await new IssueCommands(h.Cli).DesignedAsync(["AER-12"], default);

        Assert.Equal(0, code);
        Assert.Single(h.Wire.To("POST", "/api/issues/AER-12/designed"));
        Assert.Equal("AER-12: designed", h.Said);
    }

    [Fact]
    public async Task A_second_call_prints_the_same_line()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", "/api/issues/AER-12/designed", Fixtures.Issue("AER-12"));
        var commands = new IssueCommands(h.Cli);

        Assert.Equal(0, await commands.DesignedAsync(["AER-12"], default));
        Assert.Equal(0, await commands.DesignedAsync(["AER-12"], default));

        Assert.Equal(["AER-12: designed", "AER-12: designed"], h.Say.Said);
    }

    [Fact]
    public async Task The_boards_refusal_is_printed_as_it_came_and_the_exit_code_is_one()
    {
        using var h = new CliHarness();
        h.Wire.Reply("POST", "/api/issues/AER-12/designed", HttpStatusCode.BadRequest, "\"AER-12 is not marked for design\"");

        var code = await new IssueCommands(h.Cli).DesignedAsync(["AER-12"], default);

        Assert.Equal(1, code);
        Assert.Contains("AER-12 is not marked for design", h.Complained, StringComparison.Ordinal);
        Assert.DoesNotContain("designed", h.Said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("AER-12", "AER-13")]
    public async Task Anything_but_one_key_is_refused_before_anything_is_sent(params string[] args)
    {
        using var h = new CliHarness();

        var code = await new IssueCommands(h.Cli).DesignedAsync(args, default);

        Assert.Equal(1, code);
        Assert.Empty(h.Wire.Calls);
    }
}
