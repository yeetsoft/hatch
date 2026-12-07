using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>today</c>: moves the sender's own today line in a list, through <see cref="ListsController.PutToday"/>. It carries
/// <c>list</c> and <c>after</c>: the todo the line sits under, by its key or the id of the change that made it. An empty
/// <c>after</c> puts the line at the top, so nothing is today. The answer is the list's key.
/// </summary>
public sealed class TodayTodoChange : ITodoChangeKind
{
    public string Kind => "today";

    /// <summary>Names no todo, so a key keeps the queue's old sentence.</summary>
    public string KeyRefusal(TodoChange change) => TodoChangeQueue.KeyMayOnlyComment;

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        if (!change.TryText("list", out var list, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("after", out var after, out problem)) return TodoChangeOutcome.Refuse(problem!);

        string? afterKey = null;
        if (!string.IsNullOrWhiteSpace(after))
        {
            var named = run.Resolve(after);
            if (named.Key is null) return TodoChangeOutcome.Refuse(named.Refusal!);
            afterKey = named.Key;
        }

        var answer = await run.Controller<ListsController>().PutToday(list ?? "", new TodoTodayRequest(afterKey), ct);
        return ActionOutcome.From(answer, (list ?? "").Trim().ToUpperInvariant(), ActionOutcome.NoSuchList);
    }
}
