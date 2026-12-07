using System.Text.Json;
using System.Text.Json.Nodes;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>handoff</c>: hands a todo to another member, or to the sender's own agent in the todo's list, through
/// <see cref="TodosController.PostTodoHandoff"/>. It carries <c>todo</c>, <c>to</c> (<c>{ "kind": "person", "id": … }</c>,
/// or <c>"kind": "key"</c> with the id of the sender's agent - any other key is refused), an optional <c>note</c>, and may add
/// <c>"was"</c>: who the sender last saw holding it (<c>{ "kind", "id" }</c>, or <c>null</c> for nobody). No
/// <c>was</c> means the hand-off is not checked against a clash at all.
/// </summary>
/// <remarks>
/// A <c>was</c> is judged the way an <c>edit</c>'s fields are (<see cref="TodoFields.JudgeAsync"/>), against
/// <see cref="TodoFields.Assignee"/>: held back where somebody else changed who has the todo since, with
/// nothing of the hand-off written - no note, no move to the inbox - and a <see cref="PickTodoChange"/> of
/// <c>"mine"</c> is what then writes it. The whole change is one candidate, so there is nothing to write
/// <em>but</em> hold back: either the route runs, or it does not.
/// </remarks>
public sealed class HandoffTodoChange : ITodoChangeKind
{
    public string Kind => "handoff";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Handoff);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.Has("to"))
            return TodoChangeOutcome.Refuse("a handoff change carries \"to\": { \"kind\", \"id\" }");
        var toElement = change.Body.GetProperty("to");

        if (!Fields.TryRead(toElement, out AssigneeRequest? toRequest, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("note", out var note, out problem)) return TodoChangeOutcome.Refuse(problem!);

        var key = Fields.Canonical(todo.Key);
        var request = new TodoHandoffRequest(toRequest, note);

        if (!change.Has("was"))
        {
            var answer = await run.Controller<TodosController>().PostTodoHandoff(todo.Key, request, ct);
            return ActionOutcome.From(answer, key, ActionOutcome.NoSuchTodo);
        }

        var wasElement = change.Body.GetProperty("was");
        var actors = run.Service<IActorDirectory>();

        var seen = TodoFields.Assignee.Was(wasElement);
        if (seen.Refusal is not null) return TodoChangeOutcome.Refuse(seen.Refusal);
        var wanted = await TodoFields.Assignee.To(toElement, actors, ct);
        if (wanted.Refusal is not null) return TodoChangeOutcome.Refuse(wanted.Refusal);
        if (seen.Value is not { } seenValue || wanted.Value is not { } wantedValue)
            return await ApplyAsync(run, todo.Key, key, request, ct);

        var sent = JsonSerializer.SerializeToElement(new JsonObject
        {
            ["to"] = toElement.ValueKind == JsonValueKind.Null ? null : JsonNode.Parse(toElement.GetRawText()),
            ["note"] = note,
        });

        var judgement = await TodoFields.JudgeAsync(run, key, [new Candidate(TodoFields.Assignee, seenValue, wantedValue, sent)], ct);
        if (judgement.NoSuchTodo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

        // A clash writes nothing of the hand-off at all: no note, no move to the inbox. Same or Write both call
        // the route, which is what makes "already theirs" write just the note.
        if (judgement.Held.Count > 0) return TodoChangeOutcome.Wrote(key, judgement.Held);

        return await ApplyAsync(run, todo.Key, key, request, ct);
    }

    private static async Task<TodoChangeOutcome> ApplyAsync(
        TodoChangeRun run, string routeKey, string key, TodoHandoffRequest request, CancellationToken ct)
    {
        var answer = await run.Controller<TodosController>().PostTodoHandoff(routeKey, request, ct);
        return ActionOutcome.From(answer, key, ActionOutcome.NoSuchTodo);
    }
}
