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

    [Fact]
    public void AMessagesWords_AreItsTitleBodyAndLinesInOneRun_AndAreCut()
    {
        var content = new ChatMessageContent(
            "Title.", "Body", ["Line one", " "], [], Rich: [[new ChatSpan("Rich "), new ChatSpan("line", Bold: true)]], TitlePrefix: "stuck:");

        Assert.Equal("stuck: Title. Body Line one Rich line", ChatConversationRouter.Told(content));
        Assert.True(ChatConversationRouter.Told(new ChatMessageContent("", new string('x', 5000), [], [])).Length <= 2001);
    }
}
