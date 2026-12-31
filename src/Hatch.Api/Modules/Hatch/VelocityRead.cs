using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How many increments and epics shipped in each period of a range: a pure fold
/// over what shipped, and the one read that finds it. <see cref="ReportsController.GetVelocity"/>
/// and the tests both go through here.
/// </summary>
/// <remarks>
/// <para>Shipped means <see cref="EfHatchIssue.ClosedAt"/> falls in the period, which
/// is the last time the issue entered a terminal column; a deferred column is not
/// terminal here, so shelved work never counts. An increment is an issue with no
/// children of its own at the time of the read. An epic is an issue of type
/// <c>epic</c>, whatever its children, so an epic with none counts as both; a
/// <c>work</c> ticket is an epic with children and, with none, an increment alone
/// (<see cref="IssueTypeKinds.RunsAs"/>).</para>
/// <para>The periods are laid back from <c>to</c>: the last ends there, each one
/// before it ends where the next begins, and the first starts at <c>from</c> and so
/// may be shorter than a whole period. Every period is half-open, <c>[start, end)</c>.</para>
/// </remarks>
internal static class VelocityRead
{
    /// <summary>What one shipped issue is to the fold: when it closed, whether it is an epic, and whether it has a child.</summary>
    internal readonly record struct Shipped(DateTimeOffset ClosedAt, string Type, bool HasChild);

    /// <summary>How many periods of <paramref name="bucket"/> a range needs: the span over the length, rounded up. None for an empty range.</summary>
    internal static int PeriodCount(DateTimeOffset from, DateTimeOffset to, TimeSpan bucket) =>
        (int)Math.Min(int.MaxValue, ((to - from).Ticks + bucket.Ticks - 1) / bucket.Ticks);

    /// <summary>The answer for <c>[from, to)</c> over what shipped in it. A close outside the range is ignored.</summary>
    internal static VelocityDto Fold(IEnumerable<Shipped> shipped, DateTimeOffset from, DateTimeOffset to, int bucketMinutes)
    {
        var bucket = TimeSpan.FromMinutes(bucketMinutes);
        var n = PeriodCount(from, to, bucket);
        var increments = new int[n];
        var epics = new int[n];

        foreach (var s in shipped)
        {
            if (s.ClosedAt < from || s.ClosedAt >= to) continue;

            // Period i is [to - (n - i) * bucket, to - (n - 1 - i) * bucket), so a close
            // sitting exactly on a boundary belongs to the period it begins.
            var behind = (to - s.ClosedAt).Ticks;
            var i = n - (int)((behind + bucket.Ticks - 1) / bucket.Ticks);

            if (!s.HasChild) increments[i]++;
            if (IssueTypeKinds.RunsAs(s.Type, s.HasChild) == "epic") epics[i]++;
        }

        var buckets = new List<VelocityBucketDto>(n);
        for (var i = 0; i < n; i++)
        {
            var end = to - (n - 1 - i) * bucket;
            var start = end - bucket;
            buckets.Add(new VelocityBucketDto(start < from ? from : start, end, increments[i], epics[i]));
        }

        var totalIncrements = increments.Sum();
        var totalEpics = epics.Sum();
        var periods = (to - from).Ticks / (double)bucket.Ticks;

        return new VelocityDto(
            from, to, bucketMinutes, buckets,
            new VelocityCountsDto(totalIncrements, totalEpics),
            periods > 0
                ? new VelocityMeanDto(totalIncrements / periods, totalEpics / periods)
                : new VelocityMeanDto(0, 0));
    }

    /// <summary>
    /// The board issues that closed in <c>[from, to)</c> into a column that is terminal and
    /// not deferred, narrowed to <paramref name="projectKeys"/> when any are given. Two
    /// statements: the closed issues, then which of them are the parent of anything. The
    /// second ignores the caller's project scope, since a child rides in any project and an
    /// epic reads the same to everyone; only a boolean leaves. It cannot be a subquery of
    /// the first: <c>IgnoreQueryFilters</c> is the whole query's, so it would lift the
    /// scope off the closed issues too.
    /// </summary>
    internal static async Task<List<Shipped>> ReadAsync(
        HatchContext db, DateTimeOffset from, DateTimeOffset to, IReadOnlyCollection<string> projectKeys, CancellationToken ct)
    {
        var closed = db.Issues.AsNoTracking().BoardsOnly()
            .Where(i => i.Status!.IsTerminal && !i.Status.IsDeferred && i.ClosedAt >= from && i.ClosedAt < to);

        if (projectKeys.Count > 0)
        {
            var keys = projectKeys.ToList();
            closed = closed.Where(i => keys.Contains(i.Project!.Key));
        }

        var rows = await closed
            .Select(i => new { i.Id, ClosedAt = i.ClosedAt!.Value, i.Type })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var ids = rows.Select(r => (long?)r.Id).ToList();
        var parents = (await db.Issues.IgnoreQueryFilters().AsNoTracking()
                .Where(c => ids.Contains(c.ParentId))
                .Select(c => c.ParentId!.Value)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        return rows.Select(r => new Shipped(r.ClosedAt, r.Type, parents.Contains(r.Id))).ToList();
    }
}
