using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Pitches: an idea put to a project for a yes or a no, before it is an issue.
/// A person or a key files one; anybody who can see the project reads it. The
/// verdict is its own route - see docs/hatch.md, "Pitch".
/// </summary>
[ApiController]
[Route("api/pitches")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PitchesController(HatchContext db, ICallerIdentity caller, IProjectAccess access, TimeProvider time) : ControllerBase
{
    private const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>
    /// Waiting pitches first, oldest first, so the longest-waiting is at the top;
    /// then the decided ones, the most recently decided first. <c>UpdatedAt</c>
    /// is the time of the decision, so a verdict must set it.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<PitchesPageDto>> GetPitches(
        [FromQuery] List<int>? projectId,
        [FromQuery] string? state,
        [FromQuery] string? sourceKind,
        [FromQuery] string? source,
        [FromQuery] int limit = DefaultLimit,
        [FromQuery] int offset = 0,
        CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxLimit)
            return BadRequest($"a limit is between 1 and {MaxLimit} - not {limit}");

        if (offset < 0)
            return BadRequest($"an offset is not negative - not {offset}");

        if (state is not null && !PitchStates.All.Contains(state))
            return BadRequest($"a state is one of {string.Join(", ", PitchStates.All)} - not \"{state}\"");

        if (sourceKind is not null && !PitchSourceKinds.All.Contains(sourceKind))
            return BadRequest($"a source kind is one of {string.Join(", ", PitchSourceKinds.All)} - not \"{sourceKind}\"");

        var query = db.Pitches.AsNoTracking().AsQueryable();

        var projectIds = (projectId ?? []).Distinct().ToList();
        if (projectIds.Count > 0) query = query.Where(p => projectIds.Contains(p.ProjectId));
        if (state is not null) query = query.Where(p => p.State == state);
        if (sourceKind is not null) query = query.Where(p => p.SourceKind == sourceKind);
        if (source is not null) query = query.Where(p => p.Source == source);

        var total = await query.CountAsync(ct);

        var rows = await query
            .OrderBy(p => p.State == PitchStates.Waiting ? 0 : 1)
            .ThenBy(p => p.State == PitchStates.Waiting ? p.CreatedAt : (DateTimeOffset?)null)
            .ThenByDescending(p => p.State == PitchStates.Waiting ? (DateTimeOffset?)null : p.UpdatedAt)
            .ThenBy(p => p.Id)
            .Skip(offset).Take(limit)
            .Select(p => new
            {
                p.Id, p.ProjectId, ProjectKey = p.Project!.Key, p.Title, p.Body,
                p.SourceKind, p.Source, p.FiledBy, p.FiledByKey, p.State,
                IssueProjectKey = p.Issue == null ? null : p.Issue.Project!.Key,
                IssueNumber = p.Issue == null ? 0 : p.Issue.Number,
                p.CreatedAt, p.UpdatedAt,
            })
            .ToListAsync(ct);

        var pitches = rows
            .Select(r => new PitchDto(
                r.Id, r.ProjectId, r.ProjectKey, r.Title, r.Body,
                r.SourceKind, r.Source, r.FiledBy, r.FiledByKey, r.State,
                r.IssueProjectKey is null ? null : IssueKey.Format(r.IssueProjectKey, r.IssueNumber),
                r.CreatedAt, r.UpdatedAt))
            .ToList();

        return new PitchesPageDto(pitches, total);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<PitchDto>> GetPitch(long id, CancellationToken ct) =>
        await ReadAsync(db, access, id, ct) is { } pitch ? pitch : NotFound();

    /// <summary>
    /// One pitch with its verdicts, newest first, or null where there is none
    /// the caller can see. Shared with <see cref="PitchVerdictsController"/>,
    /// which answers with the pitch as it now stands.
    /// </summary>
    internal static async Task<PitchDto?> ReadAsync(HatchContext db, IProjectAccess access, long id, CancellationToken ct)
    {
        var row = await db.Pitches.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.ProjectId, ProjectKey = p.Project!.Key, p.Title, p.Body,
                p.SourceKind, p.Source, p.FiledBy, p.FiledByKey, p.State,
                IssueProjectKey = p.Issue == null ? null : p.Issue.Project!.Key,
                IssueNumber = p.Issue == null ? 0 : p.Issue.Number,
                p.CreatedAt, p.UpdatedAt,
            })
            .FirstOrDefaultAsync(ct);

        if (row is null) return null;

        var verdicts = await db.PitchVerdicts.AsNoTracking()
            .Where(v => v.PitchId == id)
            .OrderByDescending(v => v.At).ThenByDescending(v => v.Id)
            .Select(v => new PitchVerdictDto(v.Id, v.Actor, v.ByKey, v.Call, v.Reason, v.At))
            .ToListAsync(ct);

        var canFile = await access.CanApproveAsync(row.ProjectId, ct);

        return new PitchDto(
            row.Id, row.ProjectId, row.ProjectKey, row.Title, row.Body,
            row.SourceKind, row.Source, row.FiledBy, row.FiledByKey, row.State,
            row.IssueProjectKey is null ? null : IssueKey.Format(row.IssueProjectKey, row.IssueNumber),
            row.CreatedAt, row.UpdatedAt, verdicts, canFile);
    }

    [HttpPost]
    public async Task<ActionResult<PitchDto>> AddPitch(PitchCreateRequest request, CancellationToken ct)
    {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title)) return BadRequest("a pitch needs a title");
        if (title.Length > EfHatchIssue.MaxTitleLength)
            return BadRequest($"a pitch's title is at most {EfHatchIssue.MaxTitleLength} characters");

        var body = request.Body?.Trim();
        if (string.IsNullOrEmpty(body)) return BadRequest("a pitch needs a body");
        if (body.Length > EfHatchIssue.MaxSpecificationLength)
            return BadRequest($"a pitch's body is at most {EfHatchIssue.MaxSpecificationLength} characters");

        if (request.ProjectId is not { } projectId) return BadRequest("a pitch needs a project");

        // The query filter hides a project the caller cannot see, so a hidden
        // project and a missing one answer alike and nothing leaks.
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId && p.Kind == ProjectKinds.Board)
            .Select(p => new { p.Id, p.Key })
            .FirstOrDefaultAsync(ct);
        if (project is null) return NotFound($"there is no project {projectId}");

        string sourceKind, source, filedBy;
        bool filedByKey;

        filedBy = await caller.ActorNameAsync(ct);
        filedByKey = await caller.IsProgramAsync(ct);

        if (request.BrainstormKey is { } brainstormKey)
        {
            if (!IssueKey.TryParse(brainstormKey, out var issueProjectKey, out var number))
                return BadRequest($"\"{brainstormKey}\" is not an issue key");

            var issue = await db.Issues.AsNoTracking()
                .WithKey(issueProjectKey, number)
                .Select(i => new { i.ProjectId, i.Type })
                .FirstOrDefaultAsync(ct);

            var formatted = IssueKey.Format(issueProjectKey, number);
            if (issue is null) return BadRequest($"there is no issue {formatted}");
            if (issue.ProjectId != project.Id)
                return BadRequest($"{formatted} is in another project, not {project.Key}");
            if (issue.Type != "brainstorm")
                return BadRequest($"{formatted} is {(issue.Type is ['a' or 'e' or 'i' or 'o' or 'u', ..] ? "an" : "a")} {issue.Type}, not a brainstorm");

            sourceKind = PitchSourceKinds.Brainstorm;
            source = formatted;
        }
        else
        {
            sourceKind = filedByKey ? PitchSourceKinds.Key : PitchSourceKinds.Person;
            source = filedBy;
        }

        var now = time.GetUtcNow();
        var pitch = new EfHatchPitch
        {
            ProjectId = project.Id,
            Title = title,
            Body = body,
            SourceKind = sourceKind,
            Source = source,
            FiledBy = filedBy,
            FiledByKey = filedByKey,
            State = PitchStates.Waiting,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Pitches.Add(pitch);
        await db.SaveChangesAsync(ct);

        var dto = new PitchDto(
            pitch.Id, project.Id, project.Key, pitch.Title, pitch.Body,
            pitch.SourceKind, pitch.Source, pitch.FiledBy, pitch.FiledByKey, pitch.State,
            null, pitch.CreatedAt, pitch.UpdatedAt);

        return Created($"/api/pitches/{pitch.Id}", dto);
    }
}
