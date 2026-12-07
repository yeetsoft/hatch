using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>comment</c>: says something on a todo, through <see cref="IssueThreadController.AddComment"/>. It carries <c>todo</c> and
/// <c>body</c>. A todo takes the plain note or a repeat ask, and the route says so. A change with <c>repeat</c> - an object,
/// <c>{ askedBy?, meeting? }</c>, and <c>{}</c> is valid - is a repeat ask: who asked and the meeting's name, written with its
/// own event. A change without it is a plain note, as it always was.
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

        var request = new CommentCreateRequest(body!);
        if (change.Has("repeat") && change.Body.GetProperty("repeat") is { ValueKind: not JsonValueKind.Null } repeat)
        {
            if (repeat.ValueKind != JsonValueKind.Object)
                return TodoChangeOutcome.Refuse("repeat is an object - { \"askedBy\": { \"name\", \"personId\" }, \"meeting\": \"...\" }, or {} for neither");
            if (!Fields.TryRead(repeat, out RepeatAsk? ask, out var repeatProblem)) return TodoChangeOutcome.Refuse(repeatProblem!);

            request = request with { Kind = EfHatchComment.Repeat, AskedBy = ask!.AskedBy, Meeting = ask.Meeting };
        }

        var answer = await run.Controller<IssueThreadController>().AddComment(todo.Key, request, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }

    /// <summary>The <c>repeat</c> object of a change, in the names the wire uses.</summary>
    private sealed record RepeatAsk(AskedByRequest? AskedBy = null, string? Meeting = null);
}
