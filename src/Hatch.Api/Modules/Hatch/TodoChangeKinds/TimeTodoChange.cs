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
///
/// <para>A person's minutes are kept once. A stretch covers the time from its start for as long as it counted; where that is time
/// already kept for the same person - on any todo, in a list the person has since left too - that part is cut out, and what is left is
/// kept, as one stretch or two. A stretch already kept is never changed by one that arrives later, and two people's time is never cut
/// against each other. A piece under <see cref="MinimumPiece"/> seconds is not kept. The answer is still <c>written</c>, and carries
/// <c>keptSeconds</c>, which is 0 where nothing was kept.</para>
/// </remarks>
public sealed class TimeTodoChange : ITodoChangeKind
{
    public const string Name = "time";

    /// <summary>What a key, or a runner with no key, is refused with.</summary>
    public const string NotAPerson = "keeping time is a person's own, not an agent's";

    /// <summary>The fewest whole seconds a piece of time is kept at. Anything less is not worth a row.</summary>
    public const long MinimumPiece = 10;

    /// <summary>The first half of the advisory lock's key; the second is a hash of the person.</summary>
    private const int LockClass = 0x746d65;

    public const string OnlyATodo = "only a todo takes time";

    public string Kind => Name;

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => NotAPerson;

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

        // A person's minutes are kept once: the first stretch to arrive keeps them. One person's stretches run one after the other, so the
        // second reads what the first kept. The lock is released with the queue's transaction.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({LockClass}, hashtext({me.Id.ToString()}))", ct);

        // Postgres keeps microseconds, so the start is taken there and what is read back lines up with what is cut against.
        var begins = new DateTimeOffset(start.UtcTicks / 10 * 10, TimeSpan.Zero);
        var from = begins.UtcTicks;
        var to = from + counted * TimeSpan.TicksPerSecond;
        var windowEnd = new DateTimeOffset(to, TimeSpan.Zero);

        // Kept stretches never overlap, so of those starting before this one, only the latest can reach into it. A list the person has
        // left hides its todos behind the query filter, and its time still counts.
        var inside = await db.TodoTimes.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.PersonId == me.Id && t.StartedAt >= begins && t.StartedAt < windowEnd)
            .Select(t => new { t.StartedAt, t.CountedSeconds })
            .ToListAsync(ct);
        var before = await db.TodoTimes.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.PersonId == me.Id && t.StartedAt < begins)
            .OrderByDescending(t => t.StartedAt)
            .Select(t => new { t.StartedAt, t.CountedSeconds })
            .Take(1)
            .ToListAsync(ct);

        var covered = before.Concat(inside)
            .Select(t => (Start: t.StartedAt.UtcTicks, End: t.StartedAt.UtcTicks + t.CountedSeconds * TimeSpan.TicksPerSecond))
            .Where(t => t.End > from)
            .OrderBy(t => t.Start)
            .ToList();

        var pieces = new List<(long Start, long End)>();
        var cursor = from;
        foreach (var (coveredStart, coveredEnd) in covered)
        {
            if (coveredStart > cursor) pieces.Add((cursor, Math.Min(coveredStart, to)));
            cursor = Math.Max(cursor, coveredEnd);
            if (cursor >= to) break;
        }

        if (cursor < to) pieces.Add((cursor, to));

        var kept = 0L;
        var whole = pieces.Count == 1 && pieces[0].Start == from && pieces[0].End == to;
        foreach (var (pieceStart, pieceEnd) in pieces)
        {
            var seconds = (pieceEnd - pieceStart) / TimeSpan.TicksPerSecond;
            if (seconds < MinimumPiece) continue;

            db.TodoTimes.Add(new EfHatchTodoTime
            {
                IssueId = todo.Id,
                PersonId = me.Id,
                StartedAt = new DateTimeOffset(pieceStart, TimeSpan.Zero),
                // A stretch nothing cut is kept as sent; a piece of one that was cut ran for as long as it counted.
                RanSeconds = whole ? ran : seconds,
                CountedSeconds = seconds,
                ChangeId = change.Id,
                ReceivedAt = now,
            });
            kept += seconds;
        }

        return TodoChangeOutcome.Kept(Fields.Canonical(name.Key), kept);
    }
}
