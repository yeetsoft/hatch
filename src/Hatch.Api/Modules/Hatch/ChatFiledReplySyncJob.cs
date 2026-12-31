using Hatch.Api.Common;
using Hatch.Api.Jobs;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Keeps the reply to a ticket filed from chat true: when the ticket's title, type or key is no longer
/// what the reply shows (<see cref="EfHatchChatFilingReply.Shown"/>), the reply is edited in place.
/// A timed job, since a ticket is changed from several places. It also keeps the type emoji on the
/// message the ticket was filed from: when the ticket's type is no longer the one the emoji was last put
/// on for, Quacker's own emoji is swapped for the new type's.
/// </summary>
/// <remarks>
/// <para>A reply is followed for <see cref="FollowFor"/>, and only while the ticket's project is bound
/// to the reply's workspace, so a move never names another project's ticket in a channel. A command's
/// answer is private and is never followed.</para>
///
/// <para>Takes no send lock: <see cref="ChatSendJob"/> holds it most of the time.
/// <see cref="DisallowConcurrentExecutionAttribute"/> keeps two ticks apart, and an edit sent twice
/// changes nothing.</para>
///
/// <para>The emoji is swapped on the same terms as the reply: the same age, the same workspace and
/// project, and never for a command's answer. A row with no filed message (a ticket filed before it was
/// kept) is left. It is swapped after the reply's edit, and not at all after an edit that stopped the
/// workspace for this tick, since <see cref="ChatTypeReaction"/> records what it tried whatever the
/// service answers and a throttled swap would never be tried again.</para>
///
/// <para>Never throws, because Quartz re-fires a job that does.</para>
/// </remarks>
[DisallowConcurrentExecution]
public class ChatFiledReplySyncJob(
    HatchContext db, ChatMentionFiler filer, IChatProvider provider, ChatLinks links, TimeProvider time,
    ILogger<ChatFiledReplySyncJob> logger) : IAppJob
{
    /// <summary>How long after it was made a reply is still edited.</summary>
    public static readonly TimeSpan FollowFor = TimeSpan.FromDays(14);

    /// <summary>
    /// The most calls to the chat service in one tick, across every workspace. Checked before each reply,
    /// so a reply may run over it by its own calls: an edit, a take-off, a put-on and a fallback, at most four.
    /// </summary>
    public const int MaxCallsPerTick = 20;

    private readonly ChatTypeReaction typeReaction = new(provider);

    public string Name => "ChatFiledReplySync";

    public string Group => "Hatch.Api";

    public TimeSpan Interval => TimeSpan.FromSeconds(30);

    public Task Execute(IJobExecutionContext context) => RunAsync(context.CancellationToken);

    /// <summary>A workspace that can be written to this tick, and the projects it carries.</summary>
    private sealed record Target(EfHatchChatWorkspace Workspace, string Token, List<ChatProject> Bound);

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await TickAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            // The token is only ever in a header, which no exception's message quotes.
            logger.LogWarning(e, "Keeping chat replies current failed - the next tick tries again");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - FollowFor;

        var replies = await db.ChatFilingReplies.AsNoTracking()
            .Where(r => r.IssueId != null && r.CreatedAt >= cutoff && !r.MessageId.StartsWith(ChatMentionFiler.CommandAskPrefix))
            .OrderBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.WorkspaceId,
                r.ChannelId,
                r.MessageId,
                r.TitleIsGuess,
                r.ThreadUnread,
                r.Shown,
                r.FiledMessageId,
                r.ReactedType,
                r.ReactedName,
                r.Issue!.ProjectId,
                ProjectKey = r.Issue.Project!.Key,
                r.Issue.Number,
                r.Issue.Type,
                r.Issue.Category,
                r.Issue.Title,
                r.Issue.TitleStandIn,
            })
            .ToListAsync(ct);

        // Null is a workspace that is left alone for the rest of this tick.
        Dictionary<int, Target?> targets = [];
        var calls = 0;

        foreach (var reply in replies)
        {
            if (calls >= MaxCallsPerTick) break;
            ct.ThrowIfCancellationRequested();

            var key = IssueKey.Format(reply.ProjectKey, reply.Number);
            var guess = reply.TitleIsGuess && reply.TitleStandIn;
            var signature = ChatFiledReply.Signature(key, reply.Type, reply.Title, guess, reply.Category);

            // A reply nothing was recorded for is taken to be right: there is nothing to compare it with.
            var needsEdit = reply.Shown != signature;
            if (reply.Shown is null)
            {
                await ShowAsync(reply.Id, signature, ct);
                needsEdit = false;
            }

            var needsEmoji = !string.IsNullOrEmpty(reply.FiledMessageId) && reply.ReactedType != reply.Type;
            if (!needsEdit && !needsEmoji) continue;

            if (!targets.TryGetValue(reply.WorkspaceId, out var target))
                targets[reply.WorkspaceId] = target = await TargetAsync(reply.WorkspaceId, ct);
            if (target is null) continue;

            var project = target.Bound.FirstOrDefault(p => p.Id == reply.ProjectId);
            if (project is null) continue;

            var stopped = false;
            if (needsEdit)
            {
                var content = ChatFiledReply.Build(
                    links, target.Workspace.TypeEmoji, key, reply.Title, reply.Type, project, guess, reply.ThreadUnread,
                    target.Bound, category: reply.Category);
                // With no app-level token nothing hears a press, so the reply offers none.
                if (string.IsNullOrEmpty(target.Workspace.AppToken)) content = content with { Actions = null };

                calls++;
                var sent = await provider.UpdateAsync(target.Token, reply.ChannelId, reply.MessageId, content, ct);
                switch (sent.Outcome)
                {
                    case ChatSendOutcome.Sent:
                        await ShowAsync(reply.Id, signature, ct);
                        break;

                    case ChatSendOutcome.RoomRefused:
                        // The message or its channel is gone: recorded as shown, so it is not asked again.
                        logger.LogWarning(
                            "A reply in chat workspace {WorkspaceId} could not be brought up to date: {Sentence}",
                            reply.WorkspaceId, sent.Sentence);
                        await ShowAsync(reply.Id, signature, ct);
                        break;

                    default:
                        targets[reply.WorkspaceId] = null;
                        stopped = true;
                        break;
                }
            }

            if (!needsEmoji || stopped) continue;

            var swapped = await typeReaction.SwapAsync(
                target.Token, reply.ChannelId, reply.FiledMessageId, reply.ReactedType, reply.ReactedName,
                reply.Type, target.Workspace.TypeEmoji, ct);
            calls += swapped.Calls;
            await KeepReactedAsync(reply.Id, swapped, ct);
        }
    }

    /// <summary>The workspace to write to, or null where it cannot be opened, is another provider's, or is on hold.</summary>
    private async Task<Target?> TargetAsync(int workspaceId, CancellationToken ct)
    {
        if (await filer.OpenAsync(workspaceId, ct) is not var (workspace, token)) return null;
        if (workspace.Provider != provider.Name || workspace.HoldUntil > time.GetUtcNow()) return null;

        return new Target(workspace, token, await filer.BoundProjectsAsync(workspaceId, ct));
    }

    private async Task ShowAsync(long replyId, string signature, CancellationToken ct)
    {
        var row = await db.ChatFilingReplies.FirstOrDefaultAsync(r => r.Id == replyId, ct);
        if (row is null) return;

        row.Shown = signature;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The row went with its ticket or its workspace while this ran.
            db.ChangeTracker.Clear();
        }
    }

    private async Task KeepReactedAsync(long replyId, ChatTypeReacted swapped, CancellationToken ct)
    {
        var row = await db.ChatFilingReplies.FirstOrDefaultAsync(r => r.Id == replyId, ct);
        if (row is null) return;

        row.ReactedType = swapped.Type;
        row.ReactedName = swapped.Name;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The row went with its ticket or its workspace while this ran.
            db.ChangeTracker.Clear();
        }
    }
}
