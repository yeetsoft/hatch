using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Which way a press on a button of a filing reply went. Only <see cref="Changed"/> writes anything.</summary>
public enum FixCase
{
    /// <summary>Not a button this story draws: a <c>hatch.answer:</c> press, or anything else. No reply.</summary>
    Ignored,

    /// <summary>The ticket was changed, or filed from an ask, and the reply edited. No reply to the presser.</summary>
    Changed,

    /// <summary>The ticket already was what the button says. Nothing written.</summary>
    Unchanged,

    /// <summary>No reply of ours matches the room and message, or its ticket is gone.</summary>
    NoSuchReply,

    /// <summary>The ticket has left the column it was filed in, or has a parent or children: it is corrected in Hatch.</summary>
    Left,

    /// <summary>The linked person cannot see the ticket's project, or the one asked for.</summary>
    CannotSee,

    /// <summary>The project asked for is not bound to this workspace, or is not a board.</summary>
    NotBound,

    /// <summary>The reply no longer waits for a project: it was filed, or is too old.</summary>
    AskClosed,

    /// <summary>The project could not be given a number, or the workspace's token cannot be opened.</summary>
    NotDone,

    /// <summary>A button of a command's private answer, pressed by somebody but the person who ran the command.</summary>
    NotYours,

    /// <summary>A button of a command's private answer, pressed after <see cref="ChatMentionFiler.AskLifetime"/> from when it was sent.</summary>
    Expired,
}

/// <summary>What a press came to, with what a reply to the presser needs.</summary>
/// <param name="IssueKey">The ticket's key, for <see cref="FixCase.Left"/>.</param>
public sealed record FixOutcome(FixCase Case, string? IssueKey = null);

/// <summary>
/// Corrects a ticket filed from chat, from a press on a button of its reply: its type, or its project,
/// or - on an ask - files it. The ticket is found by the message the button is on, never by anything
/// in the button, so a press cannot name another ticket. A command's private answer is on no message of
/// ours: its button names the stored row, which must be a command's in the same room, and is the
/// typist's alone for a day.
/// </summary>
/// <remarks>
/// <para>Like <see cref="ChatMentionFiler"/>, it has no request behind it, so the query filters hide
/// nothing from it, and who may see a project is <see cref="PersonScope"/>'s to say for the
/// linked person. A member with no link is not refused: anybody in the channel may file, and the
/// ticket was filed in their name or their Slack name.</para>
///
/// <para>A press changes only a ticket still in the column it was filed in with no parent and no
/// children, so a correction never reshapes work somebody has begun. The change is the event a person's
/// edit in Hatch writes, by the linked person's name, else the member's. Nothing here logs the press's
/// reply address or any message's words.</para>
/// </remarks>
public sealed partial class ChatFilingFixes(
    HatchContext db, ChatMentionFiler filer, IChatProvider provider, ChatLinks links, IOptions<AuthOptions> auth,
    TimeProvider time, ILogger<ChatFilingFixes> logger)
{
    private readonly ChatTypeReaction typeReaction = new(provider);

    /// <summary>Same bound as <c>IssuesController.MintAttempts</c>, for the same reason.</summary>
    private const int MintAttempts = 5;

    public async Task<FixOutcome> ApplyAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(press);

        if (ChatFixAction.Read(press.ActionId) is not { } target) return new FixOutcome(FixCase.Ignored);

        if (target.Kind == ChatFixKind.Ask)
            return new FixOutcome(await filer.FileFromAskAsync(workspaceId, press, target.ProjectId, ct, target.AskId) ? FixCase.Changed : FixCase.AskClosed);

        // The reply is the ticket's: found by where the button is, never by what it says. A command's
        // private answer is on no message of ours, so there its button names the stored row, and the row
        // must be one of a command's, in this room, so a button cannot name a thread's reply.
        var byCommand = target.AskId > 0;
        var rowId = target.AskId;
        var row = byCommand
            ? await db.ChatFilingReplies.AsNoTracking().FirstOrDefaultAsync(
                r => r.Id == rowId && r.WorkspaceId == workspaceId && r.ChannelId == press.ChannelId
                    && r.IssueId != null && r.MessageId.StartsWith(ChatMentionFiler.CommandAskPrefix), ct)
            : await db.ChatFilingReplies.AsNoTracking().FirstOrDefaultAsync(
                r => r.WorkspaceId == workspaceId && r.ChannelId == press.ChannelId && r.MessageId == press.MessageId
                    && r.IssueId != null, ct);
        var issue = row is null
            ? null
            : await db.Issues.Include(i => i.Project).FirstOrDefaultAsync(i => i.Id == row.IssueId, ct);
        if (row is null || issue is null) return new FixOutcome(FixCase.NoSuchReply);

        var key = IssueKey.Format(issue.Project!.Key, issue.Number);
        if (byCommand)
        {
            // Only the person who ran the command may use its buttons, and only for a day after it was sent.
            if (row.MemberId != press.MemberId) return new FixOutcome(FixCase.NotYours);
            if (time.GetUtcNow() - row.CreatedAt > ChatMentionFiler.AskLifetime) return new FixOutcome(FixCase.Expired, key);
        }

        var broken = issue.ParentId != null || await db.Issues.AnyAsync(c => c.ParentId == issue.Id, ct);
        if (issue.StatusId != row.StatusId || broken) return new FixOutcome(FixCase.Left, key);

        var personId = await db.ChatLinks.AsNoTracking().Confirmed()
            .Where(l => l.WorkspaceId == workspaceId && l.MemberId == press.MemberId)
            .OrderBy(l => l.Id)
            .Select(l => (Guid?)l.PersonId)
            .FirstOrDefaultAsync(ct);
        if (personId is { } person && !await PersonScope.SeesAsync(db, auth, person, issue.ProjectId, ct))
            return new FixOutcome(FixCase.CannotSee);

        if (await filer.OpenAsync(workspaceId, ct) is not var (workspace, token)) return new FixOutcome(FixCase.NotDone);

        EfHatchProject? destination = null;
        if (target.Kind == ChatFixKind.Project)
        {
            if (target.ProjectId == issue.ProjectId) return new FixOutcome(FixCase.Unchanged);

            destination = await db.Projects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == target.ProjectId && p.Kind == ProjectKinds.Board, ct);
            if (destination is null || !await db.ChatWorkspaceProjects.AnyAsync(
                    p => p.WorkspaceId == workspaceId && p.ProjectId == target.ProjectId, ct))
                return new FixOutcome(FixCase.NotBound, key);

            if (personId is { } seeing && !await PersonScope.SeesAsync(db, auth, seeing, destination.Id, ct))
                return new FixOutcome(FixCase.CannotSee);
        }
        else if (target.Type == issue.Type)
        {
            return new FixOutcome(FixCase.Unchanged);
        }

        var actor = await filer.ActorAsync(workspaceId, token, press.MemberId, ct, ct);
        var now = time.GetUtcNow();

        if (destination is null)
        {
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.Retyped,
                Payload = JsonSerializer.Serialize(new { from = issue.Type, to = target.Type }),
                At = now,
            });
            issue.Type = target.Type!;
            issue.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        else if (!await MoveAsync(issue.Id, destination.Id, actor, now, ct))
        {
            return new FixOutcome(FixCase.NotDone);
        }

        // Read again: a move rekeys the ticket, and either change is what the reply now says.
        var changed = await db.Issues.AsNoTracking().Include(i => i.Project).FirstAsync(i => i.Id == issue.Id, ct);
        var bound = await filer.BoundProjectsAsync(workspaceId, ct);
        // A ticket moved since to a project the workspace does not carry is not named in the channel, as
        // ChatFiledReplySyncJob does not name it: the press still changes it, and the reply stays as it was.
        if (bound.FirstOrDefault(p => p.Id == changed.ProjectId) is not { } project)
        {
            logger.LogInformation("Corrected {Key} from a button press in chat workspace {WorkspaceId}.", key, workspaceId);
            return new FixOutcome(FixCase.Changed, key);
        }

        var newKey = IssueKey.Format(changed.Project!.Key, changed.Number);
        // A guess somebody has since rewritten is not one any more.
        var guess = row.TitleIsGuess && changed.TitleStandIn;
        var reply = ChatFiledReply.Build(
            links, workspace.TypeEmoji, newKey, changed.Title, changed.Type, project, guess, row.ThreadUnread, bound,
            byCommand ? row.Id : 0, changed.Category);
        if (byCommand)
            reply = reply with { Actions = [.. reply.Actions!, new ChatAction(ChatShareAction.Write(changed.Id), "Post in channel")] };

        ChatSendResult updated;
        if (byCommand)
        {
            // A private answer is replaced through the press's own address, and ChatFiledReplySyncJob does
            // not follow it, so nothing is kept of what it shows.
            try
            {
                updated = await provider.ReplyAsync(press.ReplyUrl, reply, ct, replaceOriginal: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // The type alone: an HTTP exception's message can carry the address.
                logger.LogWarning(
                    "A corrected private answer in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
                updated = ChatSendResult.Failed(ChatSendOutcome.Unreachable, "the reply could not be sent");
            }

            if (updated.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning("A corrected private answer in chat workspace {WorkspaceId} was not replaced: {Sentence}", workspaceId, updated.Sentence);
        }
        else
        {
            updated = await provider.UpdateAsync(token, press.ChannelId, press.MessageId, reply, ct);
            if (updated.Outcome != ChatSendOutcome.Sent)
            {
                // What it shows stays as it was, so ChatFiledReplySyncJob tries again.
                logger.LogWarning("A corrected reply in chat workspace {WorkspaceId} was not edited: {Sentence}", workspaceId, updated.Sentence);
            }
        }

        // A retype swaps the type's emoji on the message the ticket was filed from, on the same terms as
        // the reply. A move changes no type. What was tried is kept whether the service took it or not,
        // so the next press changes only from this one's type.
        var swapped = destination is null
            ? await typeReaction.SwapAsync(
                token, press.ChannelId, row.FiledMessageId, row.ReactedType, row.ReactedName,
                changed.Type, workspace.TypeEmoji, ct)
            : null;

        if (await db.ChatFilingReplies.FirstOrDefaultAsync(r => r.Id == row.Id, ct) is { } kept)
        {
            if (updated.Outcome == ChatSendOutcome.Sent && !byCommand)
                kept.Shown = ChatFiledReply.Signature(newKey, changed.Type, changed.Title, guess, changed.Category);
            if (swapped is not null)
            {
                kept.ReactedType = swapped.Type;
                kept.ReactedName = swapped.Name;
            }

            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Corrected {Key} from a button press in chat workspace {WorkspaceId}.", key, workspaceId);
        return new FixOutcome(FixCase.Changed, key);
    }

    /// <summary>
    /// Moves the ticket alone, as <c>IssuesController</c> does a move with no descendants: the target's
    /// next number, the project, and a <c>project_changed</c> event. The number can race a filing, so
    /// a clash is read again, as <c>FileAsync</c> does. False when no number could be had.
    /// </summary>
    private async Task<bool> MoveAsync(long issueId, int targetId, string actor, DateTimeOffset now, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MintAttempts; attempt++)
        {
            var target = await db.Projects.FirstOrDefaultAsync(p => p.Id == targetId, ct);
            var issue = await db.Issues.Include(i => i.Project).FirstOrDefaultAsync(i => i.Id == issueId, ct);
            if (target is null || issue is null) return false;

            var from = IssueKey.Format(issue.Project!.Key, issue.Number);
            var oldProjectId = issue.ProjectId;
            var description = issue.Description;

            issue.Number = target.NextIssueNumber++;
            issue.ProjectId = target.Id;
            // EF does not refresh a loaded reference just because its key changed.
            issue.Project = target;
            issue.UpdatedAt = now;
            issue.Events.Add(new EfHatchIssueEvent
            {
                Actor = actor,
                Kind = EfHatchIssueEvent.ProjectChanged,
                Payload = JsonSerializer.Serialize(new { from, to = IssueKey.Format(target.Key, issue.Number), descendants = 0 }),
                At = now,
            });

            // A capability belongs to a project, so one the ticket holds goes with it.
            foreach (var held in await db.Capabilities.Where(c => c.IssueId == issueId).ToListAsync(ct))
                held.ProjectId = target.Id;

            // The screenshots the filing stored for it are scoped to a project too: they follow, so whoever
            // sees the ticket in its new project still sees them. Only those its own text shows.
            var shown = ImageIds(description);
            if (shown.Count > 0)
                foreach (var image in await db.Attachments
                             .Where(a => shown.Contains(a.Id) && a.ProjectId == oldProjectId).ToListAsync(ct))
                    image.ProjectId = target.Id;

            try
            {
                await db.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateException)
            {
                // Somebody took the number: drop what this attempt staged and read the project again.
                db.ChangeTracker.Clear();
            }
        }

        logger.LogWarning("A ticket from a chat press could not be given a number after {Attempts} attempts.", MintAttempts);
        return false;
    }

    private static List<Guid> ImageIds(string description) =>
        ImageLink().Matches(description).Select(m => Guid.Parse(m.Groups[1].Value)).Distinct().ToList();

    [GeneratedRegex(@"/api/images/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ImageLink();
}
