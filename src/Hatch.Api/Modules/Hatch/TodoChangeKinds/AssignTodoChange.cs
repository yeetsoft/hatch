using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>assign</c>: gives a todo to a person, or to nobody, through <see cref="AssigneeController.PutIssueAssignee"/>. It carries
/// <c>todo</c> and <c>assignee</c>: <c>{ "kind": "person", "id": … }</c>, or <c>null</c> for nobody. An empty object reads as nobody,
/// as an empty body does at the route. A change with no <c>assignee</c> at all is refused.
/// </summary>
/// <remarks>
/// It never carries <c>"was"</c>: the assignee is not a field a clash can hold, so the last write stands. Everything else the route
/// refuses, this refuses in the route's words: a person who is not on the list, one who does not exist, a key, a kind with no id.
/// </remarks>
public sealed class AssignTodoChange : ITodoChangeKind
{
    public string Kind => "assign";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Assignee);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.Has("assignee"))
            return TodoChangeOutcome.Refuse("an assign change carries \"assignee\": { \"kind\", \"id\" }, or null for nobody");

        var element = change.Body.GetProperty("assignee");
        AssigneeRequest? request;
        if (element.ValueKind == JsonValueKind.Null) request = new AssigneeRequest(null, null);
        else if (!Fields.TryRead(element, out request, out var problem)) return TodoChangeOutcome.Refuse(problem!);

        var answer = await run.Controller<AssigneeController>().PutIssueAssignee(todo.Key, request!, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
