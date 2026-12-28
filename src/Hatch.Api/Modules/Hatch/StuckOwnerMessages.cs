using System.Globalization;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A ticket the <c>stuck</c> check has watched for the bound is told once: in a direct message to its project's only
/// owner, or else in the project's blockers channel. That one message is then kept current. Called by
/// <see cref="GooseStuckCheck"/> in halves, so the roster's own save never lands in the middle of the check's
/// changes: <see cref="PlanAsync"/> reads (and may save, through the roster) and <see cref="ReadWaitsAsync"/> reads;
/// <see cref="QueueAsync"/> and <see cref="ReconcileAsync"/> only add and change rows.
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
/// <para><b>Away.</b> An only owner who is away (<see cref="AwayRule"/>) is not messaged: the ticket goes to the channel,
/// and the message is held for them. A post names an away owner with the date and never tags them, since a tag
/// reaches them.</para>
/// <para><b>Once, ever.</b> <c>ChatSubjects</c> remembers, keyed by the issue's
/// id, and only <see cref="ChatOutbox"/> writes it. A ticket already there, as a direct message or a post, is never told
/// again - not when it sticks again, not for a second reason, not for a new owner. A ticket remembered as
/// <c>stuck:{id}</c> was told before its message was kept current, and that message is left as it was. Where a proposal
/// message about the ticket went to the same person first, the message is a reply in that thread
/// (<see cref="PartProposalMessages"/>); it is still sent once, and still <c>ticket:{id}</c>.</para>
/// <para><b>Kept current.</b> A ticket told as <c>ticket:{id}</c> has its message edited: the direct message follows
/// the ticket's item in the waiting list (<see cref="TicketMessages"/>), and either kind says how the wait ended and
/// is edited back if the ticket waits again. A post keeps its own text while the ticket waits. A direct message whose
/// person has left Hatch or no longer sees the project is left alone.</para>
/// <para>It never calls <c>SaveChangesAsync</c>; the roster may, to drop a link
/// whose person is gone, so <see cref="PlanAsync"/> is called before the caller
/// changes anything it tracks.</para>
/// </remarks>
public class StuckOwnerMessages(
    HatchContext db, ChatLinkRoster roster, ChatOutbox outbox, ChatLinks links, TicketMessages tickets,
    IOptions<AuthOptions> auth, TimeProvider time, ILogger<StuckOwnerMessages> logger)
{
    /// <summary>The sentence for a ticket the board cannot say more about.</summary>
    internal const string NoReason = "The board cannot move it";

    /// <summary>One ticket past the bound. A null <paramref name="Title"/> is read from the database.</summary>
    public sealed record StuckTicket(long IssueId, string Key, int ProjectId, string? Title, string Reason, DateTimeOffset Since);

    /// <summary>A ticket with somebody to tell: the one link, chosen.</summary>
    public sealed record Planned(long IssueId, string Key, string Title, string Reason, DateTimeOffset Since, int LinkId);

    /// <summary>
    /// An owner as the channel post names them: tagged where <paramref name="MemberId"/> is set, named otherwise, with
    /// <paramref name="AwayUntil"/> said where they are away.
    /// </summary>
    public sealed record PlannedOwner(string Name, string? MemberId, DateTimeOffset? AwayUntil = null);

    /// <summary>A ticket to be told to its project's blockers channel: the room, chosen, and the owners to name.</summary>
    public sealed record PlannedRoom(
        long IssueId, string Key, string Title, string Reason, DateTimeOffset Since, int RoomId, int ProjectId,
        IReadOnlyList<PlannedOwner> Owners);

    /// <summary>A direct message not sent because its person is away.</summary>
    public sealed record HeldFor(Guid PersonId, long IssueId);

    /// <summary>
    /// What <see cref="PlanAsync"/> decided. <paramref name="NowhereToGo"/> counts tickets not yet told with neither
    /// a person nor a channel to send to.
    /// </summary>
    public sealed record Plan(IReadOnlyList<Planned> Send, int NowhereToGo, IReadOnlyList<PlannedRoom>? Channel = null)
    {
        /// <summary>The messages to record as held.</summary>
        public IReadOnlyList<HeldFor> Held { get; init; } = [];

        public static Plan Empty { get; } = new([], 0);

        /// <summary>The tickets told to a channel.</summary>
        public IReadOnlyList<PlannedRoom> Post => Channel ?? [];
    }

    private const string TicketPrefix = "ticket:";

    /// <summary>The subject a ticket is remembered under.</summary>
    internal static string SubjectOf(long issueId) => $"{TicketPrefix}{issueId}";

    /// <summary>The subject of a ticket told before its message was kept current. Still told, never edited.</summary>
    internal static string OldSubjectOf(long issueId) => $"stuck:{issueId}";

    /// <summary>
    /// The live owners of each of <paramref name="projects"/>, in the order they are named, and every live owner's name.
    /// The query filter is for a request's own scope, which a background sweep has none of, so it is passed.
    /// </summary>
    internal static async Task<(Dictionary<int, List<Guid>> Owners, Dictionary<Guid, string> Names)> LiveOwnersAsync(
        HatchContext db, ChatLinkRoster roster, IReadOnlyCollection<int> projects, CancellationToken ct)
    {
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

        return (liveOwners, names);
    }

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
        var subjects = over.SelectMany(t => new[] { SubjectOf(t.IssueId), OldSubjectOf(t.IssueId) }).ToList();
        var told = (await db.ChatSubjects.Where(s => kinds.Contains(s.Kind) && subjects.Contains(s.Subject))
            .Select(s => s.Subject).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var fresh = over.Where(t => !told.Contains(SubjectOf(t.IssueId)) && !told.Contains(OldSubjectOf(t.IssueId))).ToList();
        if (fresh.Count == 0) return Plan.Empty;

        // 2. The live owners of each project.
        var projects = fresh.Select(t => t.ProjectId).Distinct().ToList();
        var (liveOwners, names) = await LiveOwnersAsync(db, roster, projects, ct);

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

        var now = time.GetUtcNow();
        var away = await QuestionOwnersAway.UntilAsync(db, liveOwners.Values.SelectMany(p => p), now, ct);
        DateTimeOffset? AwayUntil(Guid person) => away.TryGetValue(person, out var until) ? until : null;

        // A project with exactly one live owner who has a link is told directly, unless they are away: then
        // the channel is told, and the message is held for them.
        var linkOf = new Dictionary<int, int>();
        var awayOwnerOf = new Dictionary<int, Guid>();
        foreach (var (projectId, people) in liveOwners)
        {
            if (people.Count != 1 || !bindings.TryGetValue(projectId, out var workspaces)) continue;
            if (OldestLink(people[0], workspaces) is not { } chosen) continue;

            if (AwayRule.MayReach(AwayUntil(people[0]), now)) linkOf[projectId] = chosen.Id;
            else awayOwnerOf[projectId] = people[0];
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

        // Held whether or not there is a channel to post to instead.
        var held = fresh.Where(t => awayOwnerOf.ContainsKey(t.ProjectId))
            .Select(t => new HeldFor(awayOwnerOf[t.ProjectId], t.IssueId))
            .ToList();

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
                    names[id],
                    AwayRule.MayReach(AwayUntil(id), now)
                        ? confirmed.GetValueOrDefault(room.WorkspaceId, []).Where(l => l.PersonId == id)
                            .OrderBy(l => l.ConfirmedAt).ThenBy(l => l.Id).FirstOrDefault()?.MemberId
                        : null,
                    AwayUntil(id)))
                .ToList();
            post.Add(new PlannedRoom(t.IssueId, t.Key, TitleOf(t), t.Reason, t.Since, room.Id, t.ProjectId, named));
        }

        return new Plan(send, fresh.Count - tellable.Count, post) { Held = held };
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
    /// What waits on a person, read once for <see cref="QueueAsync"/> and <see cref="ReconcileAsync"/>. The read is
    /// the whole waiting list, so it is made only where there is a message to write or one to keep current.
    /// </summary>
    public async Task<TicketWaits> ReadWaitsAsync(Plan plan, CancellationToken ct) =>
        plan.Send.Count > 0 || await Kept().AnyAsync(ct) ? await tickets.ReadAsync(ct) : TicketWaits.None;

    /// <summary>
    /// Queues one message for each planned ticket - a direct message, or a post to the blockers channel - and returns how
    /// many were queued. A ticket whose message cannot be made is logged and left unremembered, and the rest go on.
    /// Adds rows; saves nothing.
    /// </summary>
    public async Task<int> QueueAsync(Plan plan, TicketWaits waits, CancellationToken ct)
    {
        foreach (var held in plan.Held)
            await outbox.HoldAsync(held.PersonId, SubjectOf(held.IssueId), ct);

        // The thread a proposal about the ticket began for that person, where there is one: this message is a reply in it.
        // A ticket already told is not planned, so the root can only be a proposal's.
        var roots = plan.Send.Count == 0
            ? []
            : await PartProposalMessages.ThreadRootsAsync(db, plan.Send.Select(t => t.IssueId).Distinct().ToList(), ct);

        var queued = 0;
        foreach (var ticket in plan.Send)
        {
            try
            {
                // Built first: a throw here leaves no subject behind.
                var content = Build(ticket, waits);
                long? parent = roots.TryGetValue((ticket.IssueId, ticket.LinkId), out var root) ? root : null;
                await outbox.QueueToLinksAsync(ChatMessageKind.Direct, SubjectOf(ticket.IssueId), [ticket.LinkId], content, ct, parent);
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
    /// Edits every message that is kept current and no longer says what is so. Called after <see cref="QueueAsync"/>,
    /// whose new rows are not saved yet and so are not read here. A message that would read the same is not touched:
    /// <see cref="ChatOutbox"/> compares. Adds and changes rows; saves nothing.
    /// </summary>
    public async Task ReconcileAsync(TicketWaits waits, CancellationToken ct)
    {
        var rows = await Kept()
            .Select(m => new { m.Kind, m.Subject, m.Content, m.RoomId, m.ProjectId, m.PendingSince, m.LinkId })
            .ToListAsync(ct);
        if (rows.Count == 0) return;

        var ids = rows.Select(r => IssueIdOf(r.Subject)).OfType<long>().Distinct().ToList();
        var issues = await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, i.ProjectId, ProjectKey = i.Project!.Key, i.Number, i.Title })
            .ToDictionaryAsync(i => i.Id, ct);

        var linkIds = rows.Where(r => r.LinkId != null).Select(r => r.LinkId!.Value).Distinct().ToList();
        var personOf = await db.ChatLinks.AsNoTracking()
            .Where(l => linkIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.PersonId, ct);
        var live = await roster.LiveAsync(personOf.Values.Distinct().ToList(), ct);

        var direct = ChatOutbox.KindName(ChatMessageKind.Direct);
        var now = time.GetUtcNow();

        foreach (var row in rows)
        {
            if (IssueIdOf(row.Subject) is not { } id || !issues.TryGetValue(id, out var issue)) continue;
            if (ChatMessageContent.Read(row.Content) is not { } said) continue;

            var key = IssueKey.Format(issue.ProjectKey, issue.Number);
            var item = waits.Items.GetValueOrDefault(key);
            var ended = TicketMessages.IsEnded(said);

            // Ended and still nothing waits: rebuilding it would only move the time.
            if (ended && item is null) continue;

            try
            {
                if (row.Kind == direct)
                {
                    if (row.LinkId is not { } linkId || !personOf.TryGetValue(linkId, out var person)) continue;

                    // An edit carries the ticket's text as it is now, to somebody who may have left, or lost the
                    // project, since they were told.
                    if (!live.Contains(person) || !await PersonScope.SeesAsync(db, auth, person, issue.ProjectId, ct)) continue;

                    var content = item is null
                        ? tickets.Ended(key, issue.Title, await tickets.EndedLineAsync(id, row.PendingSince, now, ct))
                        : tickets.Waits(key, issue.Title, item, waits.Questions.GetValueOrDefault(id));
                    await outbox.QueueToLinksAsync(ChatMessageKind.Direct, row.Subject, [], content, ct);
                }
                else if (row.RoomId is { } roomId && ended != (item is null))
                {
                    // The post's own text, with the ending added under it or taken off again.
                    var content = said with
                    {
                        Lines = item is null
                            ? [.. said.Lines, await tickets.EndedLineAsync(id, row.PendingSince, now, ct)]
                            : [.. said.Lines.SkipLast(1)],
                    };
                    await outbox.QueueToRoomAsync(
                        ChatMessageKind.Blocker, row.Subject, roomId, content, ct, projectId: row.ProjectId);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The message about ticket {Key} could not be kept current", key);
            }
        }
    }

    /// <summary>The messages that are kept current: told as <c>ticket:{id}</c>, and not given up on.</summary>
    private IQueryable<EfHatchChatMessage> Kept()
    {
        var kinds = new[] { ChatOutbox.KindName(ChatMessageKind.Direct), ChatOutbox.KindName(ChatMessageKind.Blocker) };
        return db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db).AsNoTracking()
            .Where(m => kinds.Contains(m.Kind) && m.Subject.StartsWith(TicketPrefix) && m.DroppedAt == null);
    }

    private static long? IssueIdOf(string subject) =>
        long.TryParse(subject.AsSpan(TicketPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    /// <summary>
    /// The direct message, as plain text: the provider escapes what it sends, so nothing is escaped here.
    /// </summary>
    internal virtual ChatMessageContent Build(Planned ticket, TicketWaits waits) =>
        waits.Items.TryGetValue(ticket.Key, out var item)
            ? tickets.Waits(ticket.Key, ticket.Title, item, waits.Questions.GetValueOrDefault(ticket.IssueId))
            : tickets.Stuck(ticket.Key, ticket.Title, ticket.Reason, ticket.Since);

    /// <summary>
    /// The channel post: the reason, since when, and an owners line when there are owners. An owner with a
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
                if (owner.AwayUntil is { } until) spans.Add(new ChatSpan($" (away until {ChatText.When(until)})"));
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

    private static string OneLine(string text) => TicketMessages.OneLine(text);
}
