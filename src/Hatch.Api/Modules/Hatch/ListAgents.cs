using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>A key that reaches a list for one of its members: the key's id and its name, as the members read prints it.</summary>
public sealed record ListAgent(Guid KeyId, string Name);

/// <summary>One agent row that still reaches: the list, the member and the key's id and name.</summary>
public sealed record ListReach(int ListId, Guid PersonId, Guid KeyId, string KeyName);

/// <summary>What the rule needs to know of a key: its name, the person it belongs to and whether it is live.</summary>
public readonly record struct ListAgentKey(string Name, Guid? OwnerPersonId, bool Live);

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
/// for a key, and a key never reads a list. What it reads is the todos assigned to it in the lists it reaches
/// (<see cref="HeldByAsync"/>), on the routes marked <see cref="TakesHeldTodosAttribute"/>.
/// The rule is asked in two shapes that share <see cref="Reaching"/>: this class, for the routes that hold
/// one, and <see cref="ReachingAsync"/>, which needs only a context and a directory - for the projection,
/// which is static and has too many callers to be handed a new argument.
/// </remarks>
public sealed class ListAgents(HatchContext db, IAuthService keys, TimeProvider time)
{
    /// <summary>One agent row, as stored.</summary>
    internal sealed record AgentRow(int ProjectId, Guid PersonId, Guid ApiKeyId);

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
    /// The keys that still reach these lists, asked of a context and a directory alone. The same rule as
    /// the instance form - both call <see cref="Reaching"/> - with the key's name, owner and liveness read
    /// from <see cref="IActorDirectory"/>, which answers only a live key.
    /// </summary>
    public static async Task<IReadOnlyList<ListReach>> ReachingAsync(
        HatchContext db, IActorDirectory actors, IReadOnlyCollection<int> listIds, CancellationToken ct)
    {
        var (rows, members) = await ReadRowsAsync(db, listIds, null, ct);
        if (rows.Count == 0) return [];

        // The directory answers only a live key, so a key it does not resolve is one that does not reach.
        var facts = new Dictionary<Guid, ListAgentKey>();
        foreach (var keyId in rows.Select(r => r.ApiKeyId).Distinct())
            if (await actors.ResolveAsync(ActorKind.Key, keyId, ct) is { } key)
                facts[keyId] = new ListAgentKey(key.Name, key.OwnerId, Live: true);

        return Reaching(rows, members, id => facts.TryGetValue(id, out var found) ? found : null);
    }

    /// <summary>The todos a key holds, with the lists they are in, the files they link and their display keys - see <see cref="HeldByAsync"/>.</summary>
    public sealed record Held(IReadOnlySet<long> Todos, IReadOnlySet<int> Lists, IReadOnlySet<Guid> Files, IReadOnlySet<string> Keys)
    {
        public static Held None { get; } = new(new HashSet<long>(), new HashSet<int>(), new HashSet<Guid>(), new HashSet<string>());
    }

    /// <summary>
    /// The todos <paramref name="keyId"/> holds: assigned to it, in a list it still reaches (<see cref="Reaching"/>), whatever
    /// their state. It is what <see cref="TakesHeldTodosAttribute"/> asks for, and the only thing that lets a key read a todo.
    /// </summary>
    /// <remarks>
    /// Reads only this key's own agent rows, and then the todos assigned to it in the lists those rows still reach - never
    /// every key's, never a list. Past the query filters, because it is what decides which todos the filters show. A todo
    /// stops being held the moment the assignment or the reach does, with no write: the next request asks again.
    /// </remarks>
    public static async Task<Held> HeldByAsync(HatchContext db, IActorDirectory actors, Guid keyId, CancellationToken ct)
    {
        var (rows, members) = await ReadRowsAsync(db, null, keyId, ct);
        if (rows.Count == 0) return Held.None;

        // The directory answers only a live key, so a key it does not resolve is one that does not reach.
        if (await actors.ResolveAsync(ActorKind.Key, keyId, ct) is not { } key) return Held.None;

        var reached = Reaching(rows, members, id => id == keyId ? new ListAgentKey(key.Name, key.OwnerId, Live: true) : null)
            .Select(r => r.ListId).Distinct().ToList();
        if (reached.Count == 0) return Held.None;

        var todos = await db.Issues.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.Type == EfHatchIssue.Todo && i.AssigneePersonId == null && i.AssigneeApiKeyId == keyId
                && reached.Contains(i.ProjectId))
            .Select(i => new { i.Id, i.ProjectId, i.Description, i.Specification, ProjectKey = i.Project!.Key, i.Number })
            .ToListAsync(ct);
        if (todos.Count == 0) return Held.None;

        return new Held(
            todos.Select(t => t.Id).ToHashSet(),
            todos.Select(t => t.ProjectId).ToHashSet(),
            todos.SelectMany(t => ShapeBrief.LinkedFiles(t.Description, t.Specification)).ToHashSet(),
            todos.Select(t => IssueKey.Format(t.ProjectKey, t.Number)).ToHashSet());
    }

    /// <summary>
    /// The agent rows that still reach, for one list or for one key. Read past the query filters: a
    /// request that has not been let through to a list is hidden from it, and this is the read that
    /// says who is. What leaves is a key's id and name, to a caller who holds the list or the key.
    /// </summary>
    private async Task<IReadOnlyList<ListReach>> ReadAsync(IReadOnlyCollection<int>? listIds, Guid? keyId, CancellationToken ct)
    {
        var (rows, members) = await ReadRowsAsync(db, listIds, keyId, ct);
        if (rows.Count == 0) return [];

        var now = time.GetUtcNow();
        var keysById = (await keys.ListApiKeysAsync(ct)).ToDictionary(k => k.Id);

        return Reaching(rows, members, id => keysById.TryGetValue(id, out var key)
            ? new ListAgentKey(key.Name, key.OwnerPersonId, key.IsLive(now))
            : null);
    }

    private static async Task<(List<AgentRow> Rows, HashSet<(int ProjectId, Guid PersonId)> Members)> ReadRowsAsync(
        HatchContext db, IReadOnlyCollection<int>? listIds, Guid? keyId, CancellationToken ct)
    {
        var rows = await db.ListAgents.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.Project!.Kind == ProjectKinds.List
                && (listIds == null || listIds.Contains(a.ProjectId))
                && (keyId == null || a.ApiKeyId == keyId))
            .Select(a => new AgentRow(a.ProjectId, a.PersonId, a.ApiKeyId))
            .ToListAsync(ct);
        if (rows.Count == 0) return ([], []);

        var held = rows.Select(r => r.ProjectId).Distinct().ToList();
        var members = (await db.ProjectMembers.IgnoreQueryFilters().AsNoTracking()
                .Where(m => held.Contains(m.ProjectId))
                .Select(m => new { m.ProjectId, m.PersonId })
                .ToListAsync(ct))
            .Select(m => (m.ProjectId, m.PersonId))
            .ToHashSet();

        return (rows, members);
    }

    /// <summary>
    /// The rule itself, the one place its four conditions are asked: the row exists (it is in
    /// <paramref name="rows"/>), the key is live, the key's owner is still the person who let it in, and
    /// that person is still a member of the list. <paramref name="keyOf"/> answers null for a key that
    /// does not exist.
    /// </summary>
    internal static List<ListReach> Reaching(
        IReadOnlyList<AgentRow> rows, IReadOnlySet<(int ProjectId, Guid PersonId)> members,
        Func<Guid, ListAgentKey?> keyOf)
    {
        var reach = new List<ListReach>(rows.Count);
        foreach (var row in rows)
        {
            if (keyOf(row.ApiKeyId) is not { } key) continue;
            if (!key.Live) continue;
            if (key.OwnerPersonId != row.PersonId) continue;
            if (!members.Contains((row.ProjectId, row.PersonId))) continue;

            reach.Add(new ListReach(row.ProjectId, row.PersonId, row.ApiKeyId, key.Name));
        }

        return reach;
    }
}
