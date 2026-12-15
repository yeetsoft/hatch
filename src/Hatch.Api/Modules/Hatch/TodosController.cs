using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A todo's state: open, done or dropped. A member of the todo's list may set it, an owner or a plain member
/// alike; to anyone else - an admin too - and to every key, the todo does not exist.
/// </summary>
/// <remarks>
/// <para>It is a move between columns, and the one move that is not the board's. The board's gates are
/// there to keep work from landing where nobody reviewed it, and a todo is nobody's work to review: a
/// protected done column, a full WIP section and a claim each leave a member able to close or reopen it, so
/// none of <c>WipGate</c>, <c>ProtectedMoveRefusalAsync</c> or <c>CheckClaimMoveRefusalAsync</c> is asked.
/// Nor does it announce anything. It takes no <see cref="Services.Chat.ChatOutbox"/>, files no changelog
/// task and leaves no deferral note: a todo never reaches the board's gates, rooms or changelog.</para>
///
/// <para>The server picks the column (<see cref="TodoStates.ColumnFor"/>), so a client never has to know a
/// board's columns. The order of the body is the guarantee that a refused request writes nothing: the todo
/// is loaded and judged, the state read, the column picked and the neighbours resolved before anything
/// is touched, and there is one save.</para>
///
/// <para>Every route here is Peck's alone, so the class wears <see cref="RequirePeckAttribute"/>: while Peck is off
/// each refuses. The issue routes that reach a todo are the board's too and stay open.</para>
/// </remarks>
[ApiController]
[Route("api/todos")]
[RequirePeck]
public class TodosController(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims, ListAgents agents,
    ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// The open todos the caller has, the longest held first. A person has the todos assigned to them in every list they are in;
    /// a key has the todos assigned to it in the lists it reaches (<see cref="ListAgents"/>) - and nothing else in them.
    /// </summary>
    /// <remarks>
    /// Open is any column that is neither closed nor deferred. "Held" is read off the todo's latest <c>assignee_changed</c> event -
    /// every route that assigns a todo writes one - and off its creation where it has none. The order is the same for a key and a
    /// person. A key reaches its todos through <see cref="TakesHeldTodosAttribute"/> and a person through <see cref="TakesListsAttribute"/>,
    /// so the one query is read through the filters for both.
    /// </remarks>
    [HttpGet("mine")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    [TakesHeldTodos]
    public async Task<ActionResult<MineTodosDto>> GetMine(CancellationToken ct)
    {
        if (await actors.MeAsync(ct) is not { } me) return Unauthorized();
        var isKey = me.Kind == ActorKind.Key;
        var myId = me.Id;

        var open = db.Issues.Include(i => i.Project)
            .Where(i => i.Type == EfHatchIssue.Todo && !i.Status!.IsTerminal && !i.Status!.IsDeferred);
        var todos = await (isKey
                ? open.Where(i => i.AssigneePersonId == null && i.AssigneeApiKeyId == myId)
                : open.Where(i => i.AssigneePersonId == myId))
            .AsNoTracking()
            .ToListAsync(ct);
        if (todos.Count == 0)
        {
            // A person is always let into every list they are a member of, so there is no "reaches no list" for one to be told.
            var reachesAnyList = !isKey || (await agents.ListsReachedByAsync(myId, ct)).Count > 0;
            return new MineTodosDto([], reachesAnyList);
        }

        var ids = todos.Select(t => t.Id).ToList();
        var assigned = (await db.IssueEvents.AsNoTracking()
                .Where(e => ids.Contains(e.IssueId) && e.Kind == EfHatchIssueEvent.AssigneeChanged)
                .Select(e => new { e.IssueId, e.At })
                .ToListAsync(ct))
            .GroupBy(e => e.IssueId)
            .ToDictionary(g => g.Key, g => g.Max(e => e.At));

        var now = time.GetUtcNow();
        var dtos = await IssueProjection.ToDtosAsync(db, actors, todos, claims, now, ct);

        var mine = todos
            .OrderBy(t => assigned.TryGetValue(t.Id, out var at) ? at : t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t =>
            {
                var dto = dtos[t.Id];
                return new MineTodoDto(dto.Key, dto.Title, t.Project!.Key, t.Project.Name, dto.AskedBy, dto.Source, dto.DueAt, dto.Given, dto.Description);
            })
            .ToList();

        return new MineTodosDto(mine, ReachesAnyList: true);
    }

    /// <summary>
    /// Sets the todo to <c>open</c>, <c>done</c> or <c>dropped</c>, and answers it. Setting the state it
    /// already has writes nothing. A closed todo goes to the bottom of its new column, and a reopened one to
    /// the bottom of the open column unless <c>afterKey</c> and <c>beforeKey</c> name where it was.
    /// </summary>
    [HttpPut("{key}/state")]
    [TodoAct(TodoKeyRefusals.State)]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> PutTodoState(string key, TodoStateRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var todo = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();

        var state = request.State?.Trim();
        if (!TodoStates.IsKnown(state))
            return BadRequest($"a todo's state is \"{TodoStates.Open}\", \"{TodoStates.Done}\" or \"{TodoStates.Dropped}\"");

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var from = statuses.FirstOrDefault(s => s.Id == todo.StatusId);

        // The state it is in already: nothing is written, and "open" never shuffles a todo between two open columns.
        if (from is not null && TodoStates.Of(from) == state)
            return await IssueProjection.ToDtoAsync(db, actors, todo, claims, time.GetUtcNow(), ct);

        var to = TodoStates.ColumnFor(statuses, state!);
        if (to is null) return Conflict(TodoStates.NoColumn(state!));

        // Only a reopened todo is put back between neighbours; a closed one goes to the bottom of its column.
        long? after = null, before = null;
        if (state == TodoStates.Open)
        {
            after = (await TodoNeighbours.NeighbourAsync(db, request.AfterKey, todo, ct)).Id;
            before = (await TodoNeighbours.NeighbourAsync(db, request.BeforeKey, todo, ct)).Id;
        }

        var now = time.GetUtcNow();

        // A todo leaving the open column takes no today line with it: each steps up to the todo above. Before the
        // status and rank change, since closing gives it a new rank in another column; it rides the one save below.
        if (state != TodoStates.Open) await TodayLines.StepUpAsync(db, todo, ct);

        todo.Events.Add(new EfHatchIssueEvent
        {
            Actor = await caller.ActorNameAsync(ct),
            Kind = EfHatchIssueEvent.StatusChanged,
            Payload = System.Text.Json.JsonSerializer.Serialize(
                IssueEventPayload.StatusChanged(from, to, ("state", TodoStates.Of(to)), ("fromState", from is null ? null : TodoStates.Of(from)))),
            At = now,
        });
        todo.StatusId = to.Id;
        todo.ClosedAt = Columns.ClosedAt(from, to, now, todo.ClosedAt);
        if (state == TodoStates.Done) todo.ClosedAt ??= now;
        todo.UpdatedAt = now;

        // Closing takes a todo out of the inbox; reopening it with no neighbour that still qualifies puts it back in,
        // since nothing says where it goes. With one or both it is placed, and leaves the inbox alone.
        if (state != TodoStates.Open && todo.InboxAt is not null)
            TodoInbox.Set(todo, null, await caller.ActorNameAsync(ct), now);
        else if (state == TodoStates.Open && after is null && before is null && todo.InboxAt is null)
            TodoInbox.Set(todo, now, await caller.ActorNameAsync(ct), now);

        // Placed after the column is set, and saved in one call with it, so a renumbered column and the todo that
        // caused it never land separately.
        todo.Rank = await ranks.PlaceAsync(to.Id, todo.Id, after, before, ct);

        // A todo finished while clocked in joins the session as a line, in this save. Dropping and reopening add
        // none, and the same-state return above covers done-on-done. A todo closed because its column was ticked
        // Done is closed by no route here, so it adds none either (HA-3280).
        if (state == TodoStates.Done)
            await WorkSessionTodoLines.AddAsync(db, actors, time, WorkSessionEntryKind.TodoDone, todo, ct);

        await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    /// <summary>
    /// Places an open todo in its list's rank, between the two neighbours named: either may be left out, for the top
    /// or the bottom. The todo leaves the inbox, with an <c>inbox_changed</c> event; one already placed is only
    /// re-ranked, and nothing is logged. A neighbour must be an open, placed todo of the same list, or nothing is written.
    /// </summary>
    [HttpPut("{key}/place")]
    [TodoAct(TodoKeyRefusals.Place)]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> PutTodoPlace(string key, TodoPlaceRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var todo = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();
        if (await IsClosedAsync(todo, ct)) return Conflict(Closed(todo, "placed"));

        var after = await TodoNeighbours.NeighbourAsync(db, request.AfterKey, todo, ct);
        if (after.Why is not null) return BadRequest(after.Why);
        var before = await TodoNeighbours.NeighbourAsync(db, request.BeforeKey, todo, ct);
        if (before.Why is not null) return BadRequest(before.Why);

        var now = time.GetUtcNow();

        // Dragging the todo a line sits under leaves the line where it was, rather than carrying it.
        await TodayLines.StepUpAsync(db, todo, ct);
        todo.Rank = await ranks.PlaceAsync(todo.StatusId, todo.Id, after.Id, before.Id, ct);
        if (todo.InboxAt is not null)
        {
            TodoInbox.Set(todo, null, await caller.ActorNameAsync(ct), now);
            todo.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    /// <summary>
    /// Sends an open todo back to its list's inbox, keeping its rank. One already there is answered unchanged,
    /// and a closed one is refused.
    /// </summary>
    [HttpPut("{key}/inbox")]
    [TodoAct(TodoKeyRefusals.Inbox)]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> PutTodoInbox(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var todo = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();
        if (await IsClosedAsync(todo, ct)) return Conflict(Closed(todo, "sent to the inbox"));

        var now = time.GetUtcNow();
        if (todo.InboxAt is null)
        {
            await TodayLines.StepUpAsync(db, todo, ct);
            TodoInbox.Set(todo, now, await caller.ActorNameAsync(ct), now);
            todo.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    /// <summary>
    /// Hands an open todo to another member of its list, or to the caller's own agent in it, with an optional note.
    /// One write: the assignee becomes <c>to</c>, the note is added as a plain comment, the todo goes to the inbox
    /// (<see cref="TodoInbox.Set"/>), and the todo records who gave it (<see cref="TodoGiving"/>) - unless it is
    /// already <c>to</c>'s, in which case only the note is written. Given to an agent, the todo is not sent to the
    /// inbox and keeps the place it had. Any other key is refused.
    /// </summary>
    /// <remarks>
    /// The order of the body is the usual guarantee: the recipient is read and judged, the caller checked
    /// against it and the note's length checked, before the todo is touched. The assignee half shares its
    /// event payload with <see cref="AssigneeController.PutIssueAssignee"/> so the two routes cannot drift.
    /// </remarks>
    [HttpPost("{key}/handoff")]
    [TodoAct(TodoKeyRefusals.Handoff)]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> PostTodoHandoff(string key, TodoHandoffRequest request, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var todo = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();

        var kind = request.To?.Kind?.Trim();
        if (string.IsNullOrEmpty(kind) || request.To?.Id is null)
            return BadRequest("a hand-off names who it goes to: a kind and an id");

        var me = await actors.MeAsync(ct);

        // A person on its list, or the caller's own agent in it. Nothing else is a todo's holder.
        Actor? to;
        if (kind == ActorKind.Key)
        {
            if (await AgentRefusalAsync(todo.ProjectId, me, request.To.Id.Value, ct) is { } refusal) return BadRequest(refusal);
            to = await actors.ResolveAsync(ActorKind.Key, request.To.Id, ct);
            if (to is null) return BadRequest("there is no such key");
        }
        else
        {
            if (kind != ActorKind.Person)
                return BadRequest("a todo is given to a person on its list - not to a key");

            to = await actors.ResolveAsync(ActorKind.Person, request.To.Id, ct);
            if (to is null) return BadRequest("there is no such person");
            if (!await db.ProjectMembers.AnyAsync(m => m.ProjectId == todo.ProjectId && m.PersonId == to.Id, ct))
                return BadRequest("a todo is given to a member of its list - that person is not on it");

            if (me is { Kind: ActorKind.Person } && me.Id == to.Id)
                return BadRequest("you cannot hand a todo off to yourself - taking it is the assignee write");
        }

        var note = request.Note?.Trim();
        if (note is { Length: > 0 } && note.Length > EfHatchComment.MaxBodyLength)
            return BadRequest($"a note is at most {EfHatchComment.MaxBodyLength} characters");

        if (await IsClosedAsync(todo, ct)) return Conflict(Closed(todo, "handed off"));

        var alreadyTheirs = to.Kind == ActorKind.Key ? todo.AssigneeApiKeyId == to.Id : todo.AssigneePersonId == to.Id;
        if (alreadyTheirs && string.IsNullOrEmpty(note))
            return await IssueProjection.ToDtoAsync(db, actors, todo, claims, time.GetUtcNow(), ct);

        var now = time.GetUtcNow();
        var actorName = await caller.ActorNameAsync(ct);

        if (!alreadyTheirs)
        {
            await TodoHandBack.Assign(db, actors, todo, to, actorName, now, ct);
        }

        EfHatchComment? comment = null;
        if (!string.IsNullOrEmpty(note))
        {
            comment = new EfHatchComment
            {
                IssueId = todo.Id,
                Author = actorName,
                AuthorKind = await caller.IsProgramAsync(ct) ? ActorKind.Key : ActorKind.Person,
                Body = note,
                Kind = EfHatchComment.Note,
                CreatedAt = now,
            };
            db.Comments.Add(comment);
            todo.Events.Add(new EfHatchIssueEvent { Actor = actorName, Kind = EfHatchIssueEvent.Commented, Payload = null, At = now });
        }

        // The agent is not somebody who looks at the inbox: giving it a todo leaves the todo where it was.
        if (!alreadyTheirs) await TodoHandBack.ToInboxAsync(db, todo, to, actorName, now, ct);

        todo.UpdatedAt = now;

        // Sent through the queue (POST /api/todos/changes) the whole batch is already in one transaction,
        // and a second cannot be opened on its connection: join it, and let its owner commit.
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.SaveChangesAsync(ct);

        // The note's comment has an id only after the save above; the giver is
        // recorded with it in the same transaction so the two cannot disagree.
        if (!alreadyTheirs)
        {
            if (me is { Kind: ActorKind.Person }) TodoGiving.Give(todo, me, now, comment?.Id);
            else TodoGiving.Clear(todo);
            await db.SaveChangesAsync(ct);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    /// <summary>
    /// Why this caller may not give a todo to this key, or null where the key is the caller's own agent in the
    /// todo's list. Another member's agent gets its own sentence, since the key is real and only its member
    /// gives it a todo; any other key is the plain refusal.
    /// </summary>
    private async Task<string?> AgentRefusalAsync(int listId, Actor? me, Guid keyId, CancellationToken ct)
    {
        var reach = await ListAgents.ReachingAsync(db, actors, [listId], ct);
        if (me is { Kind: ActorKind.Person } && reach.Any(r => r.PersonId == me.Id && r.KeyId == keyId)) return null;

        return reach.Any(r => r.KeyId == keyId)
            ? "that key is another member's agent on this list - only its member gives it a todo"
            : "a todo is given to a person on its list - not to a key";
    }

    private Task<bool> IsClosedAsync(EfHatchIssue todo, CancellationToken ct) => TodoStates.IsClosedAsync(db, todo, ct);

    /// <summary>Shared with <see cref="ListsController.AddTodo"/>, which a split's closed first refuses with the same words.</summary>
    internal static string Closed(EfHatchIssue todo, string verb) =>
        $"{IssueKey.Format(todo.Project!.Key, todo.Number)} is closed - only an open todo is {verb}; reopen it first";
}
