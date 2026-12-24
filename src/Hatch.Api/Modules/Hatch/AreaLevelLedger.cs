using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Leaves a row behind where an area's level changed: the history <c>since</c> reads. The level
/// itself is still worked out, never typed - this only notices what <see cref="AreaLevel"/> now says
/// and writes it down where it differs from what the area's newest row says.
/// </summary>
/// <remarks>
/// <para>It reads the database, so it must run after the change that moved the level is <em>saved</em>:
/// a verdict or a placement still in the change tracker is invisible to it, and a second copy of the
/// level rule over tracked rows would be a second rule. A write therefore saves, records, and saves
/// again, in one transaction. It adds rows and never saves.</para>
/// <para>A fixed number of statements however many areas it is given: the areas, which of them have
/// areas under them, their capabilities, the newest verdicts, and each area's newest row.</para>
/// </remarks>
internal static class AreaLevelLedger
{
    internal static async Task RecordAsync(
        HatchContext db, IEnumerable<long> areaIds, string cause, long? capabilityId, DateTimeOffset now, CancellationToken ct)
    {
        var ids = areaIds.Distinct().ToList();
        if (ids.Count == 0) return;

        var areas = await db.Areas.AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.ProjectId })
            .ToListAsync(ct);
        if (areas.Count == 0) return;
        ids = areas.Select(a => a.Id).ToList();

        var headings = (await db.Areas.AsNoTracking()
                .Where(a => a.ParentId != null && ids.Contains(a.ParentId.Value))
                .Select(a => a.ParentId!.Value)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.AreaId != null && ids.Contains(c.AreaId.Value) && c.Level != null)
            .Select(c => new { c.Id, AreaId = c.AreaId!.Value, Level = c.Level!.Value, c.PlacedByKey })
            .ToListAsync(ct);

        var newest = await CapabilityWrites.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);
        var owned = capabilities.ToLookup(c => c.AreaId);

        var last = await db.AreaLevels.AsNoTracking()
            .Where(l => ids.Contains(l.AreaId))
            .Where(l => !db.AreaLevels.Any(m => m.AreaId == l.AreaId && m.Id > l.Id))
            .Select(l => new { l.AreaId, l.Level })
            .ToListAsync(ct);
        var lastLevel = last.ToDictionary(l => l.AreaId, l => l.Level);

        foreach (var area in areas)
        {
            var standing = owned[area.Id]
                .Select(c => (c.Level, Holds: newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds, Draft: c.PlacedByKey))
                .ToList();

            // A heading has no level, so nothing to write until it has one.
            if (AreaLevel.OfAreaDrafts(standing, headings.Contains(area.Id)) is not { } level) continue;
            if (lastLevel.TryGetValue(area.Id, out var was) && was == level) continue;

            db.AreaLevels.Add(new EfHatchAreaLevel
            {
                ProjectId = area.ProjectId,
                AreaId = area.Id,
                Level = level,
                At = now,
                Cause = cause,
                CapabilityId = capabilityId,
            });
        }
    }
}
