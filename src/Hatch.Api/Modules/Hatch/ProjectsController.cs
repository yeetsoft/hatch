using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Projects, which in Hatch are key namespaces rather than containers - see
/// <see cref="EfHatchProject"/>. Six verbs, and the interesting half of them
/// is what they refuse.
/// </summary>
/// <remarks>
/// No class-level attribute, and that is the fifth time this split has been
/// drawn (<see cref="RunnersController"/>, <see cref="AssigneeController"/>,
/// <see cref="IssuePlaybookController"/>, <see cref="SettingsController"/>):
/// <see cref="RequireRoleAttribute"/> is <c>AllowMultiple = false</c>, so a
/// method-level attribute silently *replaces* a class-level one rather than
/// tightening it. Decorating every action explicitly is what keeps
/// <see cref="PutRepositories"/> closed to a key whatever else is added
/// beside it.
/// </remarks>
[ApiController]
[Route("api/projects")]
public class ProjectsController(
    HatchContext db, TimeProvider time, ICallerIdentity caller,
    IActorDirectory actors, IProjectAccess access, ILogger<ProjectsController> logger,
    RankService ranks, IssueClaims claims, ModelFamilies? families = null) : ControllerBase
{
    /// <summary>A project may bind at most this many remotes - generous for anything a repository page has to draw in one row.</summary>
    public const int MaxRepositories = 20;

    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ProjectDto>>> GetProjects(CancellationToken ct)
    {
        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Key).ToListAsync(ct);

        var counts = await db.Issues.GroupBy(i => i.ProjectId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var reposByProject = (await db.ProjectRepositories.AsNoTracking().OrderBy(r => r.SortOrder).ToListAsync(ct))
            .GroupBy(r => r.ProjectId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ProjectRepositoryDto>)g.Select(r => new ProjectRepositoryDto(r.Remote, r.Canonical, r.BaseBranch, r.Changelog)).ToList());

        var logosByProject = await db.ProjectLogos.AsNoTracking()
            .Select(l => new { l.ProjectId, l.UpdatedAt })
            .ToDictionaryAsync(l => l.ProjectId, l => (DateTimeOffset?)l.UpdatedAt, ct);

        var memberRows = await db.ProjectMembers.AsNoTracking().ToListAsync(ct);
        var rowsByProject = memberRows.GroupBy(m => m.ProjectId).ToDictionary(g => g.Key, g => g.ToList());
        var personById = (await actors.LiveAsync(ct)).Where(a => a.Kind == ActorKind.Person).ToDictionary(a => a.Id);
        var me = await actors.MeAsync(ct);
        var awayUntil = await QuestionOwnersAway.UntilAsync(db, memberRows.Select(m => m.PersonId), time.GetUtcNow(), ct);

        // One query for every project's last-act issue key, rather than one
        // per project - the same reason reposByProject above is batched.
        var actIssueIds = projects.Where(p => p.TrainActIssueId is not null).Select(p => p.TrainActIssueId!.Value).ToList();
        var numbersById = await db.Issues.Where(i => actIssueIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Number }).ToDictionaryAsync(i => i.Id, i => i.Number, ct);

        // What each limited project owes: the house's count, read only where some
        // project the reader sees has a limit, so a board with none builds no tree.
        var owed = projects.Any(p => p.DecisionsLimit is not null)
            ? await DecisionsOwed.ReadAsync(db, await PriorityTree.ForReaderAsync(db, actors, ct), ct)
            : [];

        return projects.Select(p =>
        {
            var rows = rowsByProject.GetValueOrDefault(p.Id, []);
            var members = (IReadOnlyList<ProjectMemberDto>)rows
                .Where(row => personById.ContainsKey(row.PersonId))
                .Select(row => MemberOf(row, personById[row.PersonId].Name, awayUntil))
                .ToList();
            var canAdminister = me is { Kind: ActorKind.Person } && rows.Any(row => row.PersonId == me.Id && row.Role == ProjectMemberRole.Owner);
            var canApprove = canAdminister || (me is { Kind: ActorKind.Person } && rows.Any(row => row.PersonId == me.Id && row.Role == ProjectMemberRole.Approver));

            var trainDriver = p.TrainActBy is null
                ? null
                : new ProjectTrainActDto(
                    p.TrainActBy, p.TrainActKind!,
                    p.TrainActIssueId is { } issueId && numbersById.TryGetValue(issueId, out var number) ? IssueKey.Format(p.Key, number) : null,
                    p.TrainActAt!.Value, p.TrainActElected ?? false, p.TrainOffElectionSince);

            return ToDto(p, counts.GetValueOrDefault(p.Id), reposByProject.GetValueOrDefault(p.Id, []), logosByProject.GetValueOrDefault(p.Id), members, canApprove, canAdminister, time.GetUtcNow(), trainDriver,
                p.DecisionsLimit is null ? null : owed.TryGetValue(p.Id, out var decisions) ? decisions.Owed : 0);
        }).ToList();
    }

    /// <summary>
    /// Where every project's feed stands, in key order - <see cref="FeedStanding.ReadAsync"/>'s verdict,
    /// so the dialog, `hatch queue` and the feed job's log say one sentence. A project with the feed
    /// off returns before any board read. Not on <see cref="ProjectDto"/>: that list is read on every page.
    /// </summary>
    [HttpGet("feeds")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ProjectFeedStandingDto>>> GetFeeds(CancellationToken ct)
    {
        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Key).ToListAsync(ct);
        var now = time.GetUtcNow();
        var standings = new List<ProjectFeedStandingDto>(projects.Count);
        foreach (var project in projects)
        {
            var (verdict, _) = await FeedStanding.ReadAsync(db, project, now, ct);
            var kind = verdict.Kind.ToString();
            standings.Add(new ProjectFeedStandingDto(
                project.Id, project.Key, project.FeedFloor, verdict.Count,
                char.ToLowerInvariant(kind[0]) + kind[1..],
                verdict.Sentence, verdict.OpenKey, verdict.NextMayFileAt));
        }

        return standings;
    }

    /// <summary>
    /// Where every project's screening of pitches stands, in key order - <see cref="ScreeningStanding.ReadAsync"/>'s
    /// verdict, so the dialog, `hatch queue` and the screening job's log say one sentence. A project with nothing
    /// unread returns after one count. A project that does not screen pitches from outside still counts its own.
    /// </summary>
    [HttpGet("screenings")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ProjectScreeningStandingDto>>> GetScreenings(CancellationToken ct)
    {
        var projects = await db.Projects.AsNoTracking().OrderBy(p => p.Key).ToListAsync(ct);
        var now = time.GetUtcNow();
        var standings = new List<ProjectScreeningStandingDto>(projects.Count);
        foreach (var project in projects)
        {
            var (verdict, _, _) = await ScreeningStanding.ReadAsync(db, project, now, ct);
            var kind = verdict.Kind.ToString();
            standings.Add(new ProjectScreeningStandingDto(
                project.Id, project.Key, project.ScreensPitches, verdict.Unread,
                char.ToLowerInvariant(kind[0]) + kind[1..],
                verdict.Sentence, verdict.OpenKey, verdict.NextMayFileAt));
        }

        return standings;
    }

    [HttpPost]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<ProjectDto>> CreateProject(ProjectCreateRequest request, CancellationToken ct)
    {
        // Upper-cased on the way in rather than refused: keys are shouted in
        // storage, and typing one in lower case is not a mistake worth a 400.
        var key = request.Key?.Trim().ToUpperInvariant();
        if (!EfHatchProject.IsValidKey(key))
            return BadRequest($"a project key is two to six letters or digits starting with a letter - not \"{request.Key}\"");

        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name)) return BadRequest("a project needs a name");
        if (name.Length > EfHatchProject.MaxNameLength)
            return BadRequest($"a project name is at most {EfHatchProject.MaxNameLength} characters");

        // Checked here for the sentence, and enforced by a unique index
        // underneath for the race - the message is the point of doing it twice.
        if (await KeyTakenAsync(key!, null, ct))
            return Conflict($"{key} is already taken");

        var color = request.Color?.Trim();
        if (string.IsNullOrEmpty(color)) color = null;
        else if (!EfHatchProject.IsValidColor(color)) return BadRequest($"a project colour is a hex value like #6b7280 - not \"{request.Color}\"");
        else color = EfHatchProject.NormalizeColor(color);

        var icon = request.Icon?.Trim();
        if (string.IsNullOrEmpty(icon)) icon = null;
        else if (!EfHatchProject.IsValidIcon(icon)) return BadRequest($"a project icon is 1-40 lower-case letters, digits or hyphens - not \"{request.Icon}\"");

        var project = new EfHatchProject { Key = key!, Name = name, Color = color, Icon = icon, CreatedAt = time.GetUtcNow() };
        db.Projects.Add(project);

        var principal = await actors.PrincipalAsync(ct);
        if (principal is { Kind: ActorKind.Person })
        {
            db.ProjectMembers.Add(new EfHatchProjectMember
            {
                Project = project,
                PersonId = principal.Id,
                Role = ProjectMemberRole.Owner,
                CreatedAt = time.GetUtcNow(),
            });
        }

        await db.SaveChangesAsync(ct);

        var me = await actors.MeAsync(ct);
        var members = (IReadOnlyList<ProjectMemberDto>)(principal is { Kind: ActorKind.Person } p
            ? [new ProjectMemberDto(p.Id, p.Name, ProjectMemberRole.Owner)]
            : []);
        var isSelfOwner = me is { Kind: ActorKind.Person } && principal is { Kind: ActorKind.Person } && me.Id == principal.Id;

        return CreatedAtAction(nameof(GetProjects), ToDto(project, 0, [], null, members, isSelfOwner, isSelfOwner, time.GetUtcNow()));
    }

    /// <summary>
    /// Renames a project, and - if the body says so - rekeys it.
    ///
    /// The name is the ordinary edit. The key is the one that costs something:
    /// every <c>AER-12</c> in a commit message, a branch name, or a chat log
    /// goes dead, because those are references this database has never seen and
    /// cannot rewrite. What survives is the structure - parentage is a foreign
    /// key and numbers are their own column, so every story stays under its
    /// epic and <c>AER-12</c> becomes <c>OPS-12</c> rather than becoming a
    /// different issue.
    ///
    /// The speed bump is the browser's: this endpoint refuses a bad key and
    /// takes a good one, and does not ask twice. A program that has decided to
    /// rekey a project has decided.
    /// </summary>
    [HttpPatch("{id:int}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<ProjectDto>> PatchProject(int id, ProjectPatchRequest request, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        // Both fields are optional here, unlike on a create - a request that
        // only rekeys must not have to re-send a name it is not touching.
        if (request.Name is not null)
        {
            var name = request.Name.Trim();
            if (string.IsNullOrEmpty(name)) return BadRequest("a project needs a name");
            if (name.Length > EfHatchProject.MaxNameLength)
                return BadRequest($"a project name is at most {EfHatchProject.MaxNameLength} characters");

            project.Name = name;
        }

        if (request.Key is not null)
        {
            // Upper-cased on the way in, the same way a create does it: keys are
            // shouted in storage, and typing one in lower case is not a mistake
            // worth a 400.
            var key = request.Key.Trim().ToUpperInvariant();
            if (!EfHatchProject.IsValidKey(key))
                return BadRequest($"a project key is two to six letters or digits starting with a letter - not \"{request.Key}\"");

            if (key != project.Key)
            {
                if (await KeyTakenAsync(key, id, ct))
                    return Conflict($"{key} is already taken");

                project.Key = key;
            }
        }

        if (request.Color is not null)
        {
            var color = request.Color.Trim();
            if (color.Length == 0) project.Color = null;
            else
            {
                if (!EfHatchProject.IsValidColor(color))
                    return BadRequest($"a project colour is a hex value like #6b7280 - not \"{request.Color}\"");
                project.Color = EfHatchProject.NormalizeColor(color);
            }
        }

        if (request.Icon is not null)
        {
            var icon = request.Icon.Trim();
            if (icon.Length == 0) project.Icon = null;
            else
            {
                if (!EfHatchProject.IsValidIcon(icon))
                    return BadRequest($"a project icon is 1-40 lower-case letters, digits or hyphens - not \"{request.Icon}\"");
                project.Icon = icon;
            }
        }

        await db.SaveChangesAsync(ct);

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Deletes an empty project. Never a full one: the issues would have to go
    /// somewhere, and every answer to "where" is worse than making the operator
    /// deal with them first.
    /// </summary>
    /// <remarks>
    /// Its bindings go with it - <see cref="HatchContext"/> cascades
    /// <see cref="EfHatchProjectRepository"/> off <see cref="EfHatchProject"/>,
    /// unlike an issue, which is why this delete never has to check for one.
    /// </remarks>
    [HttpDelete("{id:int}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<IActionResult> DeleteProject(int id, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        if (count > 0) return Conflict($"{project.Key} still has {count} issue{(count == 1 ? "" : "s")} in it");

        // A capability belongs to its project, with or without an ambition, so one left loose keeps it here.
        var capabilityCount = await CapabilityWrites.OfProject(db, id).CountAsync(ct);
        if (capabilityCount > 0)
            return Conflict($"{project.Key} still has {capabilityCount} capabilit{(capabilityCount == 1 ? "y" : "ies")} in it");

        var playbookCount = await db.Playbooks.CountAsync(p => p.ProjectId == id, ct);
        if (playbookCount > 0)
            return Conflict($"{project.Key} still has {playbookCount} playbook{(playbookCount == 1 ? "" : "s")} naming it");

        db.Projects.Remove(project);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---- Repositories ----

    /// <summary>The remotes this project is bound to, in order. Read by everything a dispatch needs - it is what tells a runner where to check out.</summary>
    [HttpGet("{id:int}/repositories")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ProjectRepositoryDto>>> GetRepositories(int id, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        return await RepositoriesAsync(id, ct);
    }

    /// <summary>
    /// Replaces the whole ordered list of remotes - the first entry is the
    /// primary. Refused as a whole, naming the entry, when any remote is
    /// empty, over the limit, unparseable, or a duplicate of another entry by
    /// canonical form; re-sending the list it already holds writes nothing.
    /// </summary>
    /// <remarks>
    /// Person only, and checked twice for <see cref="NotAPerson"/>'s reason: a
    /// runner that could bind a remote could point every runner on the board
    /// at a repository nobody chose - the exact edge playbooks and runner
    /// bounds are already closed to a key.
    /// </remarks>
    [HttpPut("{id:int}/repositories")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IReadOnlyList<ProjectRepositoryDto>>> PutRepositories(
        int id, List<ProjectRepositoryWriteRequest> request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        if (request.Count > MaxRepositories)
            return BadRequest($"a project may bind at most {MaxRepositories} repositories");

        // Every entry validated before anything is touched, so a request
        // naming one good entry and one bad one changes neither.
        var parsed = new List<(string Remote, string Canonical, string? BaseBranch, bool Changelog)>(request.Count);
        for (var i = 0; i < request.Count; i++)
        {
            var position = i + 1;
            var remote = request[i].Remote?.Trim();
            if (string.IsNullOrEmpty(remote))
                return BadRequest($"entry {position} needs a remote");
            if (remote.Length > EfHatchProjectRepository.MaxRemoteLength)
                return BadRequest($"entry {position}'s remote is at most {EfHatchProjectRepository.MaxRemoteLength} characters");

            var baseBranch = request[i].BaseBranch?.Trim();
            if (baseBranch is { Length: 0 }) baseBranch = null;
            if (baseBranch is { Length: > EfHatchProjectRepository.MaxBaseBranchLength })
                return BadRequest($"entry {position}'s base branch is at most {EfHatchProjectRepository.MaxBaseBranchLength} characters");

            var (canonical, error) = RemoteIdentity.Canonical(remote);
            if (canonical is null) return BadRequest($"entry {position}: {error}");

            parsed.Add((remote, canonical, baseBranch, request[i].Changelog));
        }

        for (var i = 1; i < parsed.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                if (parsed[i].Canonical == parsed[j].Canonical)
                    return BadRequest($"entry {i + 1} is the same repository as entry {j + 1}");
            }
        }

        var current = await db.ProjectRepositories
            .Where(r => r.ProjectId == id)
            .OrderBy(r => r.SortOrder)
            .ToListAsync(ct);

        var unchanged = current.Count == parsed.Count &&
            current.Zip(parsed).All(pair => pair.First.Remote == pair.Second.Remote && pair.First.BaseBranch == pair.Second.BaseBranch
                && pair.First.Changelog == pair.Second.Changelog);

        if (!unchanged)
        {
            // Read before the rows are replaced: every write gives them new ids,
            // so a repository is "turned on" by its remote, never by a row.
            var turnedOn = parsed
                .Where(p => p.Changelog && !current.Any(c => c.Canonical == p.Canonical && c.Changelog))
                .Select(p => p.Canonical)
                .ToList();

            db.ProjectRepositories.RemoveRange(current);

            var now = time.GetUtcNow();
            db.ProjectRepositories.AddRange(parsed.Select((r, i) => new EfHatchProjectRepository
            {
                ProjectId = id,
                Remote = r.Remote,
                Canonical = r.Canonical,
                BaseBranch = r.BaseBranch,
                Changelog = r.Changelog,
                SortOrder = i,
                CreatedAt = now,
            }));

            await db.SaveChangesAsync(ct);

            foreach (var canonical in turnedOn)
                await ChangelogTasks.FileForRepositoryAsync(db, actors, ranks, time, id, canonical, ct, logger);
        }

        return await RepositoriesAsync(id, ct);
    }

    // ---- Logo ----

    [HttpGet("{id:int}/logo")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<IActionResult> GetLogo(int id, CancellationToken ct)
    {
        var logo = await db.ProjectLogos.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == id, ct);
        if (logo is null) return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=0, must-revalidate";

        var etag = new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{logo.UpdatedAt.UtcTicks:x}\"");
        return File(logo.Bytes, logo.ContentType, lastModified: logo.UpdatedAt, entityTag: etag);
    }

    [HttpPut("{id:int}/logo")]
    [RequireRole(PersonRole.User)]
    [RequestSizeLimit(PersonPhoto.MaxBytes + 1024)]
    public async Task<ActionResult<ProjectDto>> PutLogo(int id, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();

        if (!PersonPhoto.TryDetectContentType(bytes, out var contentType, out var error)) return BadRequest(error);

        var now = time.GetUtcNow();
        var logo = await db.ProjectLogos.FirstOrDefaultAsync(l => l.ProjectId == id, ct);
        if (logo is null)
            db.ProjectLogos.Add(new EfHatchProjectLogo { ProjectId = id, Bytes = bytes, ContentType = contentType, UpdatedAt = now });
        else
        {
            logo.Bytes = bytes;
            logo.ContentType = contentType;
            logo.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, await RepositoriesAsync(id, ct), now, members, canApprove, canAdminister, now);
    }

    [HttpDelete("{id:int}/logo")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> DeleteLogo(int id, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        var logo = await db.ProjectLogos.FirstOrDefaultAsync(l => l.ProjectId == id, ct);
        if (logo is null) return NotFound();

        db.ProjectLogos.Remove(logo);
        await db.SaveChangesAsync(ct);
        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, await RepositoriesAsync(id, ct), null, members, canApprove, canAdminister, time.GetUtcNow());
    }

    // ---- Members ----

    /// <summary>Who owns or approves on this project, read by everybody - reading who is on a project is not a power.</summary>
    [HttpGet("{id:int}/members")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> GetMembers(int id, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == id, ct)) return NotFound();

        return await LiveMembersAsync(id, ct);
    }

    /// <summary>
    /// Sets one person's role, adding them if they hold none yet, and optionally the forge account
    /// they open pull requests from and whether those are approved in advance. Only an
    /// owner may call this, and it refuses to leave a project with no owner at
    /// all - the one state <see cref="ClaimProject"/> exists to recover from.
    /// A field left out is left alone; an empty forge account clears it. Another member's account,
    /// compared ignoring case, is a 409; the switch on with no account is a 400.
    /// </summary>
    [HttpPut("{id:int}/members/{personId:guid}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> PutMember(
        int id, Guid personId, ProjectMemberWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may add or remove its members") { StatusCode = StatusCodes.Status403Forbidden };

        if (await actors.ResolveAsync(ActorKind.Person, personId, ct) is null)
            return BadRequest("there is no such person");

        var role = request.Role?.Trim();
        if (!ProjectMemberRole.IsBoardRole(role))
            return BadRequest($"a role is \"owner\" or \"approver\" - not \"{request.Role}\"");

        var existing = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == id && m.PersonId == personId, ct);

        // A field left out keeps the row's; an empty account clears it. Stored trimmed, as typed.
        var login = request.ForgeLogin is null ? existing?.ForgeLogin : request.ForgeLogin.Trim();
        if (login is { Length: 0 }) login = null;
        if (login is { Length: > ContributionRequest.MaxAuthorLoginLength })
            return BadRequest($"a forge account is at most {ContributionRequest.MaxAuthorLoginLength} characters");

        var on = request.PreApprovesPullRequests ?? existing?.PreApprovesPullRequests ?? false;
        if (on && login is null)
            return BadRequest("a member's pull requests are known by their forge account, so pre-approval needs one");

        if (login is not null)
        {
            var lowered = login.ToLower();
            var holderId = await db.ProjectMembers.AsNoTracking()
                .Where(m => m.ProjectId == id && m.PersonId != personId && m.ForgeLogin != null && m.ForgeLogin.ToLower() == lowered)
                .Select(m => (Guid?)m.PersonId)
                .FirstOrDefaultAsync(ct);
            if (holderId is { } holder)
            {
                var holderName = (await actors.ResolveAsync(ActorKind.Person, holder, ct))?.Name ?? "another member";
                return Conflict($"{holderName} already holds the forge account \"{login}\" on {project.Key}");
            }
        }

        var members = await LiveMembersAsync(id, ct);

        if (existing is { Role: ProjectMemberRole.Owner } && role != ProjectMemberRole.Owner &&
            members.Count(m => m.Role == ProjectMemberRole.Owner) == 1)
            return Conflict($"{project.Key} would be left with no owner");

        var switchChanged = on != (existing?.PreApprovesPullRequests ?? false);
        if (existing is not null && existing.Role == role && existing.ForgeLogin == login && !switchChanged)
            return await LiveMembersAsync(id, ct);

        var actor = await caller.ActorNameAsync(ct);
        var now = time.GetUtcNow();
        if (existing is null)
        {
            existing = new EfHatchProjectMember { ProjectId = id, PersonId = personId, Role = role!, CreatedAt = now };
            db.ProjectMembers.Add(existing);
        }

        existing.Role = role!;
        existing.ForgeLogin = login;
        if (switchChanged)
        {
            existing.PreApprovesPullRequests = on;
            existing.PreApprovesPullRequestsBy = actor;
            existing.PreApprovesPullRequestsAt = now;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Project {ProjectKey} member {PersonId} set to {Role}, forge account {ForgeLogin}, pre-approves pull requests {PreApprovesPullRequests} by {Actor}",
            project.Key, personId, role, login, on, actor);

        return await LiveMembersAsync(id, ct);
    }

    /// <summary>
    /// How a project expects its work to land - <see cref="EfHatchProject.Landing"/>,
    /// <see cref="EfHatchProject.ChecksRequired"/>, <see cref="EfHatchProject.UpdateBeforeMerge"/>,
    /// <see cref="EfHatchProject.OnePullRequest"/>, and its
    /// auto-heal settings (<see cref="EfHatchProject.AutoHealBugEnabled"/>,
    /// <see cref="EfHatchProject.AutoHealBugPriority"/>, <see cref="EfHatchProject.AutoHealBugPreApproval"/>,
    /// <see cref="EfHatchProject.AutoHealBugStatusId"/>, <see cref="EfHatchProject.AutoHealBugModel"/>,
    /// <see cref="EfHatchProject.AutoHealBugEffort"/>). Only an owner may call this;
    /// unlike <see cref="PatchProject"/>, which never reads either field, this is the
    /// only route that writes them.
    /// </summary>
    [HttpPut("{id:int}/landing")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutLanding(int id, ProjectLandingWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change how its work lands") { StatusCode = StatusCodes.Status403Forbidden };

        var landing = request.Landing;
        if (landing is not null && landing != Landings.PullRequest && landing != Landings.Trunk)
            return BadRequest($"landing is \"{Landings.PullRequest}\" or \"{Landings.Trunk}\" - not \"{request.Landing}\"");

        var autoHealPriority = project.AutoHealBugPriority;
        if (request.AutoHealBugPriority is { } autoHealPriorityName && !PriorityLevels.TryParse(autoHealPriorityName, out autoHealPriority))
            return BadRequest($"\"{autoHealPriorityName}\" is not a priority - paused, economy, low, normal, expedited or emergency");

        var autoHealPreApproval = project.AutoHealBugPreApproval;
        if (request.AutoHealBugPreApproval is { } autoHealPreApprovalName && !PreApprovalLevels.TryParse(autoHealPreApprovalName, out autoHealPreApproval))
            return BadRequest($"\"{autoHealPreApprovalName}\" is not a pre-approval level - none, express or preapproved");

        // Present-but-empty puts the default back, as the issue override's
        // blank hands a field back to the playbook. The refusals are the
        // playbook's own sentences, judged only on the field that was sent.
        var autoHealModel = project.AutoHealBugModel;
        if (request.AutoHealBugModel is { } rawAutoHealModel)
        {
            var trimmed = rawAutoHealModel.Trim();
            autoHealModel = trimmed.Length == 0 ? TrunkBugDefaults.Model : trimmed;
            if (trimmed.Length > 0 && PlaybookFile.InvalidModel(trimmed, families) is { } modelError)
                return BadRequest(modelError);
        }

        var autoHealEffort = project.AutoHealBugEffort;
        if (request.AutoHealBugEffort is { } rawAutoHealEffort)
        {
            var trimmed = rawAutoHealEffort.Trim();
            autoHealEffort = trimmed.Length == 0 ? TrunkBugDefaults.Effort : trimmed;
            if (trimmed.Length > 0 && PlaybookFile.InvalidEffort(trimmed) is { } effortError)
                return BadRequest(effortError);
        }

        int? autoHealStatusId = project.AutoHealBugStatusId;
        var autoHealStatusIdChanged = false;
        if (request.AutoHealBugStatusId is { } rawAutoHealStatusId)
        {
            autoHealStatusIdChanged = true;
            if (rawAutoHealStatusId == "")
            {
                autoHealStatusId = null;
            }
            else if (!int.TryParse(rawAutoHealStatusId, out var parsedAutoHealStatusId) || !await db.Statuses.AnyAsync(s => s.Id == parsedAutoHealStatusId, ct))
            {
                return BadRequest($"there is no column {rawAutoHealStatusId}");
            }
            else
            {
                autoHealStatusId = parsedAutoHealStatusId;
            }
        }

        var unchanged = (landing is null || landing == project.Landing) &&
            (request.ChecksRequired is null || request.ChecksRequired == project.ChecksRequired) &&
            (request.UpdateBeforeMerge is null || request.UpdateBeforeMerge == project.UpdateBeforeMerge) &&
            (request.OnePullRequest is null || request.OnePullRequest == project.OnePullRequest) &&
            (request.AutoHealBugEnabled is null || request.AutoHealBugEnabled == project.AutoHealBugEnabled) &&
            autoHealPriority == project.AutoHealBugPriority &&
            autoHealPreApproval == project.AutoHealBugPreApproval &&
            autoHealModel == project.AutoHealBugModel &&
            autoHealEffort == project.AutoHealBugEffort &&
            (!autoHealStatusIdChanged || autoHealStatusId == project.AutoHealBugStatusId);

        if (!unchanged)
        {
            // Before the default moves: a story that has started work and reads
            // it would change under its tasks - work begun on one branch cannot
            // be moved onto the other - so it is given, as its own setting, the
            // value it was reading. A story with nothing started still follows.
            if (request.OnePullRequest is { } next && next != project.OnePullRequest)
            {
                var startedInheriting = await OnePrLock.StartedInheritingAsync(db, id, ct);

                // Turning it on makes every story or bug that reads it share one
                // pull request, which a task in another project cannot do. A
                // started one is frozen to the old value below and keeps it, so
                // it is not asked. Refused before anything is written.
                if (next)
                {
                    var frozen = startedInheriting.Select(s => s.Id).ToHashSet();
                    var reading = (await InheritingStoryIdsAsync(id, ct)).Where(storyId => !frozen.Contains(storyId)).ToList();
                    if (await OnePrLock.CrossProjectTaskCountAsync(db, reading, ct) is > 0 and var crossing)
                        return Conflict(OnePrLock.CrossProjectRefusal($"{project.Key}'s stories and bugs", crossing));
                }

                var actor = await caller.ActorNameAsync(ct);
                var now = time.GetUtcNow();
                foreach (var story in startedInheriting)
                {
                    story.Events.Add(new EfHatchIssueEvent
                    {
                        Actor = actor,
                        Kind = EfHatchIssueEvent.OnePrChanged,
                        Payload = JsonSerializer.Serialize(new
                        {
                            from = "inherit",
                            to = project.OnePullRequest ? "on" : "off",
                            fixedBecause = "the project's default changed with work under this story already started",
                        }),
                        At = now,
                    });
                    story.OnePullRequest = project.OnePullRequest;
                    story.UpdatedAt = now;
                }
            }

            if (landing is not null) project.Landing = landing;
            if (request.ChecksRequired is { } checksRequired) project.ChecksRequired = checksRequired;
            if (request.UpdateBeforeMerge is { } updateBeforeMerge) project.UpdateBeforeMerge = updateBeforeMerge;
            if (request.OnePullRequest is { } onePullRequest) project.OnePullRequest = onePullRequest;
            if (request.AutoHealBugEnabled is { } autoHealEnabled) project.AutoHealBugEnabled = autoHealEnabled;
            if (request.AutoHealBugPriority is not null) project.AutoHealBugPriority = autoHealPriority;
            if (request.AutoHealBugPreApproval is not null) project.AutoHealBugPreApproval = autoHealPreApproval;
            if (request.AutoHealBugModel is not null) project.AutoHealBugModel = autoHealModel;
            if (request.AutoHealBugEffort is not null) project.AutoHealBugEffort = autoHealEffort;
            if (autoHealStatusIdChanged) project.AutoHealBugStatusId = autoHealStatusId;

            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} landing set to {Landing}/{ChecksRequired}/{UpdateBeforeMerge}/{OnePullRequest} by {Actor}", project.Key, project.Landing, project.ChecksRequired, project.UpdateBeforeMerge, project.OnePullRequest, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// The ids of the project's stories and bugs that carry no setting of their
    /// own, and so read the project's default.
    /// </summary>
    private async Task<List<long>> InheritingStoryIdsAsync(int projectId, CancellationToken ct) =>
        await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == projectId && (i.Type == "story" || i.Type == "bug") && i.OnePullRequest == null)
            .Select(i => i.Id)
            .ToListAsync(ct);

    /// <summary>
    /// Whether <see cref="EfHatchProject.RepoSourced"/> is on - playbooks read
    /// from the project's repository rather than written on the board. Only an
    /// owner may call this. Turning it on is refused if the project binds no
    /// repository, or if any <see cref="EfHatchPlaybook"/> row still names it -
    /// those have to be deleted or re-pointed to the board first. Turning it
    /// off writes nothing else; the playbook rows are untouched either way.
    /// </summary>
    [HttpPut("{id:int}/playbooks-source")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutPlaybooksSource(int id, ProjectRepoSourcedWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether its playbooks are sourced from its repository") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.RepoSourced && !project.RepoSourced)
        {
            if (!await db.ProjectRepositories.AnyAsync(r => r.ProjectId == id, ct))
                return BadRequest($"{project.Key} binds no repository - bind one on the Projects page first");

            var playbookCount = await db.Playbooks.CountAsync(p => p.ProjectId == id, ct);
            if (playbookCount > 0)
                return BadRequest($"{playbookCount} playbook row{(playbookCount == 1 ? "" : "s")} still name{(playbookCount == 1 ? "s" : "")} this project - delete {(playbookCount == 1 ? "it" : "them")} or hand {(playbookCount == 1 ? "it" : "them")} to the board first");
        }

        project.RepoSourced = request.RepoSourced;
        project.RepoSourcedBy = await caller.ActorNameAsync(ct);
        project.RepoSourcedAt = time.GetUtcNow();

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Project {ProjectKey} playbooks source set to {RepoSourced} by {Actor}", project.Key, project.RepoSourced, project.RepoSourcedBy);

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// How often this project reflects - <see cref="EfHatchProject.ReflectionCadenceDays"/>.
    /// Only an owner may call this. A non-null cadence is refused unless some
    /// playbook row would actually run the reflection it files -
    /// <see cref="Dispatch.MatchReflection"/> is the same ranking
    /// <see cref="Dispatch.Match"/> uses, with no from/to to pin since filing is
    /// not a transition. This route never writes
    /// <see cref="EfHatchProject.ReflectionLastPeriodStart"/> - only the
    /// reflection job does.
    /// </summary>
    [HttpPut("{id:int}/reflection")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutReflection(int id, ProjectReflectionWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change how it reflects") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.CadenceDays is { } days && days <= 0)
            return BadRequest("a cadence is a positive number of days");

        if (request.CadenceDays != project.ReflectionCadenceDays)
        {
            if (request.CadenceDays is not null)
            {
                var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == id).ToListAsync(ct);
                if (Dispatch.MatchReflection(playbooks, id) is null)
                    return BadRequest($"{project.Key} has no reflection playbook row - add one on the Playbooks page first");
            }

            project.ReflectionCadenceDays = request.CadenceDays;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} reflection cadence set to {ReflectionCadenceDays} by {Actor}", project.Key, project.ReflectionCadenceDays, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// A project's feed setting - <see cref="EfHatchProject.FeedFloor"/> and the four
    /// fields beside it. Only an owner may call this. A null floor turns the feed
    /// off and clears the floor alone, whatever else the body carries; a null on
    /// any other field leaves it alone. Turning the feed on is refused unless some
    /// playbook row would run the brainstorm it files -
    /// <see cref="Dispatch.MatchBrainstorm"/>. <see cref="FeedJob"/> reads the setting.
    /// </summary>
    [HttpPut("{id:int}/feed")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutFeed(int id, ProjectFeedWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change its feed") { StatusCode = StatusCodes.Status403Forbidden };

        var changed = false;
        if (request.Floor is null)
        {
            if (project.FeedFloor is not null)
            {
                project.FeedFloor = null;
                changed = true;
            }
        }
        else
        {
            if (request.Floor < 1) return BadRequest("a feed floor is a positive number of tickets");
            if (request.BatchSize is < 1) return BadRequest("a feed batch size is a positive number of tickets");
            if (request.DailyLimit is < 1) return BadRequest("a feed daily limit is a positive number of feeds");
            if (request.Brief is { } brief && brief.Length > ProjectFeed.BriefMaxChars)
                return BadRequest($"a feed brief is at most {ProjectFeed.BriefMaxChars} characters");

            var columnIds = request.ColumnIds?.Distinct().Order().ToList();
            if (columnIds is not null)
            {
                var statuses = await db.Statuses.Where(s => columnIds.Contains(s.Id)).ToListAsync(ct);
                if (statuses.Count != columnIds.Count)
                    return BadRequest("a feed column must be a column on the board");
                if (statuses.Any(s => s.IsTerminal || s.IsDeferred))
                    return BadRequest("a feed column must not be a terminal or deferred column");
            }

            var storedIds = RunnerStatusIdsColumn.Read(project.FeedColumnIds);
            var resultingIds = columnIds ?? storedIds.ToList();
            if (resultingIds.Count == 0)
                return BadRequest("a feed with a floor needs at least one column to count");

            if (project.FeedFloor is null)
            {
                var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == id).ToListAsync(ct);
                if (Dispatch.MatchBrainstorm(playbooks, id) is null)
                    return BadRequest($"{project.Key} has no brainstorm playbook row - add one on the Playbooks page first");
            }

            if (project.FeedFloor != request.Floor) { project.FeedFloor = request.Floor; changed = true; }
            if (request.BatchSize is { } batch && batch != project.FeedBatchSize) { project.FeedBatchSize = batch; changed = true; }
            if (request.DailyLimit is { } daily && daily != project.FeedDailyLimit) { project.FeedDailyLimit = daily; changed = true; }
            if (request.Brief is { } text && text != project.FeedBrief) { project.FeedBrief = text; changed = true; }
            if (columnIds is not null && !columnIds.SequenceEqual(storedIds))
            {
                project.FeedColumnIds = RunnerStatusIdsColumn.Write(columnIds);
                changed = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} feed set to floor {FeedFloor} by {Actor}", project.Key, project.FeedFloor, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// How many area shapings the board files for a project in a day -
    /// <see cref="EfHatchProject.ShapingDailyLimit"/>, 1 to 100. Only an owner may call this, and
    /// no API key may. Sending what is already stored writes nothing. <see cref="ShapingJob"/> reads it.
    /// </summary>
    [HttpPut("{id:int}/shaping")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutShaping(int id, ProjectShapingWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change how many shapings are filed in a day") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.DailyLimit is < ProjectShaping.MinDailyLimit or > ProjectShaping.MaxDailyLimit)
            return BadRequest($"a shaping daily limit is {ProjectShaping.MinDailyLimit} to {ProjectShaping.MaxDailyLimit} shapings");

        if (request.DailyLimit != project.ShapingDailyLimit)
        {
            project.ShapingDailyLimit = request.DailyLimit;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} shaping daily limit set to {Limit} by {Actor}", project.Key, project.ShapingDailyLimit, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// How many areas of a project climb at once - <see cref="EfHatchProject.AreasClimbingAtOnce"/>,
    /// 1 to 100. Only an owner may call this, and no API key may. Sending what is already stored
    /// writes nothing. <see cref="ClimbJob"/> reads it on its next firing.
    /// </summary>
    [HttpPut("{id:int}/climbs")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutClimbs(int id, ProjectClimbsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change how many areas climb at once") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.AtOnce is < ProjectClimbs.MinAtOnce or > ProjectClimbs.MaxAtOnce)
            return BadRequest($"areas climbing at once is {ProjectClimbs.MinAtOnce} to {ProjectClimbs.MaxAtOnce}");

        if (request.AtOnce != project.AreasClimbingAtOnce)
        {
            project.AreasClimbingAtOnce = request.AtOnce;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} areas climbing at once set to {AtOnce} by {Actor}", project.Key, project.AreasClimbingAtOnce, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// How many pitches a day an agent's yes may start - <see cref="EfHatchProject.AgentAllowancePerDay"/>,
    /// 0 to 100. Only an owner may call this, and no API key may. A change keeps who made it and leaves
    /// one project event. Sending what is already stored writes nothing, the setter included - except
    /// where that setter is no longer an owner, when the same number is how an owner sets it again.
    /// </summary>
    [HttpPut("{id:int}/agent-allowance")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutAgentAllowance(int id, ProjectAgentAllowanceWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change how many pitches an agent's yes may start a day") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.PerDay is < ProjectAgentAllowance.MinPerDay or > ProjectAgentAllowance.MaxPerDay)
            return BadRequest($"an agent allowance is {ProjectAgentAllowance.MinPerDay} to {ProjectAgentAllowance.MaxPerDay} pitches a day");

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);

        if (request.PerDay != project.AgentAllowancePerDay || AgentAllowanceOf(project, members).HoldsNothing)
        {
            var was = project.AgentAllowancePerDay;
            project.AgentAllowancePerDay = request.PerDay;
            project.AgentAllowanceSetBy = await SetterAuthority.CallerAsync(actors, ct);
            var actor = await caller.ActorNameAsync(ct);
            db.ProjectEvents.Add(new EfHatchProjectEvent
            {
                ProjectId = project.Id,
                Actor = actor,
                Kind = EfHatchProjectEvent.AgentAllowanceChanged,
                Payload = JsonSerializer.Serialize(new { from = was, to = request.PerDay }),
                At = time.GetUtcNow(),
            });
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} agent allowance set to {PerDay} by {Actor}", project.Key, project.AgentAllowancePerDay, actor);
        }

        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether runners may read this project's pitches from outside -
    /// <see cref="EfHatchProject.ScreensPitches"/>. Only an owner may call this, and
    /// no API key may: it is a person's switch. The body is <c>{"on": true}</c> or
    /// <c>{"on": false}</c>; a body without <c>on</c> is refused. Sending what is
    /// already stored writes nothing.
    /// </summary>
    [HttpPut("{id:int}/screening")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutScreening(int id, ProjectScreeningWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether runners read its pitches") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.On is not { } on)
            return BadRequest("screening is set with on: true or on: false");

        if (on != project.ScreensPitches)
        {
            project.ScreensPitches = on;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} runners' reads of pitches set to {ScreensPitches} by {Actor}", project.Key, project.ScreensPitches, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Files one reflection on the spot - the route behind the reflect-now
    /// control. Only an owner may call this. Pressed again while the last one
    /// filed is still open, this answers that same issue and files nothing;
    /// <see cref="EfHatchProject.ReflectNowIssueId"/> is the only thing this
    /// checks, never a broader "any open reflection" search, so a reflection
    /// <see cref="ReflectionCadenceJob"/> filed (which never sets that field)
    /// is never mistaken for one a press already owns. This route never
    /// writes <see cref="EfHatchProject.ReflectionLastPeriodStart"/> - only
    /// the reflection job does - so a press neither postpones nor claims the
    /// next scheduled reflection.
    /// </summary>
    [HttpPost("{id:int}/reflect")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IssueDto>> PostReflect(int id, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may file a reflection on it") { StatusCode = StatusCodes.Status403Forbidden };

        if (project.ReflectNowIssueId is { } openId)
        {
            var open = await db.Issues.Include(i => i.Status).FirstOrDefaultAsync(i => i.Id == openId, ct);
            if (open is not null && !open.Status!.IsTerminal)
                return await IssueProjection.ToDtoAsync(db, actors, open, claims, time.GetUtcNow(), ct);
        }

        var playbooks = await db.Playbooks.Where(p => p.ProjectId == null || p.ProjectId == id).ToListAsync(ct);
        var row = Dispatch.MatchReflection(playbooks, id);
        if (row is null)
            return BadRequest($"{project.Key} has no reflection playbook row - add one on the Playbooks page first");

        var days = project.ReflectionCadenceDays ?? 30;
        var (title, specification, _) = ReflectionCadence.Describe(project.Key, days, time.GetUtcNow());

        var issues = new IssuesController(db, ranks, actors, claims, caller, time, new ProjectAccess(db, actors)) { ControllerContext = ControllerContext };
        var created = await issues.CreateIssueAsync(
            new IssueCreateRequest(id, "reflection", title, null, null, null, null, Specification: specification),
            priority: null, ct,
            statusId: row.FromStatusId,
            boardWrote: true, titleStandIn: true);

        if (created.Result is not CreatedAtActionResult { Value: IssueDto dto }) return created.Result!;

        IssueKey.TryParse(dto.Key, out var dtoProjectKey, out var number);
        project.ReflectNowIssueId = await db.Issues.WithKey(dtoProjectKey, number).Select(i => i.Id).SingleAsync(ct);
        await db.SaveChangesAsync(ct);

        return dto;
    }

    /// <summary>
    /// Replaces <see cref="EfHatchProject.RunnerTags"/> whole - the tags a runner
    /// must carry to implement this project's work. Only an owner may call this.
    /// An empty list clears it, and sending the stored list again changes nothing.
    /// This route is the only way to write the list; <c>PATCH</c> does not reach it.
    /// </summary>
    [HttpPut("{id:int}/runner-tags")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutRunnerTags(int id, ProjectRunnerTagsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change which runners may implement its work") { StatusCode = StatusCodes.Status403Forbidden };

        var tagError = RunnerTags.Normalise(request.Tags, out var normalized);
        if (tagError is not null) return BadRequest(tagError);

        var current = RunnerTagColumn.Read(project.RunnerTags);
        if (!current.SequenceEqual(normalized))
        {
            project.RunnerTags = RunnerTagColumn.Write(normalized);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} runner tags set to {RunnerTags} by {Actor}", project.Key, string.Join(",", normalized), await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.BindsTracker"/> is on - this project
    /// binds the tracker's own repository. At most one project on a board does,
    /// so turning it on takes the flag from whichever project had it, in the same
    /// save, and the answer names that project's key. Only an owner of the project
    /// being written may call this, and turning it on is refused if the project
    /// binds no repository. Turning it off clears nothing else, and writing the
    /// value a project already has changes nothing. This route is the only way to
    /// write the flag; <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/binds-tracker")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectBindsTrackerDto>> PutBindsTracker(int id, ProjectBindsTrackerWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether it binds the tracker") { StatusCode = StatusCodes.Status403Forbidden };

        string? clearedKey = null;
        if (request.BindsTracker != project.BindsTracker)
        {
            if (request.BindsTracker && !await db.ProjectRepositories.AnyAsync(r => r.ProjectId == id, ct))
                return BadRequest($"{project.Key} binds no repository - bind one on the Projects page first");

            var actor = await caller.ActorNameAsync(ct);
            var now = time.GetUtcNow();

            // The filtered unique index is checked row by row, so the old holder
            // has to be cleared in a statement of its own before the new one is
            // set - and the two share a transaction so a failure between them
            // leaves the board as it was. The in-memory provider has neither.
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

            if (request.BindsTracker)
            {
                foreach (var other in await db.Projects.Where(p => p.Id != id && p.BindsTracker).ToListAsync(ct))
                {
                    other.BindsTracker = false;
                    other.BindsTrackerBy = actor;
                    other.BindsTrackerAt = now;
                    clearedKey = other.Key;
                }

                if (clearedKey is not null) await db.SaveChangesAsync(ct);
            }

            project.BindsTracker = request.BindsTracker;
            project.BindsTrackerBy = actor;
            project.BindsTrackerAt = now;

            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            logger.LogInformation("Project {ProjectKey} binds tracker set to {BindsTracker} by {Actor}, cleared from {ClearedKey}", project.Key, project.BindsTracker, actor, clearedKey);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return new ProjectBindsTrackerDto(
            ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow()), clearedKey);
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.StoriesOnEpics"/> is on - this project's
    /// stories show on their epics. Only an owner may call this, and writing the
    /// value a project already has changes nothing. This route is the only way to
    /// write the flag; <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/stories-on-epics")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutStoriesOnEpics(int id, ProjectStoriesOnEpicsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether stories show on their epics") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.StoriesOnEpics != project.StoriesOnEpics)
        {
            project.StoriesOnEpics = request.StoriesOnEpics;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} stories on epics set to {StoriesOnEpics} by {Actor}", project.Key, project.StoriesOnEpics, await caller.ActorNameAsync(ct));
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.CheckApprovesMerge"/> is on - a passing
    /// check on this project's pull request counts as the approval that lets it
    /// merge. Only an owner may call this. It is accepted whatever the project
    /// binds or has playbooks for, and writing the value a project already has
    /// changes nothing, the audit columns included. This route is the only way
    /// to write the flag; <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/check-approves-merge")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutCheckApprovesMerge(int id, ProjectCheckApprovesMergeWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether a passing check approves the merge") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.CheckApprovesMerge != project.CheckApprovesMerge)
        {
            project.CheckApprovesMerge = request.CheckApprovesMerge;
            project.CheckApprovesMergeBy = await caller.ActorNameAsync(ct);
            project.CheckApprovesMergeAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} check approves merge set to {CheckApprovesMerge} by {Actor}", project.Key, project.CheckApprovesMerge, project.CheckApprovesMergeBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.RunnersWorkContributions"/> is on - a
    /// runner works a contribution's branch when it conflicts or its build
    /// fails, rather than the dispatcher holding it for a person. Only an owner
    /// may call this. It is accepted whatever the project binds or has
    /// playbooks for, and writing the value a project already has changes
    /// nothing, the audit columns included. This route is the only way to
    /// write the flag; <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/runners-work-contributions")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutRunnersWorkContributions(int id, ProjectRunnersWorkContributionsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether runners work a contribution's branch") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.RunnersWorkContributions != project.RunnersWorkContributions)
        {
            project.RunnersWorkContributions = request.RunnersWorkContributions;
            project.RunnersWorkContributionsBy = await caller.ActorNameAsync(ct);
            project.RunnersWorkContributionsAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} runners work contributions set to {RunnersWorkContributions} by {Actor}", project.Key, project.RunnersWorkContributions, project.RunnersWorkContributionsBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.FilesContributions"/> is on - the board
    /// files its repositories' outside pull requests as contributions. Only an owner
    /// may call this. It is accepted whatever the project binds or has
    /// playbooks for, and writing the value a project already has changes
    /// nothing, the audit columns included. This route is the only way to
    /// write the flag; <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/files-contributions")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutFilesContributions(int id, ProjectFilesContributionsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether this board files outside pull requests") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.FilesContributions != project.FilesContributions)
        {
            project.FilesContributions = request.FilesContributions;
            project.FilesContributionsBy = await caller.ActorNameAsync(ct);
            project.FilesContributionsAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} files contributions set to {FilesContributions} by {Actor}", project.Key, project.FilesContributions, project.FilesContributionsBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.AllowsUnsignedCommits"/> is on - the
    /// project accepts commits that are not signed, and every dispatch for it
    /// says so. Only an owner may call this, and never a key. Writing the value
    /// a project already has changes nothing, the audit columns included. This
    /// route is the only way to write the flag; <c>PATCH</c> and <c>POST</c> do
    /// not reach it.
    /// </summary>
    [HttpPut("{id:int}/allows-unsigned-commits")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutAllowsUnsignedCommits(int id, ProjectAllowsUnsignedCommitsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether it allows unsigned commits") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.AllowsUnsignedCommits != project.AllowsUnsignedCommits)
        {
            project.AllowsUnsignedCommits = request.AllowsUnsignedCommits;
            project.AllowsUnsignedCommitsBy = await caller.ActorNameAsync(ct);
            project.AllowsUnsignedCommitsAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} allows unsigned commits set to {AllowsUnsignedCommits} by {Actor}", project.Key, project.AllowsUnsignedCommits, project.AllowsUnsignedCommitsBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.FilesSecondTryTickets"/> is on - the board
    /// files a bug for a test of this project that keeps needing a second try. Only
    /// an owner may call this, and never a key. Writing the value a project already
    /// has changes nothing, the audit columns included. This route is the only way
    /// to write the flag; <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/files-second-try-tickets")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutFilesSecondTryTickets(int id, ProjectFilesSecondTryTicketsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether it files bugs for second tries") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.FilesSecondTryTickets != project.FilesSecondTryTickets)
        {
            project.FilesSecondTryTickets = request.FilesSecondTryTickets;
            project.FilesSecondTryTicketsBy = await caller.ActorNameAsync(ct);
            project.FilesSecondTryTicketsAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} files second-try tickets set to {FilesSecondTryTickets} by {Actor}", project.Key, project.FilesSecondTryTickets, project.FilesSecondTryTicketsBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.KeysPickModels"/> is on - an API key
    /// may set an issue's picks in this project, only where there is none or
    /// lower (<see cref="PickWrites"/>). Only an owner may call this, and never
    /// a key. Writing the value a project already has changes nothing, the
    /// audit columns included. This route is the only way to write the flag;
    /// <c>PATCH</c> and <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/keys-pick-models")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutKeysPickModels(int id, ProjectKeysPickModelsWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether keys may set picks") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.KeysPickModels != project.KeysPickModels)
        {
            project.KeysPickModels = request.KeysPickModels;
            project.KeysPickModelsBy = await caller.ActorNameAsync(ct);
            project.KeysPickModelsAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} keys pick models set to {KeysPickModels} by {Actor}", project.Key, project.KeysPickModels, project.KeysPickModelsBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Sets or clears the project's question clock: how many minutes an easy and a
    /// hard question wait before the board settles them, and the level each grade
    /// settles to. Each wait is null or within <see cref="QuestionClock.MinMinutes"/> and
    /// <see cref="QuestionClock.MaxMinutes"/>. Each level is <c>build</c> or
    /// <c>merge</c>: <c>level</c> for easy, and for hard too where <c>hardLevel</c> is
    /// left out. A grade with a wait needs its level, and with no wait both are null.
    /// The away waits, which apply while every owner is away, take the same bounds and
    /// count as waits. Everything null clears it. The request is the whole setting:
    /// leaving the away waits out clears them. Only an owner may call this, and never
    /// a key. Writing what the project already holds changes nothing, the audit
    /// columns included.
    /// </summary>
    [HttpPut("{id:int}/question-clock")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutQuestionClock(int id, ProjectQuestionClockWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change its question clock") { StatusCode = StatusCodes.Status403Forbidden };

        foreach (var (name, minutes) in new[]
        {
            ("easyMinutes", request.EasyMinutes), ("hardMinutes", request.HardMinutes),
            ("awayEasyMinutes", request.AwayEasyMinutes), ("awayHardMinutes", request.AwayHardMinutes),
        })
        {
            if (minutes is { } m && (m < QuestionClock.MinMinutes || m > QuestionClock.MaxMinutes))
                return BadRequest($"{name} is between {QuestionClock.MinMinutes} and {QuestionClock.MaxMinutes} minutes, or null for a grade that never settles");
        }

        var anyEasyWait = request.EasyMinutes is not null || request.AwayEasyMinutes is not null;
        var anyHardWait = request.HardMinutes is not null || request.AwayHardMinutes is not null;
        var easyLevel = request.Level;
        var hardLevel = request.HardLevel ?? request.Level;

        foreach (var level in new[] { request.Level, request.HardLevel })
        {
            if (level is not (null or QuestionLevels.BuildName or QuestionLevels.MergeName))
                return BadRequest($"a level is {QuestionLevels.BuildName} or {QuestionLevels.MergeName}; settling to {QuestionLevels.HoldName} settles nothing");
        }

        if ((anyEasyWait && easyLevel is null) || (anyHardWait && hardLevel is null))
            return BadRequest("a question clock with a wait needs a level, build or merge");
        if (!anyEasyWait && !anyHardWait && (easyLevel ?? hardLevel) is not null)
            return BadRequest("a level needs at least one wait; to clear the question clock, send every field as null");

        // The hard column holds only a difference, so the level column stays null only where there is no clock.
        var storedLevel = request.Level ?? request.HardLevel;
        var storedHardLevel = request.HardLevel == storedLevel ? null : request.HardLevel;

        if (request.EasyMinutes != project.QuestionClockEasyMinutes
            || request.HardMinutes != project.QuestionClockHardMinutes
            || storedLevel != project.QuestionClockLevel
            || storedHardLevel != project.QuestionClockHardLevel
            || request.AwayEasyMinutes != project.QuestionClockAwayEasyMinutes
            || request.AwayHardMinutes != project.QuestionClockAwayHardMinutes)
        {
            project.QuestionClockEasyMinutes = request.EasyMinutes;
            project.QuestionClockHardMinutes = request.HardMinutes;
            project.QuestionClockAwayEasyMinutes = request.AwayEasyMinutes;
            project.QuestionClockAwayHardMinutes = request.AwayHardMinutes;
            project.QuestionClockLevel = storedLevel;
            project.QuestionClockHardLevel = storedHardLevel;
            project.QuestionClockBy = await caller.ActorNameAsync(ct);
            project.QuestionClockAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} question clock set to easy {EasyMinutes}, hard {HardMinutes}, away easy {AwayEasyMinutes}, away hard {AwayHardMinutes}, level {Level}, hard level {HardLevel} by {Actor}",
                project.Key, project.QuestionClockEasyMinutes, project.QuestionClockHardMinutes,
                project.QuestionClockAwayEasyMinutes, project.QuestionClockAwayHardMinutes, project.QuestionClockLevel,
                project.QuestionClockHardLevel ?? project.QuestionClockLevel, project.QuestionClockBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Sets or clears <see cref="EfHatchProject.DecisionsLimit"/> - how many
    /// decisions the project may owe a person at once. <c>null</c> clears it; a
    /// limit below one is refused. Only an owner may call this, and never a key.
    /// Who and when are recorded on a clear as on a set. Writing the value a
    /// project already holds changes nothing, the audit columns included. This
    /// route is the only way to write the limit; <c>PATCH</c> and <c>POST</c> do
    /// not reach it.
    /// </summary>
    [HttpPut("{id:int}/decisions-limit")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutDecisionsLimit(int id, ProjectDecisionsLimitWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change its decisions limit") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.DecisionsLimit is < 1)
            return BadRequest("a decisions limit is at least 1, or null for no limit");

        if (request.DecisionsLimit != project.DecisionsLimit)
        {
            project.DecisionsLimit = request.DecisionsLimit;
            project.DecisionsLimitBy = await caller.ActorNameAsync(ct);
            project.DecisionsLimitAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} decisions limit set to {DecisionsLimit} by {Actor}", project.Key, project.DecisionsLimit, project.DecisionsLimitBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.NoCodeCloses"/> is on - a no-code
    /// declaration on an issue closes it outright, rather than leaving it for
    /// a person. Only an owner may call this. It is accepted whatever the
    /// project binds or has playbooks for, and writing the value a project
    /// already has changes nothing, the audit columns included. This route is
    /// the only way to write the flag; <c>PATCH</c> and <c>POST</c> do not
    /// reach it.
    /// </summary>
    [HttpPut("{id:int}/no-code-closes")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutNoCodeCloses(int id, ProjectNoCodeClosesWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change whether a no-code declaration closes the ticket") { StatusCode = StatusCodes.Status403Forbidden };

        if (request.NoCodeCloses != project.NoCodeCloses)
        {
            project.NoCodeCloses = request.NoCodeCloses;
            project.NoCodeClosesBy = await caller.ActorNameAsync(ct);
            project.NoCodeClosesAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} no-code closes set to {NoCodeCloses} by {Actor}", project.Key, project.NoCodeCloses, project.NoCodeClosesBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Whether <see cref="EfHatchProject.OnePullRequestPolicy"/> is
    /// <see cref="OnePullRequestPolicies.Enforced"/> - every story and bug under
    /// the project follows its one-PR default - or
    /// <see cref="OnePullRequestPolicies.Optional"/>. Only an owner may call this.
    /// Tightening returns each story or bug that overrides the default and has no
    /// started work to inheriting, with one event each; a started one keeps its
    /// own setting. Loosening writes nothing beyond the project row, and writing
    /// the value a project already has changes nothing, the audit columns
    /// included. This route is the only way to write the policy; <c>PATCH</c> and
    /// <c>POST</c> do not reach it.
    /// </summary>
    [HttpPut("{id:int}/one-pr-policy")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutOnePrPolicy(int id, ProjectOnePrPolicyWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may change its one-pull-request policy") { StatusCode = StatusCodes.Status403Forbidden };

        if (!OnePullRequestPolicies.All.Contains(request.Policy))
            return BadRequest($"\"{request.Policy}\" is not a one-PR policy - {OnePullRequestPolicies.Optional} or {OnePullRequestPolicies.Enforced}");

        if (request.Policy != project.OnePullRequestPolicy)
        {
            var actor = await caller.ActorNameAsync(ct);
            var now = time.GetUtcNow();

            // Tightening: an override no work has begun under only stands in the
            // way of the rule, so it goes back to following the default. A started
            // one cannot move - its work is already on one branch.
            if (request.Policy == OnePullRequestPolicies.Enforced)
            {
                var returning = await OnePrLock.OverriddenAndUnstartedAsync(db, id, ct);

                // An override handed back to the default reads it from now on, so
                // when the default is on a task in another project would be left
                // sharing a pull request it cannot reach. Refused before the
                // first write.
                if (project.OnePullRequest)
                {
                    var reading = (await InheritingStoryIdsAsync(id, ct)).Concat(returning.Select(s => s.Id)).ToList();
                    if (await OnePrLock.CrossProjectTaskCountAsync(db, reading, ct) is > 0 and var crossing)
                        return Conflict(OnePrLock.CrossProjectRefusal($"{project.Key}'s stories and bugs", crossing));
                }

                OnePrLock.ReturnToInherit(
                    returning, actor, now,
                    "the project began enforcing its default with nothing under this story started");
            }

            project.OnePullRequestPolicy = request.Policy;
            project.OnePullRequestPolicyBy = actor;
            project.OnePullRequestPolicyAt = now;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} one-PR policy set to {Policy} by {Actor}", project.Key, project.OnePullRequestPolicy, project.OnePullRequestPolicyBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>
    /// Sets <see cref="EfHatchProject.Priority"/> to paused, low, normal or expedited.
    /// Only an owner may call this; a key, an approver and a plain member are
    /// refused. Writing the level a project already has changes nothing, the
    /// audit columns included. The dispatcher walks an expedited project's work
    /// first, a normal project's next and a low project's last; a paused
    /// project's is not picked up.
    /// </summary>
    [HttpPut("{id:int}/priority")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<ProjectDto>> PutPriority(int id, ProjectPriorityWriteRequest request, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may set its level") { StatusCode = StatusCodes.Status403Forbidden };

        if (!ProjectPriorities.All.Contains(request.Priority))
            return BadRequest($"\"{request.Priority}\" is not a project level - {string.Join(", ", ProjectPriorities.All.SkipLast(1))} or {ProjectPriorities.All[^1]}");

        if (ProjectPriorityWrites.Stage(db, project, request.Priority, await caller.ActorNameAsync(ct), time.GetUtcNow()))
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Project {ProjectKey} level set to {Priority} by {Actor}", project.Key, project.Priority, project.PriorityBy);
        }

        var count = await db.Issues.CountAsync(i => i.ProjectId == id, ct);
        var repositories = await RepositoriesAsync(id, ct);
        var logoUpdatedAt = await LogoUpdatedAtAsync(id, ct);
        var (members, canApprove, canAdminister) = await MembersAsync(id, ct);
        return ToDto(project, count, repositories, logoUpdatedAt, members, canApprove, canAdminister, time.GetUtcNow());
    }

    /// <summary>Takes a member off a project. Only an owner may call this, and it refuses to leave a project with no owner at all.</summary>
    [HttpDelete("{id:int}/members/{personId:guid}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> DeleteMember(int id, Guid personId, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return new ObjectResult($"only an owner of {project.Key} may add or remove its members") { StatusCode = StatusCodes.Status403Forbidden };

        var row = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == id && m.PersonId == personId, ct);
        if (row is null) return NotFound();

        var members = await LiveMembersAsync(id, ct);
        if (row.Role == ProjectMemberRole.Owner && members.Count(m => m.Role == ProjectMemberRole.Owner) == 1)
            return Conflict($"{project.Key} would be left with no owner");

        db.ProjectMembers.Remove(row);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Project {ProjectKey} member {PersonId} removed from {Actor}", project.Key, personId, await caller.ActorNameAsync(ct));

        return await LiveMembersAsync(id, ct);
    }

    /// <summary>
    /// Takes ownership of a project that has none - the way out of the state
    /// every owner-removal guard above exists to prevent anybody reaching any
    /// other way.
    /// </summary>
    [HttpPost("{id:int}/claim")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> ClaimProject(int id, CancellationToken ct)
    {
        if (await NotAPerson(ct) is { } refusal) return refusal;

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();

        var members = await LiveMembersAsync(id, ct);
        if (members.Any(m => m.Role == ProjectMemberRole.Owner))
            return Conflict($"{project.Key} already has an owner");

        var me = await actors.MeAsync(ct);
        var personId = me!.Id;

        var existing = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == id && m.PersonId == personId, ct);
        if (existing is null)
            db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = id, PersonId = personId, Role = ProjectMemberRole.Owner, CreatedAt = time.GetUtcNow() });
        else
            existing.Role = ProjectMemberRole.Owner;

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Project {ProjectKey} claimed by {Actor}", project.Key, await caller.ActorNameAsync(ct));

        return await LiveMembersAsync(id, ct);
    }

    private static ProjectDto ToDto(
        EfHatchProject project, int issueCount, IReadOnlyList<ProjectRepositoryDto> repositories, DateTimeOffset? logoUpdatedAt,
        IReadOnlyList<ProjectMemberDto> members, bool canApprove, bool canAdminister, DateTimeOffset now,
        ProjectTrainActDto? trainDriver = null, int? decisionsOwed = null)
    {
        var allowance = AgentAllowanceOf(project, members);
        return new(project.Id, project.Key, project.Name, issueCount, project.CreatedAt, project.Color, project.Icon, repositories, logoUpdatedAt,
            members, canApprove, canAdminister, project.Landing, project.ChecksRequired, project.OnePullRequest,
            PriorityLevels.Name(project.AutoHealBugPriority), PreApprovalLevels.Name(project.AutoHealBugPreApproval),
            project.AutoHealBugEnabled, project.AutoHealBugStatusId,
            project.AutoHealBugModel, project.AutoHealBugEffort,
            project.RepoSourced, project.RepoSourcedBy, project.RepoSourcedAt,
            RunnerTagColumn.Read(project.RunnerTags),
            project.ReflectionCadenceDays, project.ReflectionLastPeriodStart,
            ReflectionCadence.NextDue(project.ReflectionCadenceDays, project.ReflectionLastPeriodStart, now),
            project.BindsTracker, project.BindsTrackerBy, project.BindsTrackerAt,
            project.StoriesOnEpics,
            project.CheckApprovesMerge, project.CheckApprovesMergeBy, project.CheckApprovesMergeAt,
            project.NoCodeCloses, project.NoCodeClosesBy, project.NoCodeClosesAt,
            project.RunnersWorkContributions, project.RunnersWorkContributionsBy, project.RunnersWorkContributionsAt,
            project.OnePullRequestPolicy, project.OnePullRequestPolicyBy, project.OnePullRequestPolicyAt,
            project.Priority, project.PriorityBy, project.PriorityAt,
            project.FilesContributions, project.FilesContributionsBy, project.FilesContributionsAt,
            project.AllowsUnsignedCommits, project.AllowsUnsignedCommitsBy, project.AllowsUnsignedCommitsAt,
            project.NextIssueNumber - 1,
            trainDriver,
            project.Kind,
            project.UpdateBeforeMerge,
            project.DecisionsLimit, project.DecisionsLimitBy, project.DecisionsLimitAt,
            decisionsOwed,
            project.FeedFloor, project.FeedBatchSize, RunnerStatusIdsColumn.Read(project.FeedColumnIds), project.FeedBrief, project.FeedDailyLimit,
            project.KeysPickModels, project.KeysPickModelsBy, project.KeysPickModelsAt,
            project.ScreensPitches,
            project.QuestionClockEasyMinutes, project.QuestionClockHardMinutes, project.QuestionClockLevel,
            project.QuestionClockBy, project.QuestionClockAt,
            project.QuestionClockAwayEasyMinutes, project.QuestionClockAwayHardMinutes,
            project.ShapingDailyLimit,
            project.AreasClimbingAtOnce,
            project.AgentAllowancePerDay, allowance.SetBy, allowance.HoldsNothing,
            project.FilesSecondTryTickets, project.FilesSecondTryTicketsBy, project.FilesSecondTryTicketsAt,
            QuestionClockHardLevel: project.QuestionClockHardLevel ?? project.QuestionClockLevel);
    }

    /// <summary>
    /// Whose authority the agent allowance stands on, read from <paramref name="members"/> (live people
    /// only): the setter's name while they are still an owner, else no name and "holds nothing". Both are
    /// empty where nobody has set it.
    /// </summary>
    private static (string? SetBy, bool HoldsNothing) AgentAllowanceOf(EfHatchProject project, IReadOnlyList<ProjectMemberDto> members)
    {
        if (project.AgentAllowanceSetBy is not { } setter) return (null, false);
        var owner = members.FirstOrDefault(m => m.PersonId == setter && m.Role == ProjectMemberRole.Owner);
        return (owner?.Name, owner is null);
    }

    /// <summary>
    /// Whether a project already holds <paramref name="key"/>, hidden ones included. A key is unique
    /// across the house, so a scoped caller who names a hidden project's key has to be told it is
    /// taken: the filtered read would pass them on to the unique index and a 500.
    /// </summary>
    private Task<bool> KeyTakenAsync(string key, int? exceptId, CancellationToken ct) =>
        db.Projects.IgnoreQueryFilters().AnyAsync(p => p.Key == key && p.Id != exceptId, ct);

    /// <summary>A member row as every client reads it back, forge account and switch included.</summary>
    private static ProjectMemberDto MemberOf(EfHatchProjectMember row, string name, IReadOnlyDictionary<Guid, DateTimeOffset> awayUntil) =>
        new(row.PersonId, name, row.Role, ForgeLogin: row.ForgeLogin, PreApprovesPullRequests: row.PreApprovesPullRequests,
            PreApprovesPullRequestsBy: row.PreApprovesPullRequestsBy, PreApprovesPullRequestsAt: row.PreApprovesPullRequestsAt,
            AwayUntil: awayUntil.TryGetValue(row.PersonId, out var until) ? until : null);

    private async Task<List<ProjectMemberDto>> LiveMembersAsync(int projectId, CancellationToken ct)
    {
        var rows = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId).ToListAsync(ct);

        // One read of who is away for every member, never one per member.
        var awayUntil = await QuestionOwnersAway.UntilAsync(db, rows.Select(m => m.PersonId), time.GetUtcNow(), ct);

        var members = new List<ProjectMemberDto>(rows.Count);
        foreach (var row in rows)
        {
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
            members.Add(MemberOf(row, person.Name, awayUntil));
        }

        return members;
    }

    /// <summary>
    /// A single project's <see cref="ProjectDto.Members"/>/<see cref="ProjectDto.CanApprove"/>/
    /// <see cref="ProjectDto.CanAdminister"/>, computed the same way <see cref="GetProjects"/>'s
    /// batched version is: one raw row query, <see cref="ProjectMemberDto"/> resolved per row, and
    /// the two booleans checked against the same raw rows and <see cref="IActorDirectory.MeAsync"/> -
    /// not <see cref="IProjectAccess"/>, which is a second, independent expression of the same rule.
    /// </summary>
    private async Task<(IReadOnlyList<ProjectMemberDto> Members, bool CanApprove, bool CanAdminister)> MembersAsync(int projectId, CancellationToken ct)
    {
        var rows = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId).ToListAsync(ct);

        // One read of who is away for every member, never one per member.
        var awayUntil = await QuestionOwnersAway.UntilAsync(db, rows.Select(m => m.PersonId), time.GetUtcNow(), ct);

        var members = new List<ProjectMemberDto>(rows.Count);
        foreach (var row in rows)
        {
            if (await actors.ResolveAsync(ActorKind.Person, row.PersonId, ct) is not { } person) continue;
            members.Add(MemberOf(row, person.Name, awayUntil));
        }

        var me = await actors.MeAsync(ct);
        var canAdminister = me is { Kind: ActorKind.Person } && rows.Any(row => row.PersonId == me.Id && row.Role == ProjectMemberRole.Owner);
        var canApprove = canAdminister || (me is { Kind: ActorKind.Person } && rows.Any(row => row.PersonId == me.Id && row.Role == ProjectMemberRole.Approver));

        return (members, canApprove, canAdminister);
    }

    private async Task<List<ProjectRepositoryDto>> RepositoriesAsync(int projectId, CancellationToken ct) =>
        await db.ProjectRepositories.AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.SortOrder)
            .Select(r => new ProjectRepositoryDto(r.Remote, r.Canonical, r.BaseBranch, r.Changelog))
            .ToListAsync(ct);

    private Task<DateTimeOffset?> LogoUpdatedAtAsync(int projectId, CancellationToken ct) =>
        db.ProjectLogos.AsNoTracking().Where(l => l.ProjectId == projectId)
            .Select(l => (DateTimeOffset?)l.UpdatedAt).FirstOrDefaultAsync(ct);

    // ---- The one narrowing ----

    /// <summary>
    /// A person, not a key - see the type's own remark. Checked in the action
    /// as well as declared in the attribute, for
    /// <see cref="RunnersController"/>'s reason: <c>RoleGate</c> is dormant
    /// wherever the wall is off, which is all of local development, and a
    /// guarantee that evaporates under a switch is not a guarantee. A keyless
    /// runner that named itself with the runner header is refused here too -
    /// it is an agent whether or not it carries a credential.
    /// </summary>
    private async Task<ObjectResult?> NotAPerson(CancellationToken ct) =>
        await caller.IsProgramAsync(ct)
            ? new ObjectResult("which repositories a project points at, its logo, and who owns or approves on it are the operator's to set, not an agent's")
            {
                StatusCode = StatusCodes.Status403Forbidden,
            }
            : null;
}
