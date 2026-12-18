using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where each area of a caller's projects stands on the readiness scale. Evidence only: every
/// level is worked out from the capabilities' newest verdicts by <see cref="AreaLevel"/> and
/// stored nowhere, so a verdict that turns a capability away lowers its area on the next read.
/// </summary>
/// <remarks>
/// A fixed number of statements however many areas and capabilities there are: the projects, their
/// areas, the capabilities placed in them, the newest verdicts, when each capability that does not hold
/// stopped holding, the epics serving them, and the columns. Scope is carried by the query filters
/// on each table, so none is applied here. A capability is read in the <em>area's</em> project: its
/// own project column is null on a row an older build wrote.
/// </remarks>
internal static class ReadinessReads
{
    /// <summary>
    /// The read for the projects in scope, or the one named. The caller has already checked that a
    /// named project is one it can see.
    /// </summary>
    internal static async Task<ReadinessDto> ReadAsync(HatchContext db, TimeProvider time, int? projectId, CancellationToken ct)
    {
        var readAt = time.GetUtcNow();

        var projects = await db.Projects.AsNoTracking().BoardsOnly()
            .Where(p => projectId == null || p.Id == projectId)
            .OrderBy(p => p.Key)
            .Select(p => new { p.Id, p.Key, p.Name })
            .ToListAsync(ct);
        var projectIds = projects.Select(p => p.Id).ToList();

        var areas = await db.Areas.AsNoTracking().Where(a => projectIds.Contains(a.ProjectId)).ToListAsync(ct);

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && c.Level != null && projectIds.Contains(c.Area!.ProjectId))
            .Select(c => new
            {
                c.Id,
                AreaId = c.AreaId!.Value,
                Level = c.Level!.Value,
                c.Name,
                c.Statement,
                c.HowToTell,
                AmbitionProjectKey = c.Issue!.Project!.Key,
                AmbitionNumber = (int?)c.Issue!.Number,
                AmbitionTitle = c.Issue!.Title,
            })
            .ToListAsync(ct);
        capabilities = capabilities.Where(c => ReadinessScale.IsWritable(c.Level)).ToList();

        var ids = capabilities.Select(c => c.Id).ToList();
        var newest = await CapabilityWrites.NewestVerdictsAsync(db, ids, ct);

        bool Holds(long id) => newest.GetValueOrDefault(id)?.Verdict == EfHatchCapabilityVerdict.Holds;

        var stoppedHolding = await StoppedHoldingAsync(db, ids.Where(id => !Holds(id)).ToList(), ct);
        var serving = await ServingAsync(db, ids, ct);
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        var read = capabilities
            .OrderBy(c => c.Level).ThenBy(c => c.Id)
            .Select(c =>
            {
                var holds = Holds(c.Id);
                var epics = serving.GetValueOrDefault(c.Id) ?? [];

                return (AreaId: c.AreaId, Capability: new ReadinessCapabilityDto(
                    c.Id, CapabilityShortName.Of(c.Name, c.Statement), c.Statement, c.HowToTell, c.Level,
                    newest.GetValueOrDefault(c.Id)?.Verdict ?? EfHatchCapabilityVerdict.NotChecked,
                    CapabilityStage.Of(statuses, holds, epics.Select(e => e.StatusId).ToList()),
                    newest.TryGetValue(c.Id, out var v) ? CapabilityWrites.MapVerdict(v) : null,
                    stoppedHolding.TryGetValue(c.Id, out var at) ? at : null,
                    c.AmbitionNumber is { } n ? IssueKey.Format(c.AmbitionProjectKey, n) : null,
                    c.AmbitionNumber is null ? null : c.AmbitionTitle,
                    epics.Select(e => new ReadinessServedByDto(e.Key, e.Title)).ToList()), Holds: holds);
            })
            .ToLookup(r => r.AreaId);

        var hasChildren = areas.Where(a => a.ParentId is not null).Select(a => a.ParentId!.Value).ToHashSet();

        ReadinessAreaDto Map(EfHatchArea area)
        {
            var own = read[area.Id].ToList();
            var capabilitiesOf = own.Select(r => r.Capability).ToList();

            // An area with areas under it and nothing of its own is a heading: it has no level.
            if (own.Count == 0 && hasChildren.Contains(area.Id))
                return new(area.Id, area.ProjectId, area.ParentId, area.Name, area.Summary, null, null, null, null, capabilitiesOf);

            var standing = own.Select(r => (r.Capability.Level, r.Holds)).ToList();
            var level = AreaLevel.Of(standing);
            var stoppedAt = AreaLevel.StoppedAt(standing);

            var stops = stoppedAt is { } first
                ? new ReadinessStopDto(
                    first, ReadinessScale.Levels[first].Name,
                    own.Where(r => !r.Holds && r.Capability.Level == first)
                        .Select(r => new ReadinessBlockerDto(r.Capability.Id, r.Capability.ShortName, r.Capability.State))
                        .ToList())
                : null;

            return new(area.Id, area.ProjectId, area.ParentId, area.Name, area.Summary,
                level, ReadinessScale.Levels[level].Name, ReadinessScale.Levels[level].Stage, stops, capabilitiesOf);
        }

        var dtos = projects.Select(p => new ReadinessProjectDto(p.Id, p.Key, p.Name, Ordered(areas.Where(a => a.ProjectId == p.Id)).Select(Map).ToList())).ToList();

        return new ReadinessDto(readAt, ReadinessScale.Levels, ReadinessScale.Stages, dtos);
    }

    /// <summary>A project's areas as <see cref="AreaWrites.ReadAsync"/> orders them: each top-level area, then those under it.</summary>
    private static IEnumerable<EfHatchArea> Ordered(IEnumerable<EfHatchArea> rows)
    {
        var all = rows.ToList();
        var children = all.Where(r => r.ParentId is not null).ToLookup(r => r.ParentId!.Value);

        static IEnumerable<EfHatchArea> Siblings(IEnumerable<EfHatchArea> s) => s.OrderBy(r => r.Position).ThenBy(r => r.Id);

        foreach (var top in Siblings(all.Where(r => r.ParentId is null)))
        {
            yield return top;
            foreach (var child in Siblings(children[top.Id])) yield return child;
        }
    }

    /// <summary>
    /// When each capability given stopped holding: the instant of its first verdict after its newest
    /// holding one. A capability that never held has no such verdict and is absent. One query, and
    /// none at all where every capability holds.
    /// </summary>
    private static async Task<Dictionary<long, DateTimeOffset>> StoppedHoldingAsync(HatchContext db, List<long> capabilityIds, CancellationToken ct)
    {
        if (capabilityIds.Count == 0) return [];

        // A capability that never held has a null newest holding id, which no verdict is above.
        var after = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => capabilityIds.Contains(v.CapabilityId))
            .Where(v => v.Id > db.CapabilityVerdicts
                .Where(h => h.CapabilityId == v.CapabilityId && h.Verdict == EfHatchCapabilityVerdict.Holds)
                .Max(h => (long?)h.Id))
            .Select(v => new { v.CapabilityId, v.Id, v.CreatedAt })
            .ToListAsync(ct);

        return after
            .GroupBy(v => v.CapabilityId)
            .ToDictionary(g => g.Key, g => g.OrderBy(v => v.Id).First().CreatedAt);
    }

    private sealed record Epic(string Key, string Title, int StatusId);

    /// <summary>The epics serving each capability given, in key order: the key, title and column of each.</summary>
    private static async Task<Dictionary<long, List<Epic>>> ServingAsync(HatchContext db, List<long> capabilityIds, CancellationToken ct)
    {
        if (capabilityIds.Count == 0) return [];

        var rows = await db.CapabilityLinks.AsNoTracking()
            .Where(l => capabilityIds.Contains(l.CapabilityId))
            .OrderBy(l => l.Issue!.Project!.Key).ThenBy(l => l.Issue!.Number)
            .Select(l => new { l.CapabilityId, ProjectKey = l.Issue!.Project!.Key, l.Issue!.Number, l.Issue!.Title, l.Issue!.StatusId })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.CapabilityId)
            .ToDictionary(g => g.Key, g => g.Select(r => new Epic(IssueKey.Format(r.ProjectKey, r.Number), r.Title, r.StatusId)).ToList());
    }
}
