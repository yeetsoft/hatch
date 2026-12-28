using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The stored contribution record, as a client reads it.</summary>
public static class IssueContributions
{
    /// <param name="c">The stored record.</param>
    /// <param name="preApprovedFor">The name of the person <see cref="EfHatchContribution.PreApprovedFor"/> is, where the caller has resolved it.</param>
    public static ContributionDto Project(EfHatchContribution c, string? preApprovedFor = null) => new(
        c.PullRequestUrl, c.HeadBranch, c.AuthorLogin, c.AuthorAssociation, c.FiledAt, c.FiledBy,
        c.OriginInstance, c.OriginProjectKey, c.OriginKey, c.EnvelopeVersion, c.EnvelopeNote, preApprovedFor);

    /// <summary>
    /// An origin instance as it is stored and as it is asked for: trimmed, and
    /// without a trailing slash, so that two spellings of one address match
    /// exactly.
    /// </summary>
    public static string NormalizeInstance(string instance) => instance.Trim().TrimEnd('/');

    /// <summary>
    /// The records of a batch of issues, by issue id, in one query - a fixed
    /// number of reads however many issues are scanned, and one lookup for each
    /// distinct person a record was pre-approved for.
    /// </summary>
    public static async Task<Dictionary<long, ContributionDto>> ForIssuesAsync(
        HatchContext db, IActorDirectory actors, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var rows = await db.Contributions.AsNoTracking()
            .Where(c => ids.Contains(c.IssueId))
            .ToListAsync(ct);

        var names = new Dictionary<Guid, string?>();
        foreach (var id in rows.Where(c => c.PreApprovedFor is not null).Select(c => c.PreApprovedFor!.Value).Distinct())
            names[id] = (await actors.ResolveAsync(ActorKind.Person, id, ct))?.Name;

        return rows.ToDictionary(c => c.IssueId, c => Project(c, c.PreApprovedFor is { } id ? names[id] : null));
    }
}
