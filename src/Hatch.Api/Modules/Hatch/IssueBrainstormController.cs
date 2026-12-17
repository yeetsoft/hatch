using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a session handed a brainstorm needs to know, in one read: what to ask
/// for, how many ideas, what it has filed so far, where to file them, what the
/// project already has open, and what a person decided about the last few
/// batches.
/// </summary>
/// <remarks>
/// A read and nothing else - it writes no row and no event. A key may call it,
/// since the session on the brainstorm's row is the one that wants it, and so
/// may a person. Any issue that is not a brainstorm gets <c>400</c> with a
/// sentence, so a session pointed at the wrong ticket is told so rather than
/// handed an empty brief.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/brainstorm")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueBrainstormController(HatchContext db) : ControllerBase
{
    /// <summary>How many earlier brainstorms' decisions the read carries.</summary>
    public const int EarlierBrainstorms = 3;

    [HttpGet]
    public async Task<ActionResult<BrainstormDto>> GetBrainstorm(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.AsNoTracking().Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (issue.Type != "brainstorm") return BadRequest($"{key} is not a brainstorm");

        var project = issue.Project!;
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync(ct);
        var names = statuses.ToDictionary(s => s.Id, s => s.Name);
        var deferred = statuses.Where(s => s.IsDeferred).Select(s => s.Id).ToHashSet();
        var terminal = statuses.Where(s => s.IsTerminal).Select(s => s.Id).ToHashSet();

        string KeyOf(int n) => IssueKey.Format(project.Key, n);

        var asked = await AskedAsync(issue, project.FeedBatchSize, ct);

        var filed = await db.Issues.AsNoTracking()
            .Where(i => i.FiledFromId == issue.Id && i.Project!.Kind == ProjectKinds.Board)
            .OrderBy(i => i.Project!.Key).ThenBy(i => i.Number)
            .Select(i => new { ProjectKey = i.Project!.Key, i.Number })
            .ToListAsync(ct);

        var fileInto = Columns.Board(statuses).FirstOrDefault(s => !s.IsTerminal);

        var openEpics = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "epic" && i.ParentId == null)
            .OrderBy(i => i.Number)
            .Select(i => new { i.Number, i.Title, i.StatusId })
            .ToListAsync(ct);

        var earlier = await db.Issues.AsNoTracking()
            .Where(i => i.ProjectId == project.Id && i.Type == "brainstorm" && i.Number < issue.Number)
            .OrderByDescending(i => i.Number)
            .Take(EarlierBrainstorms)
            .Select(i => new { i.Id, i.Number })
            .ToListAsync(ct);

        var earlierIds = earlier.Select(e => e.Id).ToList();

        // One query for every earlier brainstorm's epics, one for their comments: never a query to an epic.
        var epics = earlierIds.Count == 0
            ? []
            : await db.Issues.AsNoTracking()
                .Where(i => i.FiledFromId != null && earlierIds.Contains(i.FiledFromId!.Value)
                            && i.Type == "epic" && i.ParentId == null)
                .OrderBy(i => i.Number)
                .Select(i => new { i.Id, FiledFromId = i.FiledFromId!.Value, i.Number, i.Title, i.StatusId, i.PreApproval, i.Design })
                .ToListAsync(ct);

        var epicIds = epics.Select(e => e.Id).ToList();

        var comments = epicIds.Count == 0
            ? []
            : await db.Comments.AsNoTracking()
                .Where(c => epicIds.Contains(c.IssueId) && c.AuthorKind == ActorKind.Person && c.Kind == EfHatchComment.Note)
                .OrderByDescending(c => c.Id)
                .Select(c => new { c.IssueId, c.Body })
                .ToListAsync(ct);

        // Newest first, so the first of each issue is the one wanted.
        var latest = comments.GroupBy(c => c.IssueId).ToDictionary(g => g.Key, g => g.First().Body);

        var decisions = earlier
            .Select(e => new BrainstormDecisionDto(
                KeyOf(e.Number),
                epics.Where(p => p.FiledFromId == e.Id)
                    .Select(p => new BrainstormDecisionEpicDto(
                        KeyOf(p.Number),
                        p.Title,
                        names.GetValueOrDefault(p.StatusId, ""),
                        p.PreApproval == PreApprovalLevels.PreApproved,
                        p.Design,
                        deferred.Contains(p.StatusId),
                        latest.GetValueOrDefault(p.Id)))
                    .ToList()))
            .ToList();

        return new BrainstormDto(
            project.FeedBrief,
            asked,
            filed.Select(f => IssueKey.Format(f.ProjectKey, f.Number)).ToList(),
            fileInto is null ? null : new BrainstormColumnDto(fileInto.Id, fileInto.Name),
            openEpics
                .Where(e => !deferred.Contains(e.StatusId) && !terminal.Contains(e.StatusId))
                .Select(e => new BrainstormEpicDto(KeyOf(e.Number), e.Title, names.GetValueOrDefault(e.StatusId, "")))
                .ToList(),
            decisions);
    }

    /// <summary>
    /// The number of ideas this brainstorm was filed to ask for: the <c>asked</c>
    /// integer on its <c>created</c> event, or the project's batch size where
    /// the event names none - a brainstorm a person filed by hand has no such
    /// number. Read defensively: a payload that is absent, is not an object, or
    /// carries something other than a positive whole number means the batch size.
    /// </summary>
    private async Task<int> AskedAsync(EfHatchIssue issue, int batchSize, CancellationToken ct)
    {
        var payload = await db.IssueEvents.AsNoTracking()
            .Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.Created)
            .OrderBy(e => e.Id)
            .Select(e => e.Payload)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(payload)) return batchSize;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("asked", out var asked)
                && asked.ValueKind == JsonValueKind.Number
                && asked.TryGetInt32(out var n) && n > 0)
                return n;
        }
        catch (JsonException)
        {
        }

        return batchSize;
    }
}
