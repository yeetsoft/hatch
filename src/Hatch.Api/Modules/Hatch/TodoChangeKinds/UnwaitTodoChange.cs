using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>unwait</c>: stops a todo waiting on a board ticket, through <see cref="TodoWaitsController.DeleteWait"/>. It carries <c>todo</c>,
/// named by its key or the id of the change that made it, and <c>ticket</c>: the key of the ticket it no longer waits on.
/// </summary>
/// <remarks>
/// It never carries <c>"was"</c>, for the reason <see cref="WaitTodoChange"/> does not: stopping a wait that is not there writes nothing
/// and is not a clash. A closed todo is refused in the route's words.
/// </remarks>
public sealed class UnwaitTodoChange : ITodoChangeKind
{
    public string Kind => "unwait";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Wait);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryText("ticket", out var ticket, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (string.IsNullOrWhiteSpace(ticket)) return TodoChangeOutcome.Refuse("an unwait change carries \"ticket\": the key of the ticket to stop waiting on");

        var answer = await run.Controller<TodoWaitsController>().DeleteWait(todo.Key, ticket, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
