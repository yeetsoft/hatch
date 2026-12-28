using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The default and limits of how many pitches a day an agent's yes may start in a project - see
/// <see cref="EfHatchProject.AgentAllowancePerDay"/> - and whether the allowance holds. One home so the entity, the
/// route, the migration, a key's yes and the readiness read agree.
/// </summary>
public static class ProjectAgentAllowance
{
    /// <summary>Agents only advise, until an owner says otherwise.</summary>
    public const int DefaultPerDay = 0;

    /// <summary>The fewest it may be set to.</summary>
    public const int MinPerDay = 0;

    /// <summary>The most it may be set to.</summary>
    public const int MaxPerDay = 100;

    /// <summary>The span the allowance counts over.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>
    /// Of the people who set an allowance, those who are still an owner of its project: live, with the project in
    /// scope and holding the owner role. Answers each one's id and name by project id; a project whose setter is left
    /// out has an allowance that holds nothing. Sends no statement for an empty list.
    /// </summary>
    internal static async Task<Dictionary<int, (Guid Id, string Name)>> OwnersAsync(
        HatchContext db, IActorDirectory actors, ChatLinkRoster roster, List<EfHatchStatus> statuses,
        IReadOnlyList<(int ProjectId, Guid Setter)> setters, CancellationToken ct)
    {
        var owners = new Dictionary<int, (Guid Id, string Name)>();
        if (setters.Count == 0) return owners;

        // A key's request never lists the local person, so the roster is asked, as ClimbJob asks it.
        var local = setters.Any(s => s.Setter == LocalCaller.PersonId) && await roster.IsLiveAsync(LocalCaller.PersonId, ct)
            ? LocalCaller.PersonId
            : (Guid?)null;
        var authority = await SetterAuthority.ReadAsync(db, actors, statuses, ct, alsoLive: local);

        foreach (var (projectId, setter) in setters)
        {
            if (!authority.Owns(setter, projectId)) continue;

            var name = (await actors.ResolveAsync(ActorKind.Person, setter, ct))?.Name
                ?? (await roster.NamesAsync([setter], ct)).GetValueOrDefault(setter);
            if (name is not null) owners[projectId] = (setter, name);
        }

        return owners;
    }
}
