using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>comment</c>: says something on a todo, through <see cref="IssueThreadController.AddComment"/>. It carries <c>todo</c> and
/// <c>body</c>. A todo takes the plain note and nothing else, and the route says so.
/// </summary>
public sealed class CommentTodoChange : ITodoChangeKind
{
    public string Kind => "comment";

    /// <summary>The one kind a key sends: it comments on a todo it has, through the same route a member does.</summary>
    public bool AcceptsKey => true;

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryText("body", out var body, out var problem)) return TodoChangeOutcome.Refuse(problem!);

        var answer = await run.Controller<IssueThreadController>().AddComment(todo.Key, new CommentCreateRequest(body!), ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
