using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>place</c>: puts a todo in its list's rank, through <see cref="TodosController.PutTodoPlace"/>. It carries <c>todo</c>,
/// <c>above</c> and <c>below</c>: the todos it was put between, up to five on each side, nearest first, each named by its key or
/// the id of the change that made it.
/// </summary>
/// <remarks>
/// The sender names more than it needs because the rank has moved on since: a neighbour may have been closed, moved to the inbox or
/// deleted. The nearest one on each side that still qualifies is used, and one that does not is passed over. With none left on either
/// side the todo goes to the top of the list's rank, where the person will see it. Nothing here compares ranks, so two people who place
/// the same todo never clash: whichever change arrives last stands.
/// </remarks>
public sealed class PlaceTodoChange : ITodoChangeKind
{
    /// <summary>How many todos a place may name on each side.</summary>
    public const int MostNeighbours = 5;

    public string Kind => "place";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Place);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var named = Fields.Todo(change, run);
        if (named.Key is null) return TodoChangeOutcome.Refuse(named.Refusal!);

        if (!change.TryTextList("above", out var above, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryTextList("below", out var below, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (above.Count > MostNeighbours) return TodoChangeOutcome.Refuse($"above names at most {MostNeighbours} todos, nearest first");
        if (below.Count > MostNeighbours) return TodoChangeOutcome.Refuse($"below names at most {MostNeighbours} todos, nearest first");

        var db = run.Service<HatchContext>();
        if (!IssueKey.TryParse(named.Key, out var projectKey, out var number)) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);
        var todo = await db.Issues.AsNoTracking().Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

        var after = await NearestAsync(db, run, above, todo, null, ct);
        var before = await NearestAsync(db, run, below, todo, after, ct);

        // Nobody left to go between: the top of the rank.
        if (after is null && before is null) before = await TodoNeighbours.TopKeyAsync(db, todo, ct);

        var answer = await run.Controller<TodosController>().PutTodoPlace(named.Key, new TodoPlaceRequest(after, before), ct);
        return ActionOutcome.From(answer, Fields.Canonical(named.Key), ActionOutcome.NoSuchTodo);
    }

    /// <summary>The first of the names that is still a neighbour the todo can go next to: open, placed and of the same list.</summary>
    private static async Task<string?> NearestAsync(
        HatchContext db, TodoChangeRun run, IReadOnlyList<string> names, EfHatchIssue todo, string? not, CancellationToken ct)
    {
        foreach (var name in names)
        {
            // Never made, or made by nobody before: it is not in the rank, so it is passed over.
            if (run.Resolve(name).Key is not { } key || key == not) continue;
            if ((await TodoNeighbours.NeighbourAsync(db, key, todo, ct)).Id is not null) return key;
        }

        return null;
    }
}
