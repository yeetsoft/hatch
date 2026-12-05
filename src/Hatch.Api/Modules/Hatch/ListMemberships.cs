using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Marks an action that asks for lists: <see cref="ScopeResolutionFilter"/> lets
/// the request through to the lists its caller is a member of, and to no other.
/// Every other route leaves <see cref="RequestScope.AllowedLists"/> empty, so a
/// list reads as a project that does not exist.
/// </summary>
/// <remarks>
/// A marker and not a property of <see cref="ICallerScope"/>: scope says which
/// boards a person sees and a list is no part of any scope, so the two answers
/// are kept apart.
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class TakesListsAttribute : Attribute
{
}

/// <summary>
/// Which lists the caller is a member of. Only a person is one: a key is a
/// <see cref="ActorKind.Key"/> actor and belongs to no list, whoever owns it,
/// so a key's answer is empty. Scope and role are never consulted - an admin is
/// no more a member than anybody else.
/// </summary>
public sealed class ListMemberships(HatchContext db, IActorDirectory actors)
{
    /// <summary>The ids of the lists the caller is a member of, empty for anybody who is not a person.</summary>
    public async Task<IReadOnlySet<int>> IdsAsync(CancellationToken ct)
    {
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Person } me) return new HashSet<int>();

        // Past the query filters: a list is hidden from a request that has not been
        // let through to it, and this is the read that decides who is.
        var ids = await db.ProjectMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.PersonId == me.Id && m.Project!.Kind == ProjectKinds.List)
            .Select(m => m.ProjectId)
            .ToListAsync(ct);

        return ids.ToHashSet();
    }
}
