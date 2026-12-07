using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>comment</c>: says something on a todo, through <see cref="IssueThreadController.AddComment"/>. It carries <c>todo</c> and
/// <c>body</c>. A todo takes the plain note or a repeat ask here, and the route says so. A change with <c>draft</c> or <c>commentKind</c> is refused: a draft is posted through the single route. A change with <c>repeat</c> - an object,
/// <c>{ askedBy?, meeting? }</c>, and <c>{}</c> is valid - is a repeat ask: who asked and the meeting's name, written with its
/// own event. A change without it is a plain note, as it always was.
/// </summary>
public sealed class CommentTodoChange : ITodoChangeKind
{
    public string Kind => "comment";

    /// <summary>The one kind a key sends: it comments on a todo it has, through the same route a member does.</summary>
    public bool AcceptsKey => true;

    /// <summary>Never asked: a key may send a comment. Said in the generic sentence all the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Generic);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        // The queue is the phone's, and a phone never posts a draft. Refused here rather than dropped: this reads only the fields below,
        // so a draft sent along would otherwise be posted as a plain note. (A change's own "kind" is the kind of change, so a comment's
        // kind has no name here at all; a draft named under any other is refused the same.) It holds for a key too, which reaches the
        // queue by the same route.
        if (change.Has("draft") || change.Has("commentKind"))
            return TodoChangeOutcome.Refuse("a draft is posted through POST /issues/{key}/comments - a phone never posts one");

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
