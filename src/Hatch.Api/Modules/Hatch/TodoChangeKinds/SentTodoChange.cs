using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>sent</c>: a person says an agent's draft on a todo was sent, through <see cref="IssueThreadController.PutCommentSent"/>. It carries
/// <c>todo</c>, named by its key or the id of the change that made it, and <c>comment</c>: the id of the draft, a whole number.
/// </summary>
/// <remarks>
/// It never carries <c>"was"</c>: a draft is sent or it is not, so two people who both say it was sent say the same thing, and a draft
/// already marked is written once and answered as it stands. Nothing is sent, and the todo stays open. A comment that is not a draft on
/// that todo is refused in the route's words.
/// </remarks>
public sealed class SentTodoChange : ITodoChangeKind
{
    public string Kind => "sent";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Sent);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var todo = Fields.Todo(change, run);
        if (todo.Key is null) return TodoChangeOutcome.Refuse(todo.Refusal!);

        if (!change.TryWholeNumber("comment", out var comment, out var problem))
            return TodoChangeOutcome.Refuse("comment is the whole number id of the draft");
        if (comment is null) return TodoChangeOutcome.Refuse("a sent change carries \"comment\": the id of the draft that was sent");

        var answer = await run.Controller<IssueThreadController>().PutCommentSent(todo.Key, comment.Value, ct);
        return ActionOutcome.From(answer, Fields.Canonical(todo.Key), ActionOutcome.NoSuchTodo);
    }
}
