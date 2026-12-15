using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What one work-session rule decided: the session it leaves, or a refusal with a
/// status and a sentence. The controller turns it into a response.
/// </summary>
public sealed record WorkSessionOutcome(EfHatchWorkSession? Session, int Status, string? Message, bool Created = false)
{
    public static WorkSessionOutcome Ok(EfHatchWorkSession session) => new(session, StatusCodes.Status200OK, null);

    /// <summary>A session written by this request, which a route answers with 201.</summary>
    public static WorkSessionOutcome Made(EfHatchWorkSession session) => new(session, StatusCodes.Status201Created, null, true);

    public static WorkSessionOutcome Refused(int status, string message) => new(null, status, message);

    public bool IsOk => Session is not null;
}

/// <summary>
/// What adding a note decided: the entry it leaves or found, or a refusal with a
/// status and a sentence.
/// </summary>
public sealed record WorkSessionEntryOutcome(EfHatchWorkSessionEntry? Entry, int Status, string? Message)
{
    public static WorkSessionEntryOutcome Ok(EfHatchWorkSessionEntry entry) => new(entry, StatusCodes.Status200OK, null);

    public static WorkSessionEntryOutcome Refused(int status, string message) => new(null, status, message);
}

/// <summary>
/// The rules of a person's work sessions (HA-3243 and HA-3244), kept out of the
/// controller so each can be tested alone.
/// </summary>
/// <remarks>
/// Every time is compared and stored in UTC, because Npgsql refuses a
/// <see cref="DateTimeOffset"/> with another offset. Rule 6 of the epic, one running
/// session at a time, is held by a unique partial index; the code answers the
/// common case itself and treats the index's refusal as the same answer.
/// </remarks>
public sealed class WorkSessions(HatchContext db, TimeProvider time)
{
    /// <summary>A session is at most this long.</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromHours(24);

    /// <summary>
    /// The session as it is answered, its entries oldest first (by time, then id). The
    /// <paramref name="step"/> is required so that no route can forget the person's rounding,
    /// <paramref name="todos"/> so that none forgets to name the todos its lines are about,
    /// <paramref name="tickets"/> so that none forgets to name the tickets its purpose or its notes
    /// name, and <paramref name="focus"/> so that none forgets to say how much of it was Focus time.
    /// </summary>
    public static WorkSessionDto Dto(
        EfHatchWorkSession s, string step, IReadOnlyDictionary<long, WorkSessionTodoDto> todos,
        IReadOnlyDictionary<Guid, IReadOnlyList<WorkSessionTicketDto>> tickets,
        IReadOnlyDictionary<Guid, WorkSessionFocusDto> focus)
    {
        long? seconds = s.EndedAt is { } ended ? Math.Max(0, (long)Math.Floor((ended - s.StartedAt).TotalSeconds)) : null;
        return new(
            s.Id, s.StartedAt, s.EndedAt, s.Purpose,
            s.Entries.OrderBy(e => e.At).ThenBy(e => e.Id).Select(e => EntryDto(e, todos)).ToList(),
            seconds, seconds is { } exact ? HoursOf(exact, step) : null,
            tickets.GetValueOrDefault(s.Id, []), focus.GetValueOrDefault(s.Id));
    }

    /// <summary>
    /// The seconds of a session once rounded to <paramref name="step"/>: to the nearest step,
    /// a tie going up. With <see cref="WorkRoundingStep.None"/> (or any step it does not know)
    /// they are the seconds as they came. The one rule: every figure, in the app and in an
    /// export, comes from here.
    /// </summary>
    public static long RoundedSeconds(long seconds, string step)
    {
        var size = WorkRoundingStep.Seconds(step);
        return size == 0 ? seconds : (seconds + size / 2) / size * size;
    }

    /// <summary>
    /// The hours of a session of <paramref name="seconds"/> at <paramref name="step"/>, to two
    /// places, half away from zero.
    /// </summary>
    public static decimal HoursOf(long seconds, string step) =>
        Math.Round(RoundedSeconds(seconds, step) / 3600m, 2, MidpointRounding.AwayFromZero);

    /// <summary>The person's rounding step; none where they have never chosen.</summary>
    public async Task<string> StepAsync(Guid personId, CancellationToken ct) =>
        await db.PersonRoundings.AsNoTracking().Where(r => r.PersonId == personId).Select(r => r.Step).FirstOrDefaultAsync(ct)
        ?? WorkRoundingStep.None;

    /// <summary>Saves the person's rounding step, one row each.</summary>
    public async Task SetStepAsync(Guid personId, string step, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var row = await db.PersonRoundings.FirstOrDefaultAsync(r => r.PersonId == personId, ct);
        if (row is null)
            db.PersonRoundings.Add(new EfHatchPersonRounding { PersonId = personId, Step = step, UpdatedAt = now });
        else
        {
            row.Step = step;
            row.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// An entry as it is answered. A todo line reads its todo from <paramref name="todos"/>; one the map lacks has a
    /// null todo, which is how a todo the person can no longer see reads.
    /// </summary>
    public static WorkSessionEntryDto EntryDto(EfHatchWorkSessionEntry e, IReadOnlyDictionary<long, WorkSessionTodoDto> todos) =>
        new(e.Id, e.Kind, e.At, e.Text, e.TodoId is { } id && todos.TryGetValue(id, out var todo) ? todo : null);

    /// <summary>The map for a route whose answer holds no todo line.</summary>
    public static readonly IReadOnlyDictionary<long, WorkSessionTodoDto> NoTodos = new Dictionary<long, WorkSessionTodoDto>();

    /// <summary>
    /// The todos the todo lines of <paramref name="sessions"/> are about, as they stand now, by id. A todo the
    /// caller can no longer see is not in the map - see <see cref="TodoNamesAsync"/>, the one definition of
    /// "can still see" this and <see cref="FocusOfAsync"/> both share.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, WorkSessionTodoDto>> TodosOfAsync(
        IEnumerable<EfHatchWorkSession> sessions, CancellationToken ct)
    {
        var ids = sessions.SelectMany(s => s.Entries).Where(e => e.TodoId != null).Select(e => e.TodoId!.Value).Distinct().ToList();
        return ids.Count == 0 ? NoTodos : await TodoNamesAsync(ids, ct);
    }

    /// <summary>
    /// The todos of <paramref name="ids"/>, as they stand now, by id. One query, read through the filtered
    /// issues: a todo the caller can no longer see is not in the map, and that filter is the one definition
    /// of "can still see", so there is no second test of membership here.
    /// </summary>
    private async Task<IReadOnlyDictionary<long, WorkSessionTodoDto>> TodoNamesAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return NoTodos;

        var rows = await db.Issues.AsNoTracking()
            .Where(i => i.Type == EfHatchIssue.Todo && ids.Contains(i.Id))
            .Select(i => new { i.Id, ListKey = i.Project!.Key, i.Number, i.Title, ListName = i.Project.Name })
            .ToListAsync(ct);
        return rows.ToDictionary(
            r => r.Id,
            r => new WorkSessionTodoDto(IssueKey.Format(r.ListKey, r.Number), r.Title, r.ListKey, r.ListName));
    }

    /// <summary>The map for a session with no Focus time, or for a route whose answer holds no session.</summary>
    public static readonly IReadOnlyDictionary<Guid, WorkSessionFocusDto> NoFocus = new Dictionary<Guid, WorkSessionFocusDto>();

    /// <summary>
    /// The person's own Focus time (<see cref="EfHatchTodoTime"/>) that falls inside each of
    /// <paramref name="sessions"/>, by session id: the seconds in all, and the seconds on each todo it was
    /// spent on. A session with none is absent, not a zero entry. One query across every session passed
    /// in, read with <c>IgnoreQueryFilters</c> the way <see cref="TodoChangeKinds.TimeTodoChange"/> and
    /// <see cref="ListReport"/> read it, since a hidden todo's time still counts; each stretch is clipped to
    /// the session's own span - <c>[start, end)</c>, a running session's end being <paramref name="now"/> -
    /// exactly as <see cref="ListReport"/> clips a list's. A todo <see cref="TodoNamesAsync"/> still finds is
    /// named; one it does not is added into the one "todos you can no longer see" row, last of a tie.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, WorkSessionFocusDto>> FocusOfAsync(
        IEnumerable<EfHatchWorkSession> sessions, Guid personId, DateTimeOffset now, CancellationToken ct)
    {
        var list = sessions.ToList();
        if (list.Count == 0) return NoFocus;

        var earliest = list.Min(s => s.StartedAt);
        var latest = list.Max(s => s.EndedAt ?? now);

        var stretches = await db.TodoTimes.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.PersonId == personId && t.StartedAt < latest && t.StartedAt.AddSeconds(t.CountedSeconds) > earliest)
            .Select(t => new { t.IssueId, t.StartedAt, t.CountedSeconds })
            .ToListAsync(ct);
        if (stretches.Count == 0) return NoFocus;

        var names = await TodoNamesAsync(stretches.Select(s => s.IssueId).Distinct().ToList(), ct);

        var result = new Dictionary<Guid, WorkSessionFocusDto>();
        foreach (var session in list)
        {
            var start = session.StartedAt;
            var end = session.EndedAt ?? now;

            var byTodo = new Dictionary<long, long>();
            foreach (var stretch in stretches)
            {
                var starts = stretch.StartedAt > start ? stretch.StartedAt : start;
                var stretchEnd = stretch.StartedAt.AddSeconds(stretch.CountedSeconds);
                var ends = stretchEnd < end ? stretchEnd : end;
                var seconds = (ends - starts).Ticks / TimeSpan.TicksPerSecond;
                if (seconds <= 0) continue;

                byTodo[stretch.IssueId] = byTodo.GetValueOrDefault(stretch.IssueId) + seconds;
            }

            if (byTodo.Count == 0) continue;

            long hidden = 0;
            var todos = new List<WorkSessionFocusTodoDto>();
            foreach (var (issueId, seconds) in byTodo)
            {
                if (names.TryGetValue(issueId, out var todo)) todos.Add(new WorkSessionFocusTodoDto(seconds, todo));
                else hidden += seconds;
            }

            if (hidden > 0) todos.Add(new WorkSessionFocusTodoDto(hidden, null));

            var total = byTodo.Values.Sum();
            if (total <= 0) continue;

            var ordered = todos
                .OrderByDescending(t => t.Seconds)
                .ThenBy(t => t.Todo is null ? 1 : 0)
                .ThenBy(t => t.Todo?.Key, StringComparer.Ordinal)
                .ToList();
            result[session.Id] = new WorkSessionFocusDto(total, ordered);
        }

        return result;
    }

    /// <summary>
    /// A ticket key, such as <c>AER-12</c>, cannot sit against another letter or digit on either
    /// side - so a page link such as <c>.../issues/ha-12</c> still yields <c>HA-12</c>, since <c>/</c>
    /// is not a word character, but <c>XHA-12</c> and <c>HA-12x</c> do not. A leading zero on the
    /// number, as in <c>HA-012</c>, is never a real key, so it is refused by the class itself. One
    /// second is the most this is ever given to run.
    /// </summary>
    private static readonly Regex KeyPattern = new(
        @"(?<![A-Za-z0-9_])([A-Za-z][A-Za-z0-9]{1,5})-([1-9][0-9]{0,8})(?![A-Za-z0-9_])",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The ticket keys <paramref name="text"/> names, upper-cased, in the order they stand in it.</summary>
    public static IReadOnlyList<string> KeysIn(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        return KeyPattern.Matches(text).Select(m => $"{m.Groups[1].Value}-{m.Groups[2].Value}".ToUpperInvariant()).ToList();
    }

    /// <summary>The map for a route whose answer holds no ticket.</summary>
    public static readonly IReadOnlyDictionary<Guid, IReadOnlyList<WorkSessionTicketDto>> NoTickets =
        new Dictionary<Guid, IReadOnlyList<WorkSessionTicketDto>>();

    /// <summary>
    /// The tickets the purpose and the notes of <paramref name="sessions"/> name, by session id: each key once,
    /// in order of first appearance, reading the purpose then the notes in the order <see cref="Dto"/> lists
    /// them. Every key of every session is resolved in one query on the boards, filtered to the set of project
    /// keys and numbers named and then narrowed in memory to the exact pairs; a key the filter already hides is
    /// what keeps a todo's key from naming anything. A pair found there is visible; one the filter hides but a
    /// second read (ignoring the filter) still finds is a hidden entry, with an empty key; one found nowhere is
    /// dropped.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<WorkSessionTicketDto>>> TicketsOfAsync(
        IEnumerable<EfHatchWorkSession> sessions, CancellationToken ct)
    {
        var keysBySession = sessions.ToDictionary(s => s.Id, KeysOf);

        if (keysBySession.Values.All(k => k.Count == 0)) return NoTickets;
        var resolved = await ResolveAsync(keysBySession.Values.SelectMany(k => k), ct);

        WorkSessionTicketDto? DtoOf(string key) => resolved.TryGetValue(key, out var found)
            ? found.Row is { } row
                ? new WorkSessionTicketDto(row.Key, row.Title, row.Type, row.Column, row.Landed)
                : new WorkSessionTicketDto("", "", "", "", false)
            : null;

        return keysBySession.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<WorkSessionTicketDto>)kv.Value.Select(DtoOf).Where(t => t is not null).Select(t => t!).ToList());
    }

    /// <summary>A board ticket as the caller reads it now.</summary>
    internal sealed record TicketRow(string Key, string Title, string Type, string Column, bool Landed);

    /// <summary>
    /// What a key found on the boards is: a ticket the caller can read (<see cref="Row"/> set) or one the
    /// filter hides (<see cref="Row"/> null). A key that names no board issue is not in the answer at all.
    /// </summary>
    internal readonly record struct Resolved(TicketRow? Row);

    /// <summary>
    /// Resolves ticket keys, as <see cref="KeysIn"/> yields them, in one query on the boards filtered to the set
    /// of project keys and numbers named and then narrowed in memory to the exact pairs; a key the filter already
    /// hides is what keeps a todo's key from naming anything. A pair found there is a visible row; one the filter
    /// hides but a second read (ignoring the filter) still finds is hidden, with no row; one found nowhere is
    /// left out. Keyed by the key as given.
    /// </summary>
    internal async Task<Dictionary<string, Resolved>> ResolveAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        // KeysIn upper-cases and refuses a leading zero, so one key is one pair and the other way round.
        var pairOf = new Dictionary<string, (string ProjectKey, int Number)>();
        foreach (var key in keys.Distinct())
            if (IssueKey.TryParse(key, out var projectKey, out var number)) pairOf[key] = (projectKey, number);

        var result = new Dictionary<string, Resolved>();
        var pairs = pairOf.Values.Distinct().ToList();
        if (pairs.Count == 0) return result;

        var projectKeys = pairs.Select(p => p.ProjectKey).Distinct().ToList();
        var numbers = pairs.Select(p => p.Number).Distinct().ToList();

        var rows = await db.Issues.AsNoTracking().BoardsOnly()
            .Where(i => projectKeys.Contains(i.Project!.Key) && numbers.Contains(i.Number))
            .Select(i => new
            {
                ProjectKey = i.Project!.Key, i.Number, i.Title, i.Type, Column = i.Status!.Name,
                Landed = i.Status.IsTerminal || i.Status.IsDeferred,
            })
            .ToListAsync(ct);
        var visible = rows
            .Where(r => pairs.Contains((r.ProjectKey, r.Number)))
            .ToDictionary(r => (r.ProjectKey, r.Number));

        var missing = pairs.Where(p => !visible.ContainsKey(p)).ToList();
        var hidden = new HashSet<(string ProjectKey, int Number)>();
        if (missing.Count > 0)
        {
            var missingProjectKeys = missing.Select(p => p.ProjectKey).Distinct().ToList();
            var missingNumbers = missing.Select(p => p.Number).Distinct().ToList();
            var hiddenRows = await db.Issues.AsNoTracking().IgnoreQueryFilters().BoardsOnly()
                .Where(i => missingProjectKeys.Contains(i.Project!.Key) && missingNumbers.Contains(i.Number))
                .Select(i => new { ProjectKey = i.Project!.Key, i.Number })
                .ToListAsync(ct);
            foreach (var row in hiddenRows)
                if (missing.Contains((row.ProjectKey, row.Number))) hidden.Add((row.ProjectKey, row.Number));
        }

        foreach (var (key, pair) in pairOf)
        {
            if (visible.TryGetValue(pair, out var row))
                result[key] = new Resolved(new TicketRow(IssueKey.Format(row.ProjectKey, row.Number), row.Title, row.Type, row.Column, row.Landed));
            else if (hidden.Contains(pair))
                result[key] = new Resolved(null);
        }

        return result;
    }

    /// <summary>
    /// The tickets the sessions of one person that started from <paramref name="start"/> up to
    /// <paramref name="end"/> name, each once, in the order first named: sessions by start then id, and within a
    /// session as <see cref="KeysOf"/> reads. Each carries the distinct days, <c>yyyy-MM-dd</c> by
    /// <paramref name="offsetMinutes"/>, of the sessions that start and name it. A ticket the caller may not see
    /// is only counted, once however many sessions name it. Nothing is stored.
    /// </summary>
    public async Task<WorkSessionMonthTicketsDto> MonthTicketsAsync(
        Guid personId, DateTimeOffset start, DateTimeOffset end, int offsetMinutes, string month, CancellationToken ct)
    {
        var sessions = await db.WorkSessions.AsNoTracking()
            .Where(w => w.PersonId == personId && w.StartedAt >= start && w.StartedAt < end)
            .Include(w => w.Entries)
            .OrderBy(w => w.StartedAt).ThenBy(w => w.Id)
            .ToListAsync(ct);

        var offset = TimeSpan.FromMinutes(offsetMinutes);
        var order = new List<string>();
        var days = new Dictionary<string, SortedSet<string>>();
        foreach (var session in sessions)
        {
            var day = session.StartedAt.ToOffset(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var key in KeysOf(session))
            {
                if (!days.TryGetValue(key, out var named)) { days[key] = named = []; order.Add(key); }
                named.Add(day);
            }
        }

        var resolved = await ResolveAsync(order, ct);

        var tickets = new List<WorkSessionMonthTicketDto>();
        var hidden = 0;
        foreach (var key in order)
        {
            if (!resolved.TryGetValue(key, out var found)) continue;
            if (found.Row is not { } row) hidden++;
            else tickets.Add(new WorkSessionMonthTicketDto(row.Key, row.Title, row.Type, row.Column, row.Landed, days[key].ToList()));
        }

        return new WorkSessionMonthTicketsDto(month, tickets, hidden);
    }

    /// <summary>The ticket keys one session's purpose and notes name, each once, in order of first appearance.</summary>
    internal static List<string> KeysOf(EfHatchWorkSession session)
    {
        var seen = new HashSet<string>();
        var keys = new List<string>();
        void Add(string? text)
        {
            foreach (var key in KeysIn(text))
                if (seen.Add(key)) keys.Add(key);
        }

        Add(session.Purpose);
        foreach (var entry in session.Entries.OrderBy(e => e.At).ThenBy(e => e.Id))
            if (entry.Kind == WorkSessionEntryKind.Note) Add(entry.Text);

        return keys;
    }

    /// <summary>The person's running session, with its entries, or none.</summary>
    public Task<EfHatchWorkSession?> RunningAsync(Guid personId, CancellationToken ct) =>
        db.WorkSessions.Include(w => w.Entries).FirstOrDefaultAsync(w => w.PersonId == personId && w.EndedAt == null, ct);

    /// <summary>
    /// Starts a session, then or now. With one running it answers that one and
    /// writes nothing, whatever <paramref name="startedAt"/> says.
    /// </summary>
    public async Task<WorkSessionOutcome> ClockInAsync(Guid personId, DateTimeOffset? startedAt, CancellationToken ct)
    {
        if (await RunningAsync(personId, ct) is { } running) return WorkSessionOutcome.Ok(running);

        var now = time.GetUtcNow();
        var start = (startedAt ?? now).ToUniversalTime();
        if (start > now) start = now;

        if (now - start > MaxLength)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, "a session can start at most 24 hours ago - add it as a session of its own");

        if (await OverlapAsync(personId, null, start, now, now, ct) is { } other)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, RunsInto(other));

        var session = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = personId, StartedAt = start };
        db.WorkSessions.Add(session);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsOneRunning(e))
        {
            // Another request clocked this person in between the read and the write:
            // the index kept the second out, and the answer is the one that won.
            db.Entry(session).State = EntityState.Detached;
            if (await RunningAsync(personId, ct) is { } winner) return WorkSessionOutcome.Ok(winner);
            throw;
        }

        return WorkSessionOutcome.Ok(session);
    }

    /// <summary>The most notes one added session may carry.</summary>
    public const int MaxAddedNotes = 200;

    /// <summary>
    /// Adds a whole session after the fact, with its notes, in one save. The same
    /// <c>id</c> sent again on the person's own session answers it and writes nothing,
    /// whatever else the body says; on another person's it is a conflict that does not
    /// say whose. A running session counts to now, so a session may be added beside one.
    /// </summary>
    public async Task<WorkSessionOutcome> AddAsync(Guid personId, AddWorkSessionRequest? body, CancellationToken ct)
    {
        if (body?.Id is not { } id || id == Guid.Empty)
            return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "give an id for the session: a GUID the device made");

        if (await db.WorkSessions.Include(w => w.Entries).FirstOrDefaultAsync(w => w.Id == id, ct) is { } known)
            return Known(known, personId);

        if (body.StartedAt is not { } startedAt || body.EndedAt is not { } endedAt)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, "give startedAt and endedAt - a session with no end is made by clocking in");

        var now = time.GetUtcNow();
        var start = startedAt.ToUniversalTime();
        var end = endedAt.ToUniversalTime();
        if (Check(start, end, now) is { } refusal) return refusal;

        var purpose = body.Purpose is null ? null : TidyPurpose(body.Purpose);
        if (purpose is { Length: > MaxPurposeLength })
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, $"a purpose can be at most {MaxPurposeLength} characters");

        var notes = body.Notes ?? [];
        if (notes.Count > MaxAddedNotes)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, $"a session can be added with at most {MaxAddedNotes} notes");

        var session = new EfHatchWorkSession { Id = id, PersonId = personId, StartedAt = start, EndedAt = end, Purpose = purpose };
        foreach (var note in notes)
        {
            if (note is null)
                return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "a note needs some text");
            if (TidyNote(note.Text) is { } textRefusal)
                return WorkSessionOutcome.Refused(textRefusal.Status, textRefusal.Message!);

            var when = (note.At ?? end).ToUniversalTime();
            if (WithinRefusal(session, when, now) is { } outside)
                return WorkSessionOutcome.Refused(outside.Status, outside.Message!);

            session.Entries.Add(new EfHatchWorkSessionEntry
            {
                Id = Guid.NewGuid(),
                WorkSessionId = id,
                Kind = WorkSessionEntryKind.Note,
                At = when,
                Text = note.Text!.Trim(),
            });
        }

        if (await OverlapAsync(personId, null, start, end, now, ct) is { } other)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status409Conflict, RunsInto(other, TimeSpan.FromMinutes(body.OffsetMinutes)));

        db.WorkSessions.Add(session);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsIdTaken(e))
        {
            // Another request wrote this id between the read and the write: the key kept
            // the second out, and the answer is the row that won.
            db.Entry(session).State = EntityState.Detached;
            foreach (var entry in session.Entries) db.Entry(entry).State = EntityState.Detached;
            if (await db.WorkSessions.Include(w => w.Entries).AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) is { } winner)
                return Known(winner, personId);
            throw;
        }

        return WorkSessionOutcome.Made(session);
    }

    private static WorkSessionOutcome Known(EfHatchWorkSession session, Guid personId) =>
        session.PersonId == personId
            ? WorkSessionOutcome.Ok(session)
            : WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, "that id is already used by another session");

    /// <summary>Ends the running session, then or now.</summary>
    public async Task<WorkSessionOutcome> ClockOutAsync(Guid personId, DateTimeOffset? endedAt, CancellationToken ct)
    {
        if (await RunningAsync(personId, ct) is not { } running)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, "there is no session running to clock out of");

        var now = time.GetUtcNow();
        if (endedAt is null && now - running.StartedAt > MaxLength)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status409Conflict,
                "this session has run more than 24 hours - say when it ended with endedAt");

        var end = (endedAt ?? now).ToUniversalTime();
        if (Check(running.StartedAt, end, now) is { } refusal) return refusal;

        // Shrinking a session into its own span cannot run it into another, but the
        // rule is cheap and the check is the one every write holds.
        if (await OverlapAsync(personId, running.Id, running.StartedAt, end, now, ct) is { } other)
            return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, RunsInto(other));

        running.EndedAt = end;
        await db.SaveChangesAsync(ct);
        return WorkSessionOutcome.Ok(running);
    }

    /// <summary>The longest purpose, after its line breaks are made spaces and it is trimmed.</summary>
    public const int MaxPurposeLength = 300;

    /// <summary>The session with its entries, or none where it is not this person's.</summary>
    public Task<EfHatchWorkSession?> FindAsync(Guid personId, Guid id, CancellationToken ct) =>
        db.WorkSessions.Include(w => w.Entries).FirstOrDefaultAsync(w => w.Id == id && w.PersonId == personId, ct);

    /// <summary>One of the person's sessions with its entries. Another person's, or one that is not there, is none.</summary>
    public async Task<WorkSessionOutcome> GetAsync(Guid personId, Guid id, CancellationToken ct) =>
        await FindAsync(personId, id, ct) is { } session
            ? WorkSessionOutcome.Ok(session)
            : NoSuchSession;

    /// <summary>
    /// Changes a session's start, its end, its purpose, or any of them. Another person's
    /// session is none. A running session given an end is ended. The times are checked
    /// only where the body gives one, so a purpose can always be written. Where the
    /// times change, every entry outside the new span moves to the nearer end of it.
    /// One save, so a refusal writes nothing.
    /// </summary>
    public async Task<WorkSessionOutcome> PatchAsync(Guid personId, Guid id, WorkSessionPatchRequest? body, CancellationToken ct)
    {
        var session = await FindAsync(personId, id, ct);
        if (session is null) return NoSuchSession;

        var endedAtNull = body is { EndedAtGiven: true, EndedAt: null };
        if (endedAtNull && session.EndedAt is not null)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, "a session is started again by clocking in");

        // "startedAt": null and "purpose": null mean what leaving them out means, so only
        // an endedAt that is null can name a field without carrying a value - and on a
        // running session that is a field named and nothing to do.
        if (body is null || (body.StartedAt is null && body.EndedAt is null && body.Purpose is null && !endedAtNull))
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest, "give startedAt, endedAt or purpose");

        string? purpose = null;
        var purposeGiven = body.Purpose is not null;
        if (purposeGiven)
        {
            purpose = TidyPurpose(body.Purpose!);
            if (purpose is { Length: > MaxPurposeLength })
                return WorkSessionOutcome.Refused(
                    StatusCodes.Status400BadRequest, $"a purpose can be at most {MaxPurposeLength} characters");
        }

        var now = time.GetUtcNow();
        var timesGiven = body.StartedAt is not null || body.EndedAt is not null;
        if (timesGiven)
        {
            var start = body.StartedAt?.ToUniversalTime() ?? session.StartedAt;
            var end = body.EndedAt?.ToUniversalTime() ?? session.EndedAt;

            if (Check(start, end, now) is { } refusal) return refusal;

            if (await OverlapAsync(personId, session.Id, start, end ?? now, now, ct) is { } other)
                return WorkSessionOutcome.Refused(StatusCodes.Status409Conflict, RunsInto(other));

            session.StartedAt = start;
            session.EndedAt = end;

            var last = end ?? now;
            foreach (var entry in session.Entries)
            {
                if (entry.At < start) entry.At = start;
                else if (entry.At > last) entry.At = last;
            }
        }

        if (purposeGiven) session.Purpose = purpose;

        await db.SaveChangesAsync(ct);
        return WorkSessionOutcome.Ok(session);
    }

    /// <summary>
    /// Deletes one of the person's sessions, running or not, and its entries. Another
    /// person's session is none.
    /// </summary>
    public async Task<WorkSessionOutcome> DeleteAsync(Guid personId, Guid id, CancellationToken ct)
    {
        var session = await FindAsync(personId, id, ct);
        if (session is null) return NoSuchSession;

        db.WorkSessions.Remove(session);
        await db.SaveChangesAsync(ct);
        return WorkSessionOutcome.Ok(session);
    }

    /// <summary>
    /// Each line break becomes a space and the ends are trimmed; blank is null, which is
    /// how an empty purpose clears one.
    /// </summary>
    private static string? TidyPurpose(string purpose)
    {
        var tidy = LineBreaks.Replace(purpose, " ").Trim();
        return tidy.Length == 0 ? null : tidy;
    }

    private static readonly System.Text.RegularExpressions.Regex LineBreaks =
        new("\\r\\n|[\\r\\n\\u2028\\u2029]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static WorkSessionOutcome NoSuchSession { get; } =
        WorkSessionOutcome.Refused(StatusCodes.Status404NotFound, "no such session");

    /// <summary>
    /// Adds a note to the person's session, at <paramref name="at"/>, or now, or - on a
    /// session that has ended - at its end. The note must lie within the session: from
    /// its start to its end, or to now while it runs. The same <paramref name="id"/> sent
    /// again on the same session answers the note already written and writes nothing,
    /// whatever the text says and whether or not the session has ended since; on another
    /// session it is a conflict that does not say whose.
    /// </summary>
    public async Task<WorkSessionEntryOutcome> AddNoteAsync(
        Guid personId, Guid sessionId, Guid id, string? text, DateTimeOffset? at, CancellationToken ct)
    {
        var session = await db.WorkSessions.FirstOrDefaultAsync(w => w.Id == sessionId && w.PersonId == personId, ct);
        if (session is null) return WorkSessionEntryOutcome.Refused(StatusCodes.Status404NotFound, "no such session");

        if (await db.WorkSessionEntries.FirstOrDefaultAsync(e => e.Id == id, ct) is { } existing)
            return Known(existing, sessionId);

        if (TidyNote(text) is { } textRefusal) return textRefusal;
        var body = text!.Trim();

        var now = time.GetUtcNow();
        var when = (at ?? session.EndedAt ?? now).ToUniversalTime();
        if (WithinRefusal(session, when, now) is { } outside) return outside;

        var entry = new EfHatchWorkSessionEntry
        {
            Id = id,
            WorkSessionId = sessionId,
            Kind = WorkSessionEntryKind.Note,
            At = when,
            Text = body,
        };
        db.WorkSessionEntries.Add(entry);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (IsIdTaken(e))
        {
            // Another request wrote this id between the read and the write: the key
            // kept the second out, and the answer is the row that won.
            db.Entry(entry).State = EntityState.Detached;
            if (await db.WorkSessionEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } winner)
                return Known(winner, sessionId);
            throw;
        }

        return WorkSessionEntryOutcome.Ok(entry);
    }

    /// <summary>
    /// Changes a note's text, its time, or both. The entry must be on this session and
    /// the session the person's; either missing is none. Only a note has text to change.
    /// The time must lie within the session.
    /// </summary>
    public async Task<WorkSessionEntryOutcome> PatchEntryAsync(
        Guid personId, Guid sessionId, Guid entryId, string? text, DateTimeOffset? at, CancellationToken ct)
    {
        var found = await FindEntryAsync(personId, sessionId, entryId, ct);
        if (found.Refusal is { } missing) return missing;
        var (session, entry) = (found.Session!, found.Entry!);

        // Whatever the body names: a todo line has nothing of its own to change.
        if (entry.Kind != WorkSessionEntryKind.Note)
            return WorkSessionEntryOutcome.Refused(
                StatusCodes.Status400BadRequest, "a todo line has no text of its own - delete it instead");

        if (text is null && at is null)
            return WorkSessionEntryOutcome.Refused(StatusCodes.Status400BadRequest, "give text or at");

        if (text is not null)
        {
            if (TidyNote(text) is { } textRefusal) return textRefusal;
            entry.Text = text.Trim();
        }

        if (at is { } when)
        {
            if (WithinRefusal(session, when.ToUniversalTime(), time.GetUtcNow()) is { } outside) return outside;
            entry.At = when.ToUniversalTime();
        }

        await db.SaveChangesAsync(ct);
        return WorkSessionEntryOutcome.Ok(entry);
    }

    /// <summary>Deletes one entry of one of the person's sessions.</summary>
    public async Task<WorkSessionEntryOutcome> DeleteEntryAsync(Guid personId, Guid sessionId, Guid entryId, CancellationToken ct)
    {
        var found = await FindEntryAsync(personId, sessionId, entryId, ct);
        if (found.Refusal is { } missing) return missing;

        db.WorkSessionEntries.Remove(found.Entry!);
        await db.SaveChangesAsync(ct);
        return WorkSessionEntryOutcome.Ok(found.Entry!);
    }

    private async Task<(EfHatchWorkSession? Session, EfHatchWorkSessionEntry? Entry, WorkSessionEntryOutcome? Refusal)> FindEntryAsync(
        Guid personId, Guid sessionId, Guid entryId, CancellationToken ct)
    {
        var session = await db.WorkSessions.FirstOrDefaultAsync(w => w.Id == sessionId && w.PersonId == personId, ct);
        if (session is null)
            return (null, null, WorkSessionEntryOutcome.Refused(StatusCodes.Status404NotFound, "no such session"));

        var entry = await db.WorkSessionEntries.FirstOrDefaultAsync(e => e.Id == entryId && e.WorkSessionId == sessionId, ct);
        return entry is null
            ? (null, null, WorkSessionEntryOutcome.Refused(StatusCodes.Status404NotFound, "no such entry"))
            : (session, entry, null);
    }

    /// <summary>The refusal of a note's text: blank, or longer than a comment. Null where it is good.</summary>
    private static WorkSessionEntryOutcome? TidyNote(string? text)
    {
        var body = text?.Trim();
        if (string.IsNullOrEmpty(body))
            return WorkSessionEntryOutcome.Refused(StatusCodes.Status400BadRequest, "a note needs some text");
        if (body.Length > EfHatchComment.MaxBodyLength)
            return WorkSessionEntryOutcome.Refused(
                StatusCodes.Status400BadRequest, $"a note can be at most {EfHatchComment.MaxBodyLength:N0} characters");
        return null;
    }

    /// <summary>
    /// The refusal of a time outside the session: before it started, or after it ended
    /// (or, while it runs, after now). Null where it lies within.
    /// </summary>
    private static WorkSessionEntryOutcome? WithinRefusal(EfHatchWorkSession session, DateTimeOffset when, DateTimeOffset now)
    {
        if (when < session.StartedAt)
            return WorkSessionEntryOutcome.Refused(
                StatusCodes.Status400BadRequest, "a note cannot be written before its session started");
        if (session.EndedAt is { } ended)
        {
            return when > ended
                ? WorkSessionEntryOutcome.Refused(
                    StatusCodes.Status400BadRequest, "a note cannot be written after its session ended")
                : null;
        }

        return when > now
            ? WorkSessionEntryOutcome.Refused(StatusCodes.Status400BadRequest, "a note cannot be written in the future")
            : null;
    }

    private static WorkSessionEntryOutcome Known(EfHatchWorkSessionEntry entry, Guid sessionId) =>
        entry.WorkSessionId == sessionId
            ? WorkSessionEntryOutcome.Ok(entry)
            : WorkSessionEntryOutcome.Refused(StatusCodes.Status409Conflict, "that id is already used by another note");

    /// <summary>
    /// Rule 4: starts no later than it ends, ends no later than now, at most 24
    /// hours long. A running session ends now, for all three.
    /// </summary>
    private static WorkSessionOutcome? Check(DateTimeOffset start, DateTimeOffset? end, DateTimeOffset now)
    {
        if (end is { } ended && ended > now)
            return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "a session cannot end in the future");

        var until = end ?? now;
        if (start > until)
            return WorkSessionOutcome.Refused(
                StatusCodes.Status400BadRequest,
                end is null ? "a session cannot start in the future" : "a session cannot end before it starts");

        if (until - start > MaxLength)
            return WorkSessionOutcome.Refused(StatusCodes.Status400BadRequest, "a session can be at most 24 hours long");

        return null;
    }

    /// <summary>
    /// Another of the person's sessions that [<paramref name="start"/>, <paramref name="end"/>)
    /// runs into, the earliest first. A running session ends now; one that ends
    /// exactly where another starts does not overlap it.
    /// </summary>
    private Task<EfHatchWorkSession?> OverlapAsync(
        Guid personId, Guid? except, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now, CancellationToken ct) =>
        db.WorkSessions
            .Where(o => o.PersonId == personId && o.Id != except)
            .Where(o => o.StartedAt < end && start < (o.EndedAt ?? now))
            .OrderBy(o => o.StartedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The sentence a session that runs into <paramref name="other"/> is refused with. Without an
    /// <paramref name="offset"/> its times are UTC and say so; with one they are in the person's
    /// own clock, which needs no label.
    /// </summary>
    private static string RunsInto(EfHatchWorkSession other, TimeSpan? offset = null) =>
        $"this would run into the session that started {Stamp(other.StartedAt, offset)} and "
        + (other.EndedAt is { } ended ? $"ended {Stamp(ended, offset)}" : "is still running")
        + $" ({other.Id})";

    private static string Stamp(DateTimeOffset at, TimeSpan? offset = null) =>
        offset is { } local && local != TimeSpan.Zero
            ? at.ToOffset(local).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The unique index on the running session refused a second one.</summary>
    private static bool IsOneRunning(DbUpdateException e) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>The entry table's key refused a second row with one id.</summary>
    private static bool IsIdTaken(DbUpdateException e) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
