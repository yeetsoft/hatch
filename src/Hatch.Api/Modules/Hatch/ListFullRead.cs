using System.Security.Cryptography;
using System.Text;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything <c>GET /lists/{key}/full</c> answers for one list, in a fixed number of
/// queries whatever the list holds - see <see cref="ListsController.GetListFull"/>. A
/// static beside <see cref="WhatChanged"/> and <see cref="TodayLines"/>, so the read does
/// not grow <see cref="ListsController"/>, already its module's longest file.
/// </summary>
public static class ListFullRead
{
    /// <summary>How far back a closed todo still answers. Named once; nowhere else counts days.</summary>
    public const int ClosedWindowDays = 28;

    /// <summary>A todo's own fields, read once for whichever of <see cref="ListFullDto.Open"/> or <see cref="ListFullDto.Closed"/> it lands in.</summary>
    private sealed record Row(
        long Id, int Number, string Title, DateTimeOffset? InboxAt, DateTimeOffset? DueAt, bool DueAtHasTime,
        Guid? AssigneePersonId, Guid? AssigneeApiKeyId, Guid? GivenByPersonId, Guid? GivenByApiKeyId,
        DateTimeOffset? GivenAt, long? GivenCommentId, string? AskedByName, Guid? AskedByPersonId,
        string? SourceKind, string? SourceQuote, string? SourceLink, string? SourceName,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ClosedAt, long? FiledFromId, bool NeedsTicket, bool LeftOutOfReport, string Description);

    /// <summary>What one person has counted on one todo, and in how many stretches. A stretch writes no event and no <c>UpdatedAt</c>, so the mark is built from these.</summary>
    private sealed record TimeRow(long TodoId, Guid PersonId, long CountedSeconds, int Stretches);

    /// <summary>
    /// One ticket a todo names, with what the mark and the sort need beside the entry the body carries. A ticket
    /// of a board the caller cannot see keeps its id, its landed state and its updated time here, and an entry
    /// with no key, title or column.
    /// </summary>
    private sealed record Named(long TodoId, long TicketId, bool Waits, bool Landed, DateTimeOffset UpdatedAt, TodoTicketDto Dto);

    /// <summary>
    /// One member as every list answer names them. The one place the rule is written: the agent's name is on every
    /// row, and the id of its key on the caller's own row alone, so no key id of somebody else's is ever sent.
    /// </summary>
    internal static ProjectMemberDto MemberOf(Guid personId, string name, string role, ListAgent? agent, Actor? me) =>
        new(personId, name, role, agent?.Name, me is { Kind: ActorKind.Person } && me.Id == personId ? agent?.KeyId : null);

    /// <summary>The list's members whose person still exists, as the body and <see cref="ListHeard"/> both read them.</summary>
    internal static async Task<List<ProjectMemberDto>> ReadMembersAsync(
        HatchContext db, IActorDirectory actors, ListAgents agents, EfHatchProject list, Actor? me, CancellationToken ct,
        IReadOnlyDictionary<Guid, ListAgent>? agentsRead = null)
    {
        var memberRows = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == list.Id).ToListAsync(ct);
        var agentOf = agentsRead ?? await agents.AgentsOfAsync(list.Id, ct);
        var members = new List<ProjectMemberDto>(memberRows.Count);
        foreach (var row in memberRows)
        {
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
            members.Add(MemberOf(row.PersonId, person.Name, row.Role, agentOf.GetValueOrDefault(row.PersonId), me));
        }

        return members;
    }

    public static async Task<ListFullDto> ReadAsync(
        HatchContext db, IActorDirectory actors, ListAgents agents, EfHatchProject list, DateTimeOffset now, CancellationToken ct)
    {
        // The list's agents, read once: the members read prints their names, and a todo held by a key reads
        // as nobody's unless the key is one of them.
        var agentsRead = await agents.AgentsOfAsync(list.Id, ct);
        var reachingKeys = agentsRead.Values.Select(a => a.KeyId).ToHashSet();
        var me = await actors.MeAsync(ct);
        var members = await ReadMembersAsync(db, actors, agents, list, me, ct, agentsRead);

        long? anchor = me is { Kind: ActorKind.Person }
            ? await db.ListTodayLines.AsNoTracking()
                .Where(l => l.ProjectId == list.Id && l.PersonId == me.Id)
                .Select(l => (long?)l.AfterTodoId)
                .FirstOrDefaultAsync(ct)
            : null;

        var cutoff = now.AddDays(-ClosedWindowDays);

        var open = await Project(db.Issues.AsNoTracking()
                .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && !i.Status!.IsTerminal && !i.Status.IsDeferred)
                .OrderBy(i => i.Rank).ThenBy(i => i.Id))
            .ToListAsync(ct);

        var done = await Project(db.Issues.AsNoTracking()
                .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo
                    && i.Status!.IsTerminal && !i.Status.IsDeferred && i.ClosedAt >= cutoff))
            .ToListAsync(ct);

        var droppedCandidates = await Project(db.Issues.AsNoTracking()
                .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && i.Status!.IsDeferred))
            .ToListAsync(ct);

        // The moment each dropped candidate last changed column, so the window applies to a
        // dropped todo the same way it applies to a done one - without a per-row subquery.
        var droppedIds = droppedCandidates.Select(d => d.Id).ToList();
        var droppedMovedAt = droppedIds.Count == 0
            ? new Dictionary<long, DateTimeOffset>()
            : (await db.IssueEvents.AsNoTracking()
                    .Where(e => droppedIds.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.StatusChanged)
                    .Select(e => new { e.IssueId, e.At })
                    .ToListAsync(ct))
                .GroupBy(e => e.IssueId)
                .ToDictionary(g => g.Key, g => g.Max(e => e.At));

        // Newest first: a done todo by when it closed, a dropped one by its latest move, or its
        // updated time where it has never been moved. The window is applied here, before the mark
        // is built from what is left, so a todo ageing past it changes the mark on its own.
        var closed = done.Select(d => (Row: d, State: TodoStates.Done, When: d.ClosedAt!.Value))
            .Concat(droppedCandidates
                .Select(d => (Row: d, State: TodoStates.Dropped, When: droppedMovedAt.GetValueOrDefault(d.Id, d.UpdatedAt)))
                .Where(d => d.When >= cutoff))
            .OrderByDescending(d => d.When).ThenByDescending(d => d.Row.Id)
            .ToList();

        var every = open.Select(o => (Row: o, State: TodoStates.Open)).Concat(closed.Select(c => (c.Row, c.State))).ToList();
        var allIds = every.Select(e => e.Row.Id).ToList();

        var namedByTodo = await ReadNamedTicketsAsync(db, every.Select(e => e.Row).ToList(), allIds, ct);

        var comments = allIds.Count == 0
            ? []
            : await db.Comments.AsNoTracking()
                .Where(c => allIds.Contains(c.IssueId))
                .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
                .ToListAsync(ct);
        var commentsByIssue = comments.GroupBy(c => c.IssueId).ToDictionary(g => g.Key, g => g.ToList());
        var elsewhere = await QuestionAskedAgain.ReadAsync(db, comments.Select(c => c.AskedAgainId), ct);

        var events = allIds.Count == 0
            ? []
            : await db.IssueEvents.AsNoTracking()
                .Where(e => allIds.Contains(e.IssueId))
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .ToListAsync(ct);
        var eventsByIssue = events.GroupBy(e => e.IssueId).ToDictionary(g => g.Key, g => g.ToList());
        var eventFor = await ConversationStamps.NamesAsync(actors, events, ct);

        // One grouped read for the whole list: what each person has counted on each todo, and in how many stretches.
        var timeRows = allIds.Count == 0
            ? []
            : await db.TodoTimes.AsNoTracking()
                .Where(t => allIds.Contains(t.IssueId))
                .GroupBy(t => new { t.IssueId, t.PersonId })
                .Select(g => new TimeRow(g.Key.IssueId, g.Key.PersonId, g.Sum(t => t.CountedSeconds), g.Count()))
                .ToListAsync(ct);
        var timeNames = new Dictionary<Guid, string?>();
        foreach (var person in timeRows.Select(t => t.PersonId).Distinct())
            timeNames[person] = (await actors.ResolveAsync(ActorKind.Person, person, ct))?.Name;
        var timeByTodo = timeRows.GroupBy(t => t.TodoId).ToDictionary(g => g.Key, g => g.ToList());

        // Every asker the list has ever held a todo for, not only the window.
        var askedByNames = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && i.AskedByName != null)
            .Select(i => i.AskedByName!)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

        async Task<TodoFullDto> ToDtoAsync(Row row, string state)
        {
            AskedByDto? askedBy = null;
            if (row.AskedByName is { } name)
            {
                var person = await actors.ResolveAsync(ActorKind.Person, row.AskedByPersonId, ct);
                askedBy = new AskedByDto(name, person?.Id);
            }

            var tickets = namedByTodo.GetValueOrDefault(row.Id, []).Select(n => n.Dto).ToList();
            var assignee = await IssueProjection.ToTodoAssigneeAsync(actors, row.AssigneePersonId, row.AssigneeApiKeyId, reachingKeys, ct);

            var ownComments = commentsByIssue.GetValueOrDefault(row.Id, []);
            var ownEvents = eventsByIssue.GetValueOrDefault(row.Id, []);
            var ownTime = timeByTodo.GetValueOrDefault(row.Id, []);

            return new TodoFullDto(
                IssueKey.Format(list.Key, row.Number),
                row.Title,
                state,
                row.InboxAt is not null,
                askedBy,
                row.SourceKind is { } sourceKind ? new SourceDto(sourceKind, row.SourceQuote, row.SourceLink, row.SourceName) : null,
                IssueMoment.Format(row.DueAt, row.DueAtHasTime),
                assignee,
                row.CreatedAt,
                row.ClosedAt,
                tickets,
                ownComments.Select(c => new CommentDto(
                    c.Id, c.Author, c.Body, c.Kind, c.AnswersId, Questions.ReadOptions(c.Options), c.CreatedAt, c.DeliveredAt, c.DeliveredTo,
                    c.Kind == EfHatchComment.Question ? QuestionLevels.Normalise(c.Level) : null, AuthorKind: c.AuthorKind, SentAt: c.SentAt, SentBy: c.SentBy,
                    AskedAgain: c.AskedAgainId is { } newer ? elsewhere[newer] : null)).ToList(),
                ownEvents.Select(e => ConversationStamps.Dto(e, eventFor)).ToList(),
                ownTime.Sum(t => t.CountedSeconds),
                TimeShares.Order(ownTime.Select(t => new TodoTimePersonDto(t.PersonId, timeNames[t.PersonId], t.CountedSeconds))),
                await IssueProjection.ToGivenAsync(
                    actors, assignee is not null,
                    row.GivenByPersonId, row.GivenByApiKeyId, row.GivenAt, row.GivenCommentId, ct),
                row.NeedsTicket,
                row.Description,
                row.LeftOutOfReport);
        }

        var openDtos = new List<TodoFullDto>(open.Count);
        foreach (var row in open) openDtos.Add(await ToDtoAsync(row, TodoStates.Open));

        var closedDtos = new List<TodoFullDto>(closed.Count);
        foreach (var (row, state, _) in closed) closedDtos.Add(await ToDtoAsync(row, state));

        var todayAfterKey = anchor is { } anchorId
            && open.FirstOrDefault(o => o.InboxAt is null && o.Id == anchorId) is { } found
                ? IssueKey.Format(list.Key, found.Number)
                : null;

        var mark = ComputeMark(members, anchor, open.Select(o => o.Id), every.Select(e => e.Row), namedByTodo, comments.Select(c => c.Id), events.Select(e => e.Id), timeRows);

        return new ListFullDto(list.Key, list.Name, members, todayAfterKey, openDtos, closedDtos, askedByNames, mark, now);
    }

    /// <summary>
    /// The tickets each todo names, by todo id, in the order the body carries them: not landed before landed,
    /// then a wait before a plain link, then the oldest ticket first. A todo names a ticket it was filed from,
    /// a ticket filed from it, or a ticket it waits on, once whichever way it is named. Four reads and one
    /// more only where a wait points at a board the caller cannot see, whatever the list holds.
    /// </summary>
    private static async Task<Dictionary<long, List<Named>>> ReadNamedTicketsAsync(
        HatchContext db, IReadOnlyList<Row> todos, List<long> allIds, CancellationToken ct)
    {
        var result = new Dictionary<long, List<Named>>();
        if (allIds.Count == 0) return result;

        // Todo id to ticket id to whether the todo waits on it and whether it is linked apart from any wait
        // (filed from the ticket, or the ticket filed from it). Both are OR-ed across the reads.
        var links = new Dictionary<long, Dictionary<long, (bool Waits, bool Linked)>>();
        void Link(long todoId, long ticketId, bool waits, bool linked)
        {
            if (!links.TryGetValue(todoId, out var own)) links[todoId] = own = [];
            var had = own.GetValueOrDefault(ticketId);
            own[ticketId] = (had.Waits || waits, had.Linked || linked);
        }

        foreach (var todo in todos)
            if (todo.FiledFromId is { } filedFrom) Link(todo.Id, filedFrom, waits: false, linked: true);

        var filedFromTodo = await db.Issues.AsNoTracking().BoardsOnly()
            .Where(i => i.FiledFromId != null && allIds.Contains(i.FiledFromId.Value))
            .Select(i => new { i.Id, TodoId = i.FiledFromId!.Value })
            .ToListAsync(ct);
        foreach (var row in filedFromTodo) Link(row.TodoId, row.Id, waits: false, linked: true);

        var waitedOn = await db.Dependencies.AsNoTracking()
            .Where(d => allIds.Contains(d.IssueId))
            .Select(d => new { d.IssueId, d.DependsOnId })
            .ToListAsync(ct);
        foreach (var row in waitedOn) Link(row.IssueId, row.DependsOnId, waits: true, linked: false);

        var ticketIds = links.Values.SelectMany(l => l.Keys).Distinct().ToList();
        if (ticketIds.Count == 0) return result;

        // The board as it is drawn now: every column that is not deferred, in the order the board shows them.
        var statuses = await db.Statuses.AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);
        var board = Columns.Board(statuses);
        var places = board.Count;
        int PlaceOf(long statusId)
        {
            var at = board.FindIndex(s => s.Id == statusId);
            if (at < 0) return 0; // a deferred column: shelved
            return board[at].IsTerminal ? places : at + 1;
        }

        var visible = (await db.Issues.AsNoTracking().BoardsOnly()
                .Where(i => ticketIds.Contains(i.Id))
                .Select(i => new
                {
                    i.Id, ProjectKey = i.Project!.Key, i.Number, i.Title, ColumnName = i.Status!.Name, i.StatusId,
                    Landed = i.Status.IsTerminal || i.Status.IsDeferred, i.UpdatedAt,
                })
                .ToListAsync(ct))
            .ToDictionary(i => i.Id);

        // A wait on a ticket of a board the caller cannot see still says that the todo waits and whether
        // it landed. Nothing else is read of it: no key, no title, no column.
        var hiddenIds = links.Values.SelectMany(l => l.Where(t => t.Value.Waits).Select(t => t.Key))
            .Distinct().Where(id => !visible.ContainsKey(id)).ToList();
        var hidden = hiddenIds.Count == 0
            ? new Dictionary<long, (bool Landed, DateTimeOffset UpdatedAt)>()
            : (await db.Issues.AsNoTracking().IgnoreQueryFilters().BoardsOnly()
                    .Where(i => hiddenIds.Contains(i.Id))
                    .Select(i => new { i.Id, Landed = i.Status!.IsTerminal || i.Status.IsDeferred, i.UpdatedAt })
                    .ToListAsync(ct))
                .ToDictionary(i => i.Id, i => (i.Landed, i.UpdatedAt));

        foreach (var (todoId, own) in links)
        {
            var named = new List<Named>();
            foreach (var (ticketId, (waits, linked)) in own)
            {
                if (visible.TryGetValue(ticketId, out var ticket))
                    named.Add(new Named(todoId, ticketId, waits, ticket.Landed, ticket.UpdatedAt,
                        new TodoTicketDto(IssueKey.Format(ticket.ProjectKey, ticket.Number), ticket.Title, ticket.ColumnName, ticket.Landed, waits,
                            PlaceOf(ticket.StatusId), places, linked)));
                else if (waits && hidden.TryGetValue(ticketId, out var blank))
                    named.Add(new Named(todoId, ticketId, true, blank.Landed, blank.UpdatedAt,
                        new TodoTicketDto("", "", "", blank.Landed, true)));
            }

            if (named.Count > 0)
                result[todoId] = named.OrderBy(n => n.Landed).ThenByDescending(n => n.Waits).ThenBy(n => n.TicketId).ToList();
        }

        return result;
    }

    private static IQueryable<Row> Project(IQueryable<EfHatchIssue> query) =>
        query.Select(i => new Row(
            i.Id, i.Number, i.Title, i.InboxAt, i.DueAt, i.DueAtHasTime,
            i.AssigneePersonId, i.AssigneeApiKeyId, i.GivenByPersonId, i.GivenByApiKeyId, i.GivenAt, i.GivenCommentId,
            i.AskedByName, i.AskedByPersonId,
            i.SourceKind, i.SourceQuote, i.SourceLink, i.SourceName, i.CreatedAt, i.UpdatedAt, i.ClosedAt, i.FiledFromId, i.NeedsTicket, i.LeftOutOfReport, i.Description));

    /// <summary>
    /// A SHA-256 digest of everything already read for the body, in a fixed order: the members - each with the agent the
    /// caller sees on them and its key's id, so a key let in, replaced or taken out moves the mark -
    /// the caller's own today-line anchor, the order the open todos stand in, every todo in <see cref="ListFullDto.Open"/> or
    /// <see cref="ListFullDto.Closed"/>, every ticket a todo names - one line each, whether it is a wait, whether it is linked apart from any wait, whether it has landed and when it last
    /// changed, and where its column stands on the board and how many columns the board draws, a wait on a hidden ticket included by its id alone - every comment id, every event id and what each person has counted on each todo.
    /// Nothing here is read a second time for it, and nothing outside this set can change the
    /// answer: a todo ageing past <see cref="ClosedWindowDays"/> is already gone from
    /// <paramref name="todos"/> by the time this runs, so it moves the mark on its own.
    /// </summary>
    private static string ComputeMark(
        IReadOnlyList<ProjectMemberDto> members, long? anchor, IEnumerable<long> openOrder, IEnumerable<Row> todos,
        IReadOnlyDictionary<long, List<Named>> namedByTodo, IEnumerable<long> commentIds, IEnumerable<long> eventIds,
        IEnumerable<TimeRow> time)
    {
        var text = new StringBuilder();
        // A member's agent is on its own ListAgents row, which touches no member's role and no todo's
        // UpdatedAt - without it here, letting a key in or taking it out would be answered 304 and a
        // phone would never read the new agent.
        text.AppendJoin(',', members.OrderBy(m => m.PersonId).Select(m => $"{m.PersonId}|{m.Role}|{m.Agent}|{m.AgentId}"));
        text.Append('\n').Append(anchor?.ToString() ?? "none");
        // A re-rank touches no todo's UpdatedAt, so the order the open todos stand in is part of the mark: without it a
        // dragged todo would be answered 304 and the phone would keep the order from before the drag.
        text.Append('\n').AppendJoin(',', openOrder);
        text.Append('\n').AppendJoin(',', todos.OrderBy(t => t.Id).Select(t => $"{t.Id}|{t.UpdatedAt.UtcTicks}"));
        // Always written, even with nothing named, so a list that names no ticket still reads a new mark once. The place
        // is on each line because adding, removing or reordering a column touches no ticket's UpdatedAt: without it a
        // phone would be answered 304 and keep the old bar.
        text.Append('\n').AppendJoin(',', namedByTodo.OrderBy(t => t.Key)
            .SelectMany(t => t.Value.OrderBy(n => n.TicketId))
            .Select(n => $"{n.TodoId}>{n.TicketId}|{n.Waits}|{n.Dto.Linked}|{n.Landed}|{n.UpdatedAt.UtcTicks}|{n.Dto.Place}/{n.Dto.Places}"));
        text.Append('\n').AppendJoin(',', commentIds.Order());
        text.Append('\n').AppendJoin(',', eventIds.Order());
        // A stretch writes no event and does not touch a todo's UpdatedAt, so without its own line a new total would be answered 304
        // and the phone would keep the one from before. Seconds and count both: a stretch only ever adds to either.
        text.Append('\n').AppendJoin(',', time.OrderBy(t => t.TodoId).ThenBy(t => t.PersonId).Select(t => $"{t.TodoId}|{t.PersonId}|{t.CountedSeconds}|{t.Stretches}"));
        // Always written: a todo's notes are in the body now, so a phone that held the list before they were sent reads a new mark
        // once and fetches them. A later edit of the notes moves the todo's UpdatedAt, which is already above.
        text.Append("\ndescription");

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
