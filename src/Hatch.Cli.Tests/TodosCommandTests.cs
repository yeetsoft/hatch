namespace Hatch.Cli.Tests;

/// <summary>
/// <c>hatch todos</c>: what a session started on somebody's own machine reads
/// first.
/// </summary>
public sealed class TodosCommandTests
{
    private static MineTodoDto ATodo(
        string key = "TODO-1", string title = "Water the plants", string list = "TODO",
        GivenDto? given = null, string description = "") =>
        new(key, title, list, list, null, null, null, given, description);

    [Fact]
    public async Task Todos_with_nothing_to_do_says_so_in_one_line_and_exits_0()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/todos/mine", new MineTodosDto([], true));

        Assert.Equal(0, await new TodosCommand(h.Cli).RunAsync([], default));
        Assert.Equal("hatch: nothing to do", h.Said);
    }

    [Fact]
    public async Task Todos_reaching_no_list_is_told_so_and_still_exits_0()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/todos/mine", new MineTodosDto([], false));

        Assert.Equal(0, await new TodosCommand(h.Cli).RunAsync([], default));
        Assert.Contains("reaches no list", h.Said, StringComparison.Ordinal);
        Assert.Contains("The list's people", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Todos_prints_one_line_each_the_key_the_title_the_list_who_gave_it_and_the_first_line_of_the_notes()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/todos/mine", new MineTodosDto(
            [
                ATodo("TODO-1", "Water the plants", "TODO",
                    given: new GivenDto(new AssigneeDto("person", Guid.NewGuid(), "Mary"), DateTimeOffset.UtcNow.AddHours(-3), null),
                    description: "Use the green can\nand not the blue one"),
                ATodo("LLL-2", "Feed the cat", "LLL"),
            ],
            true));

        Assert.Equal(0, await new TodosCommand(h.Cli).RunAsync([], default));

        Assert.Equal(
            "TODO-1  Water the plants (TODO), given by Mary, 3h ago - Use the green can\n"
            + "LLL-2  Feed the cat (LLL)",
            h.Said);
    }

    [Fact]
    public async Task Todos_takes_no_arguments()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new TodosCommand(h.Cli).RunAsync(["TODO-1"], default));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Todos_h_prints_usage_and_makes_no_request()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await new TodosCommand(h.Cli).RunAsync(["-h"], default));
        Assert.Empty(h.Wire.Calls);
        Assert.Contains("usage: hatch todos", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Todos_with_no_key_against_a_wall_off_hatch_reads_whatever_the_route_answers()
    {
        // The CLI makes the one request either way; the server is what tells a
        // key's answer from a wall-off local person's own. This is that: the
        // route answered, and todos prints it the same way regardless.
        using var h = new CliHarness(key: "");
        h.Wire.Json("GET", "/api/todos/mine", new MineTodosDto([ATodo()], true));

        Assert.Equal(0, await new TodosCommand(h.Cli).RunAsync([], default));
        Assert.Contains("TODO-1", h.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Todos_against_a_hatch_with_no_such_route_prints_the_servers_sentence_and_exits_as_any_refused_call_does()
    {
        using var h = new CliHarness();
        h.Wire.Reply("GET", "/api/todos/mine", System.Net.HttpStatusCode.NotFound);

        var thrown = await Assert.ThrowsAsync<HatchException>(() => new TodosCommand(h.Cli).RunAsync([], default));

        Assert.Contains("no such issue or route", thrown.Message, StringComparison.Ordinal);
    }
}
