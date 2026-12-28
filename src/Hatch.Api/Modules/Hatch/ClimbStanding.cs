using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One open climb as read: the area, the row (tracked, so it can be written), its level, what the rule makes of it and
/// <see cref="OpenKeys"/>, the key of each filed issue that is still open, by the level it was filed for.
/// </summary>
public sealed record ClimbStandingRow(
    EfHatchArea Area, EfHatchAreaClimb Climb, int? Level, ClimbJudgement Judgement, IReadOnlyDictionary<int, string> OpenKeys);

/// <summary>
/// A project's ladder, the playbook row that says where its epics start (null where none does), and its open climbs,
/// in the order places are taken. <see cref="AreasClimbingAtOnce"/> is the project's limit and <see cref="AreasClimbing"/>
/// how many of its areas are climbing now, which may be over the limit.
/// </summary>
public sealed record ClimbStandingRead(
    LadderDto Ladder, EfHatchPlaybook? EpicRow, IReadOnlyList<ClimbStandingRow> Climbs, int AreasClimbingAtOnce, int AreasClimbing);

/// <summary>
/// Reads projects' areas, climbs, filed issues, capabilities, ladders and epic rows, and gives <see cref="ClimbVerdict.Judge"/>
/// what it needs. The order is the Readiness page's (<see cref="ReadinessReads.Ordered"/>, over every area
/// of a project) and a level is worked out as <see cref="AreaLevelLedger"/> does.
/// </summary>
public static class ClimbStanding
{
    /// <summary>
    /// A read for each project given, by id. Each table is asked once for all of them, apart from the playbooks, which
    /// are read for each project that has an open climb.
    /// </summary>
    public static async Task<IReadOnlyDictionary<int, ClimbStandingRead>> ReadAsync(
        HatchContext db, IReadOnlyList<int> projectIds, CancellationToken ct)
    {
        if (projectIds.Count == 0) return new Dictionary<int, ClimbStandingRead>();

        var ladders = (await db.ProjectLadders.AsNoTracking().Where(l => projectIds.Contains(l.ProjectId)).ToListAsync(ct))
            .ToDictionary(l => l.ProjectId);

        var areas = await db.Areas.AsNoTracking().Where(a => projectIds.Contains(a.ProjectId)).ToListAsync(ct);
        var areaIds = areas.Select(a => a.Id).ToList();

        var climbs = await db.AreaClimbs.Where(c => projectIds.Contains(c.ProjectId) && c.EndedAt == null).ToListAsync(ct);
        var climbIds = climbs.Select(c => c.Id).ToList();
        var filed = await db.AreaClimbIssues.AsNoTracking()
            .Where(i => climbIds.Contains(i.ClimbId))
            .Select(i => new { i.ClimbId, i.IssueId, i.Level })
            .ToListAsync(ct);
        var filedIds = filed.Select(f => f.IssueId).ToList();
        var openKeys = (await db.Issues.AsNoTracking()
                .Where(i => filedIds.Contains(i.Id) && db.Statuses.Any(s => s.Id == i.StatusId && !s.IsTerminal && !s.IsDeferred))
                .Select(i => new { i.Id, ProjectKey = i.Project!.Key, i.Number })
                .ToListAsync(ct))
            .ToDictionary(i => i.Id, i => IssueKey.Format(i.ProjectKey, i.Number));
        var filedOf = filed.ToLookup(f => f.ClimbId);

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && areaIds.Contains(c.AreaId.Value) && c.Level != null)
            .Select(c => new { c.Id, AreaId = c.AreaId!.Value, Level = c.Level!.Value, c.PlacedByKey })
            .ToListAsync(ct);
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);
        var owned = capabilities.ToLookup(c => c.AreaId);
        var headings = areas.Where(a => a.ParentId is not null).Select(a => a.ParentId!.Value).ToHashSet();

        bool Holds(long id) => newest.GetValueOrDefault(id)?.Verdict == EfHatchCapabilityVerdict.Holds;

        int? LevelOf(EfHatchArea area) => AreaLevel.OfAreaDrafts(
            owned[area.Id].Select(c => (c.Level, Holds: Holds(c.Id), Draft: c.PlacedByKey)).ToList(),
            headings.Contains(area.Id));

        // With its repositories: a repo-sourced project's epic row is its file's.
        var projects = await db.Projects.AsNoTracking()
            .Include(p => p.Repositories)
            .Where(p => projectIds.Contains(p.Id))
            .ToListAsync(ct);

        var climbOf = climbs.ToDictionary(c => c.AreaId);
        var reads = new Dictionary<int, ClimbStandingRead>();

        foreach (var project in projects)
        {
            var ladder = LadderWrites.Read(ladders.GetValueOrDefault(project.Id));
            var ordered = ReadinessReads.Ordered(areas.Where(a => a.ProjectId == project.Id)).Where(a => climbOf.ContainsKey(a.Id)).ToList();

            if (ordered.Count == 0)
            {
                reads[project.Id] = new ClimbStandingRead(ladder, null, [], project.AreasClimbingAtOnce, 0);
                continue;
            }

            var levels = ordered.ToDictionary(a => a.Id, LevelOf);
            var epicRow = Dispatch.MatchWeave(await Dispatch.PlaybooksForLadderAsync(db, project, ct), project.Id);

            var judgements = ClimbVerdict.Judge(
                ladder,
                ordered.Select(a => new ClimbArea(
                    a.Id, levels[a.Id], a.GoalLevel,
                    owned[a.Id].Where(c => ReadinessScale.IsWritable(c.Level))
                        .Select(c => new ClimbCapability(c.Level, Holds(c.Id)))
                        .ToList(),
                    new ClimbOpen(
                        climbOf[a.Id].PlacedAt is not null,
                        filedOf[climbOf[a.Id].Id].Select(f => new ClimbFiled(f.Level, openKeys.ContainsKey(f.IssueId))).ToList()))).ToList(),
                project.AreasClimbingAtOnce,
                epicRow is not null);

            var byArea = judgements.ToDictionary(j => j.AreaId);

            reads[project.Id] = new ClimbStandingRead(
                ladder,
                epicRow,
                ordered.Select(a => new ClimbStandingRow(
                    a, climbOf[a.Id], levels[a.Id], byArea[a.Id],
                    filedOf[climbOf[a.Id].Id]
                        .Where(f => openKeys.ContainsKey(f.IssueId))
                        .ToDictionary(f => f.Level, f => openKeys[f.IssueId]))).ToList(),
                project.AreasClimbingAtOnce,
                judgements.Count(j => j.End is null && j.Waiting is null));
        }

        return reads;
    }
}
