using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>time</c>: keeps a stretch of the caller's time against a todo. It carries <c>todo</c>, <c>startedAt</c>, <c>ranSeconds</c> and,
/// optionally, <c>countedSeconds</c>, which is <c>ranSeconds</c> where it is left out. Both are whole seconds.
/// </summary>
/// <remarks>
/// <para>The person is always the caller, and the change has no field to name anybody else. A key is refused, and so is a runner with
/// no key that names itself: a person's time is their own, not an agent's. The route takes keys, so the handler is where that is said.</para>
///
/// <para>Time never clashes, so the answer is <c>written</c>, or <c>already_written</c> for a resend, which the queue answers from the
/// record of the change before this runs. A stretch is not an issue event and does not touch the todo's <c>UpdatedAt</c>: nothing
/// built for the board reads it. A todo that is done or dropped still takes time, and <c>happenedAt</c> is not read: <c>startedAt</c>
/// is the time.</para>
///
/// <para>Counted is never more than ran, and neither is zero or less, judged on the numbers as sent. A start ahead of the server's
/// clock is taken as the server's time, and a stretch that would end after the clock is cut to end at it. Where that leaves no whole
/// second, the stretch has not happened yet and is refused.</para>
/// </remarks>
public sealed class TimeTodoChange : ITodoChangeKind
{
    public const string Name = "time";

    /// <summary>What a key, or a runner with no key, is refused with.</summary>
    public const string NotAPerson = "keeping time is a person's own, not an agent's";

    public const string OnlyATodo = "only a todo takes time";

    public string Kind => Name;

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var db = run.Service<HatchContext>();
        var actors = run.Service<IActorDirectory>();

        if (await run.Service<ICallerIdentity>().IsProgramAsync(ct)
            || await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me)
            return TodoChangeOutcome.Refuse(NotAPerson);

        var name = Fields.Todo(change, run);
        if (name.Key is null) return TodoChangeOutcome.Refuse(name.Refusal!);

        if (!IssueKey.TryParse(name.Key, out var projectKey, out var number)) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);
        var todo = await db.Issues.AsNoTracking().WithKey(projectKey, number).Select(i => new { i.Id, i.Type }).FirstOrDefaultAsync(ct);
        if (todo is null) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);
        if (todo.Type != EfHatchIssue.Todo) return TodoChangeOutcome.Refuse(OnlyATodo);

        if (!change.TryTime("startedAt", out var sentStart, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (sentStart is not { } startedAt) return TodoChangeOutcome.Refuse("startedAt is when the stretch started");

        if (!change.TryWholeNumber("ranSeconds", out var sentRan, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (sentRan is not { } ran) return TodoChangeOutcome.Refuse("ranSeconds is how many whole seconds the clock ran");

        if (!change.TryWholeNumber("countedSeconds", out var sentCounted, out problem)) return TodoChangeOutcome.Refuse(problem!);
        var counted = sentCounted ?? ran;

        if (ran < 1) return TodoChangeOutcome.Refuse("ranSeconds is at least 1");
        if (counted < 1) return TodoChangeOutcome.Refuse("countedSeconds is at least 1");
        if (counted > ran) return TodoChangeOutcome.Refuse("countedSeconds is never more than ranSeconds");

        var now = run.Service<TimeProvider>().GetUtcNow();
        var start = startedAt.ToUniversalTime();
        if (start > now) start = now;
        ran = Math.Min(ran, (long)Math.Floor((now - start).TotalSeconds));
        counted = Math.Min(counted, ran);
        if (ran < 1) return TodoChangeOutcome.Refuse("that stretch has not happened yet");

        db.TodoTimes.Add(new EfHatchTodoTime
        {
            IssueId = todo.Id,
            PersonId = me.Id,
            StartedAt = start,
            RanSeconds = ran,
            CountedSeconds = counted,
            ChangeId = change.Id,
            ReceivedAt = now,
        });

        return TodoChangeOutcome.Wrote(Fields.Canonical(name.Key));
    }
}
