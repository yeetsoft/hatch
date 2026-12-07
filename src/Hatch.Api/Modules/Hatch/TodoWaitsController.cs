using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a todo waits on: the two verbs that make a todo wait on a board ticket and stop it. A member of the todo's list may call
/// either; to anyone else - an admin too - and to every key, the todo does not exist.
/// </summary>
/// <remarks>
/// <para>The wait is a row of the table a board's dependencies live in, with the todo as the one that waits and the ticket as the
/// one waited on. There is no table and no kind of link of its own. The board never reads it: <see cref="BoardRows.BoardsOnly(IQueryable{EfHatchIssueDependency})"/>
/// wants both ends on a board, which is what keeps a ticket's dispatch, counts and column moves exactly as they were.</para>
///
/// <para>The event is the todo's alone. The ticket gets none and its <c>UpdatedAt</c> does not move: a person who cannot see
/// the list must learn nothing of it from the ticket. A board issue never waits on a todo, so there is no verb here for that
/// direction and <see cref="IssueDependenciesController"/> reads a todo's key as no issue at all. None of its tree or cycle walks
/// is needed: a todo is under no ticket, and nothing waits on it.</para>
///
/// <para>Every refusal is judged before anything is written, so a refused request leaves the table as it was.</para>
/// </remarks>
[ApiController]
[Route("api/todos/{key}/waits")]
[RequirePeck]
public class TodoWaitsController(
    HatchContext db, IActorDirectory actors, IssueClaims claims, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Makes the todo wait on a ticket, and answers the todo. A todo may wait on more than one. Asking for a wait that is already
    /// there writes nothing. A ticket in a terminal or a deferred column has landed, and a closed todo waits on nothing.
    /// </summary>
    [HttpPut("{ticketKey}")]
    [TodoAct(TodoKeyRefusals.Wait)]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> PutWait(string key, string ticketKey, CancellationToken ct)
    {
        if (await LoadTodoAsync(key, ct) is not { } todo) return NotFound();

        var ticket = await LoadTicketAsync(ticketKey, ct);
        if (ticket is null) return BadRequest(NoSuch(ticketKey));

        if (await IsClosedAsync(todo, ct)) return Conflict(Closed(todo));

        var column = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == ticket.StatusId, ct);
        if (column is not null && (column.IsTerminal || column.IsDeferred))
            return Conflict($"{Format(ticket)} has already landed - a todo cannot wait on it");

        var now = time.GetUtcNow();
        await AddWaitAsync(todo, ticket, ct);

        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    /// <summary>
    /// Writes the wait of a todo on a ticket, with the one event on the todo, and nothing where the wait is already there. It judges
    /// nothing: the caller has checked the todo is open and the ticket is one the todo may wait on. The file change calls it for a
    /// ticket it has just filed, which has not landed whatever column it was born in.
    /// </summary>
    internal async Task AddWaitAsync(EfHatchIssue todo, EfHatchIssue ticket, CancellationToken ct)
    {
        if (await db.Dependencies.AnyAsync(d => d.IssueId == todo.Id && d.DependsOnId == ticket.Id, ct)) return;

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);

        db.Dependencies.Add(new EfHatchIssueDependency
        {
            IssueId = todo.Id,
            DependsOnId = ticket.Id,
            CreatedBy = actor,
            CreatedAt = now,
        });

        // On the todo alone, in the shape the board's own dependency event has, so the page's event line reads it as it does there.
        todo.Events.Add(Event(actor, EfHatchIssueEvent.DependencyAdded, new { from = (string?)null, to = Format(ticket) }, now));
        todo.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Stops the todo waiting on a ticket, and answers the todo. Stopping a wait that is not there writes nothing, whether the
    /// ticket is one the todo never waited on or one the caller cannot see. A closed todo is refused, as it is for a wait.
    /// </summary>
    [HttpDelete("{ticketKey}")]
    [TodoAct(TodoKeyRefusals.Wait)]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> DeleteWait(string key, string ticketKey, CancellationToken ct)
    {
        if (await LoadTodoAsync(key, ct) is not { } todo) return NotFound();
        if (await IsClosedAsync(todo, ct)) return Conflict(Closed(todo));

        var now = time.GetUtcNow();

        // A key that names no ticket the caller can see is a wait that was never there: DELETE says what should not exist afterwards.
        if (await LoadTicketAsync(ticketKey, ct) is { } ticket)
        {
            var edge = await db.Dependencies.FirstOrDefaultAsync(d => d.IssueId == todo.Id && d.DependsOnId == ticket.Id, ct);
            if (edge is not null)
            {
                var actor = await caller.ActorNameAsync(ct);

                db.Dependencies.Remove(edge);
                todo.Events.Add(Event(actor, EfHatchIssueEvent.DependencyRemoved, new { from = Format(ticket), to = (string?)null }, now));
                todo.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }
        }

        return await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
    }

    private async Task<EfHatchIssue?> LoadTodoAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        var todo = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        return todo is { Type: EfHatchIssue.Todo } ? todo : null;
    }

    /// <summary>A board issue the caller can see. A todo, of this list or another, is not one.</summary>
    private async Task<EfHatchIssue?> LoadTicketAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key?.Trim() ?? "", out var projectKey, out var number)) return null;

        return await db.Issues.Include(i => i.Project).BoardsOnly().WithKey(projectKey, number).FirstOrDefaultAsync(ct);
    }

    internal async Task<bool> IsClosedAsync(EfHatchIssue todo, CancellationToken ct)
    {
        var column = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == todo.StatusId, ct);
        return column is not null && TodoStates.Of(column) != TodoStates.Open;
    }

    private static string NoSuch(string key) => $"there is no {key?.Trim()}";

    private static string Closed(EfHatchIssue todo) =>
        $"{Format(todo)} is closed - only an open todo waits on a ticket; reopen it first";

    private static string Format(EfHatchIssue issue) => IssueKey.Format(issue.Project!.Key, issue.Number);

    private static EfHatchIssueEvent Event(string actor, string kind, object payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = JsonSerializer.Serialize(payload),
        At = at,
    };
}
