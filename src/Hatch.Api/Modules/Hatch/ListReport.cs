using System.Text.Json;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything <c>GET /lists/{key}/report</c> answers for one list: what came in and what went out over a
/// period, the time its todos had in it, and the tickets its todos sent to engineering. A static beside
/// <see cref="ListHeard"/>.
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
/// <para>A repeat ask is counted from its <c>repeat_asked</c> event, which is written with its comment and at the
/// same time. It is not a todo coming in, so no other figure sees it. A todo in the period's repeat asks counts
/// once however many it had; an open todo's times asked is one plus every repeat ask up to the period's end.</para>
///
/// <para>Time is read from the stretches, not the trail. A stretch covers the time from its start for as long
/// as it counted, and only the part inside the period is counted, whatever became of the todo.</para>
///
/// <para>A ticket is the list's while a link to it stands: it was filed from a todo, a todo waits on it, or a
/// todo was made from it (Pull in). It is sent by the first two alone, once, on the earliest of the day it was
/// filed and the day each standing wait began. It is shipped while it stands in a done column, on its
/// <see cref="EfHatchIssue.ClosedAt"/>, and shelved while it stands in a deferred one, on its latest move: a
/// deferred column sets no closing time. A wait's day is its <c>dependency_added</c> event's, found by the
/// time the two were written rather than by the ticket's key, which changes when a ticket changes project.</para>
///
/// <para>A ticket of a board the reader may not see is counted and never named. <see cref="ReadTicketsAsync"/>
/// reads past the query filters for what counting needs, and the names come from a second read through them.</para>
///
/// <para>Written for the client, the read leaves out every todo marked <see cref="EfHatchIssue.LeftOutOfReport"/>:
/// its todo, its stretches and its links are dropped once, as they are read, so every count, row, title, key and
/// time below is worked out from what is left. <see cref="ListReportLeftOutDto"/> is worked out from the whole and
/// answered by both readers.</para>
///
/// <para>Six reads and the directory's one list, however many todos and tickets the list holds.</para>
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
        DateTimeOffset MadeAt, IReadOnlyList<Change> Changes, IReadOnlyList<DateTimeOffset> RepeatedAt, bool LeftOut);

    /// <summary>The seconds one stretch put inside the period, with the todo and the person it was for.</summary>
    private sealed record Stretch(
        int Number, string Title, string? AskerName, Guid? AskerPersonId, Guid PersonId, long Seconds, bool LeftOut);

    /// <summary>A todo that went out: when its unbroken closed run began, and the latest state in it.</summary>
    private sealed record Exit(Todo Todo, DateTimeOffset At, string State);

    /// <summary>What a todo's links hang off, whatever its trail says. <paramref name="FiledFromId"/> is the ticket it was made from.</summary>
    private sealed record TodoRow(long Id, int Number, long? FiledFromId, bool LeftOut);

    /// <summary>One event of one of the list's todos.</summary>
    private sealed record TrailEvent(
        long Id, long TodoId, string Kind, DateTimeOffset At, DateTimeOffset? ArrivedAt, string? Payload);

    /// <summary>A wait that stands: the todo, the ticket, and when its row was written.</summary>
    private sealed record Wait(long TodoId, long TicketId, DateTimeOffset RowAt);

    /// <summary>What counting reads of a ticket, whether or not the reader may see it: no key, title, type or column name.</summary>
    private sealed record Ticket(
        long Id, long? FiledFromId, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt, bool IsTerminal, bool IsDeferred,
        DateTimeOffset? MadeAt, DateTimeOffset? MovedAt);

    /// <summary>What names a ticket the reader may see.</summary>
    private sealed record Name(string ProjectKey, int Number, string Title, string Type);

    /// <summary>One of the list's tickets: the numbers of the todos linked to it, its name where the reader may see it, and when it was first sent.</summary>
    private sealed record Linked(Ticket Ticket, Name? Name, SortedSet<int> Numbers, DateTimeOffset? SentAt)
    {
        public DateTimeOffset? ShippedAt => Ticket is { IsTerminal: true, IsDeferred: false } ? Ticket.ClosedAt : null;
    }

    /// <param name="db">The request's own context: the query filters are what keep a list to its members.</param>
    /// <param name="actors">Which people still exist, and what they are called.</param>
    /// <param name="list">The list, already found for this caller.</param>
    /// <param name="from">The first instant of the period.</param>
    /// <param name="to">The first instant past the period.</param>
    /// <param name="offsetMinutes">The reader's minutes east of UTC, which decides every day.</param>
    /// <param name="readAt">The server's clock, read once: nothing after it is counted.</param>
    /// <param name="forClient">Whether the read is written for the client: a todo marked left out of the report is then in none of it.</param>
    /// <param name="ct">The request's own.</param>
    public static async Task<ListReportDto> ReadAsync(
        HatchContext db, IActorDirectory actors, EfHatchProject list,
        DateTimeOffset from, DateTimeOffset to, int offsetMinutes, DateTimeOffset readAt, bool forClient, CancellationToken ct)
    {
        var (todos, rows, trail) = await ReadTodosAsync(db, list, ct);
        var stretches = await ReadTimeAsync(db, list, from, to < readAt ? to : readAt, ct);
        var people = (await actors.LiveAsync(ct)).Where(a => a.Kind == ActorKind.Person).ToDictionary(a => a.Id, a => a.Name);
        var live = people.Keys.ToHashSet();

        bool BeforeEnd(DateTimeOffset at) => at < to && at <= readAt;
        bool Counted(DateTimeOffset at) => at >= from && BeforeEnd(at);

        // Worked out from every todo, before the client's filter drops the left-out ones, so both readers say the same.
        var leftOut = LeftOutOf(todos, stretches, Counted, BeforeEnd);
        if (forClient)
        {
            todos = todos.Where(t => !t.LeftOut).ToList();
            rows = rows.Where(r => !r.LeftOut).ToList();
            stretches = stretches.Where(s => !s.LeftOut).ToList();
        }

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

        var tickets = await ReadLinkedAsync(db, rows, trail, ct);
        var sent = Ordered(tickets.Where(t => t.SentAt is { } at && Counted(at)), t => t.SentAt!.Value)
            .Select(t =>
            {
                var (key, title, type, todoKeys) = Row(t, KeyOf);
                return new ListReportSentDto(key, title, type, todoKeys, t.ShippedAt is { } at && BeforeEnd(at));
            })
            .ToList();
        var shipped = Ordered(tickets.Where(t => t.ShippedAt is { } at && Counted(at)), t => t.ShippedAt!.Value)
            .Select(t => Row(t, KeyOf))
            .ToList();
        var shelved = tickets.Count(t => t.Ticket.IsDeferred && Counted(t.Ticket.MovedAt ?? t.Ticket.CreatedAt));
        var cameBack = rows.Count(row => trail[row.Id].Any(e => e.Kind == EfHatchIssueEvent.InboxChanged
            && Counted(e.At) && TextOf(e.Payload, "reason") is TodoInbox.Landed or TodoInbox.Shelved));
        var repeatAsks = rows
            .Select(row => trail[row.Id].Count(e => e.Kind == EfHatchIssueEvent.RepeatAsked && Counted(e.At)))
            .Where(count => count > 0)
            .ToList();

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
                .Select(t => new ListReportOpenDto(
                    KeyOf(t.Number), t.Title, AskedBy(t.AskerName, t.AskerPersonId), t.MadeAt,
                    1 + t.RepeatedAt.Count(BeforeEnd)))
                .ToList(),
            time,
            sent,
            shipped,
            shelved,
            cameBack,
            repeatAsks.Count,
            repeatAsks.Sum(),
            leftOut);
    }

    /// <summary>
    /// What the todos marked left out of the report did in the period: how many of them came in, went out or had
    /// time, each once, and the seconds of time they had.
    /// </summary>
    private static ListReportLeftOutDto LeftOutOf(
        List<Todo> todos, List<Stretch> stretches, Func<DateTimeOffset, bool> counted, Func<DateTimeOffset, bool> beforeEnd)
    {
        var numbers = new HashSet<int>();
        foreach (var todo in todos.Where(t => t.LeftOut))
        {
            if (counted(todo.MadeAt)
                || (beforeEnd(todo.MadeAt) && ClosedRun(todo, beforeEnd) is { } run && counted(run.At)))
                numbers.Add(todo.Number);
        }

        var time = stretches.Where(s => s.LeftOut).ToList();
        numbers.UnionWith(time.Select(s => s.Number));
        return new ListReportLeftOutDto(numbers.Count, time.Sum(s => s.Seconds));
    }

    /// <summary>
    /// The list's todos with their trail. A todo with no <c>created</c> event never came in, and is left out of the
    /// first answer; its links and its trail are still in the other two.
    /// </summary>
    private static async Task<(List<Todo> Todos, List<TodoRow> Rows, ILookup<long, TrailEvent> Trail)> ReadTodosAsync(
        HatchContext db, EfHatchProject list, CancellationToken ct)
    {
        var rows = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo)
            .Select(i => new { i.Id, i.Number, i.Title, i.AskedByName, i.AskedByPersonId, i.SourceKind, i.FiledFromId, i.LeftOutOfReport })
            .ToListAsync(ct);

        var events = (await db.IssueEvents.AsNoTracking()
                .Where(e => e.Issue!.ProjectId == list.Id && e.Issue.Type == EfHatchIssue.Todo
                    && (e.Kind == EfHatchIssueEvent.Created || e.Kind == EfHatchIssueEvent.StatusChanged
                        || e.Kind == EfHatchIssueEvent.DependencyAdded || e.Kind == EfHatchIssueEvent.InboxChanged
                        || e.Kind == EfHatchIssueEvent.RepeatAsked))
                .Select(e => new TrailEvent(e.Id, e.IssueId, e.Kind, e.At, e.ArrivedAt, e.Payload))
                .ToListAsync(ct))
            .ToLookup(e => e.TodoId);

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
                made.At, changes,
                trail.Where(e => e.Kind == EfHatchIssueEvent.RepeatAsked).Select(e => e.At).ToList(),
                row.LeftOutOfReport));
        }

        return (todos, rows.Select(r => new TodoRow(r.Id, r.Number, r.FiledFromId, r.LeftOutOfReport)).ToList(), events);
    }

    /// <summary>Every ticket a todo of the list has a standing link to, each once.</summary>
    private static async Task<List<Linked>> ReadLinkedAsync(
        HatchContext db, List<TodoRow> todos, ILookup<long, TrailEvent> trail, CancellationToken ct)
    {
        var numberOf = todos.ToDictionary(t => t.Id, t => t.Number);
        var todoIds = numberOf.Keys.ToList();

        var waits = await db.Dependencies.AsNoTracking()
            .Where(d => todoIds.Contains(d.IssueId))
            .Select(d => new Wait(d.IssueId, d.DependsOnId, d.CreatedAt))
            .ToListAsync(ct);
        var waitsOn = waits.ToLookup(w => w.TicketId);
        var pulledIn = todos.Where(t => t.FiledFromId is not null).ToLookup(t => t.FiledFromId!.Value, t => t.Number);

        var tickets = await ReadTicketsAsync(
            db, todoIds, waits.Select(w => w.TicketId).Concat(pulledIn.Select(g => g.Key)).Distinct().ToList(), ct);

        // Through the filters: a ticket this read does not hand back is one the reader may not see.
        var ticketIds = tickets.Select(t => t.Id).ToList();
        var names = (await db.Issues.AsNoTracking().BoardsOnly()
                .Where(i => ticketIds.Contains(i.Id))
                .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, i.Title, i.Type })
                .ToListAsync(ct))
            .ToDictionary(i => i.Id, i => new Name(i.ProjectKey, i.Number, i.Title, i.Type));

        DateTimeOffset DayOf(Wait wait) =>
            trail[wait.TodoId]
                .Where(e => e.Kind == EfHatchIssueEvent.DependencyAdded && (e.ArrivedAt ?? e.At) == wait.RowAt)
                .Min(e => (DateTimeOffset?)e.At) ?? wait.RowAt;

        return tickets
            .Select(ticket =>
            {
                var numbers = new SortedSet<int>(pulledIn[ticket.Id]);
                var sentOn = new List<DateTimeOffset>();

                foreach (var wait in waitsOn[ticket.Id])
                {
                    numbers.Add(numberOf[wait.TodoId]);
                    sentOn.Add(DayOf(wait));
                }

                if (ticket.FiledFromId is { } filedFrom && numberOf.TryGetValue(filedFrom, out var number))
                {
                    numbers.Add(number);
                    sentOn.Add(ticket.MadeAt ?? ticket.CreatedAt);
                }

                return new Linked(
                    ticket, names.GetValueOrDefault(ticket.Id), numbers, sentOn.Count == 0 ? null : sentOn.Min());
            })
            .ToList();
    }

    /// <summary>
    /// The board tickets filed from one of <paramref name="todoIds"/>, with those in <paramref name="linkedIds"/>,
    /// which the list's todos wait on or were made from. Past the query filters, since a ticket the reader may not
    /// see is still counted: it takes ids, times and the column's two flags, and no key, title, type or column name.
    /// </summary>
    private static async Task<List<Ticket>> ReadTicketsAsync(
        HatchContext db, List<long> todoIds, List<long> linkedIds, CancellationToken ct) =>
        await db.Issues.AsNoTracking().IgnoreQueryFilters().BoardsOnly()
            .Where(i => linkedIds.Contains(i.Id) || (i.FiledFromId != null && todoIds.Contains(i.FiledFromId.Value)))
            .Select(i => new Ticket(
                i.Id, i.FiledFromId, i.CreatedAt, i.ClosedAt, i.Status!.IsTerminal, i.Status.IsDeferred,
                i.Events.Where(e => e.Kind == EfHatchIssueEvent.Created).Min(e => (DateTimeOffset?)e.At),
                i.Events.Where(e => e.Kind == EfHatchIssueEvent.StatusChanged).Max(e => (DateTimeOffset?)e.At)))
            .ToListAsync(ct);

    /// <summary>
    /// The tickets the reader may see by <paramref name="at"/> and then by key. The blank ones come last, by their
    /// todos alone, so that where one stands tells nothing of a date the reader may not read.
    /// </summary>
    private static IEnumerable<Linked> Ordered(IEnumerable<Linked> tickets, Func<Linked, DateTimeOffset> at) =>
        tickets
            .OrderBy(t => t.Name is null)
            .ThenBy(t => t.Name is null ? default : at(t))
            .ThenBy(t => t.Name?.ProjectKey, StringComparer.Ordinal)
            .ThenBy(t => t.Name?.Number)
            .ThenBy(t => t.Numbers.Min);

    /// <summary>A ticket as the answer carries it, blank where the reader may not see it.</summary>
    private static ListReportTicketDto Row(Linked ticket, Func<int, string> keyOf)
    {
        var todoKeys = ticket.Numbers.Select(keyOf).ToList();
        return ticket.Name is { } name
            ? new ListReportTicketDto(IssueKey.Format(name.ProjectKey, name.Number), name.Title, name.Type, todoKeys)
            : new ListReportTicketDto("", "", "", todoKeys);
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
                t.PersonId, t.StartedAt, t.CountedSeconds, t.Issue.LeftOutOfReport,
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
                    (ends - starts).Ticks / TimeSpan.TicksPerSecond, row.LeftOutOfReport);
            })
            .Where(s => s.Seconds > 0)
            .ToList();
    }

    /// <summary>The asker's name without its end spaces, or null where nobody is named.</summary>
    private static string? AskerOf(string? name) => name?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>The state a status change put the todo in, or null where the payload does not say.</summary>
    private static string? StateOf(string? payload) =>
        TextOf(payload, "state") is { } state && TodoStates.IsKnown(state) ? state : null;

    /// <summary>The text a payload holds under <paramref name="name"/>, or null where it holds none.</summary>
    private static string? TextOf(string? payload, string name)
    {
        if (string.IsNullOrEmpty(payload)) return null;

        using var json = JsonDocument.Parse(payload);
        return json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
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
