using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A ticket the <c>stuck</c> check has watched for the bound is told once: in a direct message to its project's only
/// owner, or else in the project's blockers channel. Called by
/// <see cref="GooseStuckCheck"/> in two halves, so the roster's own save never
/// lands in the middle of the check's changes: <see cref="PlanAsync"/> reads
/// (and may save, through the roster), <see cref="QueueAsync"/> only adds rows.
/// </summary>
/// <remarks>
/// <para><b>Who, directly.</b> The one person with the role <c>owner</c> on the project who
/// is still in Hatch, when they have a confirmed link in a workspace the project is bound to - the oldest, by
/// <see cref="EfHatchChatLink.ConfirmedAt"/> then id. A link with <see cref="EfHatchChatLink.StuckTickets"/> off is not one: that
/// owner has nowhere to be messaged, and is still tagged in the channel. Approvers do not count.</para>
/// <para><b>Otherwise, the channel.</b> Every other ticket goes to a room in a bound workspace named for the project:
/// its key, else its name with each space a hyphen, then <c>-blockers</c>, case aside. Its switches are not read, but a room on
/// chosen projects must have this one chosen. Hatch makes no room: with none, nothing is queued and nothing is
/// remembered, so a room added later is told on the next sweep if the ticket is still stuck. The post names the live
/// owners, tagging each with a confirmed link in the room's workspace.</para>
/// <para><b>Once, ever.</b> <c>ChatSubjects</c> remembers, keyed by the issue's
/// id, and only <see cref="ChatOutbox"/> writes it. A ticket already there, as a direct message or a post, is never told
/// again - not when it sticks again, not for a second reason, not for a new owner - and the message is never edited.</para>
/// <para>It never calls <c>SaveChangesAsync</c>; the roster may, to drop a link
/// whose person is gone, so <see cref="PlanAsync"/> is called before the caller
/// changes anything it tracks.</para>
/// </remarks>
public class StuckOwnerMessages(
    HatchContext db, ChatLinkRoster roster, ChatOutbox outbox, ChatLinks links, ILogger<StuckOwnerMessages> logger)
{
    /// <summary>The sentence for a ticket the board cannot say more about.</summary>
    internal const string NoReason = "The board cannot move it";

    /// <summary>One ticket past the bound. A null <paramref name="Title"/> is read from the database.</summary>
    public sealed record StuckTicket(long IssueId, string Key, int ProjectId, string? Title, string Reason, DateTimeOffset Since);

    /// <summary>A ticket with somebody to tell: the one link, chosen.</summary>
    public sealed record Planned(long IssueId, string Key, string Title, string Reason, DateTimeOffset Since, int LinkId);

    /// <summary>An owner as the channel post names them: tagged where <paramref name="MemberId"/> is set, named otherwise.</summary>
    public sealed record PlannedOwner(string Name, string? MemberId);

    /// <summary>A ticket to be told to its project's blockers channel: the room, chosen, and the owners to name.</summary>
    public sealed record PlannedRoom(
        long IssueId, string Key, string Title, string Reason, DateTimeOffset Since, int RoomId, int ProjectId,
        IReadOnlyList<PlannedOwner> Owners);

    /// <summary>
    /// What <see cref="PlanAsync"/> decided. <paramref name="NowhereToGo"/> counts tickets not yet told with neither
    /// a person nor a channel to send to.
    /// </summary>
    public sealed record Plan(IReadOnlyList<Planned> Send, int NowhereToGo, IReadOnlyList<PlannedRoom>? Channel = null)
    {
        public static Plan Empty { get; } = new([], 0);

        /// <summary>The tickets told to a channel.</summary>
        public IReadOnlyList<PlannedRoom> Post => Channel ?? [];
    }

    /// <summary>The subject a ticket is remembered under.</summary>
    internal static string SubjectOf(long issueId) => $"stuck:{issueId}";

    /// <summary>The most owners the channel post names before it says how many more.</summary>
    internal const int MostOwners = 10;

    /// <summary>The ending of the room's name that makes it the blockers channel.</summary>
    internal const string RoomSuffix = "-blockers";

    /// <summary>
    /// Which of <paramref name="over"/> are to be told, and where: directly through one link, or in the project's blockers channel.
    /// Reads, and may save through the roster; call it before the caller's own changes.
    /// </summary>
    public async Task<Plan> PlanAsync(IReadOnlyList<StuckTicket> over, CancellationToken ct)
    {
        if (over.Count == 0) return Plan.Empty;

        // 1. Once, ever: drop what is already remembered, either way. A ticket told in one place is not told in the other.
        var kinds = new[] { ChatOutbox.KindName(ChatMessageKind.Direct), ChatOutbox.KindName(ChatMessageKind.Blocker) };
        var subjects = over.Select(t => SubjectOf(t.IssueId)).ToList();
        var told = (await db.ChatSubjects.Where(s => kinds.Contains(s.Kind) && subjects.Contains(s.Subject))
            .Select(s => s.Subject).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var fresh = over.Where(t => !told.Contains(SubjectOf(t.IssueId))).ToList();
        if (fresh.Count == 0) return Plan.Empty;

        // 2. The live owners of each project. The query filter is for a request's
        // own scope, which a background sweep has none of.
        var projects = fresh.Select(t => t.ProjectId).Distinct().ToList();
        var owners = (await db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.Role == ProjectMemberRole.Owner && projects.Contains(m.ProjectId))
            .Select(m => new { m.ProjectId, m.PersonId })
            .ToListAsync(ct)).GroupBy(m => m.ProjectId).ToDictionary(g => g.Key, g => g.Select(m => m.PersonId).Distinct().ToList());

        var everyone = owners.Values.SelectMany(p => p).Distinct().ToList();
        var live = await roster.LiveAsync(everyone, ct);
        var names = await roster.NamesAsync(everyone.Where(live.Contains).ToList(), ct);
        var liveOwners = owners.ToDictionary(
            o => o.Key,
            o => o.Value.Where(live.Contains)
                .OrderBy(id => names.GetValueOrDefault(id, ""), StringComparer.Ordinal).ThenBy(id => id)
                .ToList());

        // 3. The workspaces each project is bound to, and each one's confirmed links. Each
        // workspace is read once per sweep: ConfirmedAsync is the one read for who may be written to.
        var bindings = (await db.ChatWorkspaceProjects.IgnoreQueryFilters().BoardsOnly()
            .Where(w => projects.Contains(w.ProjectId))
            .Select(w => new { w.ProjectId, w.WorkspaceId })
            .ToListAsync(ct)).GroupBy(w => w.ProjectId).ToDictionary(g => g.Key, g => g.Select(w => w.WorkspaceId).Distinct().ToList());

        var confirmed = new Dictionary<int, List<EfHatchChatLink>>();
        foreach (var workspaceId in bindings.Values.SelectMany(w => w).Distinct().OrderBy(w => w))
            confirmed[workspaceId] = await roster.ConfirmedAsync(workspaceId, ct);

        EfHatchChatLink? OldestLink(Guid person, IEnumerable<int> workspaces) =>
            workspaces.SelectMany(w => confirmed[w])
                .Where(l => l.PersonId == person && l.StuckTickets)
                .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id)
                .FirstOrDefault();

        // A project with exactly one live owner who has a link is told directly.
        var linkOf = new Dictionary<int, int>();
        foreach (var (projectId, people) in liveOwners)
        {
            if (people.Count != 1 || !bindings.TryGetValue(projectId, out var workspaces)) continue;
            if (OldestLink(people[0], workspaces) is { } chosen) linkOf[projectId] = chosen.Id;
        }

        // 4. Every other project's blockers channel, where there is one.
        var channelProjects = fresh.Select(t => t.ProjectId).Distinct().Where(p => !linkOf.ContainsKey(p)).ToList();
        var roomOf = await RoomsAsync(channelProjects, bindings, ct);

        var tellable = fresh.Where(t => linkOf.ContainsKey(t.ProjectId) || roomOf.ContainsKey(t.ProjectId)).ToList();

        // Titles the check did not have to hand (a step with no row).
        var missing = tellable.Where(t => t.Title is null).Select(t => t.IssueId).ToList();
        var titles = missing.Count == 0
            ? []
            : await db.Issues.IgnoreQueryFilters().BoardsOnly().Where(i => missing.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Title, ct);

        string TitleOf(StuckTicket t) => t.Title ?? titles.GetValueOrDefault(t.IssueId, t.Key);

        var send = new List<Planned>();
        var post = new List<PlannedRoom>();
        foreach (var t in tellable)
        {
            if (linkOf.TryGetValue(t.ProjectId, out var linkId))
            {
                send.Add(new Planned(t.IssueId, t.Key, TitleOf(t), t.Reason, t.Since, linkId));
                continue;
            }

            var room = roomOf[t.ProjectId];
            var people = liveOwners.GetValueOrDefault(t.ProjectId, []);
            var named = people
                .Where(names.ContainsKey)
                .Select(id => new PlannedOwner(
                    names[id], confirmed.GetValueOrDefault(room.WorkspaceId, []).Where(l => l.PersonId == id)
                        .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id).FirstOrDefault()?.MemberId))
                .ToList();
            post.Add(new PlannedRoom(t.IssueId, t.Key, TitleOf(t), t.Reason, t.Since, room.Id, t.ProjectId, named));
        }

        return new Plan(send, fresh.Count - tellable.Count, post);
    }

    /// <summary>
    /// Each project's blockers channel: a room in a workspace the project is bound to, named for the project's key
    /// or its name and <see cref="RoomSuffix"/>, case aside. A room on chosen projects must have this one chosen;
    /// its other switches do not matter. A key match beats a name match, then the room added first.
    /// </summary>
    private async Task<Dictionary<int, EfHatchChatRoom>> RoomsAsync(
        List<int> projectIds, Dictionary<int, List<int>> bindings, CancellationToken ct)
    {
        var found = new Dictionary<int, EfHatchChatRoom>();
        if (projectIds.Count == 0) return found;

        var named = await db.Projects.IgnoreQueryFilters().BoardsOnly().Where(p => projectIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Key, p.Name }).ToListAsync(ct);
        var keyName = named.ToDictionary(p => p.Id, p => p.Key.ToLowerInvariant() + RoomSuffix);
        var projectName = named.ToDictionary(p => p.Id, p => p.Name.Trim().ToLowerInvariant().Replace(' ', '-') + RoomSuffix);

        var targets = keyName.Values.Concat(projectName.Values).Distinct().ToList();
        var workspaces = projectIds.Where(bindings.ContainsKey).SelectMany(p => bindings[p]).Distinct().ToList();
        if (workspaces.Count == 0) return found;

        var rooms = await db.ChatRooms.IgnoreQueryFilters()
            .Where(r => workspaces.Contains(r.WorkspaceId) && targets.Contains(r.Name.ToLower()))
            .ToListAsync(ct);
        if (rooms.Count == 0) return found;

        var chosen = rooms.Where(r => !r.AllProjects).Select(r => r.Id).ToList();
        var ticked = (await db.ChatRoomProjects.IgnoreQueryFilters()
            .Where(c => chosen.Contains(c.RoomId) && projectIds.Contains(c.ProjectId))
            .Select(c => new { c.RoomId, c.ProjectId }).ToListAsync(ct))
            .Select(c => (c.RoomId, c.ProjectId)).ToHashSet();

        foreach (var projectId in projectIds)
        {
            if (!keyName.TryGetValue(projectId, out var byKey) || !bindings.TryGetValue(projectId, out var bound)) continue;

            var pick = rooms
                .Where(r => bound.Contains(r.WorkspaceId) && (r.AllProjects || ticked.Contains((r.Id, projectId))))
                .Select(r => (Room: r, Rank: r.Name.ToLowerInvariant() == byKey ? 0 : r.Name.ToLowerInvariant() == projectName[projectId] ? 1 : -1))
                .Where(m => m.Rank >= 0)
                .OrderBy(m => m.Rank).ThenBy(m => m.Room.CreatedAt).ThenBy(m => m.Room.Id)
                .FirstOrDefault();
            if (pick.Room is not null) found[projectId] = pick.Room;
        }

        return found;
    }

    /// <summary>
    /// Queues one message for each planned ticket - a direct message, or a post to the blockers channel - and returns how
    /// many were queued. A ticket whose message cannot be made is logged and left unremembered, and the rest go on.
    /// Adds rows; saves nothing.
    /// </summary>
    public async Task<int> QueueAsync(Plan plan, CancellationToken ct)
    {
        var queued = 0;
        foreach (var ticket in plan.Send)
        {
            try
            {
                // Built first: a throw here leaves no subject behind.
                var content = Build(ticket);
                await outbox.QueueToLinksAsync(ChatMessageKind.Direct, SubjectOf(ticket.IssueId), [ticket.LinkId], content, ct);
                queued++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The message about stuck ticket {Key} could not be made", ticket.Key);
            }
        }

        foreach (var ticket in plan.Post)
        {
            try
            {
                var content = BuildBlocker(ticket);
                await outbox.QueueToRoomAsync(
                    ChatMessageKind.Blocker, SubjectOf(ticket.IssueId), ticket.RoomId, content, ct, projectId: ticket.ProjectId);
                queued++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The post about stuck ticket {Key} could not be made", ticket.Key);
            }
        }

        return queued;
    }

    /// <summary>
    /// The message, as plain text: the provider escapes what it sends, so nothing is escaped here.
    /// </summary>
    internal virtual ChatMessageContent Build(Planned ticket) =>
        new($"{ticket.Key} is stuck: {OneLine(ticket.Title)}", null,
            [OneLine(ticket.Reason), $"Since {ChatText.When(ticket.Since)}"], [],
            TitleLink: links.Issue(ticket.Key) is { } url ? new ChatLink(ticket.Key, url) : null);

    /// <summary>
    /// The channel post: the direct message's lines, and an owners line when there are owners. An owner with a
    /// confirmed link is a tag; the rest are named. The line is a rich one, which the provider never cuts, so a tag is never split.
    /// </summary>
    internal virtual ChatMessageContent BuildBlocker(PlannedRoom ticket)
    {
        var rich = new List<IReadOnlyList<ChatSpan>>();
        if (ticket.Owners.Count > 0)
        {
            var spans = new List<ChatSpan> { new("Owners: ") };
            for (var i = 0; i < Math.Min(ticket.Owners.Count, MostOwners); i++)
            {
                if (i > 0) spans.Add(new ChatSpan(", "));
                var owner = ticket.Owners[i];
                spans.Add(owner.MemberId is { } id ? new ChatSpan($"@{OneLine(owner.Name)}", MemberId: id) : new ChatSpan(OneLine(owner.Name)));
            }

            if (ticket.Owners.Count > MostOwners) spans.Add(new ChatSpan($" and {ticket.Owners.Count - MostOwners} more"));
            rich.Add(spans);
        }

        return new($"{ticket.Key} is stuck: {OneLine(ticket.Title)}", null,
            [OneLine(ticket.Reason), $"Since {ChatText.When(ticket.Since)}"], [],
            TitleLink: links.Issue(ticket.Key) is { } url ? new ChatLink(ticket.Key, url) : null,
            Rich: rich.Count == 0 ? null : rich);
    }

    /// <summary>
    /// Why a ticket is stuck, in a sentence: a ready step no live runner can take names each runner and why;
    /// otherwise the queue's own sentence for the row.
    /// </summary>
    internal static string ReasonOf(ScanRow? row, Dispatch.ReadyStep? step, int liveRunnerCount)
    {
        if (liveRunnerCount > 0 && step is { Takers.Count: 0, Untaken.Count: > 0 })
            return "No live runner can take it - " + string.Join("; ", step.Untaken.Select(u => $"{u.Runner}: {u.Reason}"));

        return string.IsNullOrWhiteSpace(row?.Blocked) ? NoReason : row.Blocked;
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
