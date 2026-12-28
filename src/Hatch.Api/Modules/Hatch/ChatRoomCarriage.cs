using Hatch.Api.Ef;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>A room, its workspace's name, and the projects it carries that the caller may see.</summary>
/// <param name="ProjectIds">The visible projects it carries, in id order.</param>
/// <param name="ProjectKeys">The keys of those projects, in the same order.</param>
/// <param name="CarriesOthers">Whether the room carries projects the caller may not see.</param>
internal sealed record CarriedRoom(
    EfHatchChatRoom Room, string WorkspaceName, IReadOnlyList<int> ProjectIds, IReadOnlyList<string> ProjectKeys, bool CarriesOthers);

/// <summary>
/// Which rooms the caller sees, and what each carries. A room names no project, so it carries its workspace's
/// bound projects under <c>AllProjects</c> and its chosen ones otherwise. Both reads pass the caller's scope,
/// so what is left is what the caller may see, and a room with none left is not seen. Whether it carries
/// others is the same read with the scope set aside, and only that comparison leaves here.
/// </summary>
/// <remarks>Shared by the schedules that hang off a room, so the lists and the routes of each cannot disagree on which rooms exist.</remarks>
internal static class ChatRoomCarriage
{
    /// <summary>
    /// Every room the caller sees, or the one asked for, in workspace then room order, oldest first.
    /// </summary>
    public static async Task<List<CarriedRoom>> ReadAsync(HatchContext db, int? roomId, CancellationToken ct)
    {
        var rooms = await db.ChatRooms.AsNoTracking()
            .Where(r => roomId == null || r.Id == roomId)
            .Join(db.ChatWorkspaces.AsNoTracking(), r => r.WorkspaceId, w => w.Id, (r, w) => new { Room = r, WorkspaceName = w.Name })
            .OrderBy(x => x.Room.WorkspaceId).ThenBy(x => x.Room.CreatedAt).ThenBy(x => x.Room.Id)
            .ToListAsync(ct);
        if (rooms.Count == 0) return [];

        var keys = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Id, p => p.Key, ct);

        var seenBound = await BoundAsync(db.ChatWorkspaceProjects.AsNoTracking(), ct);
        var allBound = await BoundAsync(db.ChatWorkspaceProjects.AsNoTracking().IgnoreQueryFilters(), ct);
        var seenChosen = await ChosenAsync(db.ChatRoomProjects.AsNoTracking(), ct);
        var allChosen = await ChosenAsync(db.ChatRoomProjects.AsNoTracking().IgnoreQueryFilters(), ct);

        var result = new List<CarriedRoom>();
        foreach (var x in rooms)
        {
            var r = x.Room;
            var seen = r.AllProjects ? seenBound.GetValueOrDefault(r.WorkspaceId, []) : seenChosen.GetValueOrDefault(r.Id, []);
            var all = r.AllProjects ? allBound.GetValueOrDefault(r.WorkspaceId, []) : allChosen.GetValueOrDefault(r.Id, []);

            var visible = seen.Where(keys.ContainsKey).Order().ToList();
            if (visible.Count == 0) continue;

            result.Add(new CarriedRoom(r, x.WorkspaceName, visible, visible.Select(p => keys[p]).ToList(), all.Count > visible.Count));
        }

        return result;
    }

    private static async Task<Dictionary<int, List<int>>> BoundAsync(IQueryable<EfHatchChatWorkspaceProject> query, CancellationToken ct) =>
        (await query.Select(p => new { p.WorkspaceId, p.ProjectId }).ToListAsync(ct))
            .GroupBy(p => p.WorkspaceId).ToDictionary(g => g.Key, g => g.Select(p => p.ProjectId).ToList());

    private static async Task<Dictionary<int, List<int>>> ChosenAsync(IQueryable<EfHatchChatRoomProject> query, CancellationToken ct) =>
        (await query.Select(p => new { p.RoomId, p.ProjectId }).ToListAsync(ct))
            .GroupBy(p => p.RoomId).ToDictionary(g => g.Key, g => g.Select(p => p.ProjectId).ToList());
}
