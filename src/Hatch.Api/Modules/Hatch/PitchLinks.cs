using Hatch.Api.Common;
using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The seeds a pitch drew on, and the pitches that drew on it - see docs/hatch.md,
/// "Pitch". Read for every pitch on a page at once, so a page costs two queries
/// however many pitches it holds.
/// </summary>
internal static class PitchLinks
{
    /// <summary>One pitch's two lists, each in id order.</summary>
    internal sealed record Links(IReadOnlyList<PitchLinkDto> DrewOn, IReadOnlyList<PitchLinkDto> DrawnOnBy)
    {
        internal static readonly Links None = new([], []);
    }

    /// <summary>
    /// The links of each pitch in <paramref name="ids"/>, by pitch id. A pitch
    /// with none has no entry: look it up with <see cref="For"/>. Reads through
    /// <c>db.PitchSeeds</c>, so the caller's scope applies.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<long, Links>> ReadAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<long, Links>();

        var drew = await db.PitchSeeds.AsNoTracking()
            .Where(l => ids.Contains(l.PitchId))
            .OrderBy(l => l.SeedId)
            .Select(l => new
            {
                Owner = l.PitchId,
                Id = l.SeedId, l.Seed!.Title, l.Seed.Source, l.Seed.State,
                IssueProjectKey = l.Seed.Issue == null ? null : l.Seed.Issue.Project!.Key,
                IssueNumber = l.Seed.Issue == null ? 0 : l.Seed.Issue.Number,
            })
            .ToListAsync(ct);

        var drawn = await db.PitchSeeds.AsNoTracking()
            .Where(l => ids.Contains(l.SeedId))
            .OrderBy(l => l.PitchId)
            .Select(l => new
            {
                Owner = l.SeedId,
                Id = l.PitchId, l.Pitch!.Title, l.Pitch.Source, l.Pitch.State,
                IssueProjectKey = l.Pitch.Issue == null ? null : l.Pitch.Issue.Project!.Key,
                IssueNumber = l.Pitch.Issue == null ? 0 : l.Pitch.Issue.Number,
            })
            .ToListAsync(ct);

        static PitchLinkDto Link(long id, string title, string source, string state, string? projectKey, int number) =>
            new(id, title, source, state, projectKey is null ? null : IssueKey.Format(projectKey, number));

        var drewBy = drew.ToLookup(r => r.Owner);
        var drawnBy = drawn.ToLookup(r => r.Owner);

        return ids.Distinct().ToDictionary(
            id => id,
            id => new Links(
                drewBy[id].Select(r => Link(r.Id, r.Title, r.Source, r.State, r.IssueProjectKey, r.IssueNumber)).ToList(),
                drawnBy[id].Select(r => Link(r.Id, r.Title, r.Source, r.State, r.IssueProjectKey, r.IssueNumber)).ToList()));
    }

    internal static Links For(this IReadOnlyDictionary<long, Links> links, long id) =>
        links.TryGetValue(id, out var found) ? found : Links.None;
}
