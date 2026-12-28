using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a queued chat message is: the room switch it answers to.</summary>
public enum ChatMessageKind
{
    Changelog,
    Question,
    Problem,

    /// <summary>A direct message to one person, through a confirmed link. Never a room's.</summary>
    Direct,

    /// <summary>The progress report, to one room, whatever the room's switches say. No switch chooses it.</summary>
    Report,

    /// <summary>A stuck ticket, told to the project's blockers channel: one room, chosen by name. No switch chooses it.</summary>
    Blocker,

    /// <summary>The flow report, to one room, whatever the room's switches say. No switch chooses it.</summary>
    Flow,

    /// <summary>One project's readiness, to one room, whatever the room's switches say. No switch chooses it.</summary>
    Readiness,
}

/// <summary>
/// The file that goes under a message: its name and bytes, or one sentence saying
/// why there is none. Exactly one side is set.
/// </summary>
public sealed record ChatFile
{
    private ChatFile() { }

    public string? FileName { get; private init; }

    public byte[]? Bytes { get; private init; }

    public string? Sentence { get; private init; }

    public static ChatFile Of(string fileName, byte[] bytes) => new() { FileName = fileName, Bytes = bytes };

    public static ChatFile NotMade(string sentence) => new() { Sentence = sentence };
}

/// <summary>
/// Queues a message for the rooms that should hear it, in the caller's own unit
/// of work. It adds rows to the request's <see cref="HatchContext"/> and never
/// saves, so the rows land or fail with the write that caused them. Nothing is
/// sent here; the sender reads what is waiting.
/// </summary>
public sealed class ChatOutbox(HatchContext db, TimeProvider time)
{
    /// <summary>
    /// Queues <paramref name="content"/> about <paramref name="subject"/>.
    /// </summary>
    /// <param name="kind">Which room switch the message answers to.</param>
    /// <param name="subject">
    /// The caller's stable id for the thing, at most
    /// <see cref="EfHatchChatSubject.MaxSubjectLength"/> characters:
    /// <c>issue:{id}</c>, <c>comment:{id}</c>, <c>finding:{id}</c>.
    /// </param>
    /// <param name="projectId">
    /// The project the thing belongs to. Null is for <see cref="ChatMessageKind.Problem"/>
    /// only, and goes to rooms that take unowned problems.
    /// </param>
    /// <param name="exceptRoomId">A room to leave out. Only the first call for a subject reads it.</param>
    /// <param name="exceptWorkspaceId">A workspace whose every room is left out. Only the first call reads it.</param>
    /// <remarks>
    /// <para>The first call for a subject chooses the rooms now and adds one row
    /// each; finding no room is not an error. Every later call is a change: it
    /// edits the rows that exist and adds none, so a room set up afterwards never
    /// receives an edit as a fresh post. A dropped row is left alone. Equal content
    /// changes nothing. A row already sent goes back to waiting, with its backoff
    /// cleared; a row still waiting keeps its place.</para>
    /// </remarks>
    public Task QueueAsync(
        ChatMessageKind kind, string subject, int? projectId, ChatMessageContent content, CancellationToken ct,
        int? exceptRoomId = null, int? exceptWorkspaceId = null)
    {
        if (kind == ChatMessageKind.Direct)
            throw new ArgumentException("A direct message goes to links: use QueueToLinksAsync.", nameof(kind));
        if (kind == ChatMessageKind.Report)
            throw new ArgumentException("A report goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (kind == ChatMessageKind.Blocker)
            throw new ArgumentException("A blocker goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (kind == ChatMessageKind.Flow)
            throw new ArgumentException("A flow report goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (kind == ChatMessageKind.Readiness)
            throw new ArgumentException("A readiness post goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (projectId is null && kind != ChatMessageKind.Problem)
            throw new ArgumentException("Only a problem may belong to no project.", nameof(projectId));

        return QueueCoreAsync(kind, subject, projectId is { } p ? [p] : [], content, exceptRoomId, exceptWorkspaceId, ct);
    }

    /// <summary>
    /// Queues <paramref name="content"/> for a thing that belongs to several
    /// projects. A different name from <see cref="QueueAsync"/>, not an overload,
    /// since a null project would otherwise be ambiguous. Everything said there
    /// holds, except the rooms: they are the union over the projects - a room
    /// whose workspace is bound to any of them, and that takes every project or
    /// has chosen any of them - and a room hears it once, however many match.
    /// </summary>
    /// <remarks>
    /// The row's <c>ProjectId</c> is the lowest id among the projects that put
    /// the room in the union. Known limit: unbinding that one project from the
    /// workspace removes the row, though another of the projects still binds.
    /// </remarks>
    /// <param name="projectIds">At least one project; use <see cref="QueueAsync"/> with a null project for none.</param>
    /// <param name="exceptRoomId">A room to leave out. Only the first call for a subject reads it.</param>
    /// <param name="exceptWorkspaceId">A workspace whose every room is left out. Only the first call reads it.</param>
    public Task QueueForProjectsAsync(
        ChatMessageKind kind, string subject, IReadOnlyCollection<int> projectIds, ChatMessageContent content, CancellationToken ct,
        int? exceptRoomId = null, int? exceptWorkspaceId = null)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        if (kind == ChatMessageKind.Direct)
            throw new ArgumentException("A direct message goes to links: use QueueToLinksAsync.", nameof(kind));
        if (kind == ChatMessageKind.Report)
            throw new ArgumentException("A report goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (kind == ChatMessageKind.Blocker)
            throw new ArgumentException("A blocker goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (kind == ChatMessageKind.Flow)
            throw new ArgumentException("A flow report goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (kind == ChatMessageKind.Readiness)
            throw new ArgumentException("A readiness post goes to one room: use QueueToRoomAsync.", nameof(kind));
        if (projectIds.Count == 0)
            throw new ArgumentException("Name at least one project; a message about none is QueueAsync with a null project.", nameof(projectIds));

        return QueueCoreAsync(kind, subject, projectIds, content, exceptRoomId, exceptWorkspaceId, ct);
    }

    /// <summary>
    /// Queues <paramref name="content"/> as a direct message to each of these
    /// links, about <paramref name="subject"/>. The links are the caller's choice:
    /// who is eligible is not decided here. The first call for a subject adds one
    /// row per link, filed under the link's workspace and no project; every later
    /// call is a change, as in <see cref="QueueAsync"/>, so a link made afterwards
    /// never receives an edit as a fresh post.
    /// </summary>
    /// <param name="kind">Only <see cref="ChatMessageKind.Direct"/>.</param>
    /// <param name="linkIds">Read on the first call for the subject only.</param>
    /// <param name="parentMessageId">
    /// The row of a message already queued, which this one is a reply to: it is posted in that message's thread, and
    /// waits until the parent has been sent. Read on the first call for the subject only. It must be on the same
    /// link as every row this adds, or the call throws.
    /// </param>
    /// <param name="cannotWait">
    /// Whether the message reaches a person who is away. Read on the first call for the subject only.
    /// </param>
    /// <remarks>
    /// <para>The first call drops every link whose person is away (<see cref="AwayRule"/>) and holds each
    /// one (<see cref="HoldAsync"/>), so no sender can start a message to an away person by forgetting to
    /// ask. Where every link was dropped, the subject is not remembered: nothing was announced. A change
    /// drops nobody, since editing a message makes no sound.</para>
    /// </remarks>
    public async Task QueueToLinksAsync(
        ChatMessageKind kind, string subject, IReadOnlyCollection<int> linkIds, ChatMessageContent content, CancellationToken ct,
        long? parentMessageId = null, bool cannotWait = false)
    {
        ArgumentNullException.ThrowIfNull(linkIds);
        if (kind != ChatMessageKind.Direct)
            throw new ArgumentException("Only a direct message goes to links.", nameof(kind));

        ValidateSubject(subject, content);
        var kindName = KindName(kind);
        var json = content.Write();
        var now = time.GetUtcNow();

        if (!await KnowsAsync(kind, subject, ct))
        {
            var ids = linkIds.Distinct().ToArray();
            var links = ids.Length == 0
                ? []
                : await db.ChatLinks.Where(l => ids.Contains(l.Id)).OrderBy(l => l.Id).ToListAsync(ct);

            // Checked before the subject is added: a throw must not leave a known subject with no rows.
            if (parentMessageId is { } parent)
            {
                var parentLinks = await db.ChatMessages.AsNoTracking()
                    .Where(m => m.Id == parent).Select(m => m.LinkId).ToListAsync(ct);
                if (parentLinks.Count == 0 || links.Any(l => parentLinks[0] != l.Id))
                    throw new ArgumentException("A reply goes on the same link as the message it is a reply to.", nameof(parentMessageId));
            }

            var away = await QuestionOwnersAway.UntilAsync(db, links.Select(l => l.PersonId), now, ct);
            var held = links
                .Where(l => !AwayRule.MayReach(away.TryGetValue(l.PersonId, out var until) ? until : null, now, cannotWait))
                .ToList();
            foreach (var person in held.Select(l => l.PersonId).Distinct()) await HoldAsync(person, subject, ct);
            if (held.Count > 0 && held.Count == links.Count) return;
            links = links.Except(held).ToList();

            db.ChatSubjects.Add(new EfHatchChatSubject { Kind = kindName, Subject = subject, CreatedAt = now });

            foreach (var link in links)
            {
                db.ChatMessages.Add(new EfHatchChatMessage
                {
                    ParentId = parentMessageId,
                    LinkId = link.Id,
                    WorkspaceId = link.WorkspaceId,
                    ProjectId = null,
                    Kind = kindName,
                    Subject = subject,
                    Content = json,
                    Revision = 1,
                    SentRevision = 0,
                    QueuedAt = now,
                    PendingSince = now,
                });
            }

            return;
        }

        await ChangeAsync(kindName, subject, json, now, ct);
    }

    /// <summary>
    /// Records that the message about <paramref name="subject"/> was not sent to this person because they
    /// are away: once for each person and subject. Adds a row; saves nothing.
    /// </summary>
    public async Task HoldAsync(Guid personId, string subject, CancellationToken ct)
    {
        if (db.ChatHeldMessages.Local.Any(h => h.PersonId == personId && h.Subject == subject)
            || await db.ChatHeldMessages.AnyAsync(h => h.PersonId == personId && h.Subject == subject, ct))
            return;

        db.ChatHeldMessages.Add(new EfHatchChatHeldMessage { PersonId = personId, Subject = subject, HeldAt = time.GetUtcNow() });
    }

    /// <summary>
    /// Queues <paramref name="content"/> as a report to this one room, about
    /// <paramref name="subject"/>. The room is the caller's choice and is not
    /// matched against its switches or projects: a person asked for it. One
    /// subject row and one message row are added, filed under the room's
    /// workspace and no project; nothing is saved here.
    /// </summary>
    /// <param name="kind">
    /// <see cref="ChatMessageKind.Report"/> or <see cref="ChatMessageKind.Flow"/>, filed under no project, or <see cref="ChatMessageKind.Blocker"/>
    /// or <see cref="ChatMessageKind.Readiness"/>, filed under <paramref name="projectId"/>: unbinding that project from the room's
    /// workspace then removes a post still waiting.
    /// </param>
    /// <param name="subject">Unique to the post, so no later post edits this one.</param>
    /// <param name="projectId">Required for a blocker and a readiness post, and not allowed for a report.</param>
    /// <param name="file">
    /// A file to send under the message, or the sentence saying why there is none. It is added with the
    /// message, in the same unit of work, and only by a first call: a change attaches nothing.
    /// </param>
    /// <remarks>
    /// A subject already known takes the change half, as in <see cref="QueueAsync"/>.
    /// The route that posts one now never repeats a subject, so it never gets there.
    /// </remarks>
    public async Task QueueToRoomAsync(
        ChatMessageKind kind, string subject, int roomId, ChatMessageContent content, CancellationToken ct,
        ChatFile? file = null, int? projectId = null)
    {
        if (kind is not (ChatMessageKind.Report or ChatMessageKind.Flow or ChatMessageKind.Blocker or ChatMessageKind.Readiness))
            throw new ArgumentException("Only a report, a flow report, a blocker or a readiness post goes to one chosen room.", nameof(kind));
        if (kind == ChatMessageKind.Blocker && projectId is null)
            throw new ArgumentException("A blocker belongs to a project.", nameof(projectId));
        if (kind == ChatMessageKind.Readiness && projectId is null)
            throw new ArgumentException("A readiness post belongs to a project.", nameof(projectId));
        if (kind is ChatMessageKind.Report or ChatMessageKind.Flow && projectId is not null)
            throw new ArgumentException("A report belongs to no project.", nameof(projectId));

        ValidateSubject(subject, content);
        var kindName = KindName(kind);
        var json = content.Write();
        var now = time.GetUtcNow();

        if (await KnowsAsync(kind, subject, ct))
        {
            await ChangeAsync(kindName, subject, json, now, ct);
            return;
        }

        var room = await db.ChatRooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, ct)
            ?? throw new ArgumentException($"No chat room {roomId}.", nameof(roomId));

        db.ChatSubjects.Add(new EfHatchChatSubject { Kind = kindName, Subject = subject, CreatedAt = now });
        var message = new EfHatchChatMessage
        {
            RoomId = room.Id,
            WorkspaceId = room.WorkspaceId,
            ProjectId = projectId,
            Kind = kindName,
            Subject = subject,
            Content = json,
            Revision = 1,
            SentRevision = 0,
            QueuedAt = now,
            PendingSince = now,
        };
        db.ChatMessages.Add(message);

        if (file is null) return;

        // Linked by the navigation: the message has no id until the caller saves.
        db.ChatMessageFiles.Add(new EfHatchChatMessageFile
        {
            Message = message,
            WorkspaceId = room.WorkspaceId,
            FileName = file.FileName,
            Bytes = file.Bytes,
            LastRefusal = file.Sentence is null ? null : ChatSendJob.Short(file.Sentence),
        });
    }

    /// <summary>
    /// Whether a first call has already been made for this subject: it is
    /// tracked by this unit of work or stored. A change is not a first call, so a
    /// caller that wants to say something only about a thing it announced asks first.
    /// </summary>
    public async Task<bool> KnowsAsync(ChatMessageKind kind, string subject, CancellationToken ct)
    {
        var kindName = KindName(kind);
        return db.ChatSubjects.Local.Any(s => s.Kind == kindName && s.Subject == subject)
            || await db.ChatSubjects.AnyAsync(s => s.Kind == kindName && s.Subject == subject, ct);
    }

    private async Task QueueCoreAsync(
        ChatMessageKind kind, string subject, IReadOnlyCollection<int> projectIds, ChatMessageContent content,
        int? exceptRoomId, int? exceptWorkspaceId, CancellationToken ct)
    {
        ValidateSubject(subject, content);

        var kindName = KindName(kind);
        var json = content.Write();
        var now = time.GetUtcNow();

        if (!await KnowsAsync(kind, subject, ct))
        {
            // The rooms are read before the subject is added: a throw in the
            // read must not leave a known subject with no rows, which no later
            // call would ever choose a room for.
            var rooms = await RoomsAsync(kind, projectIds, exceptRoomId, exceptWorkspaceId, ct);

            db.ChatSubjects.Add(new EfHatchChatSubject { Kind = kindName, Subject = subject, CreatedAt = now });

            foreach (var (room, projectId) in rooms)
            {
                db.ChatMessages.Add(new EfHatchChatMessage
                {
                    RoomId = room.Id,
                    WorkspaceId = room.WorkspaceId,
                    ProjectId = projectId,
                    Kind = kindName,
                    Subject = subject,
                    Content = json,
                    Revision = 1,
                    SentRevision = 0,
                    QueuedAt = now,
                    PendingSince = now,
                });
            }

            return;
        }

        await ChangeAsync(kindName, subject, json, now, ct);
    }

    internal static string KindName(ChatMessageKind kind) => kind.ToString().ToLowerInvariant();

    private static void ValidateSubject(string subject, ChatMessageContent content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(content);
        if (subject.Length > EfHatchChatSubject.MaxSubjectLength)
            throw new ArgumentException($"A chat subject is at most {EfHatchChatSubject.MaxSubjectLength} characters.", nameof(subject));
    }

    /// <summary>The change half, shared by every destination: edits each row of this kind and subject.</summary>
    private async Task ChangeAsync(string kindName, string subject, string json, DateTimeOffset now, CancellationToken ct)
    {
        // The tracked rows cover what this unit of work has added and the query
        // covers the rest; a row in both is the one instance.
        var rows = await db.ChatMessages.IgnoreQueryFilters().BoardsOnly(db)
            .Where(m => m.Kind == kindName && m.Subject == subject)
            .ToListAsync(ct);
        foreach (var added in db.ChatMessages.Local.Where(m => m.Kind == kindName && m.Subject == subject))
            if (!rows.Contains(added)) rows.Add(added);

        foreach (var row in rows)
        {
            // A row being deleted in this unit of work (its link's person is gone) is not edited.
            if (row.DroppedAt is not null || row.Content == json || db.Entry(row).State == EntityState.Deleted) continue;

            var wasSent = row.SentRevision == row.Revision;
            row.Content = json;
            row.Revision++;

            if (wasSent)
            {
                row.PendingSince = now;
                row.NextAttemptAt = null;
                row.Attempts = 0;
                row.LastRefusal = null;
            }
        }
    }

    /// <summary>
    /// The rooms that carry a message of this kind about these projects, each
    /// with the project its row is filed under: the switch is on, the room's
    /// workspace is bound to the project, and the room takes every project or has
    /// chosen it. No project means a problem for the rooms that take unowned ones.
    /// A room matching several projects is one row, filed under the lowest id.
    /// Read without the caller's scope, so who is writing never changes who hears.
    /// </summary>
    private async Task<List<(EfHatchChatRoom Room, int? ProjectId)>> RoomsAsync(
        ChatMessageKind kind, IReadOnlyCollection<int> projectIds, int? exceptRoomId, int? exceptWorkspaceId, CancellationToken ct)
    {
        var rooms = db.ChatRooms.IgnoreQueryFilters().AsQueryable();
        if (exceptRoomId is { } skipRoom) rooms = rooms.Where(r => r.Id != skipRoom);
        if (exceptWorkspaceId is { } skipWorkspace) rooms = rooms.Where(r => r.WorkspaceId != skipWorkspace);

        if (projectIds.Count == 0)
        {
            var unowned = await rooms.Where(r => r.UnownedProblems).OrderBy(r => r.Id).ToListAsync(ct);
            return unowned.Select(r => (r, (int?)null)).ToList();
        }

        rooms = kind switch
        {
            ChatMessageKind.Changelog => rooms.Where(r => r.Changelog),
            ChatMessageKind.Question => rooms.Where(r => r.Questions),
            _ => rooms.Where(r => r.Problems),
        };

        var ids = projectIds.Distinct().OrderBy(id => id).ToArray();

        var bound = (await db.ChatWorkspaceProjects.IgnoreQueryFilters().BoardsOnly()
            .Where(w => ids.Contains(w.ProjectId))
            .Select(w => new { w.WorkspaceId, w.ProjectId })
            .ToListAsync(ct)).Select(w => (w.WorkspaceId, w.ProjectId)).ToHashSet();
        var boundWorkspaces = bound.Select(b => b.WorkspaceId).Distinct().ToArray();

        var chosen = (await db.ChatRoomProjects.IgnoreQueryFilters().BoardsOnly(db)
            .Where(p => ids.Contains(p.ProjectId))
            .Select(p => new { p.RoomId, p.ProjectId })
            .ToListAsync(ct)).Select(p => (p.RoomId, p.ProjectId)).ToHashSet();

        var candidates = await rooms
            .Where(r => boundWorkspaces.Contains(r.WorkspaceId))
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var found = new List<(EfHatchChatRoom, int?)>();
        foreach (var room in candidates)
        {
            // ids is ascending, so the first match is the lowest.
            foreach (var id in ids)
            {
                if (!bound.Contains((room.WorkspaceId, id))) continue;
                if (!room.AllProjects && !chosen.Contains((room.Id, id))) continue;

                found.Add((room, id));
                break;
            }
        }

        return found;
    }
}
