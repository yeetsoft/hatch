using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What <see cref="ReportPoster.ComposeAsync"/> found.</summary>
public enum ReportOutcome
{
    /// <summary>The room carries no project, or none of the ones it carries is left.</summary>
    CarriesNone,

    /// <summary>No ambition is running in the room's projects and none finished in the period.</summary>
    Nothing,

    /// <summary>There is a message to queue.</summary>
    Composed,
}

/// <summary>The message a report makes, or why there is none.</summary>
/// <param name="Content">The message, set only under <see cref="ReportOutcome.Composed"/>.</param>
public sealed record ComposedReport(ReportOutcome Outcome, ChatMessageContent? Content = null);

/// <summary>
/// What a room's progress report reads, shared by the route that posts one now and the job that posts
/// them on their day, so the two cannot disagree about which projects a room carries, how they are read,
/// or where the last post left off.
/// </summary>
public sealed class ReportPoster(
    HatchContext db, DbContextOptions<HatchContext> options, ChatLinks links, IActorDirectory actors, TimeProvider time)
{
    /// <summary>
    /// The ids of the projects a room carries - its workspace's bound projects under <c>AllProjects</c>,
    /// its chosen ones otherwise - or null where there is no such room. Read past the caller's scope, so
    /// "carries none" and "carries some the caller may not see" can be told apart; the ids go to the
    /// bounded read alone and none reaches a response.
    /// </summary>
    public async Task<List<int>?> CarriedAsync(int roomId, CancellationToken ct)
    {
        var room = await db.ChatRooms.AsNoTracking().Where(r => r.Id == roomId)
            .Select(r => new { r.WorkspaceId, r.AllProjects }).FirstOrDefaultAsync(ct);
        if (room is null) return null;

        var ids = room.AllProjects
            ? await db.ChatWorkspaceProjects.AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.WorkspaceId == room.WorkspaceId).Select(p => p.ProjectId).ToListAsync(ct)
            : await db.ChatRoomProjects.AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.RoomId == roomId).Select(p => p.ProjectId).ToListAsync(ct);

        return ids.Distinct().Order().ToList();
    }

    /// <summary>
    /// Reads the report for the projects <paramref name="carried"/> names, from <paramref name="start"/> to
    /// <paramref name="end"/>, and composes the message. The read is made in a context bounded to those
    /// projects, as the report file is: the caller's own would hide some, and a job's would reach an epic
    /// filed elsewhere under one of their ambitions.
    /// </summary>
    public async Task<ComposedReport> ComposeAsync(
        IReadOnlyCollection<int> carried, string writtenFor, TimeZoneInfo zone, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        if (carried.Count == 0) return new ComposedReport(ReportOutcome.CarriesNone);

        var scope = new RequestScope { Current = new VisibleProjects(false, carried.ToHashSet()) };
        await using var bounded = new HatchContext(options, scope);

        var projects = await bounded.Projects.AsNoTracking().OrderBy(p => p.Key).Select(p => new { p.Id, p.Key, p.Name }).ToListAsync(ct);
        if (projects.Count == 0) return new ComposedReport(ReportOutcome.CarriesNone);

        var read = await new AmbitionReads(bounded, actors, time).ReportBetweenAsync(
            projects.Select(p => p.Id).ToList(), start, end, AmbitionReportRead.Dates, ReportMessage.OffsetAt(zone, end), end, ct);
        if (read.Report.Ambitions.Count == 0) return new ComposedReport(ReportOutcome.Nothing);

        var keys = projects.Select(p => p.Key).ToList();
        var content = ReportMessage.Compose(
            read, projects.Select(p => new ReportMessage.Project(p.Key, p.Name)).ToList(), writtenFor, zone, links.Report(keys, start, end, writtenFor));

        return new ComposedReport(ReportOutcome.Composed, content);
    }

    /// <summary>
    /// Each room's last scheduled post: the latest one whose message was sent. A post that was dropped, or
    /// is still waiting, is not the last, so the next one covers from the one before it and the room misses
    /// no period. A room with none is left out. <c>To</c> is when the post was composed, which is where the
    /// next one picks up.
    /// </summary>
    public async Task<Dictionary<int, ReportCovers>> LastSentAsync(IReadOnlyCollection<int> roomIds, CancellationToken ct)
    {
        if (roomIds.Count == 0) return [];

        var report = ChatOutbox.KindName(ChatMessageKind.Report);
        var rows = await (
            from p in db.ChatRoomReportPosts.AsNoTracking()
            join m in db.ChatMessages.AsNoTracking() on p.Subject equals m.Subject
            where roomIds.Contains(p.RoomId) && m.Kind == report && m.SentRevision > 0 && m.SentRevision == m.Revision
            select new { p.RoomId, p.CoversFrom, p.CoversTo }).ToListAsync(ct);

        return rows
            .GroupBy(r => r.RoomId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CoversTo).Select(r => new ReportCovers(r.CoversFrom, r.CoversTo)).First());
    }
}
