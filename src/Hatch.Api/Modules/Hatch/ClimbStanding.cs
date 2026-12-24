using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One open climb as read: the area, the row (tracked, so it can be written), its level and what the rule makes of it.</summary>
public sealed record ClimbStandingRow(EfHatchArea Area, EfHatchAreaClimb Climb, int? Level, ClimbJudgement Judgement);

/// <summary>A project's ladder and its open climbs, in the order places are taken.</summary>
public sealed record ClimbStandingRead(LadderDto Ladder, IReadOnlyList<ClimbStandingRow> Climbs);

/// <summary>
/// Reads a project's areas, climbs, capabilities and ladder, and gives <see cref="ClimbVerdict.Judge"/>
/// what it needs. The order is the Readiness page's (<see cref="ReadinessReads.Ordered"/>, over every area
/// of the project) and a level is worked out as <see cref="AreaLevelLedger"/> does.
/// </summary>
public static class ClimbStanding
{
    public static async Task<ClimbStandingRead> ReadAsync(HatchContext db, int projectId, int limit, CancellationToken ct)
    {
        var ladder = LadderWrites.Read(await db.ProjectLadders.AsNoTracking().FirstOrDefaultAsync(l => l.ProjectId == projectId, ct));

        var areas = await db.Areas.AsNoTracking().Where(a => a.ProjectId == projectId).ToListAsync(ct);
        var areaIds = areas.Select(a => a.Id).ToList();

        var climbs = await db.AreaClimbs.Where(c => c.ProjectId == projectId && c.EndedAt == null).ToListAsync(ct);
        var climbIds = climbs.Select(c => c.Id).ToList();
        var filed = (await db.AreaClimbIssues.AsNoTracking()
                .Where(i => climbIds.Contains(i.ClimbId))
                .Select(i => i.ClimbId)
                .ToListAsync(ct))
            .ToHashSet();

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && areaIds.Contains(c.AreaId.Value) && c.Level != null)
            .Select(c => new { c.Id, AreaId = c.AreaId!.Value, Level = c.Level!.Value, c.PlacedByKey })
            .ToListAsync(ct);
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);
        var owned = capabilities.ToLookup(c => c.AreaId);
        var headings = areas.Where(a => a.ParentId is not null).Select(a => a.ParentId!.Value).ToHashSet();

        int? LevelOf(EfHatchArea area) => AreaLevel.OfAreaDrafts(
            owned[area.Id].Select(c => (c.Level, Holds: newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds, Draft: c.PlacedByKey)).ToList(),
            headings.Contains(area.Id));

        var climbOf = climbs.ToDictionary(c => c.AreaId);
        var ordered = ReadinessReads.Ordered(areas).Where(a => climbOf.ContainsKey(a.Id)).ToList();
        var levels = ordered.ToDictionary(a => a.Id, LevelOf);

        var judgements = ClimbVerdict.Judge(
            ladder,
            ordered.Select(a => new ClimbArea(
                a.Id, levels[a.Id], a.GoalLevel,
                new ClimbOpen(climbOf[a.Id].PlacedAt is not null, filed.Contains(climbOf[a.Id].Id)))).ToList(),
            limit);

        var byArea = judgements.ToDictionary(j => j.AreaId);

        return new ClimbStandingRead(
            ladder,
            ordered.Select(a => new ClimbStandingRow(a, climbOf[a.Id], levels[a.Id], byArea[a.Id])).ToList());
    }
}
