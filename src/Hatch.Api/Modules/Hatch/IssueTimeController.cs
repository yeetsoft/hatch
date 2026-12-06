using Hatch.Api.Ef;
using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The time kept against a todo. A sibling of <see cref="IssueThreadController"/>: it shares nothing with it but the key lookup.
/// </summary>
/// <remarks>
/// A missing todo, an issue that is not a todo and a todo of a list the caller is not in all answer a bare <c>404</c>, the way
/// <see cref="ListsController.GetTodos"/> does, so the read says nothing about what it will not show. The table is read through the
/// issue and the list's filters, so nothing here reaches a stretch the todo itself is hidden from.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/time")]
[RequirePeck]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueTimeController(HatchContext db, IActorDirectory actors) : ControllerBase
{
    /// <summary>
    /// Counted seconds in all, counted seconds for each person and the stretches, newest first and not paged. A stretch is read
    /// whether the todo is open, done or dropped.
    /// </summary>
    [HttpGet]
    [TakesLists]
    public async Task<ActionResult<TodoTimeDto>> GetTime(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var todo = await db.Issues.AsNoTracking().WithKey(projectKey, number).Select(i => new { i.Id, i.Type }).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return NotFound();

        var rows = await db.TodoTimes.AsNoTracking()
            .Where(t => t.IssueId == todo.Id)
            .OrderByDescending(t => t.StartedAt).ThenByDescending(t => t.Id)
            .Select(t => new { t.PersonId, t.StartedAt, t.RanSeconds, t.CountedSeconds })
            .ToListAsync(ct);

        var names = new Dictionary<Guid, string?>();
        foreach (var person in rows.Select(r => r.PersonId).Distinct())
            names[person] = (await actors.ResolveAsync(ActorKind.Person, person, ct))?.Name;

        var people = rows
            .GroupBy(r => r.PersonId)
            .Select(g => new TodoTimePersonDto(g.Key, names[g.Key], g.Sum(r => r.CountedSeconds)))
            .ToList();

        return new TodoTimeDto(
            rows.Sum(r => r.CountedSeconds),
            TimeShares.Order(people),
            rows.Select(r => new TodoTimeStretchDto(r.PersonId, names[r.PersonId], r.StartedAt, r.RanSeconds, r.CountedSeconds)).ToList());
    }
}

/// <summary>How a todo's people are put in order wherever they are listed.</summary>
public static class TimeShares
{
    /// <summary>The most counted seconds first, then by name, a person who is gone last of their tie, then by id so the order is fixed.</summary>
    public static IReadOnlyList<TodoTimePersonDto> Order(IEnumerable<TodoTimePersonDto> people) =>
        people.OrderByDescending(p => p.CountedSeconds)
            .ThenBy(p => p.Name is null).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.PersonId)
            .ToList();
}
