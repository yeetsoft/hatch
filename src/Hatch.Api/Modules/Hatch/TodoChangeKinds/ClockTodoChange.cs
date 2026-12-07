using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>clock</c>: turns the sender's Peck clock on or off. It carries <c>on</c>, <c>true</c> or <c>false</c>, and names no todo.
/// </summary>
/// <remarks>
/// <para>The write is <see cref="MeClockController.PutClock"/>'s own, so a person's setting is saved one way whichever door it came in
/// by. A key never reaches it: the queue refuses every kind but <c>comment</c> to a key before it is applied. The route's checks are in
/// its action, which is what a handler reaches, so a runner with no key that names itself is refused with its sentence, and the queue
/// passes it on word for word. A change that is not boolean is refused before the route is
/// asked.</para>
///
/// <para>Peck being off is answered for the whole queue by <see cref="TodoChangesController"/>, so nothing here asks. The answer is
/// <c>written</c>, or <c>already_written</c> for a resend, which the queue answers from its record of the change before this runs. The
/// record's key is the empty text, as a change that names no todo carries nothing else. Saving the same value again is not a clash:
/// nothing here is held back.</para>
/// </remarks>
public sealed class ClockTodoChange : ITodoChangeKind
{
    public const string Name = "clock";

    public string Kind => Name;

    /// <summary>Names no todo, so a key keeps the queue's old sentence.</summary>
    public string KeyRefusal(TodoChange change) => TodoChangeQueue.KeyMayOnlyComment;

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        if (!change.TryBool("on", out var on, out var problem)) return TodoChangeOutcome.Refuse(problem!);

        var answer = await run.Controller<MeClockController>().PutClock(new PutClockRequest(on), ct);
        return ActionOutcome.From(answer, "", ActionOutcome.NoSuchTodo);
    }
}
