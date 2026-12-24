using System.Net;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary><c>waiting</c>: the list of what waits on a person.</summary>
public sealed class WaitingCommandTests
{
    private const string Route = "/api/waiting";

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static CliHarness AHarness() => new(clock: new FrozenClock(Now));

    private static WaitingItemDto AnItem(
        string kind = WaitingKinds.QuestionOptions, string? key = "HA-1", string does = "Answer the question.",
        TimeSpan? waited = null, int minutes = 1, int holds = 7, int frees = 5, params WaitingReasonDto[] also) =>
        new(kind, key, key is null ? null : "HA", "A title", does, "Why it waits.", Now - (waited ?? TimeSpan.FromDays(3)),
            minutes, holds, frees, WaitingClearers.Person, also);

    private static void Wire(CliHarness h, params WaitingItemDto[] items) =>
        h.Wire.Json("GET", Route, new WaitingDto(items));

    private static Task<int> Waiting(CliHarness h, params string[] args) =>
        new WaitingCommand(h.Cli).RunAsync(args, default);

    [Fact]
    public async Task It_prints_a_line_for_each_item_in_the_order_the_route_sent()
    {
        using var h = AHarness();
        Wire(h,
            AnItem(key: "HA-9", does: "Answer the question on HA-9."),
            AnItem(WaitingKinds.Review, "HA-2", "Review it.", TimeSpan.FromHours(5.9), 10, 12, 12,
                new WaitingReasonDto(WaitingKinds.Stuck, "Stuck."), new WaitingReasonDto(WaitingKinds.Stalled, "Stalled.")),
            AnItem(WaitingKinds.Backup, null, "Check the backup.", TimeSpan.FromMinutes(12.9), 5, 0, 0));

        Assert.Equal(0, await Waiting(h));

        Assert.Equal(
            "1  HA-9  question-options  Holds 7 tickets, frees 5  1m  3d  Answer the question on HA-9.\n"
            + "2  HA-2 +2 more  review  Holds 12 tickets, frees 12  10m  5h  Review it.\n"
            + "3  backup  Holds 0 tickets, frees 0  5m  12m  Check the backup.",
            h.Said);
        Assert.Equal("", Assert.Single(h.Wire.To("GET", Route)).Query);
        Assert.Single(h.Wire.Calls);
    }

    [Fact]
    public async Task A_group_of_tickets_done_in_one_sitting_is_named_by_all_its_keys()
    {
        using var h = AHarness();
        var group = AnItem(WaitingKinds.HumanWork, "HA-4", "Letters: HA-4, HA-7.", TimeSpan.FromDays(1), 35, 3, 3) with
        {
            Title = "Letters",
            Tickets =
            [
                new WaitingTicketDto("HA-4", "Letter A", "Write to A.", 20),
                new WaitingTicketDto("HA-7", "Letter B", "Write to B.", 15),
            ],
        };
        Wire(h, group);

        Assert.Equal(0, await Waiting(h));

        Assert.Equal("1  HA-4+HA-7  human-work  Holds 3 tickets, frees 3  35m  1d  Letters: HA-4, HA-7.", h.Said);
    }

    [Fact]
    public async Task One_ticket_is_said_in_the_singular()
    {
        using var h = AHarness();
        Wire(h, AnItem(holds: 1, frees: 1));

        Assert.Equal(0, await Waiting(h));

        Assert.Contains("Holds 1 ticket, frees 1", h.Said);
    }

    [Theory]
    [InlineData(-90, "0m")]
    [InlineData(59, "0m")]
    [InlineData(60, "1m")]
    [InlineData(3599, "59m")]
    [InlineData(3600, "1h")]
    [InlineData(86399, "23h")]
    [InlineData(86400, "1d")]
    public async Task The_time_waited_is_the_largest_whole_unit(int seconds, string expected)
    {
        using var h = AHarness();
        Wire(h, AnItem(waited: TimeSpan.FromSeconds(seconds)));

        Assert.Equal(0, await Waiting(h));

        Assert.Contains($"  1m  {expected}  Answer the question.", h.Said);
    }

    [Fact]
    public async Task An_empty_list_says_so()
    {
        using var h = AHarness();
        Wire(h);

        Assert.Equal(0, await Waiting(h));

        Assert.Equal("nothing waits on anyone", h.Said);
    }

    [Fact]
    public async Task Mine_asks_for_me()
    {
        using var h = AHarness();
        Wire(h);

        Assert.Equal(0, await Waiting(h, "--mine"));

        Assert.Equal("?for=me", Assert.Single(h.Wire.To("GET", Route)).Query);
    }

    [Fact]
    public async Task A_project_is_sent_by_its_id()
    {
        using var h = AHarness();
        h.Wire.Json("GET", "/api/projects",
            new List<ProjectDto> { new(3, "HA", "Hatch", 0, Now, null, null, [], null, [], false, false) });
        Wire(h);

        Assert.Equal(0, await Waiting(h, "--project", "ha", "--mine"));

        Assert.Equal("?for=me&projectId=3", Assert.Single(h.Wire.To("GET", Route)).Query);
    }

    [Fact]
    public async Task A_project_nobody_has_is_refused_without_reading_the_list()
    {
        using var h = AHarness();
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto>());

        Assert.Equal(1, await Waiting(h, "--project", "ZZ"));

        Assert.Equal("hatch: there is no project ZZ", h.Complained);
        Assert.Empty(h.Wire.To("GET", Route));
    }

    [Theory]
    [InlineData("--all")]
    [InlineData("HA-1")]
    public async Task Anything_else_is_refused_before_anything_is_asked(string arg)
    {
        using var h = AHarness();

        Assert.Equal(1, await Waiting(h, arg));

        Assert.Contains($"waiting does not take \"{arg}\"", h.Complained);
        Assert.Contains("usage: hatch waiting", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("--project")]
    [InlineData("--project", "--json")]
    public async Task A_project_flag_with_no_key_is_refused(params string[] args)
    {
        using var h = AHarness();

        Assert.Equal(1, await Waiting(h, args));

        Assert.Contains("--project takes a key", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Json_prints_the_body_as_it_came_and_nothing_else()
    {
        using var h = AHarness();
        var body = JsonSerializer.Serialize(new WaitingDto([]), Fixtures.Json);
        h.Wire.Reply("GET", Route, HttpStatusCode.OK, body);

        Assert.Equal(0, await Waiting(h, "--json"));

        Assert.Equal(body, h.Said);
        Assert.Equal("", h.Complained);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "hatch: 401 - the key was not accepted. Minted, not revoked, copied whole?")]
    [InlineData(HttpStatusCode.Forbidden, "hatch: 403 - the key is good and this route is not one it may take (CLAUDE.md).")]
    public async Task A_refusal_is_said_as_every_command_says_it(HttpStatusCode status, string expected)
    {
        using var h = AHarness();
        h.Wire.Reply("GET", Route, status, "");

        Assert.Equal(1, await Waiting(h));

        Assert.Equal(expected, h.Complained);
        Assert.Equal("", h.Said);
    }
}
