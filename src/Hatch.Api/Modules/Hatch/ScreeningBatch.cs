using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a screening is handed, and the one place that says which pitches are
/// unread and how many make a batch. The read of a screening calls it, and so
/// does the job that files screenings.
/// </summary>
/// <remarks>
/// A pitch is <em>unread</em> when it came from outside the project, still
/// waits, no key has judged it, and fewer than two screenings have been handed
/// it. The last clause keeps a pitch no screening can judge from being handed
/// out for ever; <see cref="Unjudged"/> leaves it off, because a pitch handed to
/// this screening and one other must still be read by this one.
/// </remarks>
public static class ScreeningBatch
{
    /// <summary>The most pitches one screening is given.</summary>
    public const int Max = 25;

    /// <summary>The batch stops before its bodies, added up, pass this many characters.</summary>
    public const int MaxBodyChars = 60_000;

    /// <summary>The most screenings that may be handed one pitch before it counts as read.</summary>
    public const int MaxScreeningsPerPitch = 2;

    /// <summary>A pitch as the batch rule sees it: its place in the queue, and the size of its body.</summary>
    public record Candidate(long Id, DateTimeOffset CreatedAt, int BodyChars);

    /// <summary>Outside pitches that still wait and that no key has judged. Any person's verdict is ignored.</summary>
    public static IQueryable<EfHatchPitch> Unjudged(HatchContext db) =>
        db.Pitches.Where(p => p.SourceKind == PitchSourceKinds.Outside
            && p.State == PitchStates.Waiting
            && !db.PitchVerdicts.Any(v => v.PitchId == p.Id && v.ByKey));

    /// <summary>
    /// The unjudged pitches of one project that fewer than two screenings
    /// have been handed: the pitches a new screening is for.
    /// </summary>
    public static IQueryable<EfHatchPitch> Unread(HatchContext db, int projectId) =>
        Unjudged(db).Where(p => p.ProjectId == projectId
            && db.ScreeningPitches.Count(s => s.PitchId == p.Id) < MaxScreeningsPerPitch);

    /// <summary>
    /// The unjudged pitches of one project that have been handed to as many
    /// screenings as the limit allows and are still unjudged: no screening will
    /// be handed them again, and no key has read them.
    /// </summary>
    public static IQueryable<EfHatchPitch> Stuck(HatchContext db, int projectId) =>
        Unjudged(db).Where(p => p.ProjectId == projectId
            && db.ScreeningPitches.Count(s => s.PitchId == p.Id) >= MaxScreeningsPerPitch);

    /// <summary>
    /// The batch: oldest first, at most <see cref="Max"/>, stopping before the
    /// bodies passing <see cref="MaxBodyChars"/>, and never fewer than one if
    /// there is one - however long it is.
    /// </summary>
    public static IReadOnlyList<Candidate> Take(IEnumerable<Candidate> rows)
    {
        var taken = new List<Candidate>();
        long total = 0;

        foreach (var row in rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id))
        {
            if (taken.Count >= Max) break;
            if (taken.Count > 0 && total + row.BodyChars > MaxBodyChars) break;

            taken.Add(row);
            total += row.BodyChars;
        }

        return taken;
    }
}
