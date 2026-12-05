using System.Text.Json;
using System.Text.Json.Nodes;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>edit</c>: replaces fields of a todo, through <see cref="IssuesController.PatchIssue"/>. It carries <c>todo</c> and
/// <c>fields</c>, each field as <c>{ "to": value }</c>, so that a later story can send what the field was beside what it
/// becomes. A <c>to</c> of null is refused; a field the route refuses a todo is refused in the route's words.
/// </summary>
public sealed class EditTodoChange : ITodoChangeKind
{
    private static readonly HashSet<string> Known = Fields.NamesOf<IssuePatchRequest>();

    public string Kind => "edit";

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryObject("fields", out var fields, out var problem)) return TodoChangeOutcome.Refuse(problem!);

        var patch = new JsonObject();
        if (fields is { } given)
        {
            foreach (var field in given.EnumerateObject())
            {
                if (!Known.Contains(field.Name)) return TodoChangeOutcome.Refuse($"a todo has no field called \"{field.Name}\"");

                if (field.Value.ValueKind != JsonValueKind.Object || !field.Value.TryGetProperty("to", out var to))
                    return TodoChangeOutcome.Refuse($"{field.Name} is sent as {{ \"to\": value }}");
                if (to.ValueKind == JsonValueKind.Null)
                    return TodoChangeOutcome.Refuse($"{field.Name} cannot be set to null - a field is replaced by what it becomes");

                patch[field.Name] = JsonNode.Parse(to.GetRawText());
            }
        }

        if (!Fields.TryRead(JsonSerializer.SerializeToElement(patch), out IssuePatchRequest? request, out problem))
            return TodoChangeOutcome.Refuse(problem!);

        var answer = await run.Controller<IssuesController>().PatchIssue(todo.Key, request!, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
