using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one read of who is away, for both places that need it: a project's members, and the projects
/// whose questions wait for the away times. The rule itself is <see cref="QuestionSettling.AllOwnersAway"/>.
/// </summary>
/// <remarks>
/// <see cref="HatchContext.ProjectMembers"/> keeps its query filter, and nothing opts out of it. The settle
/// job has no caller, so the filter is open to it; a request forecasts only questions on projects it can
/// see, and it sees those projects' members by the same rule.
/// </remarks>
public static class QuestionOwnersAway
{
    /// <summary>
    /// When each of <paramref name="personIds"/> who is away at <paramref name="now"/> is away until. A person with no
    /// row, or whose time has passed, is left out. One read however many people.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> UntilAsync(
        HatchContext db, IEnumerable<Guid> personIds, DateTimeOffset now, CancellationToken ct)
    {
        var ids = personIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, DateTimeOffset>();

        return await db.PersonAways.AsNoTracking()
            .Where(a => ids.Contains(a.PersonId) && a.Until > now)
            .ToDictionaryAsync(a => a.PersonId, a => a.Until, ct);
    }

    /// <summary>
    /// The ids among <paramref name="projectIds"/> whose owners are all away at <paramref name="now"/>. Owner rows are
    /// left-joined to the away table, so an owner with no row, or whose time has passed, is present; a project with
    /// no owner is never in the set. One read however many projects.
    /// </summary>
    public static async Task<HashSet<int>> ProjectsAsync(
        HatchContext db, IEnumerable<int> projectIds, DateTimeOffset now, CancellationToken ct)
    {
        var ids = projectIds.Distinct().ToList();
        if (ids.Count == 0) return [];

        var owners = await (
            from m in db.ProjectMembers.AsNoTracking()
            where m.Role == ProjectMemberRole.Owner && ids.Contains(m.ProjectId)
            join a in db.PersonAways.AsNoTracking() on m.PersonId equals a.PersonId into aways
            from a in aways.DefaultIfEmpty()
            select new { m.ProjectId, Until = a == null ? (DateTimeOffset?)null : a.Until })
            .ToListAsync(ct);

        return owners
            .GroupBy(o => o.ProjectId)
            .Where(g => QuestionSettling.AllOwnersAway(g.Select(o => o.Until), now))
            .Select(g => g.Key)
            .ToHashSet();
    }
}
