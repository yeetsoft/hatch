using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What reaching each level usually costs in one project: the median, over the areas that rose to the level inside
/// the window, of the part of each area's cost filed at that level.
/// </summary>
internal static class ReadinessLevelCosts
{
    /// <summary>How many days before the read an area's rise counts.</summary>
    internal const int Days = 90;

    /// <summary>
    /// The usual cost of each level, levels ascending, only where an area counts. An area counts toward level L where its
    /// history rose to L or above in the window (its first row a rise from 0) and it has an entry for L in its cost split;
    /// an area with none is left out, never read as zero. An area counts once however often it rose.
    /// </summary>
    internal static IReadOnlyList<ReadinessUsualCostDto> Usual(
        IEnumerable<(IReadOnlyList<(int Level, DateTimeOffset At)> History, IReadOnlyList<ReadinessLevelCostDto> ByLevel)> areas,
        DateTimeOffset readAt)
    {
        var from = readAt - TimeSpan.FromDays(Days);
        var figures = new Dictionary<int, List<decimal>>();

        foreach (var (history, byLevel) in areas)
        {
            var reached = new HashSet<int>();
            var prev = 0;
            foreach (var (level, at) in history)
            {
                if (level > prev && at >= from)
                    for (var l = prev + 1; l <= level; l++) reached.Add(l);
                prev = level;
            }

            foreach (var l in reached)
            {
                var entry = byLevel.FirstOrDefault(b => b.Level == l);
                if (entry is null) continue;
                if (!figures.TryGetValue(l, out var list)) figures[l] = list = [];
                list.Add(entry.SpentUsd);
            }
        }

        return figures
            .OrderBy(f => f.Key)
            .Select(f =>
            {
                var sorted = f.Value.Order().ToList();
                var mid = sorted.Count / 2;
                var median = sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
                return new ReadinessUsualCostDto(f.Key, median, sorted.Count);
            })
            .ToList();
    }
}
