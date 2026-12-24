using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What an epic serves: the capabilities of the ambition it hangs beneath and
/// its own project's loose ones, read and replaced whole.
/// </summary>
/// <remarks>
/// Only an epic writes. It may serve a capability of the one ambition above it,
/// at any depth - <see cref="EfHatchIssue.LegalParentTypes"/> lets at most one
/// ambition stand anywhere above an epic - and any capability of its own
/// project that no ambition drives. <see cref="IssuesController"/>
/// holds the other half of the rule: a reparent that would leave an epic
/// serving a capability of an ambition it no longer hangs beneath is refused;
/// a loose capability hangs beneath nothing, so it never refuses one.
/// A key may write in any column - a link is a statement about the work, as a
/// dependency is, not about what an ambition asks for.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/serves")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueServesController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Replaces the set of capabilities this epic serves. A request that names
    /// the set already there writes nothing, logs nothing and moves no
    /// <c>UpdatedAt</c>, as <see cref="IssueDreamsController"/> does.
    /// </summary>
    [HttpPut]
    public async Task<ActionResult<ServedCapabilityDto[]>> PutServes(string key, IssueServesWriteRequest request, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();
        if (issue.Type != "epic") return BadRequest($"only an epic serves capabilities - {key} is a {issue.Type}");

        var requested = request.CapabilityIds.Distinct().ToList();
        var ambitionId = await AmbitionAboveAsync(db, issue.Id, ct);

        var owners = await db.Capabilities.AsNoTracking()
            .Where(c => requested.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => new { c.IssueId, c.ProjectId }, ct);

        foreach (var id in requested)
        {
            if (!owners.TryGetValue(id, out var row)) return BadRequest($"there is no capability {id}");
            if (row.IssueId is not { } owner)
            {
                // No ambition drives it: an epic of its own project may serve it.
                if (row.ProjectId == issue.ProjectId) continue;

                var projectKey = row.ProjectId is { } pid
                    ? await db.Projects.Where(p => p.Id == pid).Select(p => p.Key).FirstOrDefaultAsync(ct)
                    : null;
                return BadRequest(projectKey is null
                    ? $"capability {id} belongs to no project and no ambition, and {key} is in {issue.Project!.Key}"
                    : $"capability {id} belongs to project {projectKey}, and {key} is in {issue.Project!.Key}");
            }

            if (owner == ambitionId) continue;

            var ownerKey = await IssueProjection.KeyOfAsync(db, owner, ct);
            return BadRequest(ambitionId is null
                ? $"capability {id} belongs to {ownerKey}, and {key} hangs beneath no ambition"
                : $"capability {id} belongs to {ownerKey}, not to {await IssueProjection.KeyOfAsync(db, ambitionId.Value, ct)}, "
                    + $"the ambition {key} hangs beneath");
        }

        // A link the epic cannot see - a loose capability of another project, or the leftover of a
        // moved epic - is neither listed nor counted, so a PUT that names none of them leaves it alone.
        var current = await db.CapabilityLinks
            .Where(l => l.IssueId == issue.Id)
            .Where(VisibleTo(issue.ProjectId))
            .Select(l => l.CapabilityId).ToListAsync(ct);

        if (!current.ToHashSet().SetEquals(requested))
        {
            var toAdd = requested.Except(current).ToList();
            var toRemove = current.Except(requested).ToList();

            if (toRemove.Count > 0)
            {
                var rows = await db.CapabilityLinks
                    .Where(l => l.IssueId == issue.Id && toRemove.Contains(l.CapabilityId))
                    .ToListAsync(ct);
                db.CapabilityLinks.RemoveRange(rows);
            }

            var now = time.GetUtcNow();
            var actor = await caller.ActorNameAsync(ct);

            foreach (var capabilityId in toAdd)
            {
                db.CapabilityLinks.Add(new EfHatchCapabilityLink
                {
                    CapabilityId = capabilityId,
                    IssueId = issue.Id,
                    Actor = actor,
                    At = now,
                });
            }

            issue.Events.Add(Event(
                actor,
                EfHatchIssueEvent.ServesChanged,
                new { from = current.OrderBy(x => x), to = requested.OrderBy(x => x) },
                now));

            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        return await ReadAsync(issue.Id, ct);
    }

    /// <summary>The capabilities this issue serves - any type of issue, and an empty list for one that serves none.</summary>
    [HttpGet]
    public async Task<ActionResult<ServedCapabilityDto[]>> GetServes(string key, CancellationToken ct)
    {
        if (await LoadAsync(key, ct) is not { } issue) return NotFound();

        return await ReadAsync(issue.Id, ct);
    }

    /// <summary>
    /// The id of the ambition an issue hangs beneath, at any depth, or null.
    /// An ambition takes no parent and at most one stands above anything, so
    /// the first one found walking up is the one. Starts at the issue given, so
    /// an ambition answers with itself.
    /// </summary>
    internal static async Task<long?> AmbitionAboveAsync(HatchContext db, long? from, CancellationToken ct)
    {
        var seen = new HashSet<long>();
        var current = from;

        while (current is { } id && seen.Add(id))
        {
            var step = await db.Issues.Where(i => i.Id == id).Select(i => new { i.Type, i.ParentId }).FirstOrDefaultAsync(ct);
            if (step is null) return null;
            if (step.Type == "ambition") return id;
            current = step.ParentId;
        }

        return null;
    }

    /// <summary>
    /// <see cref="AmbitionAboveAsync"/> for many issues at once: one statement a level of the
    /// deepest chain, however many issues start the walk. Every issue asked about has an entry.
    /// </summary>
    internal static async Task<Dictionary<long, long?>> AmbitionsAboveAsync(
        HatchContext db, IReadOnlyCollection<long> from, CancellationToken ct)
    {
        var rows = new Dictionary<long, (string Type, long? ParentId)>();
        var level = from.Distinct().ToList();

        while (level.Count > 0)
        {
            var steps = await db.Issues.Where(i => level.Contains(i.Id))
                .Select(i => new { i.Id, i.Type, i.ParentId })
                .ToListAsync(ct);
            foreach (var step in steps) rows[step.Id] = (step.Type, step.ParentId);

            level = steps
                .Where(s => s.Type != "ambition" && s.ParentId is not null && !rows.ContainsKey(s.ParentId.Value))
                .Select(s => s.ParentId!.Value)
                .Distinct()
                .ToList();
        }

        long? Above(long id)
        {
            var seen = new HashSet<long>();
            long? current = id;

            while (current is { } at && seen.Add(at) && rows.TryGetValue(at, out var row))
            {
                if (row.Type == "ambition") return at;
                current = row.ParentId;
            }

            return null;
        }

        return from.Distinct().ToDictionary(id => id, Above);
    }

    /// <summary>
    /// The links an epic of <paramref name="projectId"/> can see: a capability an
    /// ambition drives, or a loose one of its own project. A loose link from
    /// another project stays hidden, as a deleted ambition's capability's was.
    /// </summary>
    internal static System.Linq.Expressions.Expression<Func<EfHatchCapabilityLink, bool>> VisibleTo(int projectId) =>
        l => l.Capability!.IssueId != null || l.Capability!.ProjectId == projectId;

    private async Task<ServedCapabilityDto[]> ReadAsync(long issueId, CancellationToken ct)
    {
        var projectId = await db.Issues.Where(i => i.Id == issueId).Select(i => i.ProjectId).FirstAsync(ct);

        var rows = await db.CapabilityLinks.AsNoTracking()
            .Where(l => l.IssueId == issueId)
            .Where(VisibleTo(projectId))
            .Select(l => new
            {
                AmbitionProject = l.Capability!.Issue == null ? null : l.Capability.Issue.Project!.Key,
                AmbitionNumber = l.Capability!.Issue == null ? (int?)null : l.Capability.Issue.Number,
                l.CapabilityId,
                l.Capability!.Position,
                l.Capability!.Statement,
                CapabilityProject = l.Capability!.Project == null ? null : l.Capability.Project.Key,
            })
            .ToListAsync(ct);

        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, rows.Select(r => r.CapabilityId), ct);

        // Capabilities an ambition drives first, as before; then the loose ones, by id.
        return rows
            .OrderBy(r => r.AmbitionProject is null ? 1 : 0)
            .ThenBy(r => r.AmbitionProject, StringComparer.Ordinal).ThenBy(r => r.AmbitionNumber).ThenBy(r => r.Position).ThenBy(r => r.CapabilityId)
            .Select(r => new ServedCapabilityDto(
                r.AmbitionProject is null ? null : IssueKey.Format(r.AmbitionProject, r.AmbitionNumber!.Value),
                r.CapabilityId, r.Position, r.Statement,
                newest.TryGetValue(r.CapabilityId, out var verdict) ? verdict.Verdict : EfHatchCapabilityVerdict.NotChecked,
                r.CapabilityProject ?? r.AmbitionProject ?? ""))
            .ToArray();
    }

    private async Task<EfHatchIssue?> LoadAsync(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
    }

    private static EfHatchIssueEvent Event(string actor, string kind, object? payload, DateTimeOffset at) => new()
    {
        Actor = actor,
        Kind = kind,
        Payload = payload is null ? null : JsonSerializer.Serialize(payload),
        At = at,
    };
}
