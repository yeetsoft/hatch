using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Dreams: a line somebody wanted said, leaning toward a project or loose.
/// No page reads this yet - see HA-1723.
/// </summary>
[ApiController]
[Route("api/dreams")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class DreamsController(HatchContext db, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    private const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    [HttpGet]
    public async Task<ActionResult<DreamsPageDto>> GetDreams(
        [FromQuery] string? q,
        [FromQuery] List<int>? projectId,
        [FromQuery] int limit = DefaultLimit,
        [FromQuery] int offset = 0,
        [FromQuery] string? issueKey = null,
        [FromQuery] bool loose = false,
        [FromQuery] bool includeNoProject = false,
        [FromQuery] string? remandedFromKey = null,
        CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxLimit)
            return BadRequest($"a limit is between 1 and {MaxLimit} - not {limit}");

        if (offset < 0)
            return BadRequest($"an offset is not negative - not {offset}");

        var query = db.Dreams.AsNoTracking().AsQueryable();

        var projectIds = (projectId ?? []).Distinct().ToList();
        if (projectIds.Count > 0)
            query = includeNoProject
                ? query.Where(d => d.ProjectId == null || projectIds.Contains(d.ProjectId.Value))
                : query.Where(d => d.ProjectId != null && projectIds.Contains(d.ProjectId.Value));

        if (issueKey is not null)
        {
            if (!IssueKey.TryParse(issueKey, out var issueProjectKey, out var number))
                return BadRequest($"\"{issueKey}\" is not an issue key");

            var issueId = await db.Issues.WithKey(issueProjectKey, number).Select(i => i.Id).FirstOrDefaultAsync(ct);
            query = issueId == 0
                ? query.Where(d => false)
                : query.Where(d => db.DreamThreads.Any(t => t.DreamId == d.Id && t.IssueId == issueId));
        }

        if (remandedFromKey is not null)
        {
            if (!IssueKey.TryParse(remandedFromKey, out var remandProjectKey, out var remandNumber))
                return BadRequest($"\"{remandedFromKey}\" is not an issue key");

            var remandIssueId = await db.Issues.WithKey(remandProjectKey, remandNumber).Select(i => i.Id).FirstOrDefaultAsync(ct);
            query = remandIssueId == 0
                ? query.Where(d => false)
                : query.Where(d => db.DreamRemands.Any(r => r.DreamId == d.Id && r.IssueId == remandIssueId));
        }

        if (loose) query = query.Where(d => !db.DreamThreads.Any(t => t.DreamId == d.Id));

        var tsquery = SearchQuery.ToTsQuery(q, anyWord: true);

        if (tsquery is not null)
        {
            query = query.Where(d => d.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)));
        }

        var total = await query.CountAsync(ct);

        var ordered = tsquery is not null
            ? query.OrderByDescending(d => d.Search!.SearchVector.Rank(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                .ThenByDescending(d => d.CreatedAt)
                .ThenByDescending(d => d.Id)
            : query.OrderByDescending(d => d.CreatedAt)
                .ThenByDescending(d => d.Id);

        var page = await ordered.Skip(offset).Take(limit)
            .Select(d => new
            {
                d.Id, d.Body, d.Author, d.Source,
                d.ProjectId, ProjectKey = d.Project == null ? null : d.Project.Key, d.CreatedAt, d.UpdatedAt,
            })
            .ToListAsync(ct);

        var pageIds = page.Select(d => d.Id).ToList();
        var lookup = await WovenIntoAsync(db, pageIds, ct);
        var remands = await RemandedFromAsync(db, pageIds, ct);

        var rows = page
            .Select(d => new DreamDto(
                d.Id, d.Body, d.Author, d.Source,
                d.ProjectId, d.ProjectKey, d.CreatedAt, d.UpdatedAt,
                lookup.GetValueOrDefault(d.Id, []),
                remands.GetValueOrDefault(d.Id, [])))
            .ToList();

        return new DreamsPageDto(rows, total);
    }

    /// <summary>
    /// Batches the issues that drew on each of a page of dreams in one query,
    /// rather than one lookup per row.
    /// </summary>
    internal static async Task<Dictionary<long, string[]>> WovenIntoAsync(
        HatchContext db, IReadOnlyList<long> dreamIds, CancellationToken ct)
    {
        var rows = await db.DreamThreads.AsNoTracking()
            .Where(t => dreamIds.Contains(t.DreamId))
            .Select(t => new { t.DreamId, ProjectKey = t.Issue!.Project!.Key, Number = t.Issue.Number })
            .ToListAsync(ct);

        return rows.GroupBy(r => r.DreamId).ToDictionary(
            g => g.Key,
            g => g.OrderBy(r => r.ProjectKey, StringComparer.Ordinal).ThenBy(r => r.Number)
                .Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToArray());
    }

    /// <summary>
    /// The same batch for the issues each dream was remanded from, the root
    /// first and the rest by project key and number.
    /// </summary>
    internal static async Task<Dictionary<long, string[]>> RemandedFromAsync(
        HatchContext db, IReadOnlyList<long> dreamIds, CancellationToken ct)
    {
        var rows = await db.DreamRemands.AsNoTracking()
            .Where(r => dreamIds.Contains(r.DreamId))
            .Select(r => new { r.DreamId, r.Root, ProjectKey = r.Issue!.Project!.Key, Number = r.Issue.Number })
            .ToListAsync(ct);

        return rows.GroupBy(r => r.DreamId).ToDictionary(
            g => g.Key,
            g => g.OrderByDescending(r => r.Root).ThenBy(r => r.ProjectKey, StringComparer.Ordinal).ThenBy(r => r.Number)
                .Select(r => IssueKey.Format(r.ProjectKey, r.Number)).ToArray());
    }

    [HttpPost]
    public async Task<ActionResult<DreamDto>> AddDream(DreamCreateRequest request, CancellationToken ct)
    {
        var body = request.Body?.Trim();
        if (string.IsNullOrEmpty(body)) return BadRequest("a dream needs some words");
        if (body.Length > EfHatchComment.MaxBodyLength)
            return BadRequest($"a dream is at most {EfHatchComment.MaxBodyLength} characters");

        var source = request.Source?.Trim();
        if (source is { Length: 0 }) source = null;
        if (source is { Length: > 500 }) return BadRequest("a dream's source is at most 500 characters");

        string? projectKey = null;
        if (request.ProjectId is { } id)
        {
            projectKey = await db.Projects.Where(p => p.Id == id).Select(p => p.Key).FirstOrDefaultAsync(ct);
            if (projectKey is null) return NotFound($"there is no project {id}");
        }

        var now = time.GetUtcNow();
        var dream = new EfHatchDream
        {
            Body = body,
            Author = await caller.ActorNameAsync(ct),
            Source = source,
            ProjectId = request.ProjectId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Dreams.Add(dream);
        await db.SaveChangesAsync(ct);

        var dto = new DreamDto(dream.Id, dream.Body, dream.Author, dream.Source, dream.ProjectId, projectKey, dream.CreatedAt, dream.UpdatedAt, WovenInto: [], RemandedFrom: []);
        return Created($"/api/dreams/{dream.Id}", dto);
    }

    [HttpPatch("{id:long}")]
    public async Task<ActionResult<DreamDto>> EditDream(long id, [FromBody] JsonElement request, CancellationToken ct)
    {
        var dream = await db.Dreams.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dream is null) return NotFound();

        var changed = false;

        if (request.TryGetProperty("body", out var bodyProp))
        {
            if (bodyProp.ValueKind != JsonValueKind.String) return BadRequest("a dream needs some words");

            var body = bodyProp.GetString()?.Trim();
            if (string.IsNullOrEmpty(body)) return BadRequest("a dream needs some words");
            if (body.Length > EfHatchComment.MaxBodyLength)
                return BadRequest($"a dream is at most {EfHatchComment.MaxBodyLength} characters");

            if (body != dream.Body)
            {
                dream.Body = body;
                changed = true;
            }
        }

        if (request.TryGetProperty("source", out var sourceProp))
        {
            string? source;
            if (sourceProp.ValueKind == JsonValueKind.Null)
            {
                source = null;
            }
            else if (sourceProp.ValueKind == JsonValueKind.String)
            {
                source = sourceProp.GetString()?.Trim();
                if (source is { Length: 0 }) source = null;
                if (source is { Length: > 500 }) return BadRequest("a dream's source is at most 500 characters");
            }
            else
            {
                return BadRequest("a dream's source is a string or null");
            }

            if (source != dream.Source)
            {
                dream.Source = source;
                changed = true;
            }
        }

        if (request.TryGetProperty("projectId", out var projectIdProp))
        {
            int? projectId;
            if (projectIdProp.ValueKind == JsonValueKind.Null)
            {
                projectId = null;
            }
            else if (projectIdProp.ValueKind == JsonValueKind.Number)
            {
                projectId = projectIdProp.GetInt32();
                if (!await db.Projects.AnyAsync(p => p.Id == projectId, ct))
                    return NotFound($"there is no project {projectId}");
            }
            else
            {
                return BadRequest("a dream's projectId is a number or null");
            }

            if (projectId != dream.ProjectId)
            {
                dream.ProjectId = projectId;
                changed = true;
            }
        }

        if (changed)
        {
            dream.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        var projectKey = dream.ProjectId is { } finalProjectId
            ? await db.Projects.Where(p => p.Id == finalProjectId).Select(p => p.Key).FirstOrDefaultAsync(ct)
            : null;

        var wovenInto = (await WovenIntoAsync(db, [dream.Id], ct)).GetValueOrDefault(dream.Id, []);
        var remandedFrom = (await RemandedFromAsync(db, [dream.Id], ct)).GetValueOrDefault(dream.Id, []);

        return new DreamDto(dream.Id, dream.Body, dream.Author, dream.Source, dream.ProjectId, projectKey, dream.CreatedAt, dream.UpdatedAt, wovenInto, remandedFrom);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> DeleteDream(long id, CancellationToken ct)
    {
        var dream = await db.Dreams.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dream is null) return NotFound();

        db.Dreams.Remove(dream);
        await db.SaveChangesAsync(ct);

        return NoContent();
    }
}
