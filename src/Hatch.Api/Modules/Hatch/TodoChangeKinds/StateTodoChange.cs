using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>state</c>: closes or reopens a todo, through <see cref="TodosController.PutTodoState"/>. It carries <c>todo</c>,
/// <c>state</c> (<c>open</c>, <c>done</c> or <c>dropped</c>) and, for a reopened todo, <c>afterKey</c> and <c>beforeKey</c>:
/// the neighbours it goes back between. A neighbour is named by its key or the id of the change that made it, and one that
/// does not qualify counts as absent, as it does for the route.
/// </summary>
/// <remarks>
/// It may carry <c>"was"</c> as well: the state the todo was in when the sender last saw it. Where it still is, the state is written;
/// where it is already the state asked for, nothing is written and nobody clashed; where it is anything else, the state is held back,
/// and the change is answered with what the todo is now and who put it there. A <c>was</c> of null is refused: a todo is always in one
/// of the three. No <c>was</c> says not to check.
/// </remarks>
public sealed class StateTodoChange : ITodoChangeKind
{
    public string Kind => "state";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.State);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryText("state", out var state, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("afterKey", out var after, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("beforeKey", out var before, out problem)) return TodoChangeOutcome.Refuse(problem!);

        var key = Fields.Canonical(todo.Key);
        IReadOnlyList<HeldField> held = [];

        if (change.Body.TryGetProperty("was", out var was))
        {
            var seen = TodoFields.State.Was(was);
            if (seen.Refusal is not null) return TodoChangeOutcome.Refuse(seen.Refusal);

            JsonElement? sent = change.Body.TryGetProperty("state", out var raw) ? raw.Clone() : null;
            var wanted = new FieldValue(state?.Trim(), null);

            var judgement = await TodoFields.JudgeAsync(run, key, [new Candidate(TodoFields.State, seen.Value!.Value, wanted, sent)], ct);
            if (judgement.NoSuchTodo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

            held = judgement.Held;

            // Held, or already there: nothing is left to write, so nothing goes to the route.
            if (judgement.NotWritten.Count > 0) return TodoChangeOutcome.Wrote(key, held);
        }

        // A neighbour that was never made is one that no longer qualifies: absent.
        var request = new TodoStateRequest(state, after is null ? null : run.Resolve(after).Key, before is null ? null : run.Resolve(before).Key);

        var answer = await run.Controller<TodosController>().PutTodoState(todo.Key, request, ct);
        return ActionOutcome.From(answer, key, ActionOutcome.NoSuchTodo);
    }
}
