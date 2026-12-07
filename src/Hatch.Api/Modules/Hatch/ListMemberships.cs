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
/// Marks an action that reads the todos a key holds: <see cref="ScopeResolutionFilter"/> fills
/// <see cref="RequestScope.HeldTodos"/>, <see cref="RequestScope.HeldLists"/> and <see cref="RequestScope.HeldFiles"/> for a
/// key, and the query filters then show it those todos, their comments, events, dependencies and linked files - and no other
/// todo, and no list. For a person it fills nothing: a person reads through <see cref="TakesListsAttribute"/>.
/// </summary>
/// <remarks>
/// A marker on the routes that name a todo, not a fact about every request: were it filled for all of them, each new route
/// would show a key its todos by default, and the board's reads and the dispatcher would be among them.
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class TakesHeldTodosAttribute : Attribute
{
}

/// <summary>
/// Which lists the caller is a member of. Only a person is one: a key is a
/// <see cref="ActorKind.Key"/> actor and belongs to no list, whoever owns it,
/// so a key's answer is empty. What a key may read of a list is the todos it holds, through
/// <see cref="TakesHeldTodosAttribute"/> and not through this class. Scope and role are never consulted - an admin is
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
