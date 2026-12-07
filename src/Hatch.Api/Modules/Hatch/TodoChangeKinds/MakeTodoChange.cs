using System.Text.Json;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>make</c>: adds a todo to a list, through <see cref="ListsController.AddTodo"/>. It carries <c>list</c> and
/// <c>fields</c>, the body of that route: <c>title</c>, <c>description</c>, <c>dueAt</c>, <c>assignee</c>, <c>askedBy</c>
/// and <c>source</c>. The answer is the new todo's key, which a later change may name by this change's id.
/// </summary>
public sealed class MakeTodoChange : ITodoChangeKind
{
    // Pulling a todo in from a ticket is the board's, through the route; a queue does not make that link.
    private static readonly HashSet<string> Known = Fields.NamesOf<TodoCreateRequest>()
        .Where(name => name != "filedFromKey").ToHashSet(StringComparer.Ordinal);

    /// <summary>The kind's name, for the queue to find the makes a sender has sent before.</summary>
    public const string Name = "make";

    public string Kind => Name;

    public bool MakesATodo => true;

    /// <summary>A split names a todo and is a person's own, in the split's sentence. Any other make names none, and a key is told it may only comment.</summary>
    public string KeyRefusal(TodoChange change) =>
        change.TryObject("fields", out var fields, out _) && fields is { ValueKind: JsonValueKind.Object } given
        && given.TryGetProperty("splitFromKey", out var split) && split.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(split.GetString())
            ? ListsController.NotAPersonSplit
            : TodoChangeQueue.KeyMayOnlyComment;

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        if (!change.TryText("list", out var list, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryObject("fields", out var fields, out problem)) return TodoChangeOutcome.Refuse(problem!);

        var request = new TodoCreateRequest(null, null, null, null);
        if (fields is { } given)
        {
            foreach (var field in given.EnumerateObject())
                if (!Known.Contains(field.Name))
                    return TodoChangeOutcome.Refuse($"a todo has no field called \"{field.Name}\" - it has {string.Join(", ", Known.Order(StringComparer.Ordinal))}");

            if (!Fields.TryRead(given, out request, out problem)) return TodoChangeOutcome.Refuse(problem!);
        }

        // A queued make may name the first by the id of the change that made it, as any todo is named here.
        if (!string.IsNullOrEmpty(request!.SplitFromKey))
        {
            var named = run.Resolve(request.SplitFromKey);
            if (named.Key is null) return TodoChangeOutcome.Refuse(named.Refusal!);
            request = request with { SplitFromKey = named.Key };
        }

        var answer = await run.Controller<ListsController>().AddTodo(list ?? "", request!, ct);

        // The key is the one the route gave the new todo.
        if (answer.Result is ObjectResult { Value: IssueDto made, StatusCode: >= 200 and < 300 }) return TodoChangeOutcome.Wrote(made.Key);
        return ActionOutcome.From(answer, "", ActionOutcome.NoSuchList);
    }
}
