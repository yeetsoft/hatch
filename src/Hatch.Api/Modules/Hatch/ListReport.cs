using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything <c>GET /lists/{key}/report</c> answers for one list: what came in and what went out over a
/// period, and the time its todos had in it. A static beside <see cref="ListHeard"/>.
/// </summary>
/// <remarks>
/// <para>The counts are read from the trail, by <see cref="EfHatchIssueEvent.At"/> - when a thing happened,
/// not when it reached Hatch - so a period that has ended reads the same however the todo moves after it.
/// Nothing is taken from the column a todo stands in today. Titles and names are the todo's own, as they
/// stand now.</para>
///
/// <para>A todo comes in at its <c>created</c> event. It goes out once, if it is closed at the period's
/// end: a close starts a closed run, a reopen ends it, and the todo goes out at the start of the run still
/// unbroken at the end, with the latest state in it. So done changed to dropped without a reopen is not a
/// second exit.</para>
///
/// <para>Time is read from the stretches, not the trail. A stretch covers the time from its start for as long
/// as it counted, and only the part inside the period is counted, whatever became of the todo.</para>
///
/// <para>Three reads and the directory's one list, however many todos the list holds.</para>
/// </remarks>
public static class ListReport
{
    /// <summary>The longest period a report covers.</summary>
    public const int MaxDays = 366;

    /// <summary>How many of the oldest open todos a report names.</summary>
    private const int OldestOpenShown = 5;

    /// <summary>One status change that said which state the todo was put in.</summary>
    private sealed record Change(long Id, DateTimeOffset At, string State);

    /// <summary>A todo and the part of its trail the report reads.</summary>
    private sealed record Todo(
        int Number, string Title, string? AskerName, Guid? AskerPersonId, string? SourceKind,
        DateTimeOffset MadeAt, IReadOnlyList<Change> Changes);

    /// <summary>The seconds one stretch put inside the period, with the todo and the person it was for.</summary>
    private sealed record Stretch(
        int Number, string Title, string? AskerName, Guid? AskerPersonId, Guid PersonId, long Seconds);

    /// <summary>A todo that went out: when its unbroken closed run began, and the latest state in it.</summary>
    private sealed record Exit(Todo Todo, DateTimeOffset At, string State);

    /// <param name="db">The request's own context: the query filters are what keep a list to its members.</param>
    /// <param name="actors">Which people still exist, and what they are called.</param>
    /// <param name="list">The list, already found for this caller.</param>
    /// <param name="from">The first instant of the period.</param>
    /// <param name="to">The first instant past the period.</param>
    /// <param name="offsetMinutes">The reader's minutes east of UTC, which decides every day.</param>
    /// <param name="readAt">The server's clock, read once: nothing after it is counted.</param>
    /// <param name="ct">The request's own.</param>
    public static async Task<ListReportDto> ReadAsync(
        HatchContext db, IActorDirectory actors, EfHatchProject list,
        DateTimeOffset from, DateTimeOffset to, int offsetMinutes, DateTimeOffset readAt, CancellationToken ct)
    {
        var todos = await ReadTodosAsync(db, list, ct);
        var people = (await actors.LiveAsync(ct)).Where(a => a.Kind == ActorKind.Person).ToDictionary(a => a.Id, a => a.Name);
        var live = people.Keys.ToHashSet();

        bool BeforeEnd(DateTimeOffset at) => at < to && at <= readAt;
        bool Counted(DateTimeOffset at) => at >= from && BeforeEnd(at);

        var cameIn = todos.Where(t => Counted(t.MadeAt)).ToList();
        var wentOut = new List<Exit>();
        var openAtEnd = new List<Todo>();
        var openAtStart = 0;

        foreach (var todo in todos)
        {
            if (todo.MadeAt < from && todo.MadeAt <= readAt
                && ClosedRun(todo, at => at < from && at <= readAt) is null)
                openAtStart++;

            if (!BeforeEnd(todo.MadeAt)) continue;

            if (ClosedRun(todo, BeforeEnd) is not { } run) openAtEnd.Add(todo);
            else if (Counted(run.At)) wentOut.Add(run);
        }

        var done = wentOut.Where(x => x.State == TodoStates.Done).ToList();
        var dropped = wentOut.Where(x => x.State == TodoStates.Dropped).ToList();

        AskedByDto? AskedBy(string? name, Guid? personId) => name is null
            ? null
            : new AskedByDto(name, personId is { } id && live.Contains(id) ? id : null);

        string KeyOf(int number) => IssueKey.Format(list.Key, number);

        var stretches = await ReadTimeAsync(db, list, from, to < readAt ? to : readAt, ct);
        var time = new ListReportTimeDto(
            stretches.Sum(s => s.Seconds),
            TimeShares.Order(stretches
                .GroupBy(s => s.PersonId)
                .Select(g => new TodoTimePersonDto(g.Key, people.GetValueOrDefault(g.Key), g.Sum(s => s.Seconds)))),
            stretches
                .GroupBy(s => s.Number)
                .Select(g => (Todo: g.First(), Seconds: g.Sum(s => s.Seconds)))
                .OrderByDescending(x => x.Seconds).ThenBy(x => x.Todo.Number)
                .Select(x => new ListReportTimeTodoDto(
                    KeyOf(x.Todo.Number), x.Todo.Title, AskedBy(x.Todo.AskerName, x.Todo.AskerPersonId), x.Seconds))
                .ToList());

        return new ListReportDto(
            from,
            to,
            offsetMinutes,
            readAt,
            new ListReportTotalsDto(
                cameIn.Count, done.Count, dropped.Count, openAtStart, openAtEnd.Count,
                MedianSeconds(done.Select(x => x.At - x.Todo.MadeAt))),
            Days(cameIn, wentOut, from, to, offsetMinutes),
            Askers(todos, cameIn, done, dropped, live),
            Sources(cameIn),
            wentOut
                .OrderBy(x => x.At).ThenBy(x => x.Todo.Number)
                .Select(x => new ListReportExitDto(
                    KeyOf(x.Todo.Number), x.Todo.Title, AskedBy(x.Todo.AskerName, x.Todo.AskerPersonId), x.State, x.At))
                .ToList(),
            openAtEnd
                .OrderBy(t => t.MadeAt).ThenBy(t => t.Number)
                .Take(OldestOpenShown)
                .Select(t => new ListReportOpenDto(KeyOf(t.Number), t.Title, AskedBy(t.AskerName, t.AskerPersonId), t.MadeAt))
                .ToList(),
            time);
    }

    /// <summary>The list's todos with their trail. A todo with no <c>created</c> event never came in, and is left out.</summary>
    private static async Task<List<Todo>> ReadTodosAsync(HatchContext db, EfHatchProject list, CancellationToken ct)
    {
        var rows = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo)
            .Select(i => new { i.Id, i.Number, i.Title, i.AskedByName, i.AskedByPersonId, i.SourceKind })
            .ToListAsync(ct);

        var events = (await db.IssueEvents.AsNoTracking()
                .Where(e => e.Issue!.ProjectId == list.Id && e.Issue.Type == EfHatchIssue.Todo
                    && (e.Kind == EfHatchIssueEvent.Created || e.Kind == EfHatchIssueEvent.StatusChanged))
                .Select(e => new { e.Id, e.IssueId, e.Kind, e.At, e.Payload })
                .ToListAsync(ct))
            .ToLookup(e => e.IssueId);

        var todos = new List<Todo>(rows.Count);
        foreach (var row in rows)
        {
            var trail = events[row.Id].OrderBy(e => e.At).ThenBy(e => e.Id).ToList();
            if (trail.FirstOrDefault(e => e.Kind == EfHatchIssueEvent.Created) is not { } made) continue;

            var changes = trail
                .Where(e => e.Kind == EfHatchIssueEvent.StatusChanged)
                .Select(e => (e.Id, e.At, State: StateOf(e.Payload)))
                .Where(e => e.State is not null)
                .Select(e => new Change(e.Id, e.At, e.State!))
                .ToList();

            todos.Add(new Todo(
                row.Number, row.Title, AskerOf(row.AskedByName), row.AskedByPersonId, row.SourceKind,
                made.At, changes));
        }

        return todos;
    }

    /// <summary>
    /// The part of every stretch on the list's todos that falls between <paramref name="from"/> and
    /// <paramref name="end"/>, in whole seconds; a stretch with none of it there is left out. The todos are the
    /// stretches' own, not <see cref="ReadTodosAsync"/>'s, so time is counted whatever the trail says.
    /// </summary>
    private static async Task<List<Stretch>> ReadTimeAsync(
        HatchContext db, EfHatchProject list, DateTimeOffset from, DateTimeOffset end, CancellationToken ct)
    {
        var rows = await db.TodoTimes.AsNoTracking()
            .Where(t => t.Issue!.ProjectId == list.Id && t.Issue.Type == EfHatchIssue.Todo
                && t.StartedAt < end && t.StartedAt.AddSeconds(t.CountedSeconds) > from)
            .Select(t => new
            {
                t.Issue!.Number, t.Issue.Title, t.Issue.AskedByName, t.Issue.AskedByPersonId,
                t.PersonId, t.StartedAt, t.CountedSeconds,
            })
            .ToListAsync(ct);

        return rows
            .Select(row =>
            {
                var starts = row.StartedAt > from ? row.StartedAt : from;
                var ends = row.StartedAt.AddSeconds(row.CountedSeconds);
                if (ends > end) ends = end;
                return new Stretch(
                    row.Number, row.Title, AskerOf(row.AskedByName), row.AskedByPersonId, row.PersonId,
                    (ends - starts).Ticks / TimeSpan.TicksPerSecond);
            })
            .Where(s => s.Seconds > 0)
            .ToList();
    }

    /// <summary>The asker's name without its end spaces, or null where nobody is named.</summary>
    private static string? AskerOf(string? name) => name?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>The state a status change put the todo in, or null where the payload does not say.</summary>
    private static string? StateOf(string? payload)
    {
        if (string.IsNullOrEmpty(payload)) return null;

        using var json = JsonDocument.Parse(payload);
        return json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty("state", out var state)
            && state.ValueKind == JsonValueKind.String
            && TodoStates.IsKnown(state.GetString())
                ? state.GetString()
                : null;
    }

    /// <summary>The closed run still unbroken after the changes <paramref name="seen"/> lets through, or null where the todo is open then.</summary>
    private static Exit? ClosedRun(Todo todo, Func<DateTimeOffset, bool> seen)
    {
        Exit? run = null;
        foreach (var change in todo.Changes.Where(c => seen(c.At)))
        {
            run = change.State == TodoStates.Open ? null
                : run is null ? new Exit(todo, change.At, change.State)
                : run with { State = change.State };
        }

        return run;
    }

    /// <summary>The middle of the times, or the mean of the middle two, in whole seconds. Null where there are none.</summary>
    private static long? MedianSeconds(IEnumerable<TimeSpan> times)
    {
        var sorted = times.Select(t => t.Ticks).Order().ToList();
        if (sorted.Count == 0) return null;

        var upper = sorted[sorted.Count / 2];
        var lower = sorted[(sorted.Count - 1) / 2];
        return (lower + (upper - lower) / 2) / TimeSpan.TicksPerSecond;
    }

    /// <summary>One row for each of the reader's days the period touches, empty ones and future ones included.</summary>
    private static List<ListReportDayDto> Days(
        List<Todo> cameIn, List<Exit> wentOut, DateTimeOffset from, DateTimeOffset to, int offsetMinutes)
    {
        if (from >= to) return [];

        var first = AmbitionProgress.DayOf(from, offsetMinutes);
        var last = AmbitionProgress.DayOf(to.AddTicks(-1), offsetMinutes);

        var made = cameIn.CountBy(t => AmbitionProgress.DayOf(t.MadeAt, offsetMinutes)).ToDictionary();
        var exits = wentOut.CountBy(x => (Day: AmbitionProgress.DayOf(x.At, offsetMinutes), x.State)).ToDictionary();

        return Enumerable.Range(0, last.DayNumber - first.DayNumber + 1)
            .Select(first.AddDays)
            .Select(day => new ListReportDayDto(
                day,
                made.GetValueOrDefault(day),
                exits.GetValueOrDefault((day, TodoStates.Done)),
                exits.GetValueOrDefault((day, TodoStates.Dropped))))
            .ToList();
    }

    /// <summary>
    /// One row for each name with something counted, ignoring case, and one for the todos nobody is named on.
    /// The spelling is the newest todo's and the login the newest one's with a person who still exists, both
    /// read over every todo of the list rather than the period's.
    /// </summary>
    private static List<ListReportAskerDto> Askers(
        List<Todo> todos, List<Todo> cameIn, List<Exit> done, List<Exit> dropped, HashSet<Guid> live)
    {
        var came = Tally(cameIn);
        var closed = Tally(done.Select(x => x.Todo));
        var left = Tally(dropped.Select(x => x.Todo));

        return todos
            .GroupBy(t => t.AskerName ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var newestFirst = group.OrderByDescending(t => t.MadeAt).ThenByDescending(t => t.Number).ToList();
                var name = newestFirst[0].AskerName;
                var login = name is null
                    ? null
                    : newestFirst.Select(t => t.AskerPersonId).FirstOrDefault(id => id is { } person && live.Contains(person));
                return new ListReportAskerDto(
                    name, login,
                    came.GetValueOrDefault(group.Key), closed.GetValueOrDefault(group.Key), left.GetValueOrDefault(group.Key));
            })
            .Where(row => row.CameIn + row.Done + row.Dropped > 0)
            .OrderByDescending(row => row.CameIn)
            .ThenBy(row => row.Name is null)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        static Dictionary<string, int> Tally(IEnumerable<Todo> todos) =>
            todos.CountBy(t => t.AskerName ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Where the todos that came in were asked from.</summary>
    private static ListReportSourcesDto Sources(List<Todo> cameIn)
    {
        int meeting = 0, slack = 0, email = 0, other = 0, none = 0;
        foreach (var todo in cameIn)
        {
            switch (todo.SourceKind)
            {
                case null: none++; break;
                case "meeting": meeting++; break;
                case "slack": slack++; break;
                case "email": email++; break;
                default: other++; break;
            }
        }

        return new ListReportSourcesDto(meeting, slack, email, other, none);
    }
}
