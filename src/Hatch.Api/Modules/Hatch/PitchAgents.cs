namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the keys think of a pitch: each key's latest call on it, and nobody
/// else's. A key that changes its mind counts once, as its latest call; a
/// person's verdict never counts here - see docs/hatch.md, "Pitch".
/// </summary>
internal static class PitchAgents
{
    /// <summary>
    /// The newest verdict each key gave on each pitch. Newest by <c>At</c>, then
    /// <c>Id</c>, the same tie-break the pitch's own read uses. Pass
    /// <c>db.PitchVerdicts</c> so the caller's scope applies.
    /// </summary>
    internal static IQueryable<EfHatchPitchVerdict> LatestByKey(this IQueryable<EfHatchPitchVerdict> all) =>
        all.Where(v => v.ByKey && !all.Any(w =>
            w.PitchId == v.PitchId && w.ByKey && w.Actor == v.Actor
            && (w.At > v.At || (w.At == v.At && w.Id > v.Id))));
}
