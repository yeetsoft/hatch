using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a session handed a shaping needs to know, in one read: the area it drafts for, the
/// level the drafts start above, every capability the area holds, what each level above asks
/// for, how the area is doing and what has happened to the area lately.
/// </summary>
/// <remarks>
/// A read and nothing else - it writes no row and no event. A key may call it, since the
/// session on the shaping's row is the one that wants it, and so may a person. The area is the
/// one the shaping's row in <c>AreaShapings</c> names. An issue that is not a shaping, and a
/// shaping with no row, each get <c>400</c> with a sentence.
/// </remarks>
[ApiController]
[Route("api/issues/{key}/shaping")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class IssueShapingController(HatchContext db) : ControllerBase
{
    /// <summary>How many of the area's events the read answers.</summary>
    public const int Events = 50;

    [HttpGet]
    public async Task<ActionResult<ShapingDto>> GetShaping(string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return NotFound();

        var issue = await db.Issues.AsNoTracking().Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null) return NotFound();

        if (issue.Type != "shaping") return BadRequest($"{key} is not a shaping");

        // Within the issue's own project, so a shaping moved elsewhere names no area of another one.
        var area = await db.AreaShapings.AsNoTracking()
            .Where(s => s.IssueId == issue.Id && s.ProjectId == issue.ProjectId)
            .OrderByDescending(s => s.Id)
            .Select(s => s.Area)
            .FirstOrDefaultAsync(ct);
        if (area is null) return BadRequest($"{key} names no area - it was filed by hand, or its area has been removed");

        var parentName = area.ParentId is { } parentId
            ? await db.Areas.AsNoTracking().Where(a => a.Id == parentId).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;

        var level = await AreaWrites.StandingAsync(db, area.Id, ct);
        var from = Math.Max(area.GoalLevel ?? 0, level ?? 0);

        var rows = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId == area.Id && c.Level != null)
            .OrderBy(c => c.Level).ThenBy(c => c.Id)
            .ToListAsync(ct);
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, rows.Select(c => c.Id), ct);

        var capabilities = rows.Select(c =>
        {
            var verdict = newest.GetValueOrDefault(c.Id);
            return new ShapingCapabilityDto(
                c.Id, c.Level!.Value, CapabilityShortName.Of(c.Name, c.Statement), c.Statement, c.HowToTell,
                verdict?.Verdict ?? EfHatchCapabilityVerdict.NotChecked,
                verdict is null ? null : CapabilityWrites.MapVerdict(verdict),
                c.PlacedByKey, c.CreatedBy, c.CreatedAt, c.UpdatedAt);
        }).ToList();

        // The one place the figures are worked out; an area with none has no entry, so its list is empty.
        var numbers = await AreaNumberReads.LatestAsync(db, [area.ProjectId], [area.Id], ct);

        var ladder = LadderWrites.Read(
            await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == area.ProjectId, ct));

        var levels = ReadinessScale.Levels
            .Where(l => l.Level > from)
            .Select(l => new ShapingLevelDto(l.Level, l.Name, l.Meaning, l.Proof, Says(ladder, l.Level)))
            .ToList();

        return new ShapingDto(
            new ShapingAreaDto(
                area.Id, area.ProjectId, area.Name, parentName, area.Summary, area.Note, level, area.GoalLevel, area.GoalBy),
            from,
            capabilities,
            levels,
            await AreaWrites.EventsAsync(db, area.Id, Events, ct),
            numbers[area.Id].ToList());
    }

    /// <summary>The ladder's words for a level, or null where it says none of the four a shaping reads.</summary>
    private static ShapingLadderLevelDto? Says(LadderDto ladder, int level) =>
        ladder.Levels.TryGetValue(level.ToString(System.Globalization.CultureInfo.InvariantCulture), out var said)
        && (said.Name is not null || said.Meaning is not null || said.Brief is not null || said.Capabilities is not null)
            ? new ShapingLadderLevelDto(said.Name, said.Meaning, said.Brief, said.Capabilities)
            : null;
}
