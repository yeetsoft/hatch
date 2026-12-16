using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether the caller may press a project's own election - change who drives
/// it. The one rule HA-3403, HA-3404 and HA-3405 each ask, so it lives here
/// once rather than once per endpoint.
/// </summary>
/// <remarks>
/// <see cref="ForAsync"/> reads every project the caller owns in one query,
/// for a caller who asks about several projects at once - the merge trains
/// dialog, with a driver column on each. With the wall off the local person
/// may; the role and owner tests apply only with the wall on, and a key never
/// may, whatever its owner's role.
/// </remarks>
public sealed class DriverPress(HatchContext db, IActorDirectory actors, ICallerIdentity caller, IOptions<AuthOptions> auth)
{
    /// <summary>Everything the caller needs answered about every project, read once.</summary>
    public async Task<Reach> ForAsync(CancellationToken ct)
    {
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return new Reach(false, new HashSet<int>());
        if (!auth.Value.Enabled) return new Reach(true, new HashSet<int>());
        if (await caller.PersonAsync(ct) is { Role: >= PersonRole.Admin }) return new Reach(true, new HashSet<int>());

        var owned = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.PersonId == me.Id && m.Role == ProjectMemberRole.Owner)
            .Select(m => m.ProjectId)
            .ToListAsync(ct);

        return new Reach(false, owned.ToHashSet());
    }

    /// <summary>Whether the caller may press this one project's election.</summary>
    public async Task<bool> MayAsync(int projectId, CancellationToken ct) => (await ForAsync(ct)).May(projectId);

    /// <summary>
    /// The answer for every project at once: <see cref="May"/>, true for an
    /// admin or for every project this reach was built with the wall off, and
    /// <see cref="Refusal"/>, the sentence to show where it is not.
    /// </summary>
    public sealed class Reach(bool all, IReadOnlySet<int> owned)
    {
        public bool May(int projectId) => all || owned.Contains(projectId);

        /// <summary>
        /// The reason to show a caller <see cref="May"/> refused, naming <paramref name="projectKey"/>. <paramref name="what"/>
        /// is what the press would have done, and reads as changing who drives where nothing else is said.
        /// </summary>
        public string Refusal(string projectKey, string what = "change who drives it") =>
            $"Only an owner of {projectKey}, or an admin, may {what}.";
    }
}
