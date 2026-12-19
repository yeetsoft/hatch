namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rule that reads an area's level from its capabilities: pure, handed everything it
/// reads, so it makes no database call. Evidence only - nobody types a level and nothing is
/// stored, so a capability that stops holding lowers its area on the next read.
/// </summary>
/// <remarks>
/// The level is the lowest level of a capability that does not hold, less one. Where every
/// capability holds it is the highest level written, and 0 with nothing written. A level
/// with nothing written is passed so long as something is written above it. A capability
/// whose level is outside 1 to 9 is ignored: see <see cref="ReadinessScale.IsWritable"/>.
/// </remarks>
public static class AreaLevel
{
    /// <summary>The area's level, 0 to 9, from each capability's level and whether its newest verdict holds.</summary>
    public static int Of(IEnumerable<(int Level, bool Holds)> capabilities)
    {
        var written = capabilities.Where(c => ReadinessScale.IsWritable(c.Level)).ToList();
        if (written.Count == 0) return 0;

        return StoppedAt(written) is { } first ? first - 1 : written.Max(c => c.Level);
    }

    /// <summary>
    /// An area's level, or null for a heading: an area with nothing of its own written and areas
    /// under it has no level. The one place that test is made - the read and the ledger both ask it.
    /// </summary>
    public static int? OfArea(IEnumerable<(int Level, bool Holds)> own, bool hasChildren)
    {
        var written = own.Where(c => ReadinessScale.IsWritable(c.Level)).ToList();
        return written.Count == 0 && hasChildren ? null : Of(written);
    }

    /// <summary>
    /// The lowest level a capability does not hold at - the level the area is stopped at - or
    /// null where every capability holds, or none is written.
    /// </summary>
    public static int? StoppedAt(IEnumerable<(int Level, bool Holds)> capabilities)
    {
        int? first = null;
        foreach (var (level, holds) in capabilities)
        {
            if (holds || !ReadinessScale.IsWritable(level)) continue;
            if (first is null || level < first) first = level;
        }

        return first;
    }
}
