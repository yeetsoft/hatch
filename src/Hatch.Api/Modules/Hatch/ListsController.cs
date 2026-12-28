using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Printing;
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
/// <para>Every route here is Peck's alone, an admin's clean-up routes included,
/// so the class wears <see cref="RequirePeckAttribute"/>: while Peck is off each
/// refuses, after the role gate and before anything is read.</para>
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
[RequirePeck]
public class ListsController(
    HatchContext db, TimeProvider time, ICallerIdentity caller,
    IActorDirectory actors, IProjectAccess access, RankService ranks, IssueClaims claims, ListAgents agents, IAuthService keys,
    ILogger<ListsController> logger) : ControllerBase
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

    /// <summary>
    /// Hands a list that nobody is looking after to one of its own live members, who becomes
    /// its owner. An admin's alone, and no key's. Only a list with no live owner: while one is
    /// left, the list is theirs and an admin cannot touch it. The admin names a person and
    /// reads back the list's key, name and members, never a todo.
    /// </summary>
    /// <remarks>
    /// Under the literal <c>all</c>, a key <see cref="CreateList"/> refuses, so it never meets
    /// the owner's <c>{key}</c> routes. Carries no <see cref="TakesListsAttribute"/>: it reads
    /// past the filters itself, in <see cref="ReadForCleanupAsync"/>.
    /// </remarks>
    [HttpPut("all/{key}/owner")]
    [RequireAdmin]
    public async Task<ActionResult<ListSummaryDto>> HandListOver(string key, ListHandOverRequest request, CancellationToken ct)
    {
        if (KeyMismatch(key, request.Key) is { } mismatch) return mismatch;
        if (request.PersonId is not { } personId)
            return BadRequest("a hand-over names the person who becomes the owner");

        var held = await ReadForCleanupAsync(key, ct);
        if (held is null) return NotFound();

        var live = await LiveRowsAsync(held.Rows, ct);
        if (live.Any(r => r.Role == ProjectMemberRole.Owner))
            return Conflict($"{held.List.Key} still has an owner, who looks after it - an admin hands a list over only when no owner is left");

        var target = live.FirstOrDefault(r => r.PersonId == personId);
        if (target is null)
            return Conflict($"that person is not a live member of {held.List.Key} - an admin hands a list to one of its own members");

        target.Role = ProjectMemberRole.Owner;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("List {ListKey} handed to {PersonId} by {Actor}", held.List.Key, personId, await caller.ActorNameAsync(ct));

        return await ToSummaryAsync(held.List.Key, held.List.Name, held.List.CreatedAt, held.Rows.Select(r => (r.PersonId, r.Role)), await agents.AgentsOfAsync(held.List.Id, ct), await actors.MeAsync(ct), ct);
    }

    /// <summary>
    /// Deletes a list that has no live member, with every todo in it: their comments and
    /// events, its attachments and its member rows. An admin's alone, and no key's. The audit
    /// trail of each todo goes with it, as it does when one todo is deleted. Refused while any
    /// member is live: they, and not an admin, decide what happens to what is in it.
    /// </summary>
    /// <remarks>
    /// The body names the key as well as the path, so a request aimed at the wrong list
    /// changes nothing. Nothing is read from a todo: only ids, never a title or a body.
    /// </remarks>
    [HttpDelete("all/{key}")]
    [RequireAdmin]
    public async Task<IActionResult> DeleteListForAdmin(string key, ListCleanupRequest request, CancellationToken ct)
    {
        if (KeyMismatch(key, request.Key) is { } mismatch) return mismatch;

        var held = await ReadForCleanupAsync(key, ct);
        if (held is null) return NotFound();

        var live = await LiveRowsAsync(held.Rows, ct);
        if (live.Count > 0)
        {
            var noun = live.Count == 1 ? "member" : "members";
            return Conflict(live.Any(r => r.Role == ProjectMemberRole.Owner)
                ? $"{held.List.Key} still has {live.Count} live {noun}, and its owner looks after it"
                : $"{held.List.Key} still has {live.Count} live {noun} but no owner - hand it to one of them, and they may delete it");
        }

        var playbooks = await PlaybooksNamingAsync(held.List.Id, ct);
        if (playbooks > 0)
            return Conflict($"{held.List.Key} still has {playbooks} playbook{(playbooks == 1 ? "" : "s")} naming it");

        await RemoveWithContentsAsync(held, ct);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("List {ListKey} deleted by {Actor}", held.List.Key, await caller.ActorNameAsync(ct));

        return NoContent();
    }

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
    /// Everything Peck keeps for one list in a single call: see <see cref="ListFullRead"/>. A
    /// member's alone, as every other route of this list's; to anyone else, an admin included,
    /// and to every key, the list is one nothing has.
    /// </summary>
    /// <remarks>
    /// The answer's own mark (<see cref="ListFullDto.Mark"/>) is also sent as the response's
    /// <c>ETag</c>. A caller that sends it back as <c>If-None-Match</c> and finds it unchanged is
    /// answered <c>304</c> with no body - <see cref="Hatch.Api.Controllers.PeopleController.GetPhoto"/>'s
    /// pattern, for a read rather than a file.
    /// </remarks>
    [HttpGet("{key}/full")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<IActionResult> GetListFull(string key, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        var full = await ListFullRead.ReadAsync(db, actors, agents, list, time.GetUtcNow(), ct);

        var etag = $"\"{full.Mark}\"";
        Response.Headers.ETag = etag;

        var sent = Request.Headers.IfNoneMatch.ToString();
        if (sent.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(etag))
            return StatusCode(StatusCodes.Status304NotModified);

        return Ok(full);
    }

    /// <summary>
    /// The names the list has heard from, with who is behind each and when it last asked: see
    /// <see cref="ListHeard"/>. A member's alone, as every other route of this list's.
    /// </summary>
    [HttpGet("{key}/heard")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<List<HeardNameDto>>> GetHeard(string key, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        return Ok(await ListHeard.ReadAsync(db, actors, agents, list, ct));
    }

    /// <summary>
    /// What came in and what went out of the list over a period: see <see cref="ListReport"/>. A
    /// member's alone, as every other route of this list's. It reads, and writes nothing.
    /// </summary>
    /// <param name="key">The list's key.</param>
    /// <param name="from">The first instant of the period, as <see cref="RangeBounds"/> reads one. Required.</param>
    /// <param name="to">The first instant past the period. Required, and at most <see cref="ListReport.MaxDays"/> days after <paramref name="from"/>.</param>
    /// <param name="offsetMinutes">The reader's minutes east of UTC, which decides every day in the answer.</param>
    /// <param name="written">Who the read is written for: <c>person</c> (the default) or <c>client</c>, in any case. The client's read leaves out every todo marked left out of the report.</param>
    /// <param name="ct">The request's own.</param>
    /// <remarks>The list is looked for before the arguments are read, so a 400 never says a list is there.</remarks>
    [HttpGet("{key}/report")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<ListReportDto>> GetReport(
        string key, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int offsetMinutes = 0,
        [FromQuery] string? written = null, CancellationToken ct = default)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        if (RangeRefusal(from, to, offsetMinutes, out var start, out var end) is { } rangeRefusal) return BadRequest(rangeRefusal);

        var forClient = string.IsNullOrWhiteSpace(written) ? false
            : written.Trim().Equals("client", StringComparison.OrdinalIgnoreCase) ? true
            : written.Trim().Equals("person", StringComparison.OrdinalIgnoreCase) ? false
            : (bool?)null;
        if (forClient is null) return BadRequest($"written is person or client - not \"{written}\"");

        return Ok(await ListReport.ReadAsync(db, actors, list, start, end, offsetMinutes, time.GetUtcNow(), forClient.Value, ct));
    }

    /// <summary>
    /// <see cref="GetReport"/>'s answer as a Letter-size PDF: the client's version, ready to send, named
    /// for the list and the last day of the period. A member's alone, as every other route of this
    /// list's; to anyone else, an admin included, and to every key, the list is one nothing has.
    /// </summary>
    /// <param name="pdfs">What assembles the printed report and prints it.</param>
    /// <param name="key">The list's key.</param>
    /// <param name="from">As <see cref="GetReport"/> takes it. Required.</param>
    /// <param name="to">As <see cref="GetReport"/> takes it. Required, exclusive.</param>
    /// <param name="offsetMinutes">As <see cref="GetReport"/> takes it. It decides every day in the file and in its name.</param>
    /// <param name="includeHours">Whether the person chose to include the hours; false where left out.</param>
    /// <param name="period">
    /// The page's own period kind, <c>week</c>, <c>month</c> or <c>range</c> in any case, so the file's
    /// words match the page's; read as <c>range</c> where the days do not fit it, and where left out.
    /// </param>
    /// <remarks>
    /// A refusal of the arguments is the same 400, in <see cref="GetReport"/>'s own words. Where nothing
    /// can print - no browser, no bundle, a page that did not finish - the answer is a 503 whose body is
    /// the sentence saying why. The file is always the client's version: there is no <c>written</c> here.
    /// </remarks>
    [HttpGet("{key}/report.pdf")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    [Produces("application/pdf")]
    public async Task<IActionResult> GetReportPdf(
        [FromServices] ListReportPdf pdfs, string key,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int offsetMinutes = 0,
        [FromQuery] bool includeHours = false, [FromQuery] string? period = null, CancellationToken ct = default)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        if (RangeRefusal(from, to, offsetMinutes, out var start, out var end) is { } rangeRefusal)
            return Refused(StatusCodes.Status400BadRequest, rangeRefusal);

        var printed = await pdfs.RenderAsync(list, start, end, offsetMinutes, includeHours, period, ct);
        if (!printed.Made)
        {
            logger.LogWarning("{ListKey}'s report did not print: {Sentence}", list.Key, printed.Sentence);
            return Refused(StatusCodes.Status503ServiceUnavailable, printed.Sentence!);
        }

        return File(printed.Pdf!, "application/pdf", printed.FileName!);
    }

    /// <summary>
    /// The <c>from</c>/<c>to</c>/<c>offsetMinutes</c> checks <see cref="GetReport"/> and
    /// <see cref="GetReportPdf"/> share, in the same order, so a request wrong twice reads the same
    /// sentence either way; null where they are good.
    /// </summary>
    private static string? RangeRefusal(string? from, string? to, int offsetMinutes, out DateTimeOffset start, out DateTimeOffset end)
    {
        start = default;
        end = default;

        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            return "a report needs both from and to - two instants, like 2026-09-12T00:00:00Z";
        if (!RangeBounds.TryBound(to, default, out end)) return RangeBounds.NotAnInstant(to);
        if (!RangeBounds.TryBound(from, default, out start)) return RangeBounds.NotAnInstant(from);
        if (start > end) return RangeBounds.EndsBeforeItBegins;
        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal) return offsetRefusal;
        if (end - start > TimeSpan.FromDays(ListReport.MaxDays))
            return $"a report covers at most {ListReport.MaxDays} days";

        return null;
    }

    /// <summary>
    /// A refusal of <see cref="GetReportPdf"/>, as plain text. Not an object result: the route produces
    /// <c>application/pdf</c>, a string cannot be formatted as that, and the framework would answer 406
    /// with no body, so the page would have no sentence to show.
    /// </summary>
    private static ContentResult Refused(int status, string sentence) =>
        new() { StatusCode = status, ContentType = "text/plain; charset=utf-8", Content = sentence };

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

        // Refused rather than ignored, so no client thinks it saved one: a list has no pull requests.
        if (request.ForgeLogin is not null || request.PreApprovesPullRequests is not null)
            return BadRequest("a list's members have no forge account or pre-approval switch");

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
    /// Lets one of the caller's own keys into the list as their agent, in place of any key they
    /// let in before. A person's alone, for themselves, and any member's, not only an owner's. A
    /// key that is revoked, somebody else's or ownerless is refused. Letting a key in gives it
    /// nothing to read: a key still meets a 404 on every list route (<see cref="ListAgents"/>).
    /// </summary>
    /// <remarks>
    /// The open todos the replaced key held in this list go back to the member in the same save.
    /// A key that calls this meets <see cref="FindAsync"/>'s 404 first, as on every list route.
    /// </remarks>
    [HttpPut("{key}/agent")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> PutAgent(string key, ListAgentWriteRequest request, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: true, ct);
        if (list is null) return NotFound();
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return NotFound();

        if (request.ApiKeyId is not { } keyId || keyId == Guid.Empty)
            return BadRequest("name one of your own keys by its apiKeyId");

        var chosen = (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == keyId);
        if (chosen is null) return BadRequest("there is no such key");
        if (!chosen.IsLive(time.GetUtcNow())) return BadRequest($"{chosen.Name} is revoked - a revoked key cannot be let in");
        if (chosen.OwnerPersonId is null) return BadRequest($"{chosen.Name} belongs to nobody - a member lets in only a key that is their own");
        if (chosen.OwnerPersonId != me.Id) return BadRequest($"{chosen.Name} is not your key - a member lets in only their own");

        var row = await db.ListAgents.FirstOrDefaultAsync(a => a.ProjectId == list.Id && a.PersonId == me.Id, ct);
        if (row is null)
        {
            db.ListAgents.Add(new EfHatchListAgent { ProjectId = list.Id, PersonId = me.Id, ApiKeyId = keyId, CreatedAt = time.GetUtcNow() });
        }
        else if (row.ApiKeyId != keyId)
        {
            await GiveBackOpenTodosAsync(list.Id, row.ApiKeyId, me.Id, ct);
            row.ApiKeyId = keyId;
            row.CreatedAt = time.GetUtcNow();
        }
        else
        {
            return await LiveMembersAsync(list.Id, ct);
        }

        await db.SaveChangesAsync(ct);
        return await LiveMembersAsync(list.Id, ct);
    }

    /// <summary>
    /// Takes the caller's agent out of the list, and gives the open todos it held back to the
    /// caller. A person's alone, for themselves, and any member's. Taking out an agent the member
    /// has none of changes nothing and answers the members as before.
    /// </summary>
    [HttpDelete("{key}/agent")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> DeleteAgent(string key, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: true, ct);
        if (list is null) return NotFound();
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return NotFound();

        var row = await db.ListAgents.FirstOrDefaultAsync(a => a.ProjectId == list.Id && a.PersonId == me.Id, ct);
        if (row is not null)
        {
            await GiveBackOpenTodosAsync(list.Id, row.ApiKeyId, me.Id, ct);
            db.ListAgents.Remove(row);
            await db.SaveChangesAsync(ct);
        }

        return await LiveMembersAsync(list.Id, ct);
    }

    /// <summary>
    /// Gives the open todos a key holds in the list back to the member who let it in, each with an
    /// <c>assignee_changed</c> event from the key to the member. Staged here and saved by the caller,
    /// so the agent changes and its todos move in one save. A todo keeps its column and its place;
    /// a done or a dropped one keeps its name.
    /// </summary>
    private async Task GiveBackOpenTodosAsync(int listId, Guid keyId, Guid personId, CancellationToken ct)
    {
        var held = await db.Issues
            .Where(i => i.ProjectId == listId && i.Type == EfHatchIssue.Todo && !i.Status!.IsTerminal && !i.Status.IsDeferred && i.AssigneeApiKeyId == keyId)
            .ToListAsync(ct);
        if (held.Count == 0) return;

        var from = await KeyActorAsync(keyId, ct);
        var to = await actors.ResolveAsync(ActorKind.Person, personId, ct);
        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        foreach (var todo in held)
        {
            todo.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.AssigneeChanged,
                Payload = JsonSerializer.Serialize(new { from = AssigneeController.Side(from), to = AssigneeController.Side(to) }),
                At = now,
            });
            todo.AssigneeApiKeyId = null;
            todo.AssigneePersonId = personId;
            todo.UpdatedAt = now;
            TodoGiving.Clear(todo);
        }
    }

    /// <summary>A key as the trail names it, revoked or not: the name a revoked key held is still the one the trail should read.</summary>
    private async Task<Actor?> KeyActorAsync(Guid keyId, CancellationToken ct) =>
        (await keys.ListApiKeysAsync(ct)).FirstOrDefault(k => k.Id == keyId) is { } key ? new Actor(ActorKind.Key, key.Id, key.Name) : null;

    private static readonly IReadOnlyDictionary<Guid, ListAgent> None = new Dictionary<Guid, ListAgent>();

    /// <summary>The most closed todos one page of <c>GET /api/lists/{key}/todos</c> holds, and what it holds when <c>limit</c> is not sent.</summary>
    private const int ClosedPageDefault = 50;
    private const int ClosedPageMax = 200;

    /// <summary>
    /// The list's todos in one state, as cards: <c>open</c> unless <c>state</c> says <c>done</c> or
    /// <c>dropped</c>. A member's alone: to anyone else, an admin included, and to every key, the list is
    /// one nothing has.
    /// </summary>
    /// <remarks>
    /// The answer is always <c>{ inbox, ranked }</c>. For <c>open</c>, <c>inbox</c> holds every todo not yet placed, newest
    /// first, and <c>ranked</c> the rest in the order they were ranked, all of them unless <c>limit</c> is sent (which
    /// pages <c>ranked</c> alone). For a closed state <c>inbox</c> is empty. Closed
    /// ones are newest first, a page at a time (50, at most 200): a done todo by when it was closed, a dropped
    /// one - which has no closed time - by when it was last moved, and by when it was last changed where
    /// that is the only thing known. The state is the column's, so a todo is open when it stands in a column
    /// that is neither terminal nor deferred - never because it has no closed time.
    /// </remarks>
    [HttpGet("{key}/todos")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<TodoListDto>> GetTodos(
        string key, CancellationToken ct, string state = TodoStates.Open, int? limit = null, int offset = 0)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();

        if (!TodoStates.IsKnown(state))
            return BadRequest($"a todo's state is \"{TodoStates.Open}\", \"{TodoStates.Done}\" or \"{TodoStates.Dropped}\"");
        if (limit is < 1) return BadRequest("limit is at least 1");
        if (offset < 0) return BadRequest("offset is at least 0");

        var todos = db.Issues.AsNoTracking().Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo);

        var cards = new IssuesController(db, ranks, actors, claims, caller, time, access) { ControllerContext = ControllerContext };

        IQueryable<EfHatchIssue> page;
        IReadOnlyList<IssueCardDto> inbox = [];
        if (state == TodoStates.Open)
        {
            var open = todos.Where(i => !i.Status!.IsTerminal && !i.Status.IsDeferred);
            inbox = await cards.CardsAsync(
                open.Where(i => i.InboxAt != null).OrderByDescending(i => i.InboxAt).ThenByDescending(i => i.Id), ct);

            page = open.Where(i => i.InboxAt == null).OrderBy(i => i.Rank).ThenBy(i => i.Id);
            if (offset > 0) page = page.Skip(offset);
            if (limit is { } all) page = page.Take(all);
        }
        else
        {
            page = state == TodoStates.Done
                ? todos.Where(i => i.Status!.IsTerminal && !i.Status.IsDeferred).OrderByDescending(i => i.ClosedAt).ThenByDescending(i => i.Id)
                : todos.Where(i => i.Status!.IsDeferred)
                    .OrderByDescending(i => i.Events.Where(e => e.Kind == EfHatchIssueEvent.StatusChanged).Max(e => (DateTimeOffset?)e.At) ?? i.UpdatedAt)
                    .ThenByDescending(i => i.Id);
            page = page.Skip(offset).Take(Math.Clamp(limit ?? ClosedPageDefault, 1, ClosedPageMax));
        }

        var ranked = await cards.CardsAsync(page, ct);

        // The caller's own line, and nobody else's: a row is read by the caller's person id alone.
        var line = await ReadTodayLineAsync(list, ct);
        if (state == TodoStates.Open && line.TodayIds.Count > 0)
            ranked = ranked.Select(c => line.TodayIds.Contains(c.Key) ? c with { Today = true } : c).ToList();

        return new TodoListDto(inbox, ranked, line.AfterKey);
    }

    /// <summary>Where the caller's today line stands: the todo it sits under, and the keys of the todos at or above it.</summary>
    private sealed record TodayLine(string? AfterKey, HashSet<string> TodayIds);

    /// <summary>
    /// Reads the caller's line in the list. No row, or a row whose todo is no longer open and placed, is the top: nothing is
    /// today. A read never writes, so a stale row is left for the next change to tidy.
    /// </summary>
    private async Task<TodayLine> ReadTodayLineAsync(EfHatchProject list, CancellationToken ct)
    {
        var none = new TodayLine(null, []);
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return none;

        var anchor = await db.ListTodayLines.AsNoTracking()
            .Where(l => l.ProjectId == list.Id && l.PersonId == me.Id)
            .Select(l => (long?)l.AfterTodoId)
            .FirstOrDefaultAsync(ct);
        if (anchor is null) return none;

        // The ranked todos in the order the page reads them, so the line cuts the same list the member sees.
        var ranked = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && i.InboxAt == null
                && !i.Status!.IsTerminal && !i.Status.IsDeferred)
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.Number })
            .ToListAsync(ct);
        var at = ranked.FindIndex(i => i.Id == anchor);
        if (at < 0) return none;

        return new TodayLine(
            IssueKey.Format(list.Key, ranked[at].Number),
            ranked.Take(at + 1).Select(i => IssueKey.Format(list.Key, i.Number)).ToHashSet());
    }

    /// <summary>
    /// Puts the caller's today line in the list's rank, just under the todo <c>afterKey</c> names: every todo at or above it
    /// is today, for the caller alone. A blank <c>afterKey</c> puts the line at the top, so nothing is today. Otherwise it must
    /// be an open todo of the list that has been placed, or nothing is written. The line is the caller's own: no route
    /// moves another member's. It writes no event and touches no todo.
    /// </summary>
    [HttpPut("{key}/today")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<TodoTodayDto>> PutToday(string key, TodoTodayRequest request, CancellationToken ct)
    {
        var list = await FindAsync(key, tracked: false, ct);
        if (list is null) return NotFound();
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return NotFound();

        var row = await db.ListTodayLines.FirstOrDefaultAsync(l => l.ProjectId == list.Id && l.PersonId == me.Id, ct);

        var afterKey = request.AfterKey?.Trim();
        if (string.IsNullOrEmpty(afterKey))
        {
            if (row is not null)
            {
                db.ListTodayLines.Remove(row);
                await db.SaveChangesAsync(ct);
            }

            return new TodoTodayDto(null);
        }

        const string Refused = "afterKey must be an open todo of this list that has been placed";
        if (!IssueKey.TryParse(afterKey, out var projectKey, out var number)) return BadRequest(Refused);

        var anchor = await db.Issues.AsNoTracking().WithKey(projectKey, number)
            .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && i.InboxAt == null
                && !i.Status!.IsTerminal && !i.Status.IsDeferred)
            .Select(i => new { i.Id, i.Number })
            .FirstOrDefaultAsync(ct);
        if (anchor is null) return BadRequest(Refused);

        if (row is null)
            db.ListTodayLines.Add(new EfHatchListTodayLine { ProjectId = list.Id, PersonId = me.Id, AfterTodoId = anchor.Id });
        else
            row.AfterTodoId = anchor.Id;

        await db.SaveChangesAsync(ct);
        return new TodoTodayDto(IssueKey.Format(list.Key, anchor.Number));
    }

    /// <summary>
    /// Adds a todo to a list, as any member may. It takes the list's next number, so
    /// its key is the list's key and a number, and it stands at the bottom of the
    /// leftmost column that is not a done or a deferred one, in the list's inbox until a
    /// member places it. It writes no <c>inbox_changed</c> event: <c>created</c> says it. The only way a todo is
    /// made: <c>POST /api/issues</c> refuses the type.
    /// </summary>
    [HttpPost("{key}/todos")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    [TakesLists]
    public async Task<ActionResult<IssueDto>> AddTodo(string key, TodoCreateRequest request, CancellationToken ct)
    {
        // A split takes its asker, source, due date and holder from the first, so none of them travels with the
        // request - and it is a person's own, checked ahead of every lookup, the list named in the route included,
        // so a program caller reads this sentence rather than the 404 a key gets from every list it is no member of.
        var splitFromKey = request.SplitFromKey?.Trim();
        if (!string.IsNullOrEmpty(splitFromKey))
        {
            if (!string.IsNullOrEmpty(request.Description) || !string.IsNullOrEmpty(request.DueAt)
                || request.Assignee is not null || request.AskedBy is not null || request.Source is not null
                || request.NeedsTicket is not null || !string.IsNullOrEmpty(request.FiledFromKey))
                return BadRequest("a split takes its asker, source, due date and holder from the first - send only a title");

            if (await caller.IsProgramAsync(ct)) return NotAPersonSplitResult();
        }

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

        AskedByDto? askedBy = null;
        if (request.AskedBy is not null)
        {
            (askedBy, var refusal) = await TodoOrigin.ReadAskedByAsync(request.AskedBy, actors, ct);
            if (refusal is not null) return BadRequest(refusal);
        }

        SourceDto? source = null;
        if (request.Source is not null && !TodoOrigin.ReadSource(request.Source, out source, out var sourceRefusal))
            return BadRequest(sourceRefusal);

        // Pulled in from a board issue: the link is made here, at birth, and the issue is only read.
        var (filedFrom, filedFromRefusal) = await IssuesController.ResolveFiledFromAsync(db, request.FiledFromKey, null, ct);
        if (filedFromRefusal is not null) return BadRequest(filedFromRefusal);

        // A todo pulled in is the caller's: the dialog cannot name a person, so the route does. A key, or a wall
        // that is off, has no person, and leaves it unassigned.
        if (filedFrom is not null && assignee is null && await caller.PersonIdAsync(ct) is { } selfId)
            assignee = await actors.ResolveAsync(ActorKind.Person, selfId, ct);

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

            EfHatchIssue? first = null;
            if (splitFromKey is not null)
            {
                var notATodo = BadRequest($"{splitFromKey} is not a todo in {list.Key}");
                if (!IssueKey.TryParse(splitFromKey, out var firstProjectKey, out var firstNumber)) return notATodo;

                first = await db.Issues.Include(i => i.Project).Include(i => i.Status)
                    .WithKey(firstProjectKey, firstNumber).FirstOrDefaultAsync(ct);
                if (first is null || first.Type != EfHatchIssue.Todo || first.ProjectId != list.Id) return notATodo;
                if (first.Status is { } firstStatus && TodoStates.Of(firstStatus) != TodoStates.Open)
                    return Conflict(TodosController.Closed(first, "split"));
            }

            // A split's holder is the first's, carried rather than given; otherwise it is whoever the request named.
            var holder = first is null ? assignee
                : first.AssigneePersonId is { } holderId ? await actors.ResolveAsync(ActorKind.Person, holderId, ct) : null;

            var todo = new EfHatchIssue
            {
                ProjectId = list.Id,
                Number = list.NextIssueNumber,
                Type = EfHatchIssue.Todo,
                Title = title,
                Description = description,
                StatusId = first?.StatusId ?? status.Id,
                Rank = first is not null
                    ? await ranks.PlaceAsync(first.StatusId, null, first.Id, null, ct)
                    : await ranks.BottomAsync(status.Id, ct),
                InboxAt = first is not null ? first.InboxAt : now,
                DueAt = first?.DueAt ?? dueAt?.At,
                DueAtHasTime = first?.DueAtHasTime ?? dueAt?.HasTime ?? false,
                AssigneePersonId = holder?.Id,
                FiledFromId = filedFrom?.Id,
                AskedByName = first?.AskedByName ?? askedBy?.Name,
                AskedByPersonId = first?.AskedByPersonId ?? askedBy?.PersonId,
                NeedsTicket = request.NeedsTicket ?? false,
                LeftOutOfReport = first?.LeftOutOfReport ?? false,
                SourceKind = first?.SourceKind ?? source?.Kind,
                SourceQuote = first?.SourceQuote ?? source?.Quote,
                SourceLink = first?.SourceLink ?? source?.Link,
                SourceName = first?.SourceName ?? source?.Name,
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
            if (holder is not null)
            {
                todo.Events.Add(new EfHatchIssueEvent
                {
                    Actor = actor, Kind = EfHatchIssueEvent.AssigneeChanged,
                    Payload = JsonSerializer.Serialize(new { from = (object?)null, to = new { kind = holder.Kind, id = holder.Id, name = holder.Name } }),
                    At = now,
                });

                // Given to somebody else: who filed the todo gave it to them. Given to
                // itself (a pulled-in todo defaults to the caller) is not a gift. A
                // split's holder is carried, not given: nobody gave it to them just now.
                if (first is null && await actors.MeAsync(ct) is { Kind: ActorKind.Person } giver && !(giver.Kind == holder.Kind && giver.Id == holder.Id))
                    TodoGiving.Give(todo, giver, now);
            }

            if (first is not null)
            {
                await TodayLines.CarryAsync(db, first, todo, ct);

                var secondKey = IssueKey.Format(list.Key, todo.Number);
                todo.Events.Add(new EfHatchIssueEvent
                {
                    Actor = actor, Kind = EfHatchIssueEvent.Split,
                    Payload = JsonSerializer.Serialize(new { from = IssueKey.Format(list.Key, first.Number) }),
                    At = now,
                });
                first.Events.Add(new EfHatchIssueEvent
                {
                    Actor = actor, Kind = EfHatchIssueEvent.Split,
                    Payload = JsonSerializer.Serialize(new { into = secondKey }),
                    At = now,
                });
                first.UpdatedAt = now;
            }

            db.Issues.Add(todo);

            // A todo made while clocked in joins the session as a line, saved with it. Added on every attempt:
            // the tracker is cleared on a retry, and the line goes with it. A split and a todo pulled in from
            // a ticket are made todos and count (HA-3280).
            await WorkSessionTodoLines.AddAsync(db, actors, time, WorkSessionEntryKind.TodoMade, todo, ct);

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

        // The agent row goes whether or not the key still reaches, and so do the todos it holds.
        var agentRow = await db.ListAgents.FirstOrDefaultAsync(a => a.ProjectId == list.Id && a.PersonId == personId, ct);
        if (agentRow is not null) db.ListAgents.Remove(agentRow);

        db.ProjectMembers.Remove(row);
        db.ListTodayLines.RemoveRange(await db.ListTodayLines.Where(l => l.ProjectId == list.Id && l.PersonId == personId).ToListAsync(ct));
        await UnassignOpenTodosAsync(list.Id, personId, agentRow?.ApiKeyId, ct);
        await db.SaveChangesAsync(ct);
        return await LiveMembersAsync(list.Id, ct);
    }

    /// <summary>
    /// Takes the person's name off the open todos they hold in the list, each with the
    /// <c>assignee_changed</c> event a person's own edit writes. Staged here and saved
    /// by the caller, so the person leaves the list and its todos in one save: a todo
    /// is never left with an assignee who is not a member. A done or a dropped todo keeps its name.
    /// The open todos the person's agent key held go with the person's own: <paramref name="agentKeyId"/>
    /// is the key of the member's agent row, whether or not it still reaches.
    /// </summary>
    private async Task UnassignOpenTodosAsync(int listId, Guid personId, Guid? agentKeyId, CancellationToken ct)
    {
        var held = await db.Issues
            .Where(i => i.ProjectId == listId && i.Type == EfHatchIssue.Todo && !i.Status!.IsTerminal && !i.Status.IsDeferred
                && (i.AssigneePersonId == personId || (agentKeyId != null && i.AssigneeApiKeyId == agentKeyId)))
            .ToListAsync(ct);
        if (held.Count == 0) return;

        var person = await actors.ResolveAsync(ActorKind.Person, personId, ct);
        var agent = agentKeyId is { } id ? await KeyActorAsync(id, ct) : null;
        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();

        foreach (var todo in held)
        {
            // Each side carries its name as well as its id, as the assignee route's does: the
            // trail has to read after the person is gone.
            var was = todo.AssigneePersonId == personId ? person : agent;
            todo.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.AssigneeChanged,
                Payload = JsonSerializer.Serialize(new
                {
                    from = AssigneeController.Side(was),
                    to = (object?)null,
                }),
                At = now,
            });
            todo.AssigneePersonId = null;
            todo.AssigneeApiKeyId = null;
            todo.UpdatedAt = now;
            TodoGiving.Clear(todo);
        }
    }

    /// <summary>The list's members whose person still exists, as every answer names them.</summary>
    private async Task<List<ProjectMemberDto>> LiveMembersAsync(int listId, CancellationToken ct)
    {
        var rows = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == listId).ToListAsync(ct);
        return await LiveMembersAsync(rows, await agents.AgentsOfAsync(listId, ct), await actors.MeAsync(ct), ct);
    }

    /// <summary>
    /// Member rows as members: a row whose person is gone is left out, here and
    /// nowhere else, so no answer names a person who does not exist.
    /// </summary>
    private async Task<List<ProjectMemberDto>> LiveMembersAsync(
        IReadOnlyList<EfHatchProjectMember> rows, IReadOnlyDictionary<Guid, ListAgent> agentOf, Actor? me, CancellationToken ct)
    {
        var members = new List<ProjectMemberDto>(rows.Count);
        foreach (var row in rows)
        {
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
            members.Add(ListFullRead.MemberOf(row.PersonId, person.Name, row.Role, agentOf.GetValueOrDefault(row.PersonId), me));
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

        var agentsByList = await agents.AgentsOfAsync(ids, ct);
        var me = await actors.MeAsync(ct);
        var summaries = new List<ListSummaryDto>(lists.Count);
        foreach (var list in lists)
        {
            var held = rows.GetValueOrDefault(list.Id, []).Select(r => (r.PersonId, r.Role));
            summaries.Add(await ToSummaryAsync(list.Key, list.Name, list.CreatedAt, held, agentsByList.GetValueOrDefault(list.Id) ?? None, me, ct));
        }

        return summaries;
    }

    /// <summary>
    /// One list as an admin sees it: its members by name, a member whose person is gone left
    /// out, and whether an owner is left. The one place a <see cref="ListSummaryDto"/> is built.
    /// </summary>
    private async Task<ListSummaryDto> ToSummaryAsync(
        string key, string name, DateTimeOffset createdAt, IEnumerable<(Guid PersonId, string Role)> held,
        IReadOnlyDictionary<Guid, ListAgent> agentOf, Actor? me, CancellationToken ct)
    {
        var members = new List<ProjectMemberDto>();
        foreach (var (personId, role) in held)
        {
            if (await actors.ResolveAsync(ActorKind.Person, personId, ct) is not { } person) continue;
            members.Add(ListFullRead.MemberOf(personId, person.Name, role, agentOf.GetValueOrDefault(personId), me));
        }

        return new ListSummaryDto(key, name, createdAt, members, members.Any(m => m.Role == ProjectMemberRole.Owner));
    }

    /// <summary>The list an admin cleans up and its member rows, tracked so they can be changed or removed.</summary>
    private sealed record Held(EfHatchProject List, List<EfHatchProjectMember> Rows);

    /// <summary>
    /// The list with this key and its member rows, read past the query filters: the one place
    /// an admin who is not in a list reaches it, to hand it over or delete it. A board never
    /// matches, as in <see cref="FindAsync"/>. What is read is the project's own row and its
    /// member rows - ids, roles and when they joined; no issue, playbook or dream is touched.
    /// </summary>
    private async Task<Held?> ReadForCleanupAsync(string key, CancellationToken ct)
    {
        var wanted = key.Trim().ToUpperInvariant();
        var list = await db.Projects.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Kind == ProjectKinds.List && p.Key == wanted, ct);
        if (list is null) return null;

        var rows = await db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.ProjectId == list.Id)
            .ToListAsync(ct);
        return new Held(list, rows);
    }

    /// <summary>The member rows whose person still exists. A row for a person who is gone looks after nothing.</summary>
    private async Task<List<EfHatchProjectMember>> LiveRowsAsync(IEnumerable<EfHatchProjectMember> rows, CancellationToken ct)
    {
        var live = new List<EfHatchProjectMember>();
        foreach (var row in rows)
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not null) live.Add(row);

        return live;
    }

    /// <summary>Refuses a body that does not name the path's key: a request aimed at the wrong list changes nothing.</summary>
    private static BadRequestObjectResult? KeyMismatch(string pathKey, string? bodyKey)
    {
        var path = pathKey.Trim().ToUpperInvariant();
        var body = bodyKey?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(body)) return new BadRequestObjectResult($"the body names the list's key, {path}, as well as the path");

        return body == path ? null : new BadRequestObjectResult($"the body names {body} and the path names {path} - they must be the same list");
    }

    /// <summary>
    /// How many playbooks name the list, past the filters: a playbook of a list is hidden from
    /// an admin who is not in it, and the foreign key would refuse the delete. One count leaves.
    /// </summary>
    private Task<int> PlaybooksNamingAsync(int projectId, CancellationToken ct) =>
        db.Playbooks.IgnoreQueryFilters().CountAsync(p => p.ProjectId == projectId, ct);

    /// <summary>
    /// Marks for removal the list, its member rows and everything in it, past the filters. Ids
    /// only are read of the todos, their comments and events and the list's attachments, and
    /// each is removed by an id-only stand-in, so no title, body or file is read: the audit
    /// trail goes with the todo, as it does in <c>DeleteIssue</c>. Done explicitly rather than
    /// left to the database's cascade, which the in-memory provider the tests use does not
    /// apply, and for attachments the key only nulls, which would leave them orphaned.
    /// </summary>
    private async Task RemoveWithContentsAsync(Held held, CancellationToken ct)
    {
        var projectId = held.List.Id;

        // The column an issue stands in is read with its id: it is the row's concurrency token, so a
        // stand-in carrying any other value would delete nothing and fail.
        var issues = await db.Issues.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.ProjectId == projectId)
            .Select(i => new { i.Id, i.StatusId })
            .ToListAsync(ct);
        var issueIds = issues.Select(i => i.Id).ToList();

        if (issueIds.Count > 0)
        {
            // An answer's own key is kept, so a question and its answer are removed in an order the
            // database accepts: the answer first.
            var comments = await db.Comments.IgnoreQueryFilters().AsNoTracking()
                .Where(c => issueIds.Contains(c.IssueId))
                .Select(c => new { c.Id, c.IssueId, c.AnswersId })
                .ToListAsync(ct);
            db.Comments.RemoveRange(comments.Select(c => new EfHatchComment
            {
                Id = c.Id, IssueId = c.IssueId, AnswersId = c.AnswersId, Author = "", Body = "", CreatedAt = default,
            }));

            var events = await db.IssueEvents.IgnoreQueryFilters().AsNoTracking()
                .Where(e => issueIds.Contains(e.IssueId))
                .Select(e => new { e.Id, e.IssueId })
                .ToListAsync(ct);
            db.IssueEvents.RemoveRange(events.Select(e => new EfHatchIssueEvent
            {
                Id = e.Id, IssueId = e.IssueId, Actor = "", Kind = "", At = default,
            }));

            db.Issues.RemoveRange(issues.Select(i => new EfHatchIssue
            {
                Id = i.Id, ProjectId = projectId, StatusId = i.StatusId,
                Number = 0, Type = "", Title = "", Rank = 0, CreatedBy = "", CreatedAt = default, UpdatedAt = default,
            }));
        }

        // Every member's today line in the list, before the todos they sit under.
        var lineIds = await db.ListTodayLines.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.ProjectId == projectId)
            .Select(l => new { l.Id, l.AfterTodoId })
            .ToListAsync(ct);
        db.ListTodayLines.RemoveRange(lineIds.Select(l => new EfHatchListTodayLine
        {
            Id = l.Id, ProjectId = projectId, AfterTodoId = l.AfterTodoId,
        }));

        var attachmentIds = await db.Attachments.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .Select(a => a.Id)
            .ToListAsync(ct);
        db.Attachments.RemoveRange(attachmentIds.Select(id => new EfHatchAttachment
        {
            Id = id, ProjectId = projectId, Bytes = [], ContentType = "", FileName = "", Size = 0, CreatedAt = default,
        }));

        // The keys let in, by id: the in-memory provider does not cascade, as for the lines above.
        var agentIds = await db.ListAgents.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .Select(a => a.Id)
            .ToListAsync(ct);
        db.ListAgents.RemoveRange(agentIds.Select(id => new EfHatchListAgent { Id = id, ProjectId = projectId, CreatedAt = default }));

        db.ProjectMembers.RemoveRange(held.Rows);
        db.Projects.Remove(held.List);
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
        var agentsByList = await agents.AgentsOfAsync(ids, ct);
        var me = await actors.MeAsync(ct);

        var dtos = new List<ListDto>(lists.Count);
        foreach (var list in lists)
        {
            var held = rows.GetValueOrDefault(list.Id, []);

            var members = await LiveMembersAsync(held, agentsByList.GetValueOrDefault(list.Id) ?? None, me, ct);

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

    /// <summary>What a key is refused with for a split, through the route and through a queue's <c>make</c>.</summary>
    public const string NotAPersonSplit = "splitting a todo is a person's own, not an agent's";

    private static ObjectResult NotAPersonSplitResult() =>
        new(NotAPersonSplit)
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };

    private ObjectResult NotAnOwner() =>
        new("only a list's owner may change it") { StatusCode = StatusCodes.Status403Forbidden };

    private ObjectResult NotAnOwnerOfMembers() =>
        new("only a list's owner may add or remove its members") { StatusCode = StatusCodes.Status403Forbidden };
}
