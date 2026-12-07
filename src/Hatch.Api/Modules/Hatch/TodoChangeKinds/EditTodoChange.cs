using System.Text.Json;
using System.Text.Json.Nodes;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>edit</c>: replaces fields of a todo, through <see cref="IssuesController.PatchIssue"/>. It carries <c>todo</c> and
/// <c>fields</c>, each field as <c>{ "to": value }</c>, and may add <c>"was"</c> beside it: what the field held when the sender last
/// saw it. A <c>to</c> of null is refused; a field the route refuses a todo is refused in the route's words.
/// </summary>
/// <remarks>
/// A field with a <c>was</c> is checked (<see cref="FieldCheck"/>): written where it still holds the <c>was</c>, left alone where it
/// already holds the <c>to</c>, and held back, with what is there and who put it there, where it holds anything else. The fields
/// with no <c>was</c> are written as they always were, and so are the others of the same change. A <c>was</c> of null says the field
/// held nothing; no <c>was</c> says not to check.
/// </remarks>
public sealed class EditTodoChange : ITodoChangeKind
{
    private static readonly HashSet<string> Known = Fields.NamesOf<IssuePatchRequest>();

    public string Kind => "edit";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Edit);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryObject("fields", out var fields, out var problem)) return TodoChangeOutcome.Refuse(problem!);

        var patch = new JsonObject();
        var checks = new List<(string Name, JsonElement Was, JsonElement To)>();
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
                if (field.Value.TryGetProperty("was", out var was)) checks.Add((field.Name, was, to));
            }
        }

        if (!Fields.TryRead(JsonSerializer.SerializeToElement(patch), out IssuePatchRequest? request, out problem))
            return TodoChangeOutcome.Refuse(problem!);

        // A field the sender says nothing about what it held is written as it always was.
        var candidates = new List<Candidate>();
        var actors = run.Service<IActorDirectory>();
        foreach (var (name, was, to) in checks)
        {
            if (TodoFields.Editable.FirstOrDefault(f => f.Name == name) is not { } row) continue;

            var seen = row.Was(was);
            if (seen.Refusal is not null) return TodoChangeOutcome.Refuse(seen.Refusal);
            var wanted = await row.To(to, actors, ct);
            if (wanted.Refusal is not null) return TodoChangeOutcome.Refuse(wanted.Refusal);
            if (seen.Value is not { } seenValue || wanted.Value is not { } wantedValue) continue;

            candidates.Add(new Candidate(row, seenValue, wantedValue, to.Clone()));
        }

        var key = Fields.Canonical(todo.Key);
        IReadOnlyList<HeldField> held = [];

        if (candidates.Count > 0)
        {
            var judgement = await TodoFields.JudgeAsync(run, key, candidates, ct);
            if (judgement.NoSuchTodo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

            held = judgement.Held;
            foreach (var name in judgement.NotWritten) patch.Remove(name);

            // Nothing left to write is not a call to the route.
            if (patch.Count == 0) return TodoChangeOutcome.Wrote(key, held);

            if (!Fields.TryRead(JsonSerializer.SerializeToElement(patch), out request, out problem))
                return TodoChangeOutcome.Refuse(problem!);
        }

        var answer = await run.Controller<IssuesController>().PatchIssue(todo.Key, request!, ct);
        var outcome = ActionOutcome.From(answer, key, ActionOutcome.NoSuchTodo);

        // A field the route refuses refuses the whole change, held fields and all: nothing is kept.
        return outcome.IsWritten ? TodoChangeOutcome.Wrote(key, held) : outcome;
    }
}
