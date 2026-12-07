using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Everything <c>GET /lists/{key}/heard</c> answers for one list: every name a todo was asked for by,
/// then the members who have asked for nothing. A static beside <see cref="ListFullRead"/>.
/// </summary>
public static class ListHeard
{
    private sealed record Row(string Name, Guid? PersonId, DateTimeOffset CreatedAt);

    public static async Task<List<HeardNameDto>> ReadAsync(
        HatchContext db, IActorDirectory actors, ListAgents agents, EfHatchProject list, CancellationToken ct)
    {
        var rows = (await db.Issues.AsNoTracking()
                .Where(i => i.ProjectId == list.Id && i.Type == EfHatchIssue.Todo && i.AskedByName != null)
                .Select(i => new { Name = i.AskedByName!, PersonId = i.AskedByPersonId, i.CreatedAt })
                .ToListAsync(ct))
            .Select(r => new Row(r.Name.Trim(), r.PersonId, r.CreatedAt))
            .Where(r => r.Name.Length > 0)
            .ToList();

        // Each distinct person id is resolved once, however many todos name it.
        var logins = new Dictionary<Guid, Guid?>();
        async Task<Guid?> LoginAsync(Guid id)
        {
            if (!logins.TryGetValue(id, out var login))
                logins[id] = login = (await actors.ResolveAsync(ActorKind.Person, id, ct))?.Id;
            return login;
        }

        var heard = new List<HeardNameDto>();
        foreach (var group in rows.GroupBy(r => r.Name, StringComparer.Ordinal))
        {
            var newestFirst = group.OrderByDescending(r => r.CreatedAt).ToList();
            Guid? personId = null;
            foreach (var row in newestFirst)
            {
                if (row.PersonId is not { } id) continue;
                if (await LoginAsync(id) is { } found) { personId = found; break; }
            }

            heard.Add(new HeardNameDto(group.Key, personId, newestFirst[0].CreatedAt, newestFirst.Count));
        }

        var result = heard
            .OrderByDescending(h => h.LastHeardAt)
            .ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.Name, StringComparer.Ordinal)
            .ToList();

        var names = new HashSet<string>(result.Select(h => h.Name), StringComparer.OrdinalIgnoreCase);
        var people = result.Where(h => h.PersonId is not null).Select(h => h.PersonId!.Value).ToHashSet();

        var quiet = (await ListFullRead.ReadMembersAsync(db, actors, agents, list, await actors.MeAsync(ct), ct))
            .Where(m => !names.Contains(m.Name.Trim()) && !people.Contains(m.PersonId))
            .Select(m => new HeardNameDto(m.Name, m.PersonId, null, 0))
            .OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.Name, StringComparer.Ordinal);

        result.AddRange(quiet);
        return result;
    }
}
