using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>A key that reaches a list for one of its members: the key's id and its name, as the members read prints it.</summary>
public sealed record ListAgent(Guid KeyId, string Name);

/// <summary>
/// Which keys reach which lists. A member lets one of their own keys into a list
/// (<see cref="EfHatchListAgent"/>), and that row is only the member's say-so: a key reaches the list
/// only while all four of these hold, and this is the one place they are asked.
/// <list type="number">
/// <item>the row exists;</item>
/// <item>the key is live (<see cref="EfApiKey.IsLive"/>);</item>
/// <item>the key's owner is still the person who let it in;</item>
/// <item>that person is still a member of the list.</item>
/// </list>
/// Revoking the key, handing it to somebody else, taking the member off the list or deleting the row
/// each ends the reach with no other write, so there is no second copy of the rule to keep in step.
/// </summary>
/// <remarks>
/// Reaching a list is not the same as reading it: <see cref="ListMemberships"/> still answers nothing
/// for a key. <see cref="ListsReachedByAsync"/> is the question a later change will put there.
/// </remarks>
public sealed class ListAgents(HatchContext db, IAuthService keys, TimeProvider time)
{
    /// <summary>One agent row that still reaches: the list, the member and the key's name.</summary>
    private sealed record Reach(int ListId, Guid PersonId, Guid KeyId, string KeyName);

    /// <summary>The id of the key that still reaches the list for this member, or null.</summary>
    public async Task<Guid?> AgentOfAsync(int listId, Guid personId, CancellationToken ct) =>
        (await ReadAsync([listId], null, ct)).FirstOrDefault(r => r.PersonId == personId)?.KeyId;

    /// <summary>The agent of each member of the list who has one, by the member's person id.</summary>
    public async Task<IReadOnlyDictionary<Guid, ListAgent>> AgentsOfAsync(int listId, CancellationToken ct) =>
        (await ReadAsync([listId], null, ct)).ToDictionary(r => r.PersonId, r => new ListAgent(r.KeyId, r.KeyName));

    /// <summary>The same for several lists in one read: list id, then member id, to that member's agent.</summary>
    public async Task<IReadOnlyDictionary<int, Dictionary<Guid, ListAgent>>> AgentsOfAsync(IReadOnlyCollection<int> listIds, CancellationToken ct) =>
        (await ReadAsync(listIds, null, ct))
        .GroupBy(r => r.ListId)
        .ToDictionary(g => g.Key, g => g.ToDictionary(r => r.PersonId, r => new ListAgent(r.KeyId, r.KeyName)));

    /// <summary>The ids of the lists this key reaches.</summary>
    public async Task<IReadOnlySet<int>> ListsReachedByAsync(Guid keyId, CancellationToken ct) =>
        (await ReadAsync(null, keyId, ct)).Select(r => r.ListId).ToHashSet();

    /// <summary>
    /// The agent rows that still reach, for one list or for one key. Read past the query filters: a
    /// request that has not been let through to a list is hidden from it, and this is the read that
    /// says who is. What leaves is a key's id and name, to a caller who holds the list or the key.
    /// </summary>
    private async Task<List<Reach>> ReadAsync(IReadOnlyCollection<int>? listIds, Guid? keyId, CancellationToken ct)
    {
        var rows = await db.ListAgents.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.Project!.Kind == ProjectKinds.List
                && (listIds == null || listIds.Contains(a.ProjectId))
                && (keyId == null || a.ApiKeyId == keyId))
            .Select(a => new { a.ProjectId, a.PersonId, a.ApiKeyId })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var held = rows.Select(r => r.ProjectId).Distinct().ToList();
        var memberships = (await db.ProjectMembers.IgnoreQueryFilters().AsNoTracking()
                .Where(m => held.Contains(m.ProjectId))
                .Select(m => new { m.ProjectId, m.PersonId })
                .ToListAsync(ct))
            .Select(m => (m.ProjectId, m.PersonId))
            .ToHashSet();

        var now = time.GetUtcNow();
        var keysById = (await keys.ListApiKeysAsync(ct)).ToDictionary(k => k.Id);

        var reach = new List<Reach>(rows.Count);
        foreach (var row in rows)
        {
            if (!keysById.TryGetValue(row.ApiKeyId, out var key)) continue;
            if (!key.IsLive(now)) continue;
            if (key.OwnerPersonId != row.PersonId) continue;
            if (!memberships.Contains((row.ProjectId, row.PersonId))) continue;

            reach.Add(new Reach(row.ProjectId, row.PersonId, row.ApiKeyId, key.Name));
        }

        return reach;
    }
}
