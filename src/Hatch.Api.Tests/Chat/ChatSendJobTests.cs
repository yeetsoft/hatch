using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// <see cref="ChatSendJob"/>: what a tick sends, in what order, and what a
/// failure costs a message. Nothing here calls Slack - <see cref="FakeChatProvider"/>
/// answers from a script - and the in-memory context has no lock to take, so
/// <see cref="ChatSendJobDatabaseTests"/> holds the two-jobs-one-database cases.
/// </summary>
public class ChatSendJobTests
{
    private static readonly DateTimeOffset Now = ChatOutboxTests.Now;

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task AQueuedMessage_IsPosted_AndItsIdStored()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "Done");

        await h.TickAsync();

        var call = Assert.Single(h.Provider.Sends);
        Assert.Equal(("post", FakeChatProvider.AcmeToken, "C1", null), (call.Kind, call.Token, call.ChannelId, call.MessageId));
        Assert.Equal("Done", call.Content.Title);
        var row = await h.OnlyRowAsync();
        Assert.Equal("ts-1", row.ExternalId);
        Assert.Equal(1, row.SentRevision);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.NextAttemptAt);
    }

    [Fact]
    public async Task AChangeAfterTheSend_EditsThatMessageInPlace()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "Done");
        await h.TickAsync();

        await h.QueueAsync("issue:1", "Done, and merged");
        await h.TickAsync();

        Assert.Equal(["post", "update"], h.Provider.Sends.Select(s => s.Kind));
        Assert.Equal("ts-1", h.Provider.Sends[1].MessageId);
        Assert.Equal("Done, and merged", h.Provider.Sends[1].Content.Title);
        var row = await h.OnlyRowAsync();
        Assert.Equal("ts-1", row.ExternalId);
        Assert.Equal(2, row.SentRevision);
    }

    [Fact]
    public async Task NothingNewToSay_SendsNothingMore()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "Done");
        await h.TickAsync();

        await h.QueueAsync("issue:1", "Done");
        await h.TickAsync();
        await h.TickAsync();

        Assert.Single(h.Provider.Sends);
    }

    [Fact]
    public async Task TwoChangesBeforeTheFirstSend_AreOnePost_WithTheLatestWords()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "First");
        await h.QueueAsync("issue:1", "Second");
        await h.QueueAsync("issue:1", "Third");

        await h.TickAsync();

        var call = Assert.Single(h.Provider.Sends);
        Assert.Equal("post", call.Kind);
        Assert.Equal("Third", call.Content.Title);
        Assert.Equal(3, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task AChangeThatLandsDuringTheSend_IsLeftWaiting_ForTheNextTick()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "First");
        h.Provider.Script = call =>
        {
            // The board writes while the call is out.
            var row = h.Db.ChatMessages.Local.Single();
            row.Content = ChatOutboxTests.Content("Second").Write();
            row.Revision++;
            return ChatSendResult.Sent("ts-9");
        };

        await h.TickAsync();

        var row = await h.OnlyRowAsync();
        Assert.Equal(1, row.SentRevision);
        Assert.Equal(2, row.Revision);

        h.Provider.Script = null;
        await h.TickAsync();

        Assert.Equal("update", h.Provider.Sends[1].Kind);
        Assert.Equal("ts-9", h.Provider.Sends[1].MessageId);
        Assert.Equal("Second", h.Provider.Sends[1].Content.Title);
        Assert.Equal(2, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task ATypeInTheTitle_IsSentAsTheWorkspacesOwnEmoji_OrTheStandardOne()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var acme = await h.Seed.WorkspaceAsync("TACME", project);
        var globex = await h.Seed.WorkspaceAsync("TGLOBEX", project);
        await h.SealAsync(acme, FakeChatProvider.AcmeToken);
        await h.SealAsync(globex, FakeChatProvider.GlobexToken);
        await h.Seed.RoomAsync(acme, "C1", changelog: true);
        await h.Seed.RoomAsync(globex, "C2", changelog: true);
        (await h.Db.ChatWorkspaces.SingleAsync(w => w.Id == acme)).TypeEmoji = "issue-{type}";
        await h.Db.SaveChangesAsync();
        h.Project = project;

        await h.Outbox.QueueAsync(
            ChatMessageKind.Changelog, "issue:1", project,
            new ChatMessageContent("AER-1 Title", null, [], [], TitlePrefix: "shipped", TitleType: "bug"), default);
        await h.Db.SaveChangesAsync();
        await h.TickAsync();

        var sent = h.Provider.Sends.ToDictionary(s => s.ChannelId, s => s.Content);
        Assert.Equal("shipped :issue-bug:", sent["C1"].TitlePrefix);
        Assert.Null(sent["C1"].TitleType);
        Assert.Equal("shipped 🪲 bug", sent["C2"].TitlePrefix);
    }

    [Fact]
    public async Task TheOldestMessageGoesFirst_ThenOneMorePerRoomEachTick()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        await h.Seed.RoomAsync(workspace, "C1", changelog: true);
        await h.Seed.RoomAsync(workspace, "C2", changelog: true);
        h.Project = project;

        await h.QueueAsync("issue:1", "one");
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.QueueAsync("issue:2", "two");
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.QueueAsync("issue:3", "three");

        await h.TickAsync();

        // One per room: the two rooms' oldest, oldest first.
        Assert.Equal([("C1", "one"), ("C2", "one")], h.Provider.Sends.Select(s => (s.ChannelId, s.Content.Title)).OrderBy(s => s.ChannelId));
        Assert.Equal(2, h.Provider.Sends.Count);

        await h.TickAsync();
        Assert.Equal(4, h.Provider.Sends.Count);
        Assert.Equal(["two", "two"], h.Provider.Sends.Skip(2).Select(s => s.Content.Title));

        await h.TickAsync();
        Assert.Equal(["three", "three"], h.Provider.Sends.Skip(4).Select(s => s.Content.Title));
        await h.TickAsync();
        Assert.Equal(6, h.Provider.Sends.Count);
    }

    [Fact]
    public async Task RoomsAreServedInTheOrderOfTheirOldestMessage()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        h.Project = project;

        // C2 is set up after the first message is queued, so it hears only the second.
        await h.Seed.RoomAsync(workspace, "C1", changelog: true);
        await h.QueueAsync("issue:1", "early");
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.Seed.RoomAsync(workspace, "C2", changelog: true);
        await h.QueueAsync("issue:2", "late");

        await h.TickAsync();

        Assert.Equal([("C1", "early"), ("C2", "late")], h.Provider.Sends.Select(s => (s.ChannelId, s.Content.Title)));
    }

    [Fact]
    public async Task AStuckRoom_StarvesNoOther()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        await h.Seed.RoomAsync(workspace, "C1", changelog: true);
        await h.Seed.RoomAsync(workspace, "C2", changelog: true);
        h.Project = project;
        h.Provider.Script = call => call.ChannelId == "C1"
            ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "not invited")
            : ChatSendResult.Sent("ts-ok");

        for (var i = 1; i <= 5; i++)
        {
            await h.QueueAsync($"issue:{i}", $"m{i}");
            h.Time.Advance(TimeSpan.FromSeconds(1));
        }

        await h.TickAsync();
        await h.TickAsync();
        await h.TickAsync();

        // C2 hears one a tick, in order, whatever C1 is doing. C1 is tried
        // once a tick too, on a message that is not backing off.
        Assert.Equal(["m1", "m2", "m3"], h.Provider.Sends.Where(s => s.ChannelId == "C2").Select(s => s.Content.Title));
        Assert.Equal(["m1", "m2", "m3"], h.Provider.Sends.Where(s => s.ChannelId == "C1").Select(s => s.Content.Title));
        Assert.Equal(6, h.Provider.Sends.Count);
    }

    [Fact]
    public async Task AnOutage_DelaysMessages_ThenEachIsDeliveredOnce_InOrder()
    {
        var h = await WithOneRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "Slack could not be reached; try again");
        for (var i = 1; i <= 3; i++)
        {
            await h.QueueAsync($"issue:{i}", $"m{i}");
            h.Time.Advance(TimeSpan.FromSeconds(1));
        }

        // Ten, twenty, forty seconds, doubling to ten minutes and staying there.
        var expected = new[] { 10, 20, 40, 80, 160, 320, 600, 600 };
        foreach (var seconds in expected)
        {
            await h.TickAsync();
            var row = await h.RowAsync("issue:1");
            Assert.Equal(h.Time.GetUtcNow() + TimeSpan.FromSeconds(seconds), row.NextAttemptAt);

            // Too early: nothing is tried.
            var calls = h.Provider.Sends.Count;
            h.Time.Advance(TimeSpan.FromSeconds(seconds - 1));
            await h.TickAsync();
            Assert.Equal(calls, h.Provider.Sends.Count);
            h.Time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(expected.Length, h.Provider.Sends.Count);
        var workspace = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Equal(expected.Length, workspace.FailStreak);
        Assert.NotNull(workspace.SendFailingSince);

        // Slack comes back.
        h.Provider.Script = null;
        h.Provider.Sends.Clear();
        for (var i = 0; i < 3; i++)
        {
            await h.TickAsync();
            h.Time.Advance(Tick);
        }

        Assert.Equal(["m1", "m2", "m3"], h.Provider.Sends.Select(s => s.Content.Title));
        Assert.All(h.Provider.Sends, s => Assert.Equal("post", s.Kind));
        Assert.All(await h.Db.ChatMessages.ToListAsync(), r => Assert.Equal(r.Revision, r.SentRevision));
        workspace = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Equal(0, workspace.FailStreak);
        Assert.Null(workspace.SendFailingSince);
        Assert.Null(workspace.LastRefusal);
    }

    [Fact]
    public async Task ARetryAfter_HoldsTheWorkspace_NotTheMessage_AndAnotherWorkspaceSends()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var acme = await h.Seed.WorkspaceAsync("TACME", project);
        var globex = await h.Seed.WorkspaceAsync("TGLOBEX", project);
        await h.SealAsync(acme, FakeChatProvider.AcmeToken);
        await h.SealAsync(globex, FakeChatProvider.GlobexToken);
        await h.Seed.RoomAsync(acme, "A1", changelog: true);
        await h.Seed.RoomAsync(acme, "A2", changelog: true);
        await h.Seed.RoomAsync(globex, "G1", changelog: true);
        h.Project = project;
        var throttled = true;
        h.Provider.Script = call => throttled && call.Token == FakeChatProvider.AcmeToken
            ? ChatSendResult.Throttled(TimeSpan.FromSeconds(7), "slow down")
            : ChatSendResult.Sent("ts-ok");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        // One call for Acme (its second room is skipped), one for Globex.
        Assert.Equal(1, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.AcmeToken));
        Assert.Equal(1, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.GlobexToken));
        Assert.All(await h.Db.ChatMessages.Where(m => m.WorkspaceId == acme).ToListAsync(), r =>
        {
            Assert.Equal(0, r.Attempts);
            Assert.Null(r.NextAttemptAt);
            Assert.Equal(0, r.SentRevision);
        });
        Assert.Equal(Now + TimeSpan.FromSeconds(7), (await h.Db.ChatWorkspaces.SingleAsync(w => w.Id == acme)).HoldUntil);

        // Six seconds on: still waiting. Seven: it goes, and nothing was spent.
        throttled = false;
        h.Time.Advance(TimeSpan.FromSeconds(6));
        await h.TickAsync();
        Assert.Equal(1, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.AcmeToken));

        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.TickAsync();
        Assert.Equal(3, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.AcmeToken));
        Assert.All(await h.Db.ChatMessages.Where(m => m.WorkspaceId == acme).ToListAsync(), r => Assert.Equal(1, r.SentRevision));
    }

    [Fact]
    public async Task AThrottleWithNoSeconds_WaitsThirty()
    {
        var h = await WithOneRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Throttled(null, "slow down");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        Assert.Equal(Now + TimeSpan.FromSeconds(30), (await h.Db.ChatWorkspaces.SingleAsync()).HoldUntil);
    }

    [Fact]
    public async Task ARefusedToken_IsOneCallPerTick_ForTheWorkspace_AndAnotherWorkspaceIsUnaffected()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var acme = await h.Seed.WorkspaceAsync("TACME", project);
        var globex = await h.Seed.WorkspaceAsync("TGLOBEX", project);
        await h.SealAsync(acme, FakeChatProvider.AcmeToken);
        await h.SealAsync(globex, FakeChatProvider.GlobexToken);
        await h.Seed.RoomAsync(acme, "A1", changelog: true);
        await h.Seed.RoomAsync(acme, "A2", changelog: true);
        await h.Seed.RoomAsync(globex, "G1", changelog: true);
        h.Project = project;
        h.Provider.Script = call => call.Token == FakeChatProvider.AcmeToken
            ? ChatSendResult.Failed(ChatSendOutcome.WorkspaceRefused, "Slack did not accept that token")
            : ChatSendResult.Sent("ts-ok");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        Assert.Equal(1, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.AcmeToken));
        Assert.Equal(1, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.GlobexToken));
        var acmeRows = await h.Db.ChatMessages.Where(m => m.WorkspaceId == acme).OrderBy(m => m.RoomId).ToListAsync();
        Assert.Equal(1, acmeRows.Sum(r => r.Attempts));
        Assert.Single(acmeRows, r => r.Attempts == 0 && r.NextAttemptAt is null && r.LastRefusal is null);
        var workspace = await h.Db.ChatWorkspaces.SingleAsync(w => w.Id == acme);
        Assert.Equal(1, workspace.FailStreak);
        Assert.Equal(Now, workspace.SendFailingSince);
        Assert.Equal(Now + TimeSpan.FromSeconds(10), workspace.HoldUntil);
        Assert.Equal("Slack did not accept that token", workspace.LastRefusal);
        Assert.Equal(Now, workspace.LastRefusalAt);
        var other = await h.Db.ChatWorkspaces.SingleAsync(w => w.Id == globex);
        Assert.Equal(0, other.FailStreak);
        Assert.Null(other.HoldUntil);
        Assert.Null(other.LastRefusal);

        // The next tick, still inside the wait: not one more call for Acme.
        await h.TickAsync();
        Assert.Equal(1, h.Provider.Sends.Count(s => s.Token == FakeChatProvider.AcmeToken));
    }

    [Fact]
    public async Task ARoomTheAppIsNotIn_RetriesOnTheBackoff_OthersSend_AndItIsDeliveredOnceTheRefusalStops()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        var shut = await h.Seed.RoomAsync(workspace, "C1", changelog: true);
        var open = await h.Seed.RoomAsync(workspace, "C2", changelog: true);
        h.Project = project;
        var refusing = true;
        h.Provider.Script = call => refusing && call.ChannelId == "C1"
            ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "the app has not been invited to that channel")
            : ChatSendResult.Sent("ts-ok");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        var row = await h.Db.ChatMessages.SingleAsync(m => m.RoomId == shut);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(Now + TimeSpan.FromSeconds(10), row.NextAttemptAt);
        Assert.Equal("the app has not been invited to that channel", row.LastRefusal);
        var room = await h.Db.ChatRooms.SingleAsync(r => r.Id == shut);
        Assert.Equal(Now, room.SendFailingSince);
        Assert.Equal("the app has not been invited to that channel", room.LastRefusal);
        var otherRoom = await h.Db.ChatRooms.SingleAsync(r => r.Id == open);
        Assert.Null(otherRoom.SendFailingSince);
        var ws = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Equal(0, ws.FailStreak);
        Assert.Null(ws.HoldUntil);
        // The other room's send, a moment later, cleared the workspace's note; the room keeps its own.
        Assert.Null(ws.LastRefusal);
        Assert.Equal(1, (await h.Db.ChatMessages.SingleAsync(m => m.RoomId == open)).SentRevision);

        // A second try on the backoff; the second wait is twenty seconds.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.TickAsync();
        Assert.Equal(2, (await h.Db.ChatMessages.SingleAsync(m => m.RoomId == shut)).Attempts);
        Assert.Equal(Now + TimeSpan.FromSeconds(30), (await h.Db.ChatMessages.SingleAsync(m => m.RoomId == shut)).NextAttemptAt);

        // Someone invites the app.
        refusing = false;
        h.Time.Advance(TimeSpan.FromSeconds(20));
        await h.TickAsync();

        row = await h.Db.ChatMessages.SingleAsync(m => m.RoomId == shut);
        Assert.Equal(1, row.SentRevision);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.NextAttemptAt);
        Assert.Null(row.LastRefusal);
        Assert.Equal(1, h.Provider.Sends.Count(s => s.ChannelId == "C2"));
        room = await h.Db.ChatRooms.SingleAsync(r => r.Id == shut);
        Assert.Null(room.SendFailingSince);
        Assert.Null(room.LastRefusal);
        ws = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Null(ws.LastRefusal);
        Assert.Null(ws.LastRefusalAt);
    }

    [Fact]
    public async Task ARoomRefusal_IsNotedOnTheWorkspaceToo_WithoutHoldingIt()
    {
        var h = await WithOneRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "that channel is archived");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        var workspace = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Equal("that channel is archived", workspace.LastRefusal);
        Assert.Equal(Now, workspace.LastRefusalAt);
        Assert.Equal(0, workspace.FailStreak);
        Assert.Null(workspace.HoldUntil);
        Assert.Null(workspace.SendFailingSince);
    }

    [Fact]
    public async Task AMessageThatWaitedADay_IsDropped_NotSent_AndALaterChangeSendsNothing()
    {
        var h = await WithOneRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "down");
        await h.QueueAsync("issue:1", "one");
        await h.TickAsync();

        h.Provider.Script = null;
        h.Provider.Sends.Clear();
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.TickAsync();

        var row = await h.OnlyRowAsync();
        Assert.Equal(h.Time.GetUtcNow(), row.DroppedAt);
        Assert.Empty(h.Provider.Sends);

        await h.QueueAsync("issue:1", "one, changed");
        await h.TickAsync();

        Assert.Empty(h.Provider.Sends);
        Assert.Equal(1, (await h.OnlyRowAsync()).Revision);
    }

    [Fact]
    public async Task AReport_IsPosted_ToItsRoom_WithEveryRoomSwitchOff()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:now:1:a", room, "Progress report");

        await h.TickAsync();

        var post = Assert.Single(h.Provider.Sends);
        Assert.Equal(("post", FakeChatProvider.AcmeToken, "C1", null), (post.Kind, post.Token, post.ChannelId, post.MessageId));
        Assert.Equal("Progress report", post.Content.Title);
        var row = await h.OnlyRowAsync();
        Assert.Equal("report", row.Kind);
        Assert.Equal(1, row.SentRevision);
        Assert.Equal("ts-1", row.ExternalId);
    }

    [Fact]
    public async Task ARefusedReport_IsTriedAgainOnTheBackoff_AndDelivered_OnceTheRefusalStops()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        var refusing = true;
        h.Provider.Script = _ => refusing
            ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "the app has not been invited to that channel")
            : ChatSendResult.Sent("ts-ok");
        await h.QueueReportAsync("report:now:1:a", room, "Progress report");

        await h.TickAsync();

        var row = await h.OnlyRowAsync();
        Assert.Equal(1, row.Attempts);
        Assert.Equal(Now + TimeSpan.FromSeconds(10), row.NextAttemptAt);
        Assert.Equal("the app has not been invited to that channel", row.LastRefusal);
        Assert.Equal(0, row.SentRevision);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.TickAsync();
        Assert.Equal(2, (await h.OnlyRowAsync()).Attempts);

        refusing = false;
        h.Time.Advance(TimeSpan.FromSeconds(20));
        await h.TickAsync();

        row = await h.OnlyRowAsync();
        Assert.Equal(1, row.SentRevision);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.NextAttemptAt);
        Assert.Null(row.LastRefusal);
        Assert.Equal("ts-ok", row.ExternalId);
    }

    [Fact]
    public async Task AReportThatWaitedADay_IsDropped_NotSent()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "down");
        await h.QueueReportAsync("report:now:1:a", room, "Progress report");
        await h.TickAsync();

        h.Provider.Script = null;
        h.Provider.Sends.Clear();
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.TickAsync();

        Assert.Equal(h.Time.GetUtcNow(), (await h.OnlyRowAsync()).DroppedAt);
        Assert.Empty(h.Provider.Sends);
    }

    [Fact]
    public async Task ARefusedReadinessPost_IsTriedAgainOnTheBackoff_AndDelivered_OnceTheRefusalStops()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        var refusing = true;
        h.Provider.Script = _ => refusing
            ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "that channel is archived")
            : ChatSendResult.Sent("ts-ok");
        await h.QueueReadinessAsync("readiness:now:a:1", room, "AER readiness");

        await h.TickAsync();

        var row = await h.OnlyRowAsync();
        Assert.Equal(("readiness", 1), (row.Kind, row.Attempts));
        Assert.Equal(Now + TimeSpan.FromSeconds(10), row.NextAttemptAt);

        refusing = false;
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.TickAsync();

        row = await h.OnlyRowAsync();
        Assert.Equal((1, 0, "ts-ok"), (row.SentRevision, row.Attempts, row.ExternalId));
    }

    [Fact]
    public async Task ARefusedReadinessFile_LeavesTheMessageSent_AndTheRetryUploadsTheSameBytes()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReadinessAsync("readiness:now:a:1", room, "AER readiness", ChatFile.Of("AER readiness 2026-11-23.pdf", Pdf));
        h.Provider.UploadScript = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "the upload was refused");

        await h.TickAsync();

        Assert.Equal(1, (await h.OnlyRowAsync()).SentRevision);
        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal((1, "the upload was refused"), (file.Attempts, file.LastRefusal));

        h.Provider.UploadScript = null;
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.TickAsync();

        Assert.Equal(2, h.Provider.Uploads.Count);
        Assert.All(h.Provider.Uploads, u =>
        {
            Assert.Equal("AER readiness 2026-11-23.pdf", u.FileName);
            Assert.Equal(Pdf, u.Bytes);
        });
        Assert.Empty(await h.FilesAsync());
        Assert.Single(h.Provider.Sends);
    }

    [Fact]
    public async Task AThrottledReadinessPost_WaitsAsLongAsSlackSays()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Throttled(TimeSpan.FromSeconds(42), "slow down");
        await h.QueueReadinessAsync("readiness:now:a:1", room, "AER readiness");

        await h.TickAsync();

        var row = await h.OnlyRowAsync();
        Assert.Equal(0, row.SentRevision);
        Assert.Null(row.DroppedAt);

        h.Provider.Script = null;
        h.Provider.Sends.Clear();
        h.Time.Advance(TimeSpan.FromSeconds(41));
        await h.TickAsync();
        Assert.Empty(h.Provider.Sends);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.TickAsync();
        Assert.Single(h.Provider.Sends);
        Assert.Equal(1, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task AReadinessPostThatWaitedADay_IsDropped_NotSent()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "down");
        await h.QueueReadinessAsync("readiness:now:a:1", room, "AER readiness");
        await h.TickAsync();

        h.Provider.Script = null;
        h.Provider.Sends.Clear();
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.TickAsync();

        Assert.Equal(h.Time.GetUtcNow(), (await h.OnlyRowAsync()).DroppedAt);
        Assert.Empty(h.Provider.Sends);
    }

    [Fact]
    public async Task ADirectMessage_GoesToTheConversation_AndAnEditUsesTheStoredId()
    {
        var h = await WithOneLinkAsync();
        await h.QueueDirectAsync("failure:1", "Cannot reach its forge");

        await h.TickAsync();

        var post = Assert.Single(h.Provider.Sends);
        Assert.Equal(("post", FakeChatProvider.AcmeToken, "D-U1", null), (post.Kind, post.Token, post.ChannelId, post.MessageId));
        Assert.Equal("ts-1", (await h.OnlyRowAsync()).ExternalId);

        await h.QueueDirectAsync("failure:1", "Ended: Cannot reach its forge");
        await h.TickAsync();

        var edit = h.Provider.Sends[1];
        Assert.Equal(("update", "D-U1", "ts-1"), (edit.Kind, edit.ChannelId, edit.MessageId));
        Assert.Equal(2, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task ARefusedDirectMessage_IsWrittenOnTheLinkAlone_AndASendClearsIt()
    {
        var h = await WithOneLinkAsync();
        var refusing = true;
        h.Provider.Script = _ => refusing
            ? ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "cannot_dm_bot")
            : ChatSendResult.Sent("ts-ok");
        await h.QueueDirectAsync("failure:1", "one");

        await h.TickAsync();

        var link = await h.Db.ChatLinks.SingleAsync();
        Assert.Equal(("cannot_dm_bot", Now), (link.LastRefusal, link.LastRefusalAt));
        var workspace = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Null(workspace.LastRefusal);
        Assert.Null(workspace.LastRefusalAt);
        Assert.Null(workspace.SendFailingSince);
        Assert.Equal(1, (await h.OnlyRowAsync()).Attempts);

        refusing = false;
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.TickAsync();

        link = await h.Db.ChatLinks.SingleAsync();
        Assert.Null(link.LastRefusal);
        Assert.Null(link.LastRefusalAt);
        Assert.Equal(1, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task ARetryAfterOnADirectMessage_HoldsTheWorkspace()
    {
        var h = await WithOneLinkAsync();
        h.Provider.Script = _ => ChatSendResult.Throttled(TimeSpan.FromSeconds(7), "slow down");
        await h.QueueDirectAsync("failure:1", "one");

        await h.TickAsync();

        Assert.Equal(Now + TimeSpan.FromSeconds(7), (await h.Db.ChatWorkspaces.SingleAsync()).HoldUntil);
        Assert.Null((await h.Db.ChatLinks.SingleAsync()).LastRefusal);
        Assert.Equal(0, (await h.OnlyRowAsync()).Attempts);
    }

    [Fact]
    public async Task ADirectMessageThatWaitedADay_IsDropped_NotSent()
    {
        var h = await WithOneLinkAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "down");
        await h.QueueDirectAsync("failure:1", "one");
        await h.TickAsync();

        h.Provider.Script = null;
        h.Provider.Sends.Clear();
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.TickAsync();

        Assert.Equal(h.Time.GetUtcNow(), (await h.OnlyRowAsync()).DroppedAt);
        Assert.Empty(h.Provider.Sends);
    }

    [Fact]
    public async Task ARoomAndALinkInOneWorkspace_EachSendInATick()
    {
        var h = await WithOneRoomAsync();
        var workspace = (await h.Db.ChatWorkspaces.SingleAsync()).Id;
        h.Links.Add(await h.Seed.LinkAsync(workspace, Guid.NewGuid()));
        await h.QueueAsync("issue:1", "room news");
        await h.QueueDirectAsync("failure:1", "direct news");

        await h.TickAsync();

        Assert.Equal(["C1", "D-U1"], h.Provider.Sends.Select(s => s.ChannelId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AMessageJustUnderADay_IsStillTried()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "one");
        h.Time.Advance(TimeSpan.FromDays(1) - TimeSpan.FromSeconds(1));

        await h.TickAsync();

        Assert.Single(h.Provider.Sends);
        Assert.Null((await h.OnlyRowAsync()).DroppedAt);
    }

    [Fact]
    public async Task ContentThatCannotBeRead_IsDropped_AndNothingIsSent()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "one");
        var row = await h.OnlyRowAsync();
        row.Content = "this is not json";
        await h.Db.SaveChangesAsync();

        await h.TickAsync();

        Assert.Empty(h.Provider.Sends);
        row = await h.OnlyRowAsync();
        Assert.NotNull(row.DroppedAt);
        Assert.NotNull(row.LastRefusal);
    }

    [Fact]
    public async Task AWorkspaceWhoseTokenCannotBeRead_IsRefused_WithoutACall()
    {
        var h = await WithOneRoomAsync();
        var workspace = await h.Db.ChatWorkspaces.SingleAsync();
        workspace.Token = "v2:garbage";
        await h.Db.SaveChangesAsync();
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        Assert.Empty(h.Provider.Sends);
        workspace = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Equal(ChatController.TokenUnreadable, workspace.LastRefusal);
        Assert.Equal(1, workspace.FailStreak);
        Assert.Equal(1, (await h.OnlyRowAsync()).Attempts);
    }

    [Fact]
    public async Task AWorkspaceOfAnotherProvider_IsLeftAlone()
    {
        var h = await WithOneRoomAsync();
        var workspace = await h.Db.ChatWorkspaces.SingleAsync();
        workspace.Provider = "elsewhere";
        await h.Db.SaveChangesAsync();
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();

        Assert.Empty(h.Provider.Sends);
    }

    [Fact]
    public async Task AtMostFiftySendsATick_TheRestWaitForTheNext()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        for (var i = 0; i < 60; i++) await h.Seed.RoomAsync(workspace, $"C{i}", changelog: true);
        h.Project = project;
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync();
        Assert.Equal(ChatDelivery.MaxSendsPerTick, h.Provider.Sends.Count);

        await h.TickAsync();
        Assert.Equal(60, h.Provider.Sends.Count);
        Assert.Equal(60, h.Provider.Sends.Select(s => s.ChannelId).Distinct().Count());
    }

    [Fact]
    public async Task WithTheLockHeldElsewhere_NothingIsSent()
    {
        var h = await WithOneRoomAsync();
        await h.QueueAsync("issue:1", "one");
        await using var other = await h.Lock.TryAcquireAsync(h.Db, default);
        Assert.NotNull(other);

        await h.TickAsync();

        Assert.Empty(h.Provider.Sends);
        Assert.Equal(0, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task AProviderThatThrows_DoesNotEscapeRunAsync()
    {
        var h = await WithOneRoomAsync();
        h.Provider.Script = _ => throw new InvalidOperationException("the provider broke");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync(mayFail: true);

        Assert.Single(h.Provider.Sends);
        Assert.Contains(h.Log.Lines, l => l.Contains("tick failed"));
    }

    [Fact]
    public async Task ALockThatFails_DoesNotEscapeRunAsync()
    {
        var h = await WithOneRoomAsync();
        h.Lock.Throws = new InvalidOperationException("no database");
        await h.QueueAsync("issue:1", "one");

        await h.TickAsync(mayFail: true);

        Assert.Empty(h.Provider.Sends);
    }

    [Fact]
    public async Task AWorkingSend_ClearsEveryFailingSign()
    {
        var h = await WithOneRoomAsync();
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.WorkspaceRefused, "no");
        await h.QueueAsync("issue:1", "one");
        await h.TickAsync();
        Assert.NotNull((await h.Db.ChatWorkspaces.SingleAsync()).SendFailingSince);

        h.Provider.Script = null;
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.TickAsync();

        var workspace = await h.Db.ChatWorkspaces.SingleAsync();
        Assert.Equal(0, workspace.FailStreak);
        Assert.Null(workspace.SendFailingSince);
        Assert.Null(workspace.LastRefusal);
        Assert.Null(workspace.LastRefusalAt);
        var room = await h.Db.ChatRooms.SingleAsync();
        Assert.Null(room.SendFailingSince);
        Assert.Null(room.LastRefusal);
    }

    [Fact]
    public void Backoff_StartsAtTen_DoublesEachTime_AndStopsAtTenMinutes()
    {
        Assert.Equal(
            [10, 20, 40, 80, 160, 320, 600, 600, 600],
            Enumerable.Range(1, 9).Select(n => (int)ChatDelivery.Backoff(n).TotalSeconds));
        Assert.Equal(TimeSpan.FromMinutes(10), ChatDelivery.Backoff(int.MaxValue));
        Assert.Equal(TimeSpan.FromSeconds(10), ChatDelivery.Backoff(0));
    }

    [Fact]
    public async Task TheJob_IsNamedAndTimedAsTheScheduleExpects()
    {
        var job = (await NewHarnessAsync()).Job;

        Assert.Equal("ChatSend", job.Name);
        Assert.Equal("Hatch.Api", job.Group);
        Assert.Equal(TimeSpan.FromSeconds(5), job.Interval);
    }

    private static ChatMessageContent WithButtons(string title) =>
        new(title, null, [], [], [new ChatAction("hatch.answer:7:0", "Five words")]);

    private static async Task QueueButtonsAsync(Harness h, string title, ChatMessageContent? content = null)
    {
        await h.Outbox.QueueAsync(ChatMessageKind.Changelog, "issue:1", h.Project, content ?? WithButtons(title), default);
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AWorkspaceWithNoAppToken_GetsAMessageWithNoButtons()
    {
        var h = await WithOneRoomAsync();
        await QueueButtonsAsync(h, "Asked");

        await h.TickAsync();

        var call = Assert.Single(h.Provider.Sends);
        Assert.Null(call.Content.Actions);
        Assert.Contains("hatch.answer:7:0", (await h.OnlyRowAsync()).Content);
    }

    [Fact]
    public async Task AWorkspaceWithAnAppToken_GetsTheButtons()
    {
        var h = await WithOneRoomAsync();
        (await h.Db.ChatWorkspaces.SingleAsync()).AppToken = "sealed";
        await QueueButtonsAsync(h, "Asked");

        await h.TickAsync();

        var actions = Assert.Single(h.Provider.Sends).Content.Actions;
        Assert.Equal(["hatch.answer:7:0"], actions!.Select(a => a.Id));
    }

    private const string ReportUrl = "https://hatch.example.test/ambitions?view=report&for=client";

    /// <summary>A message with a link and a button that go to the same address, as the report's does (HA-2913).</summary>
    private static ChatMessageContent WithLinkAndOpenButton() =>
        new(
            "Progress report", null, ["a line"],
            [new ChatLink("Open the report", ReportUrl), new ChatLink("Somewhere else", "https://hatch.example.test/ballot")],
            [new ChatAction("hatch.report.open", "Open the report", Primary: true, Url: ReportUrl)]);

    [Fact]
    public async Task AWorkspaceWithAnAppToken_GetsTheButton_AndNotTheLinkTheButtonStandsFor()
    {
        var h = await WithOneRoomAsync();
        (await h.Db.ChatWorkspaces.SingleAsync()).AppToken = "sealed";
        await QueueButtonsAsync(h, "Progress report", WithLinkAndOpenButton());

        await h.TickAsync();

        var sent = Assert.Single(h.Provider.Sends).Content;
        Assert.Equal(ReportUrl, Assert.Single(sent.Actions!).Url);
        // Only the link with the button's address is dropped.
        Assert.Equal(["Somewhere else"], sent.Links.Select(l => l.Label));
    }

    [Fact]
    public async Task AWorkspaceWithNoAppToken_GetsTheLink_AndNoButton()
    {
        var h = await WithOneRoomAsync();
        await QueueButtonsAsync(h, "Progress report", WithLinkAndOpenButton());

        await h.TickAsync();

        var sent = Assert.Single(h.Provider.Sends).Content;
        Assert.Null(sent.Actions);
        Assert.Equal(["Open the report", "Somewhere else"], sent.Links.Select(l => l.Label));
        // The stored copy is left whole, so a token set later gives the next edit its button.
        var stored = ChatMessageContent.Read((await h.OnlyRowAsync()).Content)!;
        Assert.Equal(ReportUrl, Assert.Single(stored.Actions!).Url);
        Assert.Equal(2, stored.Links.Count);
    }

    [Fact]
    public async Task AnAnswersEdit_HasNoButtons_EvenWithAnAppToken()
    {
        var h = await WithOneRoomAsync();
        (await h.Db.ChatWorkspaces.SingleAsync()).AppToken = "sealed";
        await QueueButtonsAsync(h, "Asked");
        await h.TickAsync();

        await QueueButtonsAsync(h, "Answered", ChatOutboxTests.Content("Answered"));
        await h.TickAsync();

        Assert.Equal(["post", "update"], h.Provider.Sends.Select(s => s.Kind));
        Assert.NotNull(h.Provider.Sends[0].Content.Actions);
        Assert.Null(h.Provider.Sends[1].Content.Actions);
    }

    [Fact]
    public async Task AnAppTokenSetAfterTheSend_SendsNothingAgain_ButTheNextEditCarriesTheButtons()
    {
        var h = await WithOneRoomAsync();
        await QueueButtonsAsync(h, "Asked");
        await h.TickAsync();
        Assert.Null(Assert.Single(h.Provider.Sends).Content.Actions);

        (await h.Db.ChatWorkspaces.SingleAsync()).AppToken = "sealed";
        await h.Db.SaveChangesAsync();
        await h.TickAsync();
        Assert.Single(h.Provider.Sends);

        // A change of level: the same buttons, a new line.
        await QueueButtonsAsync(h, "Asked again");
        await h.TickAsync();

        Assert.Equal(["post", "update"], h.Provider.Sends.Select(s => s.Kind));
        Assert.Equal(["hatch.answer:7:0"], h.Provider.Sends[1].Content.Actions!.Select(a => a.Id));
    }

    // ---- A message's file ----

    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46, 1, 2, 3];

    private static ChatFile Report(string name = "Hatch progress 2026-11-23.pdf") => ChatFile.Of(name, Pdf);

    [Fact]
    public async Task TheMessageGoes_ThenTheFile_ToTheSameRoom_AndTheRowIsGone()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        var sendsAtUpload = new List<int>();
        h.Provider.UploadScript = _ =>
        {
            sendsAtUpload.Add(h.Provider.Sends.Count);
            return ChatSendResult.Sent("F1");
        };
        var queued = Assert.Single(await h.FilesAsync());
        Assert.Null(queued.PendingSince);
        Assert.Equal((await h.OnlyRowAsync()).Id, queued.MessageId);

        await h.TickAsync();
        await h.TickAsync();

        var upload = Assert.Single(h.Provider.Uploads);
        Assert.Equal((FakeChatProvider.AcmeToken, "C1", "Hatch progress 2026-11-23.pdf"), (upload.Token, upload.ChannelId, upload.FileName));
        Assert.Equal(Pdf, upload.Bytes);
        Assert.Equal([1], sendsAtUpload);
        Assert.Empty(await h.FilesAsync());
        Assert.Equal(1, (await h.OnlyRowAsync()).SentRevision);
    }

    [Fact]
    public async Task NoFileGoes_WhileItsMessageIsUnsent()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "not invited");

        for (var i = 0; i < 3; i++)
        {
            await h.TickAsync();
            h.Time.Advance(TimeSpan.FromMinutes(10));
        }

        Assert.Empty(h.Provider.Uploads);
        var file = Assert.Single(await h.FilesAsync());
        Assert.Null(file.PendingSince);
        Assert.Equal(Pdf, file.Bytes);

        h.Provider.Script = null;
        await h.TickAsync();

        Assert.Single(h.Provider.Uploads);
        Assert.Empty(await h.FilesAsync());
    }

    [Fact]
    public async Task AMessageDroppedUnsent_DropsItsFile_WhichIsKeptWithoutItsBytes()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        h.Provider.Script = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "not invited");
        await h.TickAsync();

        h.Time.Advance(ChatDelivery.DropAfter);
        h.Provider.Script = null;
        await h.TickAsync();
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.TickAsync();

        Assert.NotNull((await h.OnlyRowAsync()).DroppedAt);
        Assert.Empty(h.Provider.Uploads);
        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal(Now + ChatDelivery.DropAfter, file.DroppedAt);
        Assert.Null(file.Bytes);
        // The drop wrote those two columns and no others.
        Assert.Equal("Hatch progress 2026-11-23.pdf", file.FileName);
        Assert.Equal((await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync()).Id, file.WorkspaceId);
    }

    [Fact]
    public async Task AMessageThatCannotBeRead_DropsItsFileWithIt()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        (await h.OnlyRowAsync()).Content = "not json";
        await h.Db.SaveChangesAsync();

        await h.TickAsync();

        Assert.NotNull((await h.OnlyRowAsync()).DroppedAt);
        Assert.Empty(h.Provider.Uploads);
        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal(Now, file.DroppedAt);
        Assert.Null(file.Bytes);
    }

    [Theory]
    [InlineData(ChatSendOutcome.RoomRefused)]
    [InlineData(ChatSendOutcome.Unreachable)]
    public async Task ARefusedFile_IsSaidWhereAMessageIs_BacksOff_HoldsNothing_AndSendsTheSameBytesAgain(ChatSendOutcome outcome)
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        h.Provider.UploadScript = _ => ChatSendResult.Failed(outcome, "the upload was refused");

        await h.TickAsync();

        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal((1, Now.AddSeconds(10), "the upload was refused", Now), (file.Attempts, file.NextAttemptAt, file.LastRefusal, file.PendingSince));
        var workspace = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal(("the upload was refused", Now), (workspace.LastRefusal, workspace.LastRefusalAt));
        Assert.Equal((null, 0, null), (workspace.HoldUntil, workspace.FailStreak, workspace.SendFailingSince));
        var stored = await h.Db.ChatRooms.AsNoTracking().SingleAsync();
        Assert.Equal(("the upload was refused", null), (stored.LastRefusal, stored.SendFailingSince));

        // Not before its backoff is out.
        h.Time.Advance(TimeSpan.FromSeconds(9));
        await h.TickAsync();
        Assert.Single(h.Provider.Uploads);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.TickAsync();
        file = Assert.Single(await h.FilesAsync());
        Assert.Equal((2, Now.AddSeconds(30)), (file.Attempts, file.NextAttemptAt));

        h.Provider.UploadScript = null;
        h.Time.Advance(TimeSpan.FromSeconds(20));
        await h.TickAsync();

        Assert.Equal(3, h.Provider.Uploads.Count);
        Assert.All(h.Provider.Uploads, u => Assert.Equal(Pdf, u.Bytes));
        Assert.Empty(await h.FilesAsync());
        Assert.Null((await h.Db.ChatRooms.AsNoTracking().SingleAsync()).LastRefusal);
        // One post: a file's retry never posts the message again.
        Assert.Single(h.Provider.Sends);
    }

    [Theory]
    [InlineData(45, 45)]
    [InlineData(null, 30)]
    public async Task AThrottledFile_WaitsAsAsked_AndSaysNothing(int? asked, int waits)
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        h.Provider.UploadScript = _ => ChatSendResult.Throttled(asked is { } a ? TimeSpan.FromSeconds(a) : null, "slow down");

        await h.TickAsync();

        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal((0, Now.AddSeconds(waits), null), (file.Attempts, file.NextAttemptAt, file.LastRefusal));
        var workspace = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal((null, null), (workspace.HoldUntil, workspace.LastRefusal));
    }

    [Fact]
    public async Task AFileRefusedForADay_IsDropped_AndNotTriedAgain()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        h.Provider.UploadScript = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "no");
        await h.TickAsync();

        // No message is stale, and the file's day is counted from its message's send.
        h.Time.Advance(ChatDelivery.DropAfter - TimeSpan.FromSeconds(1));
        await h.TickAsync();
        Assert.Null(Assert.Single(await h.FilesAsync()).DroppedAt);
        var tries = h.Provider.Uploads.Count;

        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.TickAsync();
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.TickAsync();

        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal(Now + ChatDelivery.DropAfter, file.DroppedAt);
        Assert.Null(file.Bytes);
        Assert.Equal(tries, h.Provider.Uploads.Count);
        Assert.Null((await h.OnlyRowAsync()).DroppedAt);
    }

    [Fact]
    public async Task AFileInAHeldWorkspace_Waits_AndIsStillDroppedAfterADay()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        h.Provider.UploadScript = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "no");
        await h.TickAsync();

        (await h.Db.ChatWorkspaces.SingleAsync()).HoldUntil = Now.AddDays(3);
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.TickAsync();
        Assert.Single(h.Provider.Uploads);

        h.Time.Advance(ChatDelivery.DropAfter);
        await h.TickAsync();

        var file = Assert.Single(await h.FilesAsync());
        Assert.NotNull(file.DroppedAt);
        Assert.Null(file.Bytes);
    }

    [Fact]
    public async Task AMissingScope_HoldsNothing_AndAChangelogToAnotherRoomGoesInTheSameTick()
    {
        const string Sentence =
            "the app lacks the files:write permission; add it to the app's manifest in Slack and install the app again";
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        var reports = await h.Seed.RoomAsync(workspace, "C1");
        await h.QueueReportAsync("report:1", reports, "Progress report", Report());
        h.Provider.UploadScript = _ => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, Sentence);
        await h.TickAsync();

        // The file is refused again on the tick that carries the changelog.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.Seed.RoomAsync(workspace, "C2", changelog: true);
        h.Project = project;
        await h.QueueAsync("issue:1", "Done");
        await h.TickAsync();

        Assert.Equal(2, h.Provider.Uploads.Count);
        Assert.Equal(["C1", "C2"], h.Provider.Sends.Select(s => s.ChannelId));
        Assert.Equal(1, (await h.RowAsync("issue:1")).SentRevision);
        var stored = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal((null, 0, null), (stored.HoldUntil, stored.FailStreak, stored.SendFailingSince));
        Assert.Equal(Sentence, stored.LastRefusal);
        var rooms = await h.Db.ChatRooms.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        Assert.Equal([Sentence, null], rooms.Select(r => r.LastRefusal));
        Assert.All(rooms, r => Assert.Null(r.SendFailingSince));
    }

    [Fact]
    public async Task AFileThatWasNotMade_SaysSoOnceItsMessageIsSent_AndIsDropped()
    {
        const string Sentence = "the PDF could not be made: no browser is installed";
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", ChatFile.NotMade(Sentence));

        await h.TickAsync();
        await h.TickAsync();

        Assert.Single(h.Provider.Sends);
        Assert.Empty(h.Provider.Uploads);
        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal((Now, Sentence), (file.DroppedAt, file.LastRefusal));
        var workspace = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Equal((Sentence, Now), (workspace.LastRefusal, workspace.LastRefusalAt));
        Assert.Null(workspace.HoldUntil);
        Assert.Equal(Sentence, (await h.Db.ChatRooms.AsNoTracking().SingleAsync()).LastRefusal);
    }

    [Fact]
    public async Task ALongSentence_IsCutToTheColumn()
    {
        var (h, room) = await WithOneQuietRoomAsync();

        await h.QueueReportAsync("report:1", room, "Progress report", ChatFile.NotMade(new string('x', 900)));

        Assert.Equal(EfHatchChatMessage.MaxRefusalLength, Assert.Single(await h.FilesAsync()).LastRefusal!.Length);
    }

    [Fact]
    public async Task AnUnreadableToken_IsSaidOfTheFile_WithoutACall()
    {
        var (h, room) = await WithOneQuietRoomAsync();
        await h.QueueReportAsync("report:1", room, "Progress report", Report());
        await h.TickAsync(); // the message and the file go

        await h.QueueReportAsync("report:2", room, "Another", Report());
        h.Provider.UploadScript = _ => ChatSendResult.Failed(ChatSendOutcome.Unreachable, "down");
        await h.TickAsync();
        (await h.Db.ChatWorkspaces.SingleAsync()).Token = "no longer sealed under this key";
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.TickAsync();

        Assert.Equal(2, h.Provider.Uploads.Count);
        var file = Assert.Single(await h.FilesAsync());
        Assert.Equal((2, ChatController.TokenUnreadable), (file.Attempts, file.LastRefusal));
        var workspace = await h.Db.ChatWorkspaces.AsNoTracking().SingleAsync();
        Assert.Null(workspace.HoldUntil);
        Assert.Equal(ChatController.TokenUnreadable, workspace.LastRefusal);
    }

    [Fact]
    public async Task ARoomsFilesGoOneATick_ToTheirOwnRooms_TenAtMost_OutsideTheSendBudget()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        var rooms = new List<int>();
        for (var i = 1; i <= ChatDelivery.MaxFilesPerTick + 2; i++) rooms.Add(await h.Seed.RoomAsync(workspace, $"C{i}"));
        foreach (var (room, i) in rooms.Select((r, i) => (r, i)))
            await h.QueueReportAsync($"report:a:{i}", room, $"first {i}", ChatFile.Of($"a-{i}.pdf", [(byte)i]));
        // A second report for the first room.
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.QueueReportAsync("report:b:0", rooms[0], "second 0", ChatFile.Of("b-0.pdf", [99]));

        await h.TickAsync();

        Assert.Equal(rooms.Count, h.Provider.Sends.Count);
        Assert.Equal(ChatDelivery.MaxFilesPerTick, h.Provider.Uploads.Count);
        Assert.Equal(h.Provider.Uploads.Count, h.Provider.Uploads.Select(u => u.ChannelId).Distinct().Count());

        await h.TickAsync();
        await h.TickAsync();

        // Each file once, with its own room and its own bytes.
        Assert.Equal(rooms.Count + 1, h.Provider.Uploads.Count);
        foreach (var upload in h.Provider.Uploads)
        {
            var i = int.Parse(upload.FileName.Split('-')[1].Split('.')[0]);
            Assert.Equal($"C{i + 1}", upload.ChannelId);
            Assert.Equal([upload.FileName.StartsWith('b') ? (byte)99 : (byte)i], upload.Bytes);
        }

        Assert.Empty(await h.FilesAsync());
    }

    [Fact]
    public async Task ATickThatHasSpentItsTimeOnFiles_StartsNoMore()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        for (var i = 1; i <= 4; i++)
            await h.QueueReportAsync($"report:{i}", await h.Seed.RoomAsync(workspace, $"C{i}"), "r", Report());
        h.Provider.UploadScript = _ =>
        {
            h.Time.Advance(TimeSpan.FromSeconds(6));
            return ChatSendResult.Sent("F");
        };

        await h.TickAsync();

        Assert.Equal(2, h.Provider.Uploads.Count);
        await h.TickAsync();
        Assert.Equal(4, h.Provider.Uploads.Count);
    }

    private static async Task<Harness> WithOneRoomAsync()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        await h.Seed.RoomAsync(workspace, "C1", changelog: true);
        h.Project = project;
        return h;
    }

    /// <summary>One room with every switch off, the way a report reaches a room that asked for nothing.</summary>
    private static async Task<(Harness H, int Room)> WithOneQuietRoomAsync()
    {
        var h = await NewHarnessAsync();
        var project = await h.Seed.ProjectAsync("AER");
        var workspace = await h.Seed.WorkspaceAsync("TACME", project);
        await h.SealAsync(workspace);
        var room = await h.Seed.RoomAsync(workspace, "C1");
        h.Project = project;
        return (h, room);
    }

    // ---- A reply goes in its parent's thread ----

    private static async Task<(Harness H, long Parent, int Link)> WithAParentAsync()
    {
        var h = await WithOneLinkAsync();
        await h.QueueDirectAsync("ticket:1", "Stuck");
        return (h, (await h.Db.ChatMessages.SingleAsync()).Id, h.Links[0]);
    }

    private static async Task QueueReplyAsync(Harness h, long parent, int link, string title = "Do it")
    {
        await h.Outbox.QueueToLinksAsync(ChatMessageKind.Direct, "proposal:1", [link], ChatOutboxTests.Content(title), default, parent);
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AReply_WaitsForItsParentToBeSent_ThenPostsInItsThread()
    {
        var (h, parent, link) = await WithAParentAsync();
        (await h.Db.ChatMessages.SingleAsync()).NextAttemptAt = Now.AddHours(1);
        await QueueReplyAsync(h, parent, link);

        await h.TickAsync();
        Assert.Empty(h.Provider.Sends);
        Assert.Empty(h.Provider.ThreadPosts);

        // The parent's turn comes: it is posted alone, and the reply goes the tick after.
        h.Time.Advance(TimeSpan.FromHours(2));
        await h.TickAsync();
        Assert.Equal(["post"], h.Provider.Sends.Select(s => s.Kind));
        Assert.Empty(h.Provider.ThreadPosts);

        await h.TickAsync();

        var thread = Assert.Single(h.Provider.ThreadPosts);
        Assert.Equal((FakeChatProvider.AcmeToken, "D-U1", "ts-1", "Do it"), (thread.Token, thread.ChannelId, thread.ThreadId, thread.Content.Title));
        Assert.Single(h.Provider.Sends);
        var reply = await h.Db.ChatMessages.SingleAsync(m => m.Subject == "proposal:1");
        Assert.Equal(("ts-thread-1", 1), (reply.ExternalId, reply.SentRevision));
    }

    [Fact]
    public async Task AnEditOfAReply_IsAnUpdateOfItsOwnMessage_NeverAnotherPost()
    {
        var (h, parent, link) = await WithAParentAsync();
        await QueueReplyAsync(h, parent, link);
        await h.TickAsync();
        await h.TickAsync();

        await h.Outbox.QueueToLinksAsync(ChatMessageKind.Direct, "proposal:1", [], ChatOutboxTests.Content("Done"), default);
        await h.Db.SaveChangesAsync();
        await h.TickAsync();

        Assert.Single(h.Provider.ThreadPosts);
        var edit = h.Provider.Sends.Last();
        Assert.Equal(("update", "ts-thread-1", "Done"), (edit.Kind, edit.MessageId, edit.Content.Title));
    }

    [Fact]
    public async Task AReplyWhoseParentWasGivenUpOn_IsDropped_WithASentence_AndNothingIsPosted()
    {
        var (h, parent, link) = await WithAParentAsync();
        (await h.Db.ChatMessages.SingleAsync()).DroppedAt = Now;
        await QueueReplyAsync(h, parent, link);

        await h.TickAsync();

        var reply = await h.Db.ChatMessages.SingleAsync(m => m.Subject == "proposal:1");
        Assert.NotNull(reply.DroppedAt);
        Assert.Contains("replies to", reply.LastRefusal);
        Assert.Empty(h.Provider.Sends);
        Assert.Empty(h.Provider.ThreadPosts);
    }

    [Fact]
    public async Task AReplyWithNoParent_IsPostedOnItsOwn()
    {
        var h = await WithOneLinkAsync();
        await h.QueueDirectAsync("proposal:1", "Do it");

        await h.TickAsync();

        Assert.Equal(["post"], h.Provider.Sends.Select(s => s.Kind));
        Assert.Empty(h.Provider.ThreadPosts);
    }

    private static async Task<Harness> WithOneLinkAsync()
    {
        var h = await NewHarnessAsync();
        var workspace = await h.Seed.WorkspaceAsync("TACME");
        await h.SealAsync(workspace);
        h.Links.Add(await h.Seed.LinkAsync(workspace, Guid.NewGuid()));
        return h;
    }

    private static Task<Harness> NewHarnessAsync()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return Task.FromResult(new Harness(db));
    }

    internal sealed class Harness
    {
        public Harness(HatchContext db)
        {
            Db = db;
            Time = new FakeTimeProvider(Now);
            Outbox = new ChatOutbox(db, Time);
            Seed = new ChatOutboxSeed(db, Now);
            Protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
            Job = new ChatSendJob(db, Provider, Protector, Lock, Time, Log);
        }

        public HatchContext Db { get; }
        public FakeTimeProvider Time { get; }
        public ChatOutbox Outbox { get; }
        public ChatOutboxSeed Seed { get; }
        public SecretProtector Protector { get; }
        public FakeChatProvider Provider { get; } = new();
        public InProcessSendLock Lock { get; } = new();
        public ChatSendJob Job { get; }
        public CapturingLogger Log { get; } = new();
        public int Project { get; set; }

        /// <summary>The links a direct message goes to.</summary>
        public List<int> Links { get; } = [];

        public async Task QueueDirectAsync(string subject, string title)
        {
            await Outbox.QueueToLinksAsync(ChatMessageKind.Direct, subject, Links, ChatOutboxTests.Content(title), default);
            await Db.SaveChangesAsync();
        }

        public async Task QueueReportAsync(string subject, int room, string title, ChatFile? file = null)
        {
            await Outbox.QueueToRoomAsync(ChatMessageKind.Report, subject, room, ChatOutboxTests.Content(title), default, file);
            await Db.SaveChangesAsync();
        }

        public async Task QueueReadinessAsync(string subject, int room, string title, ChatFile? file = null)
        {
            await Outbox.QueueToRoomAsync(ChatMessageKind.Readiness, subject, room, ChatOutboxTests.Content(title), default, file, Project);
            await Db.SaveChangesAsync();
        }

        public Task<List<EfHatchChatMessageFile>> FilesAsync() =>
            Db.ChatMessageFiles.AsNoTracking().OrderBy(f => f.MessageId).ToListAsync();

        /// <summary>Seals a token for the workspace, the way the controller does, so the job can open it.</summary>
        public async Task SealAsync(int workspaceId, string token = FakeChatProvider.AcmeToken)
        {
            var workspace = await Db.ChatWorkspaces.SingleAsync(w => w.Id == workspaceId);
            Assert.True(Protector.TrySeal(token, SecretStores.ChatWorkspace(workspace.Provider, workspace.ExternalId), out var sealedToken));
            workspace.Token = sealedToken;
            await Db.SaveChangesAsync();
        }

        public async Task QueueAsync(string subject, string title)
        {
            await Outbox.QueueAsync(ChatMessageKind.Changelog, subject, Project, ChatOutboxTests.Content(title), default);
            await Db.SaveChangesAsync();
        }

        /// <summary>One tick. A tick that failed is a test failure unless the test said it would.</summary>
        public async Task TickAsync(bool mayFail = false)
        {
            await Job.RunAsync(CancellationToken.None);
            if (!mayFail) Assert.False(Log.Lines.Any(l => l.Contains("tick failed")), string.Join(Environment.NewLine, Log.Lines));
        }

        public Task<EfHatchChatMessage> OnlyRowAsync() => Db.ChatMessages.IgnoreQueryFilters().SingleAsync();

        public Task<EfHatchChatMessage> RowAsync(string subject) =>
            Db.ChatMessages.IgnoreQueryFilters().FirstAsync(m => m.Subject == subject);
    }

    internal sealed class CapturingLogger : ILogger<ChatSendJob>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }

    /// <summary>An in-process stand-in for the advisory lock, which in-memory EF has no way to take.</summary>
    internal sealed class InProcessSendLock : IChatSendLock
    {
        private readonly SemaphoreSlim gate = new(1, 1);

        public Exception? Throws { get; set; }

        public async Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct)
        {
            if (Throws is not null) throw Throws;
            return await gate.WaitAsync(0, ct) ? new Release(gate) : null;
        }

        private sealed class Release(SemaphoreSlim gate) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                gate.Release();
                return ValueTask.CompletedTask;
            }
        }
    }
}
