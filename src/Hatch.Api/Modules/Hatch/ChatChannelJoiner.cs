using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Keeps the app in every public channel of a workspace that asks for it
/// (<see cref="EfHatchChatWorkspace.JoinPublicChannels"/>): a sweep over the channels there are, and
/// one join as each is opened. A channel somebody removed the app from is remembered
/// (<see cref="EfHatchChatLeftChannel"/>) and left alone until somebody invites the app back.
///
/// <para>Nothing is posted. <see cref="ChatListenService"/> calls both halves, so joining happens
/// only while the workspace is being listened to, on the one instance that listens.</para>
/// </summary>
public sealed class ChatChannelJoiner(
    HatchContext db, IChatProvider provider, SecretProtector protector, TimeProvider time, ILogger<ChatChannelJoiner> logger)
    : IChatChannelHandler
{
    /// <summary>
    /// Joins each public channel the app is not in, one at a time. <paramref name="pause"/> is awaited
    /// between one join and the next. Stops as soon as the setting is off, and where the service asks
    /// for a pause, cannot be reached or refuses the workspace: the next sweep takes up what is left.
    /// </summary>
    public async Task SweepAsync(int workspaceId, Func<CancellationToken, Task> pause, CancellationToken ct)
    {
        if (await WorkspaceAsync(workspaceId, ct) is not { JoinPublicChannels: true } workspace) return;
        if (TokenOf(workspace) is not { } token) return;

        var list = await provider.ListChannelsAsync(token.Reveal(), ct);
        if (list.Channels is null)
        {
            logger.LogInformation("The channels of chat workspace {WorkspaceId} could not be listed, so none was joined.", workspaceId);
            return;
        }

        var joined = 0;
        var asked = false;

        foreach (var channel in list.Channels.Where(c => c is { IsPrivate: false, IsMember: false, IsArchived: false }))
        {
            // Asked about each time: a sweep is long, and a removal can arrive during it.
            if (await WasRemovedAsync(workspaceId, channel.Id, ct)) continue;

            if (asked) await pause(ct);
            if (!await IsOnAsync(workspaceId, ct)) break;

            asked = true;
            var result = await provider.JoinChannelAsync(token.Reveal(), channel.Id, ct);

            if (result.Outcome == ChatSendOutcome.Sent) joined++;
            else if (result.Outcome != ChatSendOutcome.RoomRefused)
            {
                logger.LogInformation("Joining stopped for chat workspace {WorkspaceId}: {Outcome}.", workspaceId, result.Outcome);
                break;
            }
        }

        if (joined > 0) logger.LogInformation("Joined {Count} public channels of chat workspace {WorkspaceId}.", joined, workspaceId);
    }

    public Task HandleAsync(int workspaceId, ChatChannelEvent channel, CancellationToken ct) => channel.Kind switch
    {
        ChatChannelEventKind.Opened => OpenedAsync(workspaceId, channel.ChannelId, ct),
        ChatChannelEventKind.AppRemoved => RemovedAsync(workspaceId, channel.ChannelId, ct),
        ChatChannelEventKind.AppAdded => AddedAsync(workspaceId, channel.ChannelId, ct),
        _ => Task.CompletedTask,
    };

    private async Task OpenedAsync(int workspaceId, string channelId, CancellationToken ct)
    {
        if (await WorkspaceAsync(workspaceId, ct) is not { JoinPublicChannels: true } workspace) return;
        if (await WasRemovedAsync(workspaceId, channelId, ct) || TokenOf(workspace) is not { } token) return;

        await provider.JoinChannelAsync(token.Reveal(), channelId, ct);
    }

    /// <summary>
    /// Remembered whether or not the setting is on, so turning it on later does not undo what
    /// somebody did. An archived channel is not: archiving can drop apps from a channel, and nobody
    /// chose that.
    /// </summary>
    private async Task RemovedAsync(int workspaceId, string channelId, CancellationToken ct)
    {
        if (channelId.Length > EfHatchChatLeftChannel.MaxChannelIdLength) return;
        if (await WorkspaceAsync(workspaceId, ct) is not { } workspace) return;
        if (await WasRemovedAsync(workspaceId, channelId, ct)) return;

        if (TokenOf(workspace) is { } token
            && (await provider.FindChannelAsync(token.Reveal(), channelId, ct)).Channel is { IsArchived: true })
            return;

        db.ChatLeftChannels.Add(new EfHatchChatLeftChannel
        {
            WorkspaceId = workspaceId,
            ChannelId = channelId,
            RemovedAt = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task AddedAsync(int workspaceId, string channelId, CancellationToken ct)
    {
        var rows = await db.ChatLeftChannels.Where(l => l.WorkspaceId == workspaceId && l.ChannelId == channelId).ToListAsync(ct);
        if (rows.Count == 0) return;

        db.ChatLeftChannels.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
    }

    private Task<EfHatchChatWorkspace?> WorkspaceAsync(int workspaceId, CancellationToken ct) =>
        db.ChatWorkspaces.AsNoTracking().FirstOrDefaultAsync(w => w.Id == workspaceId, ct);

    private Task<bool> IsOnAsync(int workspaceId, CancellationToken ct) =>
        db.ChatWorkspaces.AnyAsync(w => w.Id == workspaceId && w.JoinPublicChannels, ct);

    private Task<bool> WasRemovedAsync(int workspaceId, string channelId, CancellationToken ct) =>
        db.ChatLeftChannels.AnyAsync(l => l.WorkspaceId == workspaceId && l.ChannelId == channelId, ct);

    /// <summary>The bot token, or null where the stored one cannot be opened.</summary>
    private OpenedSecret? TokenOf(EfHatchChatWorkspace workspace) =>
        protector.Unprotect(workspace.Token, SecretStores.ChatWorkspace(workspace.Provider, workspace.ExternalId));
}
