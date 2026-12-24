using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a session proposed changing about a project's ladder: the filing, which changes nothing live; the reads,
/// open to a key; and an owner's decision. A proposal holds a whole ladder and is decided one at a time -
/// <c>PlaybookProposalsController</c> is the model, without its decide-everything routes.
/// </summary>
/// <remarks>
/// Every action is decorated, with no class-level attribute, for <see cref="ProjectsController"/>'s reason. A
/// project the caller cannot see is a 404, from the filtered <c>db.Projects</c> lookup.
/// </remarks>
[ApiController]
[Route("api/projects/{id:int}/ladder/proposals")]
public class LadderProposalsController(
    HatchContext db, TimeProvider time, ICallerIdentity caller, IProjectAccess access,
    Dispatch dispatch, ILogger<LadderProposalsController> logger) : ControllerBase
{
    /// <summary>
    /// Files a proposal. It is checked as an owner's write is - the same body, the same faults, all at once - and
    /// against the version the proposer read, so it is never filed already out of date. Nothing live moves.
    /// </summary>
    [HttpPost]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<LadderProposalDto>> ProposeLadder(int id, LadderProposalRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim() ?? "";
        if (reason.Length == 0) return BadRequest("a proposal needs a reason");
        if (reason.Length > EfHatchComment.MaxBodyLength)
            return BadRequest($"a reason is at most {EfHatchComment.MaxBodyLength} characters");

        if (await BoardProjectAsync(id, ct) is not { } project) return NotFound();

        EfHatchIssue? issue = null;
        if (!string.IsNullOrWhiteSpace(request.IssueKey))
        {
            if (!IssueKey.TryParse(request.IssueKey, out var projectKey, out var number)) return NotFound();
            issue = await db.Issues.WithKey(projectKey, number).FirstOrDefaultAsync(ct);
            if (issue is null) return NotFound();
        }

        var (body, problem) = LadderWrites.FromBody(request.Stages, request.Levels, request.Yaml);
        if (problem is not null) return BadRequest(problem);

        var row = await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == id, ct);
        var version = row?.Version ?? 0;
        if (request.BasedOn != version) return Conflict(LadderWrites.Stale);

        var faults = LadderChecks.Check(body!, await dispatch.PlaybooksForLadderAsync(project, ct), project);
        if (faults.Count > 0) return BadRequest(new { faults });

        var proposed = LadderDto.Normalise(body!);
        var current = LadderWrites.Read(row);
        if (proposed.Equals(current)) return BadRequest("it changes nothing - the ladder already reads this way");

        var now = time.GetUtcNow();
        var author = await caller.ActorNameAsync(ct);

        var proposal = new EfHatchLadderProposal
        {
            ProjectId = id,
            Reason = reason,
            IssueId = issue?.Id,
            Author = author,
            State = EfHatchLadderProposal.Pending,
            CreatedAt = now,
            Proposed = JsonSerializer.Serialize(proposed, LadderWrites.Json),
            Before = LadderDto.IsEmpty(current) ? null : JsonSerializer.Serialize(current, LadderWrites.Json),
            BasedOnVersion = version,
        };
        db.LadderProposals.Add(proposal);
        await db.SaveChangesAsync(ct);

        if (issue is not null)
        {
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = author,
                Kind = EfHatchIssueEvent.LadderProposed,
                Payload = JsonSerializer.Serialize(new { proposalId = proposal.Id, project = project.Key, reason }),
                At = now,
            });
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Project {ProjectKey} ladder proposal {ProposalId} filed by {Author}", project.Key, proposal.Id, author);
        var dto = (await ToDtosAsync([proposal], version, ct))[0];
        return CreatedAtAction(nameof(GetProposal), new { id, proposalId = proposal.Id }, dto);
    }

    /// <summary>
    /// The project's proposals, oldest first - the order they are worked in.
    /// </summary>
    /// <param name="state">
    /// Null or <c>"pending"</c> for the ones waiting on an owner; <c>"approved"</c> or <c>"rejected"</c> for that
    /// one; <c>"all"</c> for every state.
    /// </param>
    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<LadderProposalDto>>> GetProposals(int id, [FromQuery] string? state, CancellationToken ct)
    {
        var effective = state ?? EfHatchLadderProposal.Pending;
        if (effective != "all" && !EfHatchLadderProposal.States.Contains(effective))
            return BadRequest($"\"{state}\" is not a state - pending, approved, rejected or all");

        if (await BoardProjectAsync(id, ct) is null) return NotFound();

        var query = db.LadderProposals.AsNoTracking().Where(p => p.ProjectId == id);
        if (effective != "all") query = query.Where(p => p.State == effective);

        var rows = await query.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct);
        return new ActionResult<IReadOnlyList<LadderProposalDto>>(await ToDtosAsync(rows, await VersionAsync(id, ct), ct));
    }

    /// <summary>One proposal, in any state. One that belongs to another project is a 404.</summary>
    [HttpGet("{proposalId:long}")]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<LadderProposalDto>> GetProposal(int id, long proposalId, CancellationToken ct)
    {
        if (await BoardProjectAsync(id, ct) is null) return NotFound();

        var row = await db.LadderProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == proposalId && p.ProjectId == id, ct);
        if (row is null) return NotFound();

        return (await ToDtosAsync([row], await VersionAsync(id, ct), ct)).Single();
    }

    /// <summary>
    /// An owner makes the proposed ladder the project's. It is checked again, since playbooks may have changed since
    /// it was filed, and written through <see cref="LadderWrites.WriteAsync"/> as an owner's own write is, so the
    /// version rises and the change's event names the approver and the proposal.
    /// </summary>
    /// <remarks>
    /// A key is refused in the action as well as by the attribute, since <c>RoleGate</c> is off wherever the wall is.
    /// </remarks>
    [HttpPost("{proposalId:long}/approve")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<LadderProposalDto>> ApproveProposal(int id, long proposalId, CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
            return Forbidden("approving a ladder proposal is an owner's call, not an agent's");

        if (await BoardProjectAsync(id, ct) is not { } project) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return Forbidden($"only an owner of {project.Key} may decide a ladder proposal");

        var proposal = await db.LadderProposals.FirstOrDefaultAsync(p => p.Id == proposalId && p.ProjectId == id, ct);
        if (proposal is null) return NotFound();

        if (proposal.State != EfHatchLadderProposal.Pending)
            return Conflict($"proposal {proposal.Id} is already {proposal.State}");

        var version = await VersionAsync(id, ct);
        if (version != proposal.BasedOnVersion) return Conflict(OutOfDate(proposal.Id));

        var ladder = LadderDto.Normalise(JsonSerializer.Deserialize<LadderDto>(proposal.Proposed, LadderWrites.Json)!);
        var faults = LadderChecks.Check(ladder, await dispatch.PlaybooksForLadderAsync(project, ct), project);
        if (faults.Count > 0) return BadRequest(new { faults });

        var now = time.GetUtcNow();
        var actor = await caller.ActorNameAsync(ct);
        await MarkDecidedAsync(proposal, EfHatchLadderProposal.Approved, EfHatchIssueEvent.LadderProposalApproved, now, actor, ct);

        // WriteAsync saves the ladder and its event together with what is marked above, so the proposal is never
        // approved without the ladder written, nor the ladder written with the proposal still pending.
        if (!await LadderWrites.WriteAsync(
                db, project, ladder, proposal.BasedOnVersion, actor, now, new LadderProposalRef(proposal.Id, proposal.Author), ct))
            return Conflict(OutOfDate(proposal.Id));

        await db.SaveChangesAsync(ct);

        logger.LogInformation("Project {ProjectKey} ladder proposal {ProposalId} approved by {Actor}", project.Key, proposal.Id, actor);
        return (await ToDtosAsync([proposal], await VersionAsync(id, ct), ct)).Single();
    }

    /// <summary>An owner turns a pending proposal down, out of date or not. The ladder is not touched.</summary>
    [HttpPost("{proposalId:long}/reject")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<LadderProposalDto>> RejectProposal(int id, long proposalId, CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct))
            return Forbidden("rejecting a ladder proposal is an owner's call, not an agent's");

        if (await BoardProjectAsync(id, ct) is not { } project) return NotFound();

        if (!await access.IsOwnerAsync(id, ct))
            return Forbidden($"only an owner of {project.Key} may decide a ladder proposal");

        var proposal = await db.LadderProposals.FirstOrDefaultAsync(p => p.Id == proposalId && p.ProjectId == id, ct);
        if (proposal is null) return NotFound();

        if (proposal.State != EfHatchLadderProposal.Pending)
            return Conflict($"proposal {proposal.Id} is already {proposal.State}");

        var actor = await caller.ActorNameAsync(ct);
        await MarkDecidedAsync(proposal, EfHatchLadderProposal.Rejected, EfHatchIssueEvent.LadderProposalRejected, time.GetUtcNow(), actor, ct);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Project {ProjectKey} ladder proposal {ProposalId} rejected by {Actor}", project.Key, proposal.Id, actor);
        return (await ToDtosAsync([proposal], await VersionAsync(id, ct), ct)).Single();
    }

    private static string OutOfDate(long proposalId) =>
        $"the ladder has changed since proposal {proposalId} was made - reject it, or have it made again";

    /// <summary>
    /// Marks the proposal decided and writes <paramref name="kind"/> on the ticket it names, where that still exists,
    /// in the shape <c>PlaybookProposalsController</c> writes its own. Does not save.
    /// </summary>
    private async Task MarkDecidedAsync(
        EfHatchLadderProposal proposal, string state, string kind, DateTimeOffset now, string actor, CancellationToken ct)
    {
        proposal.State = state;
        proposal.DecidedAt = now;
        proposal.DecidedBy = actor;

        if (proposal.IssueId is not { } issueId) return;
        if (await db.Issues.FirstOrDefaultAsync(i => i.Id == issueId, ct) is not { } issue) return;

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = kind,
            Payload = JsonSerializer.Serialize(new { proposalId = proposal.Id }),
            At = now,
        });
    }

    private Task<int> VersionAsync(int id, CancellationToken ct) =>
        db.ProjectLadders.AsNoTracking().Where(l => l.ProjectId == id).Select(l => l.Version).FirstOrDefaultAsync(ct);

    /// <summary>The proposals as the wire has them. <paramref name="version"/> is the ladder's now, for <c>outOfDate</c>.</summary>
    private async Task<IReadOnlyList<LadderProposalDto>> ToDtosAsync(
        IReadOnlyList<EfHatchLadderProposal> proposals, int version, CancellationToken ct)
    {
        if (proposals.Count == 0) return [];

        var issueIds = proposals.Select(p => p.IssueId).OfType<long>().Distinct().ToList();
        var issues = await db.Issues.AsNoTracking()
            .Where(i => issueIds.Contains(i.Id))
            .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number, i.Title })
            .ToDictionaryAsync(r => r.Id, r => (Key: IssueKey.Format(r.ProjectKey, r.Number), r.Title), ct);

        return proposals.Select(p =>
        {
            var proposed = LadderDto.Normalise(JsonSerializer.Deserialize<LadderDto>(p.Proposed, LadderWrites.Json)!);
            var before = p.Before is null
                ? null
                : LadderDto.Normalise(JsonSerializer.Deserialize<LadderDto>(p.Before, LadderWrites.Json)!);
            var issue = p.IssueId is { } issueId && issues.TryGetValue(issueId, out var found) ? found : default;

            return new LadderProposalDto(
                p.Id, p.ProjectId, p.Reason, issue.Key, issue.Key is null ? null : issue.Title, p.Author, p.State,
                p.CreatedAt, p.DecidedAt, p.DecidedBy, p.BasedOnVersion,
                p.State == EfHatchLadderProposal.Pending && version != p.BasedOnVersion,
                proposed, LadderFile.Write(proposed), before, before is null ? null : LadderFile.Write(before));
        }).ToList();
    }

    /// <summary>
    /// The project, with the repositories <see cref="Dispatch.PlaybooksForLadderAsync"/> reads. A list is already
    /// filtered out on a route that does not take lists; the kind check only holds that if one ever does.
    /// </summary>
    private Task<EfHatchProject?> BoardProjectAsync(int id, CancellationToken ct) =>
        db.Projects.AsNoTracking().Include(p => p.Repositories)
            .FirstOrDefaultAsync(p => p.Id == id && p.Kind == ProjectKinds.Board, ct);

    private static ObjectResult Forbidden(string why) => new(why) { StatusCode = StatusCodes.Status403Forbidden };
}
