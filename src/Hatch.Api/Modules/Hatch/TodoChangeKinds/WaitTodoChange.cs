using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>wait</c>: makes a todo wait on a board ticket, through <see cref="TodoWaitsController.PutWait"/>. It carries <c>todo</c>, named by
/// its key or the id of the change that made it, and <c>ticket</c>: the key of the board ticket it waits on.
/// </summary>
/// <remarks>
/// It never carries <c>"was"</c>: a wait is either there or not, so two people who ask for the same one never clash and one asked for
/// twice is written once. Everything else the route refuses, this refuses in the route's words: a ticket that is not there or not the
/// caller's to see, one that has already landed, a todo that is closed.
/// </remarks>
public sealed class WaitTodoChange : ITodoChangeKind
{
    public string Kind => "wait";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Wait);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryText("ticket", out var ticket, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (string.IsNullOrWhiteSpace(ticket)) return TodoChangeOutcome.Refuse("a wait change carries \"ticket\": the key of the ticket to wait on");

        var answer = await run.Controller<TodoWaitsController>().PutWait(todo.Key, ticket, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
