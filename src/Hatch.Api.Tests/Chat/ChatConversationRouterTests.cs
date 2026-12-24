using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Which direct messages a conversation takes, and how. The router only reads, so these run in memory;
/// <see cref="ChatConversationFilerTests"/> does what each decision leads to.
/// </summary>
public class ChatConversationRouterTests
{
    private static async Task<ChatConversationDecision> DecideAsync(DirectConversationWorld w, ChatMessagePosted message) =>
        await w.Router.DecideAsync(w.Workspace, message, default);

    [Theory]
    [InlineData("channel")]
    [InlineData("mpim")]
    [InlineData("group")]
    [InlineData(null)]
    public async Task OnlyAOneToOneDirectMessage_IsAConversations(string? type)
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");

        Assert.Equal(ChatConversationRoute.NotForAConversation, (await DecideAsync(w, w.Said("hello", type: type))).Route);
        Assert.Equal(ChatConversationRoute.Start, (await DecideAsync(w, w.Said("hello"))).Route);
    }

    [Fact]
    public async Task AnUnlinkedMember_AnUnconfirmedLink_AndAPersonWithNoRunner_AreNot()
    {
        var w = await DirectConversationWorld.NewAsync(database: false, wall: true);
        await w.RunnerAsync("His", w.Bob);

        Assert.False((await DecideAsync(w, w.Said("hello"))).Takes);
        Assert.False((await DecideAsync(w, w.Said("hello", member: "U2"))).Takes);

        var link = await w.Db.ChatLinks.SingleAsync();
        link.ConfirmedAt = null;
        await w.Db.SaveChangesAsync();
        await w.RunnerAsync("Hers");
        Assert.False((await DecideAsync(w, w.Said("hello"))).Takes);
    }

    [Fact]
    public async Task ABlankMessage_IsNot()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");

        Assert.False((await DecideAsync(w, w.Said("   "))).Takes);
    }

    [Fact]
    public async Task TheOnlyUsableRunner_IsChosen_AndTheChosenOneWinsOverTheRest()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        var alpha = await w.RunnerAsync("Alpha");
        var down = await w.RunnerAsync("Down", seen: false);

        var only = await DecideAsync(w, w.Said("hello"));
        Assert.Equal((ChatConversationRoute.Start, "Alpha"), (only.Route, only.Chosen!.Name));
        Assert.Equal(2, only.Runners.Count);

        var beta = await w.RunnerAsync("Beta");
        var several = await DecideAsync(w, w.Said("hello"));
        Assert.Equal(ChatConversationRoute.Ask, several.Route);
        Assert.Null(several.Chosen);
        Assert.Equal(["Alpha", "Beta"], several.Candidates.Select(r => r.Name));

        await w.ChooseAsync(beta.Id);
        var chosen = await DecideAsync(w, w.Said("hello"));
        Assert.Equal((ChatConversationRoute.Start, "Beta"), (chosen.Route, chosen.Chosen!.Name));
        Assert.Equal(["Beta", "Alpha"], chosen.Candidates.Select(r => r.Name));

        // A chosen runner that is not running is not a candidate: the only one left is.
        await w.ChooseAsync(down.Id);
        var passed = await DecideAsync(w, w.Said("hello"));
        Assert.Equal(ChatConversationRoute.Ask, passed.Route);
        Assert.Equal(alpha.Id, (await DecideAsync(w, w.Said("hello"))).Candidates[0].KeyId);
    }

    [Fact]
    public async Task WithRunnersAndNoneUsable_ItIsNoneUsable_AndAPersonWithNoRunnerIsNot()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        var off = await w.RunnerAsync("Off");
        await w.SwitchOffAsync(off.Id);
        await w.RunnerAsync("Away", seen: false);

        var decision = await DecideAsync(w, w.Said("hello"));

        Assert.Equal(ChatConversationRoute.NoneUsable, decision.Route);
        Assert.Equal(["Away", "Off"], decision.Runners.Select(r => r.Name).Order());
    }

    [Fact]
    public async Task AReplyInAThreadWithARow_Joins_AndTheFirstMessageAgain_IsHandled()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        var key = await w.RunnerAsync("Nimbus");
        var conversation = new EfHatchConversation
        {
            Id = Guid.NewGuid(), ApiKeyId = key.Id, CreatedAt = w.Time.GetUtcNow(), UpdatedAt = w.Time.GetUtcNow(),
        };
        w.Db.AddRange(
            conversation,
            new EfHatchChatConversation
            {
                WorkspaceId = w.Workspace, ChannelId = DirectConversationWorld.Channel, ThreadId = "1.5", MemberId = "U1",
                ConversationId = conversation.Id, CreatedAt = w.Time.GetUtcNow(),
            });
        await w.Db.SaveChangesAsync();

        var joined = await DecideAsync(w, w.Said("more", id: "1.6", thread: "1.5"));
        Assert.Equal(ChatConversationRoute.Join, joined.Route);
        Assert.Equal(conversation.Id, joined.Row!.ConversationId);
        Assert.Equal(ChatConversationRoute.Handled, (await DecideAsync(w, w.Said("hello", id: "1.5"))).Route);
    }

    [Fact]
    public async Task AReplyInAFiledTicketsThread_AndAReplyInAnyOtherThread_AreNot()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");
        w.Db.ChatFiledThreads.Add(new EfHatchChatFiledThread
        {
            WorkspaceId = w.Workspace, ChannelId = DirectConversationWorld.Channel, ThreadId = "1.5", MemberId = "U1", IssueId = 1, LastMessageId = "1.5",
        });
        await w.Db.SaveChangesAsync();

        Assert.False((await DecideAsync(w, w.Said("It spins.", id: "1.6", thread: "1.5"))).Takes);
        Assert.False((await DecideAsync(w, w.Said("hm", id: "2.6", thread: "2.5"))).Takes);
    }

    [Fact]
    public async Task AQuestionStillWaiting_WaitsOnAPress_AndOneThatRanOut_StartsAgain()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Alpha");
        await w.RunnerAsync("Beta");
        var row = new EfHatchChatConversation
        {
            WorkspaceId = w.Workspace, ChannelId = DirectConversationWorld.Channel, ThreadId = "1.5", MemberId = "U1",
            CreatedAt = w.Time.GetUtcNow(), PendingText = "hello", PendingSince = w.Time.GetUtcNow(),
        };
        w.Db.ChatConversations.Add(row);
        await w.Db.SaveChangesAsync();

        Assert.Equal(ChatConversationRoute.WaitingOnAPress, (await DecideAsync(w, w.Said("hm", id: "1.6", thread: "1.5"))).Route);

        w.Time.Advance(ChatMentionFiler.AskLifetime + TimeSpan.FromMinutes(1));
        await w.BeatAsync();
        var again = await DecideAsync(w, w.Said("hm", id: "1.7", thread: "1.5"));

        Assert.Equal(ChatConversationRoute.Ask, again.Route);
        Assert.Equal(row.Id, again.StaleRowId);
        Assert.Equal("hm", again.Text);
    }

    [Fact]
    public async Task AStartInFlight_IsHandled_UntilItHasBeenLongEnoughToBeGivenUp()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");
        w.Db.ChatConversations.Add(new EfHatchChatConversation
        {
            WorkspaceId = w.Workspace, ChannelId = DirectConversationWorld.Channel, ThreadId = "1.5", MemberId = "U1",
            CreatedAt = w.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();

        Assert.Equal(ChatConversationRoute.Handled, (await DecideAsync(w, w.Said("hm", id: "1.6", thread: "1.5"))).Route);

        w.Time.Advance(ChatConversationRouter.InFlight + TimeSpan.FromSeconds(1));
        await w.BeatAsync();
        Assert.Equal(ChatConversationRoute.Start, (await DecideAsync(w, w.Said("hm", id: "1.7", thread: "1.5"))).Route);
    }

    [Fact]
    public async Task AReplyToAFailingRunnersMessage_OrAStuckTicket_IsAboutIt_AndAnyOtherIsNot()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");
        var content = new ChatMessageContent("Nimbus has stopped", "Its agent is signed out.", [], []);
        await w.HatchSentAsync("runner-failure:abc", "9.1", content);
        await w.HatchSentAsync("stuck:7", "9.2", new ChatMessageContent("HA-7 is stuck", null, ["Waiting on you"], []));
        await w.HatchSentAsync("changelog:1", "9.3", content);

        var failure = await DecideAsync(w, w.Said("why", id: "9.11", thread: "9.1"));
        Assert.Equal(ChatConversationRoute.Start, failure.Route);
        Assert.Equal("This is about a message Hatch sent me: Nimbus has stopped. Its agent is signed out.\n\nwhy", failure.Text);

        var stuck = await DecideAsync(w, w.Said("why", id: "9.12", thread: "9.2"));
        Assert.Equal("This is about a message Hatch sent me: HA-7 is stuck. Waiting on you\n\nwhy", stuck.Text);

        Assert.False((await DecideAsync(w, w.Said("why", id: "9.13", thread: "9.3"))).Takes);
    }

    [Theory]
    [InlineData("I have five minutes", 5)]
    [InlineData("half an hour", 30)]
    [InlineData("got an hour?", 60)]
    public async Task AMessageThatOnlySaysHowLong_IsARun_ForAPersonWithNoRunner_AndNoThreadsRowIsNeeded(string text, int minutes)
    {
        var w = await DirectConversationWorld.NewAsync(database: false, wall: true);

        var decision = await DecideAsync(w, w.Said(text));

        Assert.Equal(ChatConversationRoute.Run, decision.Route);
        Assert.True(decision.Takes);
        Assert.Equal(minutes, decision.Minutes);
        Assert.Equal(w.Ann.Id, decision.Person?.Id);
        Assert.Equal(w.LinkId, decision.Link?.Id);
    }

    [Fact]
    public async Task ARun_IsOnlyForAMessageThatStartsItsOwnThread_FromALinkedMember_InADirectMessage()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);

        // Said in a thread, by somebody nobody linked, or in a channel: not a run.
        Assert.False((await DecideAsync(w, w.Said("five minutes", id: "1.2", thread: "1.1"))).Takes);
        Assert.False((await DecideAsync(w, w.Said("five minutes", member: "U9"))).Takes);
        Assert.False((await DecideAsync(w, w.Said("five minutes", type: "channel"))).Takes);
        Assert.False((await DecideAsync(w, w.Said("five minutes", type: "mpim"))).Takes);
        Assert.Equal(ChatConversationRoute.Run, (await DecideAsync(w, w.Said("five minutes"))).Route);
    }

    [Fact]
    public async Task ARunIsDecidedBeforeTheRunners_SoAMessageWithMoreToSayStillGoesToAConversation()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");

        Assert.Equal(ChatConversationRoute.Run, (await DecideAsync(w, w.Said("5 min"))).Route);
        Assert.Equal(ChatConversationRoute.Start, (await DecideAsync(w, w.Said("I have five minutes of downtime on the login page"))).Route);
    }

    [Fact]
    public async Task Stop_IsARunStop_OnlyWhereAnOpenRunIsToBeEnded()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");

        // No run: a bare "stop" is a message like any other, and so is one in a thread nobody runs in.
        Assert.Equal(ChatConversationRoute.Start, (await DecideAsync(w, w.Said("stop"))).Route);
        Assert.False((await DecideAsync(w, w.Said("stop", id: "1.20", thread: "1.10"))).Takes);

        var now = w.Time.GetUtcNow();
        var run = new EfHatchChatWaitingRun
        {
            WorkspaceId = w.Workspace, LinkId = w.LinkId, PersonId = w.Ann.Id, ChannelId = DirectConversationWorld.Channel,
            ThreadId = "1.10", StartedAt = now, EndsAt = now.AddMinutes(5),
        };
        w.Db.ChatWaitingRuns.Add(run);
        await w.Db.SaveChangesAsync();

        var inThread = await DecideAsync(w, w.Said("Stop it", id: "1.21", thread: "1.10"));
        Assert.Equal(ChatConversationRoute.RunStop, inThread.Route);
        Assert.Equal(run.Id, inThread.OpenRun?.Id);
        Assert.Equal(ChatConversationRoute.RunStop, (await DecideAsync(w, w.Said("enough"))).Route);

        // A reply that is anything else goes as it did.
        Assert.False((await DecideAsync(w, w.Said("thanks", id: "1.22", thread: "1.10"))).Takes);

        // Out of time, a bare "stop" is no longer for the run, but one in its thread still ends it.
        w.Time.Advance(TimeSpan.FromMinutes(6));
        Assert.NotEqual(ChatConversationRoute.RunStop, (await DecideAsync(w, w.Said("stop"))).Route);
        Assert.Equal(ChatConversationRoute.RunStop, (await DecideAsync(w, w.Said("stop", id: "1.23", thread: "1.10"))).Route);

        // An ended run is nobody's to stop.
        (await w.Db.ChatWaitingRuns.SingleAsync()).EndedAt = w.Time.GetUtcNow();
        await w.Db.SaveChangesAsync();
        Assert.False((await DecideAsync(w, w.Said("stop", id: "1.24", thread: "1.10"))).Takes);
    }

    [Fact]
    public async Task AReplyInAnOpenRunsThread_IsARunReply_OnceTheRunHasSentAnItem_AndTheSameMessageAgainIsHandled()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        await w.RunnerAsync("Nimbus");
        var now = w.Time.GetUtcNow();
        var run = new EfHatchChatWaitingRun
        {
            WorkspaceId = w.Workspace, LinkId = w.LinkId, PersonId = w.Ann.Id, ChannelId = DirectConversationWorld.Channel,
            ThreadId = "1.10", StartedAt = now, EndsAt = now.AddMinutes(5),
        };
        w.Db.ChatWaitingRuns.Add(run);
        await w.Db.SaveChangesAsync();

        // Nothing sent yet: there is no item for the words to be about.
        Assert.False((await DecideAsync(w, w.Said("hm", id: "1.30", thread: "1.10"))).Takes);

        var item = new EfHatchChatWaitingRunItem
        {
            RunId = run.Id, Kind = WaitingKinds.Review, IssueKey = "P-1", State = EfHatchChatWaitingRunItem.Sent, MessageId = "ts-1",
            SentAt = now, ExpiresAt = now.AddDays(1),
        };
        w.Db.ChatWaitingRunItems.Add(item);
        await w.Db.SaveChangesAsync();

        var decision = await DecideAsync(w, w.Said("hm", id: "1.31", thread: "1.10"));
        Assert.Equal(ChatConversationRoute.RunReply, decision.Route);
        Assert.Equal(item.Id, decision.Item?.Id);
        Assert.Equal(run.Id, decision.OpenRun?.Id);
        Assert.True(decision.Takes);

        // The router only reads: asking again changes nothing, and a top-level message is not a reply.
        Assert.Equal(ChatConversationRoute.RunReply, (await DecideAsync(w, w.Said("hm", id: "1.31", thread: "1.10"))).Route);
        Assert.False((await DecideAsync(w, w.Said("hm", id: "1.32"))).Route == ChatConversationRoute.RunReply);

        item.ReplyMessageId = "1.31";
        await w.Db.SaveChangesAsync();
        Assert.Equal(ChatConversationRoute.Handled, (await DecideAsync(w, w.Said("hm", id: "1.31", thread: "1.10"))).Route);
        Assert.Equal(ChatConversationRoute.RunReply, (await DecideAsync(w, w.Said("hm again", id: "1.33", thread: "1.10"))).Route);

        // An item that is settled, or whose day is up, is not one to reply about.
        item.State = EfHatchChatWaitingRunItem.Done;
        await w.Db.SaveChangesAsync();
        Assert.False((await DecideAsync(w, w.Said("late", id: "1.34", thread: "1.10"))).Takes);
        item.State = EfHatchChatWaitingRunItem.Sent;
        await w.Db.SaveChangesAsync();
        w.Time.Advance(TimeSpan.FromDays(2));
        Assert.False((await DecideAsync(w, w.Said("later", id: "1.35", thread: "1.10"))).Takes);
    }

    [Fact]
    public async Task AReplyInAThreadThatCarriesAConversation_StaysAJoin_EvenWhereARunIsOpenThere()
    {
        var w = await DirectConversationWorld.NewAsync(database: false);
        var key = await w.RunnerAsync("Nimbus");
        var now = w.Time.GetUtcNow();
        var conversation = new EfHatchConversation { Id = Guid.NewGuid(), ApiKeyId = key.Id, CreatedAt = now, UpdatedAt = now };
        w.Db.Add(conversation);
        var run = new EfHatchChatWaitingRun
        {
            WorkspaceId = w.Workspace, LinkId = w.LinkId, PersonId = w.Ann.Id, ChannelId = DirectConversationWorld.Channel,
            ThreadId = "1.10", StartedAt = now, EndsAt = now.AddMinutes(5),
        };
        w.Db.ChatWaitingRuns.Add(run);
        await w.Db.SaveChangesAsync();
        w.Db.ChatWaitingRunItems.Add(new EfHatchChatWaitingRunItem
        {
            RunId = run.Id, Kind = WaitingKinds.Review, IssueKey = "P-1", State = EfHatchChatWaitingRunItem.Sent, MessageId = "ts-1",
            SentAt = now, ExpiresAt = now.AddDays(1),
        });
        w.Db.ChatConversations.Add(new EfHatchChatConversation
        {
            WorkspaceId = w.Workspace, ChannelId = DirectConversationWorld.Channel, ThreadId = "1.10", MemberId = "U1",
            ConversationId = conversation.Id, CreatedAt = now,
        });
        await w.Db.SaveChangesAsync();

        Assert.Equal(ChatConversationRoute.Join, (await DecideAsync(w, w.Said("hm", id: "1.31", thread: "1.10"))).Route);
    }

    [Fact]
    public void AMessagesWords_AreItsTitleBodyAndLinesInOneRun_AndAreCut()
    {
        var content = new ChatMessageContent(
            "Title.", "Body", ["Line one", " "], [], Rich: [[new ChatSpan("Rich "), new ChatSpan("line", Bold: true)]], TitlePrefix: "stuck:");

        Assert.Equal("stuck: Title. Body Line one Rich line", ChatConversationRouter.Told(content));
        Assert.True(ChatConversationRouter.Told(new ChatMessageContent("", new string('x', 5000), [], [])).Length <= 2001);
    }
}
