using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Lists: projects of kind <see cref="ProjectKinds.List"/>, made by a person who
/// becomes the owner and is the only one who sees them. These are the first
/// routes that ask for lists (<see cref="TakesListsAttribute"/>); every other
/// route leaves a list hidden, its owner's reads included.
/// </summary>
/// <remarks>
/// <para>Kept apart from <see cref="ProjectsController"/> so that
/// <c>GET /api/projects</c> never names a list, and so that the switch that
/// turns Peck off has a prefix to refuse.</para>
///
/// <para>To anyone who is not a member - an admin included, and every key - a
/// list does not exist: each <c>{key}</c> route answers 404 for it, the same as
/// for a key no list has, and the lookup comes before any other check so a 403
/// never says the list is there. Every action is decorated explicitly, and a
/// key is let in only so that it reads a 404 where it would otherwise read a
/// 403.</para>
/// </remarks>
[ApiController]
[Route("api/lists")]
public class ListsController(
    HatchContext db, TimeProvider time, ICallerIdentity caller,
    IActorDirectory actors, IProjectAccess access, RankService ranks, IssueClaims claims) : ControllerBase
{
    /// <summary>How many times adding a todo will read the list again and retry when another request took its number.</summary>
    private const int MintAttempts = 5;

    /// <summary>The lists the caller is a member of, A to Z by key. Nothing for a person with none, and for every key.</summary>
    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IReadOnlyList<ListDto>>> GetLists(CancellationToken ct)
    {
        var lists = await db.Projects.AsNoTracking()
            .Where(p => p.Kind == ProjectKinds.List)
            .OrderBy(p => p.Key)
            .ToListAsync(ct);

        return await ToDtosAsync(lists, ct);
    }

    /// <summary>
    /// Every list on the installation, A to Z by key: its key, name, when it was made and
    /// who is in it. An admin's alone, and no key's. It is the one thing an admin gains
    /// over a person who is not a member: that a list exists. Nothing inside one is read,
    /// and every route that names a list still answers 404 to an admin who is not in it.
    /// </summary>
    /// <remarks>
    /// Carries no <see cref="TakesListsAttribute"/>: that lets a request through to the
    /// caller's own lists, which this route must not rely on. It reads past the filters
    /// instead, in <see cref="ReadEveryListAsync"/>.
    /// </remarks>
    [HttpGet("all")]
    [RequireAdmin]
    public async Task<ActionResult<IReadOnlyList<ListSummaryDto>>> GetAllLists(CancellationToken ct) =>
        await ReadEveryListAsync(ct);

    [HttpGet("{key}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<ListDto>> GetList(string key, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        return (await ToDtosAsync([list], ct))[0];
    }

    /// <summary>
    /// Makes a list and makes the caller its owner. A person's alone: the owner row
    /// names whoever asked, and a program has nobody to name.
    /// </summary>
    [HttpPost]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<ListDto>> CreateList(ListCreateRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var key = request.Key?.Trim().ToUpperInvariant();
        if (!EfHatchProject.IsValidKey(key))
            return BadRequest($"a list key is two to six letters or digits starting with a letter - not \"{request.Key}\"");
        if (KeptKey(key!) is { } kept) return kept;

        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name)) return BadRequest("a list needs a name");
        if (name.Length > EfHatchProject.MaxNameLength)
            return BadRequest($"a list name is at most {EfHatchProject.MaxNameLength} characters");

        // A key is one namespace across lists and boards, so the read ignores the
        // filters: the one a list's owner cannot see is still taken.
        if (await KeyTakenAsync(key!, null, ct))
            return Conflict($"{key} is already taken");

        var owner = await actors.PrincipalAsync(ct);
        if (owner is not { Kind: ActorKind.Person }) return NotAPersonResult();

        var now = time.GetUtcNow();
        var list = new EfHatchProject { Key = key!, Name = name, Kind = ProjectKinds.List, CreatedAt = now };
        db.Projects.Add(list);
        db.ProjectMembers.Add(new EfHatchProjectMember
        {
            Project = list, PersonId = owner.Id, Role = ProjectMemberRole.Owner, CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        var dto = new ListDto(list.Key, list.Name, list.CreatedAt, [new ProjectMemberDto(owner.Id, owner.Name, ProjectMemberRole.Owner)], ProjectMemberRole.Owner);
        return CreatedAtAction(nameof(GetList), new { key = list.Key }, dto);
    }

    /// <summary>
    /// Renames a list, rekeys it, or both. An owner's alone. A rekey costs what a
    /// board project's costs: every reference to the old key written outside this
    /// database goes dead.
    /// </summary>
    [HttpPatch("{key}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<ListDto>> PatchList(string key, ListPatchRequest request, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: true, ct);
        if (list is null) return NotFound();
        if (!await access.IsOwnerAsync(list.Id, ct)) return NotAnOwner();

        if (request.Name is not null)
        {
            var name = request.Name.Trim();
            if (string.IsNullOrEmpty(name)) return BadRequest("a list needs a name");
            if (name.Length > EfHatchProject.MaxNameLength)
                return BadRequest($"a list name is at most {EfHatchProject.MaxNameLength} characters");

            list.Name = name;
        }

        if (request.Key is not null)
        {
            var rekey = request.Key.Trim().ToUpperInvariant();
            if (!EfHatchProject.IsValidKey(rekey))
                return BadRequest($"a list key is two to six letters or digits starting with a letter - not \"{request.Key}\"");
            if (KeptKey(rekey) is { } kept) return kept;

            if (rekey != list.Key)
            {
                if (await KeyTakenAsync(rekey, list.Id, ct))
                    return Conflict($"{rekey} is already taken");

                list.Key = rekey;
            }
        }

        await db.SaveChangesAsync(ct);
        return (await ToDtosAsync([list], ct))[0];
    }

    /// <summary>Deletes an empty list, an owner's alone. Never one that holds an issue: the issues would have nowhere to go.</summary>
    [HttpDelete("{key}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<IActionResult> DeleteList(string key, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: true, ct);
        if (list is null) return NotFound();
        if (!await access.IsOwnerAsync(list.Id, ct)) return NotAnOwner();

        var count = await db.Issues.CountAsync(i => i.ProjectId == list.Id, ct);
        if (count > 0) return Conflict($"{list.Key} still has {count} issue{(count == 1 ? "" : "s")} in it");

        var playbookCount = await db.Playbooks.CountAsync(p => p.ProjectId == list.Id, ct);
        if (playbookCount > 0)
            return Conflict($"{list.Key} still has {playbookCount} playbook{(playbookCount == 1 ? "" : "s")} naming it");

        db.Projects.Remove(list);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Adds a person to a list or changes their role, as an owner or a member.
    /// An owner's alone. A list keeps one owner at least, and has no claim route
    /// to recover from none, so the last owner is never demoted.
    /// </summary>
    [HttpPut("{key}/members/{personId:guid}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> PutMember(
        string key, Guid personId, ProjectMemberWriteRequest request, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: true, ct);
        if (list is null) return NotFound();
        if (!await access.IsOwnerAsync(list.Id, ct)) return NotAnOwnerOfMembers();

        if (await actors.ResolveAsync(ActorKind.Person, personId, ct) is null)
            return BadRequest("there is no such person");

        var role = request.Role?.Trim();
        if (!ProjectMemberRole.IsListRole(role))
            return BadRequest($"a list role is \"owner\" or \"member\" - not \"{request.Role}\"");

        var existing = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == list.Id && m.PersonId == personId, ct);

        if (existing is { Role: ProjectMemberRole.Owner } && role != ProjectMemberRole.Owner &&
            await LiveOwnerCountAsync(list.Id, ct) == 1)
            return Conflict($"{list.Key} would be left with no owner");

        if (existing is null)
            db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = list.Id, PersonId = personId, Role = role!, CreatedAt = time.GetUtcNow() });
        else if (existing.Role != role)
            existing.Role = role!;
        else
            return await LiveMembersAsync(list.Id, ct);

        await db.SaveChangesAsync(ct);
        return await LiveMembersAsync(list.Id, ct);
    }

    /// <summary>
    /// The list's open todos, in the order they were ranked, as cards. A member's
    /// alone: to anyone else, an admin included, and to every key, the list is one
    /// nothing has. A todo that is done is no longer open and is not here.
    /// </summary>
    [HttpGet("{key}/todos")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IReadOnlyList<IssueCardDto>>> GetTodos(string key, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        var open = db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && i.ClosedAt == null)
            .OrderBy(i => i.Rank)
            .ThenBy(i => i.Id);

        var cards = await new IssuesController(db, ranks, actors, claims, caller, time, access) { ControllerContext = ControllerContext }
            .CardsAsync(open, ct);
        return cards;
    }

    /// <summary>
    /// Adds a todo to a list, as any member may. It takes the list's next number, so
    /// its key is the list's key and a number, and it stands at the bottom of the
    /// leftmost column that is not a done or a deferred one. The only way a todo is
    /// made: <c>POST /api/issues</c> refuses the type.
    /// </summary>
    [HttpPost("{key}/todos")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> AddTodo(string key, TodoCreateRequest request, CancellationToken ct)
    {
        var found = await FindAsync(key, tracked: false, ct);
        if (found is null) return NotFound();

        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title)) return BadRequest("a todo needs a title");
        if (title.Length > EfHatchIssue.MaxTitleLength)
            return BadRequest($"a title is at most {EfHatchIssue.MaxTitleLength} characters");

        var description = request.Description ?? "";
        if (description.Length > EfHatchIssue.MaxDescriptionLength)
            return BadRequest($"a description is at most {EfHatchIssue.MaxDescriptionLength} characters");

        if (!IssuesController.ReadMoment(request.DueAt, "dueAt", out var dueAt, out var momentError)) return BadRequest(momentError);

        Actor? assignee = null;
        if (request.Assignee is { } wanted && (wanted.Kind is not null || wanted.Id is not null))
        {
            var kind = wanted.Kind?.Trim();
            if (string.IsNullOrEmpty(kind) || wanted.Id is null) return BadRequest("an assignee needs a kind and an id, or neither");
            if (kind != ActorKind.Person) return BadRequest("a todo is given to a person on its list - not to a key");

            assignee = await actors.ResolveAsync(ActorKind.Person, wanted.Id, ct);
            if (assignee is null) return BadRequest("there is no such person");
            if (!await db.ProjectMembers.AnyAsync(m => m.ProjectId == found.Id && m.PersonId == assignee.Id, ct))
                return BadRequest("a todo is given to a member of its list - that person is not on it");
        }

        // The leftmost column a board draws that a card can stand in.
        var status = await db.Statuses
            .Where(s => !s.IsTerminal && !s.IsDeferred)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .FirstOrDefaultAsync(ct);
        if (status is null) return Conflict("there is no column to put a todo in");

        var writer = await IssueTextWriters.CallerAsync(caller, ct);
        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        // The same mint a board issue takes: NextIssueNumber is a concurrency token, so a
        // second request that read the same number fails the save and tries again.
        for (var attempt = 1; ; attempt++)
        {
            var list = await FindAsync(key, tracked: true, ct);
            if (list is null) return NotFound();

            var todo = new EfHatchIssue
            {
                ProjectId = list.Id,
                Number = list.NextIssueNumber,
                Type = EfHatchIssue.Todo,
                Title = title,
                Description = description,
                StatusId = status.Id,
                Rank = await ranks.BottomAsync(status.Id, ct),
                DueAt = dueAt?.At,
                DueAtHasTime = dueAt?.HasTime ?? false,
                AssigneePersonId = assignee?.Id,
                CreatedBy = actor,
                CreatedAt = now,
                UpdatedAt = now,
            };
            IssueTextWriters.SetDescription(todo, writer, description);

            list.NextIssueNumber++;
            todo.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor, Kind = EfHatchIssueEvent.Created,
                Payload = JsonSerializer.Serialize(new { type = todo.Type, title = todo.Title }), At = now,
            });
            if (assignee is not null)
                todo.Events.Add(new EfHatchIssueEvent
                {
                    Actor = actor, Kind = EfHatchIssueEvent.AssigneeChanged,
                    Payload = JsonSerializer.Serialize(new { from = (object?)null, to = new { kind = assignee.Kind, id = assignee.Id, name = assignee.Name } }),
                    At = now,
                });
            db.Issues.Add(todo);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (attempt < MintAttempts)
            {
                db.ChangeTracker.Clear();
                continue;
            }
            catch (DbUpdateException)
            {
                return Conflict("could not mint a todo number - try again");
            }

            var issueKey = IssueKey.Format(list.Key, todo.Number);
            var dto = await IssueProjection.ToDtoAsync(db, actors, todo, claims, now, ct);
            return Created($"/api/issues/{issueKey}", dto);
        }
    }

    /// <summary>
    /// Takes a person off a list. An owner's alone, and never the last owner. An
    /// owner may take themselves off while another owner remains, and loses the
    /// list at their next request.
    /// </summary>
    [HttpDelete("{key}/members/{personId:guid}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> DeleteMember(string key, Guid personId, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: true, ct);
        if (list is null) return NotFound();
        if (!await access.IsOwnerAsync(list.Id, ct)) return NotAnOwnerOfMembers();

        var row = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == list.Id && m.PersonId == personId, ct);
        if (row is null) return NotFound();

        if (row.Role == ProjectMemberRole.Owner && await LiveOwnerCountAsync(list.Id, ct) == 1)
            return Conflict($"{list.Key} would be left with no owner");

        db.ProjectMembers.Remove(row);
        await UnassignOpenTodosAsync(list.Id, personId, ct);
        await db.SaveChangesAsync(ct);
        return await LiveMembersAsync(list.Id, ct);
    }

    /// <summary>
    /// Takes the person's name off the open todos they hold in the list, each with the
    /// <c>assignee_changed</c> event a person's own edit writes. Staged here and saved
    /// by the caller, so the person leaves the list and its todos in one save: a todo
    /// is never left with an assignee who is not a member. A done todo keeps its name.
    /// </summary>
    private async Task UnassignOpenTodosAsync(int listId, Guid personId, CancellationToken ct)
    {
        var held = await db.Issues
            .Where(i => i.ProjectId == listId && i.Type == EfHatchIssue.Todo && i.ClosedAt == null && i.AssigneePersonId == personId)
            .ToListAsync(ct);
        if (held.Count == 0) return;

        var was = await actors.ResolveAsync(ActorKind.Person, personId, ct);
        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        foreach (var todo in held)
        {
            // Each side carries its name as well as its id, as the assignee route's does: the
            // trail has to read after the person is gone.
            todo.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.AssigneeChanged,
                Payload = JsonSerializer.Serialize(new
                {
                    from = was is null ? null : new { kind = was.Kind, id = was.Id, name = was.Name },
                    to = (object?)null,
                }),
                At = now,
            });
            todo.AssigneePersonId = null;
            todo.UpdatedAt = now;
        }
    }

    /// <summary>The list's members whose person still exists, as every answer names them.</summary>
    private async Task<List<ProjectMemberDto>> LiveMembersAsync(int listId, CancellationToken ct)
    {
        var rows = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == listId).ToListAsync(ct);
        return await LiveMembersAsync(rows, ct);
    }

    /// <summary>
    /// Member rows as members: a row whose person is gone is left out, here and
    /// nowhere else, so no answer names a person who does not exist.
    /// </summary>
    private async Task<List<ProjectMemberDto>> LiveMembersAsync(IReadOnlyList<EfHatchProjectMember> rows, CancellationToken ct)
    {
        var members = new List<ProjectMemberDto>(rows.Count);
        foreach (var row in rows)
        {
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
            members.Add(new ProjectMemberDto(row.PersonId, person.Name, row.Role));
        }

        return members;
    }

    private async Task<int> LiveOwnerCountAsync(int listId, CancellationToken ct) =>
        (await LiveMembersAsync(listId, ct)).Count(m => m.Role == ProjectMemberRole.Owner);

    /// <summary>
    /// The list with this key, read through the query filters, so one the caller is
    /// not a member of reads as absent. A board never matches: the kind is asked
    /// for here, and not left to the filter.
    /// </summary>
    private async Task<EfHatchProject?> FindAsync(string key, bool tracked, CancellationToken ct)
    {
        var wanted = key.Trim().ToUpperInvariant();
        var lists = tracked ? db.Projects : db.Projects.AsNoTracking();
        return await lists.FirstOrDefaultAsync(p => p.Kind == ProjectKinds.List && p.Key == wanted, ct);
    }

    /// <summary>
    /// Refuses the key <c>ALL</c>. Routing ignores case and a literal beats <c>{key}</c>, so
    /// a list keyed that way could never be read by <c>GET /api/lists/ALL</c>: the route
    /// that lists every list would take it.
    /// </summary>
    private static BadRequestObjectResult? KeptKey(string key) =>
        key == "ALL" ? new BadRequestObjectResult("ALL is kept for the route that lists every list") : null;

    /// <summary>
    /// Every list and its members, read past the query filters: the one place a list the
    /// caller is not in is read at all. Two reads however many lists there are, each
    /// projected to the few columns that leave, so no issue, playbook or dream row is
    /// touched. A member whose person is gone is left out.
    /// </summary>
    private async Task<List<ListSummaryDto>> ReadEveryListAsync(CancellationToken ct)
    {
        var lists = await db.Projects.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.Kind == ProjectKinds.List)
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name, p.CreatedAt })
            .ToListAsync(ct);
        if (lists.Count == 0) return [];

        var ids = lists.Select(l => l.Id).ToList();
        var rows = (await db.ProjectMembers.IgnoreQueryFilters().AsNoTracking()
                .Where(m => ids.Contains(m.ProjectId))
                .Select(m => new { m.ProjectId, m.PersonId, m.Role })
                .ToListAsync(ct))
            .GroupBy(m => m.ProjectId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var summaries = new List<ListSummaryDto>(lists.Count);
        foreach (var list in lists)
        {
            var members = new List<ProjectMemberDto>();
            foreach (var row in rows.GetValueOrDefault(list.Id, []))
            {
                if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
                members.Add(new ProjectMemberDto(row.PersonId, person.Name, row.Role));
            }

            summaries.Add(new ListSummaryDto(
                list.Key, list.Name, list.CreatedAt, members,
                members.Any(m => m.Role == ProjectMemberRole.Owner)));
        }

        return summaries;
    }

    /// <summary>
    /// Whether any project holds the key - a list or a board, whoever may see it.
    /// The filtered read would pass a hidden one on to the unique index and a 500.
    /// </summary>
    private Task<bool> KeyTakenAsync(string key, int? exceptId, CancellationToken ct) =>
        db.Projects.IgnoreQueryFilters().AnyAsync(p => p.Key == key && p.Id != exceptId, ct);

    /// <summary>
    /// The lists as members read them: their members by name, a person who is gone
    /// left out, and the caller's own role. Two reads however many lists there are.
    /// </summary>
    private async Task<List<ListDto>> ToDtosAsync(IReadOnlyList<EfHatchProject> lists, CancellationToken ct)
    {
        if (lists.Count == 0) return [];

        var ids = lists.Select(l => l.Id).ToList();
        var rows = (await db.ProjectMembers.AsNoTracking().Where(m => ids.Contains(m.ProjectId)).ToListAsync(ct))
            .GroupBy(m => m.ProjectId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var me = await actors.MeAsync(ct);

        var dtos = new List<ListDto>(lists.Count);
        foreach (var list in lists)
        {
            var held = rows.GetValueOrDefault(list.Id, []);

            var members = await LiveMembersAsync(held, ct);

            var mine = me is { Kind: ActorKind.Person } ? held.FirstOrDefault(row => row.PersonId == me.Id)?.Role : null;
            dtos.Add(new ListDto(list.Key, list.Name, list.CreatedAt, members, mine ?? ""));
        }

        return dtos;
    }

    /// <summary>
    /// Refuses a program: a list is made by a person who becomes its owner, and a
    /// key has no one to make an owner of. Checked as
    /// <see cref="ProjectsController"/> does, by <see cref="ICallerIdentity.IsProgramAsync"/>.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct) ? NotAPersonResult() : null;

    private static ObjectResult NotAPersonResult() =>
        new("a list is made by a person, who becomes its owner, and not by an agent")
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };

    private ObjectResult NotAnOwner() =>
        new("only a list's owner may change it") { StatusCode = StatusCodes.Status403Forbidden };

    private ObjectResult NotAnOwnerOfMembers() =>
        new("only a list's owner may add or remove its members") { StatusCode = StatusCodes.Status403Forbidden };
}
