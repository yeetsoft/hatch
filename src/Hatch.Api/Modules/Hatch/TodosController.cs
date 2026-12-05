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
/// </remarks>
[ApiController]
[Route("api/todos")]
public class TodosController(
    HatchContext db, RankService ranks, IActorDirectory actors, IssueClaims claims,
    ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Sets the todo to <c>open</c>, <c>done</c> or <c>dropped</c>, and answers it. Setting the state it
    /// already has writes nothing. A closed todo goes to the bottom of its new column, and a reopened one to
    /// the bottom of the open column unless <c>afterKey</c> and <c>beforeKey</c> name where it was.
    /// </summary>
    [HttpPut("{key}/state")]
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
            after = await NeighbourIdAsync(request.AfterKey, ct);
            before = await NeighbourIdAsync(request.BeforeKey, ct);
        }

        var now = time.GetUtcNow();
        todo.Events.Add(new EfHatchIssueEvent
        {
            Actor = await caller.ActorNameAsync(ct),
            Kind = EfHatchIssueEvent.StatusChanged,
            Payload = System.Text.Json.JsonSerializer.Serialize(IssueEventPayload.StatusChanged(from, to)),
            At = now,
        });
        todo.StatusId = to.Id;
        todo.ClosedAt = Columns.ClosedAt(from, to, now, todo.ClosedAt);
        if (state == TodoStates.Done) todo.ClosedAt ??= now;
        todo.UpdatedAt = now;

        // Placed after the column is set, and saved in one call with it, so a renumbered column and the todo that
        // caused it never land separately.
        todo.Rank = await ranks.PlaceAsync(to.Id, todo.Id, after, before, ct);
        await db.SaveChangesAsync(ct);

        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    /// <summary>A neighbour named by the client, or null when it named none, named a board issue, or one that has since gone.</summary>
    private async Task<long?> NeighbourIdAsync(string? key, CancellationToken ct)
    {
        if (key is null || !IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await db.Issues.WithKey(projectKey, number).Where(i => i.Type == EfHatchIssue.Todo)
            .Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
    }
}
