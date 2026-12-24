using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A direct message from a person with a runner starts a conversation on it, answered in the message's
/// thread, and everybody else's does what it did. Every message handler is run for each message, in the
/// order the module registers them, as the listener does.
///
/// <para>Postgres: sending into a conversation is an update the in-memory provider cannot run, and a
/// message the service sends twice is taken once by a unique index. Skipped without
/// <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c> sets it. What only decides is
/// <see cref="ChatConversationRouterTests"/>, in memory.</para>
/// </summary>
public class ChatConversationFilerTests
{
    // ---- who gets a conversation ----

    [SkippableFact(Timeout = 120_000)]
    public async Task APersonWithOneLiveRunner_StartsAConversation_AndNoTicketIsFiled()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        var nimbus = await w.RunnerAsync("Nimbus");

        await w.DeliverAsync(w.Said("what is on my plate", id: "1.5"));

        var thread = Assert.Single(await w.ThreadsAsync());
        Assert.Equal((DirectConversationWorld.Channel, "1.5", "U1"), (thread.ChannelId, thread.ThreadId, thread.MemberId));
        var conversation = await w.Db.Conversations.AsNoTracking().SingleAsync(c => c.Id == thread.ConversationId);
        Assert.Equal(nimbus.Id, conversation.ApiKeyId);
        Assert.Equal(w.Ann.Id, conversation.PersonId);

        var turn = Assert.Single(await w.TurnsAsync());
        Assert.Equal("what is on my plate", turn.Prompt);
        var answer = Assert.Single(await w.AnswersAsync());
        Assert.Equal(("1.5", null), (answer.SourceMessageId, answer.TurnId));

        Assert.Equal(0, await w.TicketsAsync());
        Assert.Empty(w.Provider.Reactions);
        // The relay job answers; nothing here waits for the agent.
        Assert.Empty(w.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AReplyInTheThread_JoinsTheConversation_AndAReplyWhileATurnRunsIsToldSo()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");
        await w.DeliverAsync(w.Said("first", id: "1.5"));
        await w.ClaimTurnsAsync();

        await w.DeliverAsync(w.Said("too soon", id: "1.6", thread: "1.5"));

        Assert.Single(await w.TurnsAsync());
        Assert.Single(await w.AnswersAsync());
        var told = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(("1.5", "A turn is running."), (told.ThreadId, told.Content.Body));

        await w.EndTurnsAsync();
        await w.DeliverAsync(w.Said("second", id: "1.7", thread: "1.5"));

        Assert.Equal(["first", "second"], (await w.TurnsAsync()).Select(t => t.Prompt));
        Assert.Equal(["1.5", "1.7"], (await w.AnswersAsync()).Select(a => a.SourceMessageId));
        Assert.Single(await w.ThreadsAsync());
        Assert.Equal(0, await w.TicketsAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AMessageSentTwice_StartsOneConversation_AndAReplySentTwice_MakesOneTurn()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");
        var first = w.Said("hello", id: "1.5");

        await w.DeliverAsync(first);
        await w.DeliverAsync(first);

        Assert.Single(await w.ThreadsAsync());
        Assert.Single(await w.TurnsAsync());
        Assert.Single(await w.ConversationsAsync());
        Assert.Empty(w.Provider.ThreadPosts);

        await w.EndTurnsAsync();
        var reply = w.Said("again", id: "1.6", thread: "1.5");
        await w.DeliverAsync(reply);
        await w.EndTurnsAsync();
        await w.DeliverAsync(reply);

        Assert.Equal(2, (await w.TurnsAsync()).Count);
        Assert.Equal(2, (await w.AnswersAsync()).Count);
        Assert.Empty(w.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnUnlinkedMember_APersonWithNoRunner_AndSomeoneElsesRunner_FileAsBefore()
    {
        var w = await DirectConversationWorld.NewAsync(database: true, wall: true);
        await w.RunnerAsync("His", w.Bob);

        // Ann has no runner of her own, and U2 is nobody's link.
        await w.DeliverAsync(w.Said("bug The page will not load", id: "1.5"));
        await w.DeliverAsync(w.Said("bug The other page will not load", id: "1.6", member: "U2"));

        Assert.Empty(await w.ThreadsAsync());
        Assert.Empty(await w.ConversationsAsync());
        Assert.Equal(2, await w.TicketsAsync());
    }

    [SkippableTheory(Timeout = 120_000)]
    [InlineData("channel")]
    [InlineData("mpim")]
    [InlineData(null)]
    public async Task AMentionInAChannel_AndAGroupDirectMessage_AreNotConversations(string? type)
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");

        await w.Handler.HandleAsync(w.Workspace, w.Said("bug The page will not load", type: type), default);

        Assert.Empty(await w.ThreadsAsync());
        Assert.Empty(w.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AGroupDirectMessage_StillFilesATicket()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");

        await w.DeliverAsync(w.Said("bug The page will not load", type: "mpim"));

        Assert.Empty(await w.ThreadsAsync());
        Assert.Equal(1, await w.TicketsAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AReplyInAFiledTicketsThread_IsAppended_NotAConversation()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        // Filed before Ann had a runner.
        await w.DeliverAsync(w.Said("bug The page will not load", id: "1.5"));
        Assert.Equal(1, await w.TicketsAsync());
        await w.RunnerAsync("Nimbus");

        await w.DeliverAsync(w.Said("It spins.", id: "1.6", thread: "1.5"));

        Assert.Equal("It spins.", (await w.Db.Issues.SingleAsync(i => i.ProjectId == w.Project)).Description);
        Assert.Empty(await w.ThreadsAsync());
        Assert.Empty(await w.ConversationsAsync());
    }

    // ---- a reply to what Hatch sent ----

    [SkippableTheory(Timeout = 120_000)]
    [InlineData("runner-failure:abc")]
    [InlineData("stuck:41")]
    [InlineData("ticket:41")]
    public async Task AReplyToARunnerFailureOrAStuckTicket_StartsOneWithThatMessageAsItsSubject(string subject)
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");
        await w.HatchSentAsync(
            subject, "9.9", new ChatMessageContent("Nimbus has stopped", "Its agent is signed out.", ["Since 3:00pm"], []));

        await w.DeliverAsync(w.Said("what should I do", id: "9.10", thread: "9.9"));

        var thread = Assert.Single(await w.ThreadsAsync());
        Assert.Equal("9.9", thread.ThreadId);
        Assert.Equal(
            "This is about a message Hatch sent me: Nimbus has stopped. Its agent is signed out. Since 3:00pm\n\nwhat should I do",
            Assert.Single(await w.TurnsAsync()).Prompt);
        Assert.Equal("9.10", Assert.Single(await w.AnswersAsync()).SourceMessageId);
        Assert.Equal(0, await w.TicketsAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AReplyToAnyOtherHatchMessage_OrAnotherPersonsMessage_StartsNothing()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");
        var content = new ChatMessageContent("Shipped", null, [], []);
        await w.HatchSentAsync("changelog:1", "9.1", content);
        await w.HatchSentAsync("stuck:41", "9.2", content, link: await w.OtherLinkAsync());

        await w.DeliverAsync(w.Said("thanks", id: "9.11", thread: "9.1"));
        await w.DeliverAsync(w.Said("what is this", id: "9.12", thread: "9.2"));

        Assert.Empty(await w.ThreadsAsync());
        Assert.Empty(w.Provider.ThreadPosts);
    }

    // ---- which runner ----

    [SkippableFact(Timeout = 120_000)]
    public async Task WithSeveralRunners_TheChosenOneIsUsed()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Alpha");
        var beta = await w.RunnerAsync("Beta");
        await w.ChooseAsync(beta.Id);

        await w.DeliverAsync(w.Said("hello"));

        var thread = Assert.Single(await w.ThreadsAsync());
        Assert.Equal(beta.Id, (await w.Db.Conversations.AsNoTracking().SingleAsync(c => c.Id == thread.ConversationId)).ApiKeyId);
        Assert.Empty(w.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AChosenRunnerThatCannotAnswer_IsPassedOver_ForTheOnlyOneLeft()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        var alpha = await w.RunnerAsync("Alpha");
        var beta = await w.RunnerAsync("Beta");
        await w.ChooseAsync(alpha.Id);
        await w.SwitchOffAsync(alpha.Id);

        await w.DeliverAsync(w.Said("hello"));

        var thread = Assert.Single(await w.ThreadsAsync());
        Assert.Equal(beta.Id, (await w.Db.Conversations.AsNoTracking().SingleAsync(c => c.Id == thread.ConversationId)).ApiKeyId);
        Assert.Empty(w.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WithSeveralAndNoneChosen_AButtonForEachIsOfferedOnce_AndAPressStartsThere()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        var alpha = await w.RunnerAsync("Alpha");
        var beta = await w.RunnerAsync("Beta");
        var said = w.Said("hello there", id: "1.5");

        await w.DeliverAsync(said);
        await w.DeliverAsync(said);

        var thread = Assert.Single(await w.ThreadsAsync());
        Assert.Null(thread.ConversationId);
        Assert.Equal("hello there", thread.PendingText);
        Assert.Empty(await w.TurnsAsync());

        var asked = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal("1.5", asked.ThreadId);
        Assert.Equal(["Alpha", "Beta"], asked.Content.Actions!.Select(a => a.Label).Order());
        Assert.Equal(ChatRunnerAction.Write(thread.Id, beta.Id), asked.Content.Actions!.Single(a => a.Label == "Beta").Id);

        // Another word while it waits: told to press, and nothing else happens.
        await w.DeliverAsync(w.Said("hello?", id: "1.6", thread: "1.5"));
        Assert.Equal("Pick a runner on the buttons above, and I will start there.", w.Provider.ThreadPosts[1].Content.Body);
        Assert.Equal(2, w.Provider.ThreadPosts.Count);

        await w.Press.HandleAsync(w.Workspace, w.Pressed(thread.Id, beta.Id), default);

        var started = Assert.Single(await w.ThreadsAsync());
        Assert.NotNull(started.ConversationId);
        Assert.Null(started.PendingText);
        Assert.Null(started.PendingSince);
        Assert.Equal(beta.Id, (await w.Db.Conversations.AsNoTracking().SingleAsync(c => c.Id == started.ConversationId)).ApiKeyId);
        Assert.Equal("hello there", Assert.Single(await w.TurnsAsync()).Prompt);
        Assert.Equal("1.5", Assert.Single(await w.AnswersAsync()).SourceMessageId);
        var (_, reply) = Assert.Single(w.Provider.Replies);
        Assert.Equal("Using Beta", reply.Title);
        Assert.True(Assert.Single(w.Provider.ReplaceOriginals));
        Assert.Equal(0, await w.TicketsAsync());

        // A second press, on the other runner, finds the question answered.
        await w.Press.HandleAsync(w.Workspace, w.Pressed(thread.Id, alpha.Id), default);
        Assert.Single(await w.ConversationsAsync());
        Assert.Equal("This question is no longer open", w.Provider.Replies[1].Content.Title);
        Assert.False(w.Provider.ReplaceOriginals[1]);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AChosenRunnerThatCannotAnswer_WithSeveralLeft_OffersTheRestOnly()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        var alpha = await w.RunnerAsync("Alpha");
        await w.RunnerAsync("Beta");
        await w.RunnerAsync("Gamma");
        await w.ChooseAsync(alpha.Id);
        await w.SwitchOffAsync(alpha.Id);

        await w.DeliverAsync(w.Said("hello"));

        var asked = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(["Beta", "Gamma"], asked.Content.Actions!.Select(a => a.Label).Order());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task WithNoRunnerThatCanAnswer_TheThreadSaysSo_AndNothingIsStarted()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus", seen: false);
        var off = await w.RunnerAsync("Cirrus");
        await w.SwitchOffAsync(off.Id);
        var said = w.Said("hello", id: "1.5");

        await w.DeliverAsync(said);
        await w.DeliverAsync(said);

        var post = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal("1.5", post.ThreadId);
        Assert.Equal("None of your runners can answer", post.Content.Title);
        var lines = post.Content.Rich!.Select(l => string.Concat(l.Select(s => s.Text))).ToList();
        Assert.Contains("Nimbus never seen", lines);
        Assert.Contains("Cirrus offers no conversations. Switched off on the Runners page", lines);
        Assert.Contains(lines, l => l.Contains("hatch go-to-work") && l.Contains("Start one"));
        Assert.Contains(lines, l => l.Contains("mention me in a channel"));
        Assert.Contains(post.Content.Rich!.SelectMany(l => l), s => s.Url == $"{DirectConversationWorld.Origin}/runners/Nimbus");

        // The row is kept, with no conversation in it, so the repeat above was said to once.
        Assert.Null(Assert.Single(await w.ThreadsAsync()).ConversationId);
        Assert.Equal(0, await w.TicketsAsync());
        Assert.Empty(await w.TurnsAsync());
        Assert.Empty(await w.ConversationsAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AReplyToTheNoneRunningWords_AMomentOn_StartsOnceARunnerIsUp()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");
        // Not heard from for an hour: not running.
        w.Time.Advance(TimeSpan.FromHours(1));
        await w.DeliverAsync(w.Said("hello", id: "1.5"));
        Assert.Equal("None of your runners is running", Assert.Single(w.Provider.ThreadPosts).Content.Title);

        w.Time.Advance(ChatConversationRouter.InFlight + TimeSpan.FromSeconds(1));
        await w.BeatAsync();
        await w.DeliverAsync(w.Said("are you there", id: "1.6", thread: "1.5"));

        var thread = Assert.Single(await w.ThreadsAsync());
        Assert.NotNull(thread.ConversationId);
        Assert.Equal("are you there", Assert.Single(await w.TurnsAsync()).Prompt);
        Assert.Single(w.Provider.ThreadPosts);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ARunnerThatRefusesTheMessage_SaysItsSentence_AndLeavesNothingBehind()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Nimbus");

        await w.DeliverAsync(w.Said(new string('x', 100_001)));

        Assert.Equal("Text is at most 100000 characters.", Assert.Single(w.Provider.ThreadPosts).Content.Body);
        Assert.Empty(await w.ThreadsAsync());
        Assert.Empty(await w.AnswersAsync());
        Assert.Empty(await w.ConversationsAsync());
        Assert.Equal(0, await w.TicketsAsync());
    }

    // ---- the buttons ----

    [SkippableFact(Timeout = 120_000)]
    public async Task APressByAnotherMember_IsRefused_AndStartsNothing()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Alpha");
        var beta = await w.RunnerAsync("Beta");
        await w.DeliverAsync(w.Said("hello"));
        var thread = Assert.Single(await w.ThreadsAsync());

        await w.Press.HandleAsync(w.Workspace, w.Pressed(thread.Id, beta.Id, member: "U2"), default);

        Assert.Equal("This question is not yours to answer", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.False(Assert.Single(w.Provider.ReplaceOriginals));
        Assert.Null((await w.ThreadsAsync()).Single().ConversationId);
        Assert.Empty(await w.ConversationsAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressAfterADay_IsRefused_AndAMessageThenStartsAgain()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        await w.RunnerAsync("Alpha");
        var beta = await w.RunnerAsync("Beta");
        await w.DeliverAsync(w.Said("hello", id: "1.5"));
        var thread = Assert.Single(await w.ThreadsAsync());

        w.Time.Advance(ChatMentionFiler.AskLifetime + TimeSpan.FromMinutes(1));
        await w.Press.HandleAsync(w.Workspace, w.Pressed(thread.Id, beta.Id), default);

        Assert.Equal("These buttons have expired", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Empty(await w.ConversationsAsync());

        // A reply in that thread now is taken as new: the old question is let go and asked again.
        await w.BeatAsync();
        await w.DeliverAsync(w.Said("hello again", id: "1.6", thread: "1.5"));

        var again = Assert.Single(await w.ThreadsAsync());
        Assert.NotEqual(thread.Id, again.Id);
        Assert.Equal("hello again", again.PendingText);
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal("Which runner should answer?", w.Provider.ThreadPosts[1].Content.Title);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APressOnARunnerThatHasGone_SaysSo_AndTheOtherCanStillBePressed()
    {
        var w = await DirectConversationWorld.NewAsync(database: true);
        var alpha = await w.RunnerAsync("Alpha");
        var beta = await w.RunnerAsync("Beta");
        await w.DeliverAsync(w.Said("hello", id: "1.5"));
        var thread = Assert.Single(await w.ThreadsAsync());
        await w.SwitchOffAsync(alpha.Id);

        await w.Press.HandleAsync(w.Workspace, w.Pressed(thread.Id, alpha.Id), default);
        Assert.Equal("That runner cannot answer now", w.Provider.Replies[0].Content.Title);
        Assert.NotNull((await w.ThreadsAsync()).Single().PendingSince);

        await w.Press.HandleAsync(w.Workspace, w.Pressed(thread.Id, beta.Id), default);
        Assert.Equal("Using Beta", w.Provider.Replies[1].Content.Title);
        Assert.Equal("hello", Assert.Single(await w.TurnsAsync()).Prompt);
    }

    // ---- the wall ----

    [SkippableTheory(Timeout = 120_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyAPersonsOwnRunner_AnswersThem_WithTheWallOnOrOff(bool wall)
    {
        var w = await DirectConversationWorld.NewAsync(database: true, wall: wall);
        await w.RunnerAsync("Hers");
        await w.RunnerAsync("His", w.Bob);

        await w.DeliverAsync(w.Said("hello"));

        var thread = Assert.Single(await w.ThreadsAsync());
        if (wall)
        {
            var key = Assert.Single(await w.ConversationsAsync()).ApiKeyId;
            Assert.Equal("Hers", (await w.Keys.ListApiKeysAsync(default)).Single(k => k.Id == key).Name);
            Assert.Empty(w.Provider.ThreadPosts);
        }
        else
        {
            // With the wall down every runner is hers: two, and none chosen.
            Assert.Null(thread.ConversationId);
            Assert.Equal(["His", "Hers"], Assert.Single(w.Provider.ThreadPosts).Content.Actions!.Select(a => a.Label).OrderDescending());
        }
    }
}
