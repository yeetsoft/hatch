namespace Hatch.Cli;

/// <summary>
/// The todos the calling key - or, with no key against a wall-off Hatch, the
/// local person - has, in every list it was let into. What a session started
/// on somebody's own machine reads first, before it reads each one with
/// <c>hatch show</c> and answers it with <c>hatch comment --draft</c>.
/// </summary>
public sealed class TodosCommand(Cli cli)
{
    public static readonly string[] TodosUsage =
    [
        "usage: hatch todos",
        "",
        "  The open todos the calling key has, in every list it was let into - or,",
        "  with no key against a Hatch whose wall is off, the local person's own.",
        "  One line each: the key, the title, the list, who gave it and when, and",
        "  the first line of what is wanted.",
        "",
        "  With nothing to do it says so in one line. A key let into no list is",
        "  told so instead, with where a key is let in. Either way this exits 0.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, TodosUsage);
        if (args.Length != 0) return Usage.Refuse(cli.Say, "todos takes no arguments", TodosUsage);

        var mine = await cli.Board.MineTodosAsync(ct);
        if (mine is null || mine.Todos.Count == 0)
        {
            cli.Say.Line(mine?.ReachesAnyList == false
                ? "hatch: reaches no list - a list lets a key in from its \"The list's people\" screen, in Peck"
                : "hatch: nothing to do");
            return 0;
        }

        var now = cli.Clock.GetUtcNow();
        foreach (var todo in mine.Todos)
        {
            var given = todo.Given is { } g ? $", given by {g.By.Name}, {Format.Ago(now - g.At)}" : "";
            var first = FirstLine(todo.Description);
            var notes = first.Length > 0 ? $" - {first}" : "";
            cli.Say.Line($"{todo.Key}  {todo.Title} ({todo.ListName}){given}{notes}");
        }

        return 0;
    }

    private static string FirstLine(string description) =>
        description.ReplaceLineEndings("\n").Split('\n')[0].Trim();
}
