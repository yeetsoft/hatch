using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>state</c>: closes or reopens a todo, through <see cref="TodosController.PutTodoState"/>. It carries <c>todo</c>,
/// <c>state</c> (<c>open</c>, <c>done</c> or <c>dropped</c>) and, for a reopened todo, <c>afterKey</c> and <c>beforeKey</c>:
/// the neighbours it goes back between. A neighbour is named by its key or the id of the change that made it, and one that
/// does not qualify counts as absent, as it does for the route.
/// </summary>
public sealed class StateTodoChange : ITodoChangeKind
{
    public string Kind => "state";

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryText("state", out var state, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("afterKey", out var after, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("beforeKey", out var before, out problem)) return TodoChangeOutcome.Refuse(problem!);

        // A neighbour that was never made is one that no longer qualifies: absent.
        var request = new TodoStateRequest(state, after is null ? null : run.Resolve(after).Key, before is null ? null : run.Resolve(before).Key);

        var answer = await run.Controller<TodosController>().PutTodoState(todo.Key, request, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
