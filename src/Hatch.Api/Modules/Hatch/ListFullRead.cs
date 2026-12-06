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
        Guid? AssigneePersonId, Guid? AssigneeApiKeyId, string? AskedByName, Guid? AskedByPersonId,
        string? SourceKind, string? SourceQuote, string? SourceLink,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ClosedAt, long? FiledFromId);

    private sealed record LinkedTicket(TodoLinkedTicketDto Dto, DateTimeOffset UpdatedAt);

    public static async Task<ListFullDto> ReadAsync(
        HatchContext db, IActorDirectory actors, EfHatchProject list, DateTimeOffset now, CancellationToken ct)
    {
        var memberRows = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == list.Id).ToListAsync(ct);
        var members = new List<ProjectMemberDto>(memberRows.Count);
        foreach (var row in memberRows)
        {
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
            members.Add(new ProjectMemberDto(row.PersonId, person.Name, row.Role));
        }

        var me = await actors.MeAsync(ct);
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

        var filedFromIds = every.Select(e => e.Row.FiledFromId).OfType<long>().Distinct().ToList();
        var linkedTickets = filedFromIds.Count == 0
            ? new Dictionary<long, LinkedTicket>()
            : (await db.Issues.AsNoTracking()
                    .Where(i => filedFromIds.Contains(i.Id))
                    .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, i.Title, ColumnName = i.Status!.Name, i.UpdatedAt })
                    .ToListAsync(ct))
                .ToDictionary(i => i.Id, i => new LinkedTicket(new TodoLinkedTicketDto(IssueKey.Format(i.ProjectKey, i.Number), i.Title, i.ColumnName), i.UpdatedAt));

        var comments = allIds.Count == 0
            ? []
            : await db.Comments.AsNoTracking()
                .Where(c => allIds.Contains(c.IssueId))
                .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
                .ToListAsync(ct);
        var commentsByIssue = comments.GroupBy(c => c.IssueId).ToDictionary(g => g.Key, g => g.ToList());

        var events = allIds.Count == 0
            ? []
            : await db.IssueEvents.AsNoTracking()
                .Where(e => allIds.Contains(e.IssueId))
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .ToListAsync(ct);
        var eventsByIssue = events.GroupBy(e => e.IssueId).ToDictionary(g => g.Key, g => g.ToList());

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

            var linked = row.FiledFromId is { } filedFromId && linkedTickets.TryGetValue(filedFromId, out var ticket)
                ? ticket.Dto
                : null;

            var ownComments = commentsByIssue.GetValueOrDefault(row.Id, []);
            var ownEvents = eventsByIssue.GetValueOrDefault(row.Id, []);

            return new TodoFullDto(
                IssueKey.Format(list.Key, row.Number),
                row.Title,
                state,
                row.InboxAt is not null,
                askedBy,
                row.SourceKind is { } sourceKind ? new SourceDto(sourceKind, row.SourceQuote, row.SourceLink) : null,
                IssueMoment.Format(row.DueAt, row.DueAtHasTime),
                await IssueProjection.ToAssigneeAsync(actors, row.AssigneePersonId, row.AssigneeApiKeyId, ct),
                row.CreatedAt,
                row.ClosedAt,
                linked,
                ownComments.Select(c => new CommentDto(
                    c.Id, c.Author, c.Body, c.Kind, c.AnswersId, Questions.ReadOptions(c.Options), c.CreatedAt, c.DeliveredAt, c.DeliveredTo,
                    c.Kind == EfHatchComment.Question ? QuestionLevels.Normalise(c.Level) : null, AuthorKind: c.AuthorKind)).ToList(),
                ownEvents.Select(e => new IssueEventDto(
                    e.Id, e.Actor, e.Kind, IssueEventPayload.Parse(e.Payload), e.At,
                    e.ArrivedAt != e.At ? e.ArrivedAt : null)).ToList());
        }

        var openDtos = new List<TodoFullDto>(open.Count);
        foreach (var row in open) openDtos.Add(await ToDtoAsync(row, TodoStates.Open));

        var closedDtos = new List<TodoFullDto>(closed.Count);
        foreach (var (row, state, _) in closed) closedDtos.Add(await ToDtoAsync(row, state));

        var todayAfterKey = anchor is { } anchorId
            && open.FirstOrDefault(o => o.InboxAt is null && o.Id == anchorId) is { } found
                ? IssueKey.Format(list.Key, found.Number)
                : null;

        var mark = ComputeMark(members, anchor, open.Select(o => o.Id), every.Select(e => e.Row), linkedTickets, comments.Select(c => c.Id), events.Select(e => e.Id));

        return new ListFullDto(list.Key, list.Name, members, todayAfterKey, openDtos, closedDtos, askedByNames, mark, now);
    }

    private static IQueryable<Row> Project(IQueryable<EfHatchIssue> query) =>
        query.Select(i => new Row(
            i.Id, i.Number, i.Title, i.InboxAt, i.DueAt, i.DueAtHasTime,
            i.AssigneePersonId, i.AssigneeApiKeyId, i.AskedByName, i.AskedByPersonId,
            i.SourceKind, i.SourceQuote, i.SourceLink, i.CreatedAt, i.UpdatedAt, i.ClosedAt, i.FiledFromId));

    /// <summary>
    /// A SHA-256 digest of everything already read for the body, in a fixed order: the members,
    /// the caller's own today-line anchor, the order the open todos stand in, every todo in <see cref="ListFullDto.Open"/> or
    /// <see cref="ListFullDto.Closed"/>, every linked ticket, every comment id and every event id.
    /// Nothing here is read a second time for it, and nothing outside this set can change the
    /// answer: a todo ageing past <see cref="ClosedWindowDays"/> is already gone from
    /// <paramref name="todos"/> by the time this runs, so it moves the mark on its own.
    /// </summary>
    private static string ComputeMark(
        IReadOnlyList<ProjectMemberDto> members, long? anchor, IEnumerable<long> openOrder, IEnumerable<Row> todos,
        IReadOnlyDictionary<long, LinkedTicket> linkedTickets, IEnumerable<long> commentIds, IEnumerable<long> eventIds)
    {
        var text = new StringBuilder();
        text.AppendJoin(',', members.OrderBy(m => m.PersonId).Select(m => $"{m.PersonId}|{m.Role}"));
        text.Append('\n').Append(anchor?.ToString() ?? "none");
        // A re-rank touches no todo's UpdatedAt, so the order the open todos stand in is part of the mark: without it a
        // dragged todo would be answered 304 and the phone would keep the order from before the drag.
        text.Append('\n').AppendJoin(',', openOrder);
        text.Append('\n').AppendJoin(',', todos.OrderBy(t => t.Id).Select(t => $"{t.Id}|{t.UpdatedAt.UtcTicks}"));
        text.Append('\n').AppendJoin(',', linkedTickets.OrderBy(t => t.Key).Select(t => $"{t.Key}|{t.Value.UpdatedAt.UtcTicks}"));
        text.Append('\n').AppendJoin(',', commentIds.Order());
        text.Append('\n').AppendJoin(',', eventIds.Order());

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
