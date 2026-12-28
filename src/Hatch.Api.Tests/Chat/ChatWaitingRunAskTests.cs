using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A person asks their own runner about the item a run just showed them, instead of answering it: one conversation in the
/// run's thread, given the item's words and then their own, and ended when they say "next". The buttons are on the offer
/// a reply gets; the item's own message is never touched by the ask.
/// </summary>
public class ChatWaitingRunAskTests
{
    private const string Words = "Why is this one waiting on me?";

    /// <summary>A run in a thread with two questions on the board, a reply offered for the first, and Ann's runner Nimbus.</summary>
    private sealed record Asked(RunWorld W, EfApiKey Runner, string Thread, EfHatchChatWaitingRunItem Item);

    private static async Task<Asked> OfferedAsync(int runners = 1, string time = "an hour")
    {
        var w = await RunWorld.NewAsync(database: true);
        var runner = runners > 0 ? await w.W.RunnerAsync("Nimbus") : null!;
        for (var i = 1; i < runners; i++) await w.W.RunnerAsync($"Other{i}");

        await w.AskAsync("Which?", "first", "second");
        await w.AskAsync("And then?", "yes", "no");

        var thread = (await w.SayAsync(time)).ThreadId;
        await w.SayAsync(Words, thread: thread);
        return new Asked(w, runner, thread, (await w.ItemsAsync())[0]);
    }

    private static ChatPress AskPress(RunWorld w, EfHatchChatWaitingRunItem item, string member = "U1") =>
        w.Pressed(item, ChatRunAction.Ask, member, item.OfferMessageId);

    private static Task PressAskAsync(RunWorld w, EfHatchChatWaitingRunItem item, string member = "U1") =>
        w.Press.HandleAsync(w.W.Workspace, AskPress(w, item, member), default);

    private static async Task<EfHatchChatWaitingRunItem> FreshAsync(RunWorld w, int index = 0) =>
        (await w.ItemsAsync())[index];

    // ---- 1 and 2: the offer ----

    [Fact]
    public async Task AReply_WithARunnerThatCanAnswer_GetsSendAndAskAboutIt()
    {
        var a = await OfferedAsync();

        var offer = a.W.Provider.ThreadPosts[1].Content;
        var buttons = (offer.Actions ?? []).ToList();
        Assert.Equal(["Send as my answer", "Ask about it"], buttons.Select(b => b.Label));
        Assert.True(buttons[0].Primary);
        Assert.False(buttons[1].Primary);

        var ask = ChatRunAction.Read(buttons[1].Id)!;
        Assert.Equal((a.Item.Id, "ask"), (ask.ItemId, ask.Verb));
        Assert.Null(offer.Rich);
    }

    [Fact]
    public async Task AReply_WithNoRunnerToAnswer_GetsSendAlone_AndALineSayingWhy()
    {
        var a = await OfferedAsync(runners: 0);

        var offer = a.W.Provider.ThreadPosts[1].Content;
        var button = Assert.Single(offer.Actions!);
        Assert.Equal("Send as my answer", button.Label);

        var lines = (offer.Rich ?? []).Select(l => string.Concat(l.Select(s => s.Text))).ToList();
        Assert.Contains(lines, l => l.Contains("None of your runners is running"));
    }

    // ---- 3: the press ----

    [Fact]
    public async Task PressingAsk_StartsOneConversation_InTheRunsThread_WithTheItemsWordsThenTheTypedWords()
    {
        var a = await OfferedAsync();
        var item = await FreshAsync(a.W);
        var itemEdits = a.W.Provider.Sends.Count(s => s.Kind == "update");

        await PressAskAsync(a.W, item);

        var row = Assert.Single(await a.W.W.ThreadsAsync());
        Assert.Equal((DirectConversationWorld.Channel, a.Thread, "U1"), (row.ChannelId, row.ThreadId, row.MemberId));
        Assert.NotNull(row.ConversationId);

        var conversation = Assert.Single(await a.W.W.ConversationsAsync());
        Assert.Equal((row.ConversationId, a.Runner.Id, (Guid?)a.W.W.Ann.Id), ((Guid?)conversation.Id, conversation.ApiKeyId, conversation.PersonId));

        var turn = Assert.Single(await a.W.W.TurnsAsync());
        Assert.StartsWith("This is about a message Hatch sent me: ", turn.Prompt);
        Assert.EndsWith($"\n\n{Words}", turn.Prompt);
        Assert.Contains(item.Told!, turn.Prompt);

        // The item is as it was, and its message was not edited; the offer says who is asked, with no buttons.
        var after = await FreshAsync(a.W);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, after.State);
        Assert.Null(after.OfferText);
        Assert.Equal(itemEdits, a.W.Provider.Sends.Count(s => s.Kind == "update" && s.MessageId == item.MessageId));
        var edit = Assert.Single(a.W.Provider.Sends, s => s.Kind == "update" && s.MessageId == item.OfferMessageId);
        Assert.Equal("Asking Nimbus.", edit.Content.Title);
        Assert.Empty(edit.Content.Actions ?? []);
        Assert.Equal(2, a.W.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task PressingAskAgain_ChangesNothing()
    {
        var a = await OfferedAsync();
        var item = await FreshAsync(a.W);
        await PressAskAsync(a.W, item);

        await PressAskAsync(a.W, item);

        Assert.Single(await a.W.W.ThreadsAsync());
        Assert.Single(await a.W.W.ConversationsAsync());
        Assert.Single(await a.W.W.TurnsAsync());
        Assert.Equal("This one is already used", Assert.Single(a.W.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task AnItemFromBeforeItsWordsWereKept_AsksWithTheTypedWordsAlone()
    {
        var a = await OfferedAsync();
        var item = await a.W.Db.ChatWaitingRunItems.SingleAsync(i => i.Id == a.Item.Id);
        item.Told = null;
        await a.W.Db.SaveChangesAsync();

        await PressAskAsync(a.W, await FreshAsync(a.W));

        Assert.Equal(Words, Assert.Single(await a.W.W.TurnsAsync()).Prompt);
    }

    [Fact]
    public async Task SeveralRunners_NoneChosen_TheAskChangesNothing_AndTellsOnlyThePresser()
    {
        var a = await OfferedAsync(runners: 2);
        Assert.Equal(["Send as my answer", "Ask about it"], a.W.Provider.ThreadPosts[1].Content.Actions!.Select(b => b.Label));

        await PressAskAsync(a.W, await FreshAsync(a.W));

        Assert.Empty(await a.W.W.ThreadsAsync());
        Assert.Empty(await a.W.W.ConversationsAsync());
        var told = Assert.Single(a.W.Provider.Replies).Content;
        Assert.Equal("Choose which runner answers", told.Title);
        Assert.Equal("Settings", Assert.Single(told.Links).Label);
        Assert.Equal(Words, (await FreshAsync(a.W)).OfferText);
    }

    [Fact]
    public async Task AnotherMemberPressingAsk_IsRefusedAsSendIs()
    {
        var a = await OfferedAsync();
        await a.W.W.OtherLinkAsync();

        await PressAskAsync(a.W, await FreshAsync(a.W), member: "U3");

        Assert.Equal("This run is not yours", Assert.Single(a.W.Provider.Replies).Content.Title);
        Assert.Empty(await a.W.W.ThreadsAsync());
        Assert.Equal(Words, (await FreshAsync(a.W)).OfferText);
    }

    // ---- 4: the stamp ----

    [Fact]
    public async Task ACommentTheRunnerWrites_NamesTheRunner_AndThePersonItIsFor()
    {
        var a = await OfferedAsync();
        await PressAskAsync(a.W, await FreshAsync(a.W));
        var ticket = await a.W.TicketAsync((await a.W.Db.Statuses.FirstAsync()).Id);
        var conversation = Assert.Single(await a.W.W.ConversationsAsync());

        // The runner writes on the ticket as its key, naming the conversation, through the same filter and controller a call meets.
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(a.W.Db.Database.GetConnectionString()!).Options;
        var scope = new RequestScope();
        await using var db = new HatchContext(options, scope);
        var identity = new StubCallerIdentity { ApiKey = a.Runner };
        var http = new DefaultHttpContext();
        http.Request.Headers[ConversationStamps.Header] = conversation.Id.ToString();
        await ConversationStamps.ResolveAsync(http, identity, db, scope, default);

        var thread = new IssueThreadController(db, identity, a.W.W.Time);
        await thread.AddComment(a.W.Key(ticket.Number), new CommentCreateRequest("It waits because the ticket needs a decision."), default);

        var written = await a.W.Db.IssueEvents.AsNoTracking()
            .SingleAsync(e => e.IssueId == ticket.Id && e.Kind == EfHatchIssueEvent.Commented);
        Assert.Equal(("Nimbus", (Guid?)a.W.W.Ann.Id, (Guid?)conversation.Id), (written.Actor, written.ForPersonId, written.ConversationId));
    }

    // ---- 5: a further reply ----

    [Fact]
    public async Task AFurtherReply_JoinsTheConversation_AndOffersNothingNew()
    {
        var a = await OfferedAsync();
        await PressAskAsync(a.W, await FreshAsync(a.W));
        await a.W.W.ClaimTurnsAsync();
        await a.W.W.EndTurnsAsync();
        var posts = a.W.Provider.ThreadPosts.Count;

        await a.W.SayAsync("And what if I say no?", thread: a.Thread);

        Assert.Equal(["" + Words, "And what if I say no?"], (await a.W.W.TurnsAsync()).Select(t => t.Prompt.Split("\n\n").Last()));
        Assert.Equal(posts, a.W.Provider.ThreadPosts.Count);
        Assert.Single(await a.W.W.ThreadsAsync());
        Assert.All(await a.W.ItemsAsync(), i => Assert.NotEqual(EfHatchChatWaitingRunItem.Passed, i.State));
    }

    // ---- 6: next ----

    [Fact]
    public async Task Next_BeforeAnyoneAsked_IsAnOrdinaryReply_OfferedBack()
    {
        var a = await OfferedAsync();

        await a.W.SayAsync("next", thread: a.Thread);

        var items = await a.W.ItemsAsync();
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, items[0].State);
        Assert.Equal("next", items[0].OfferText);
        Assert.Empty(await a.W.W.ThreadsAsync());
        Assert.Equal(2, a.W.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task Next_AfterAsk_PassesTheItem_LetsTheConversationGo_AndSendsTheNextItem()
    {
        var a = await OfferedAsync();
        var item = await FreshAsync(a.W);
        await PressAskAsync(a.W, item);

        await a.W.SayAsync("next", thread: a.Thread);

        var items = await a.W.ItemsAsync();
        Assert.Equal([EfHatchChatWaitingRunItem.Passed, EfHatchChatWaitingRunItem.Sent], items.Select(i => i.State));
        Assert.NotNull(items[0].FinishedAt);
        Assert.Empty(await a.W.W.ThreadsAsync());
        Assert.Empty(await a.W.W.AnswersAsync());

        var edit = Assert.Single(a.W.Provider.Sends, s => s.Kind == "update" && s.MessageId == item.MessageId);
        Assert.Contains("Left for later.", edit.Content.Title);
        Assert.Equal(3, a.W.Provider.ThreadPosts.Count);
        Assert.Contains(items[1].IssueKey, a.W.Provider.ThreadPosts[2].Content.Links.Select(l => l.Label));
        Assert.NotEqual(items[0].IssueKey, items[1].IssueKey);
    }

    [Fact]
    public async Task Next_SaidTwice_PassesOneItem()
    {
        var a = await OfferedAsync();
        await a.W.AskAsync("Third?", "a", "b");
        await PressAskAsync(a.W, await FreshAsync(a.W));

        await a.W.SayAsync("next", thread: a.Thread, id: "9.1");
        await a.W.SayAsync("next", thread: a.Thread, id: "9.1");

        var items = await a.W.ItemsAsync();
        Assert.Equal([EfHatchChatWaitingRunItem.Passed, EfHatchChatWaitingRunItem.Sent], items.Select(i => i.State));
        Assert.Equal(3, a.W.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task AfterNext_TheNextItemCanBeAskedAbout()
    {
        var a = await OfferedAsync();
        await PressAskAsync(a.W, await FreshAsync(a.W));
        await a.W.SayAsync("next", thread: a.Thread);

        await a.W.SayAsync("Is this one urgent?", thread: a.Thread);
        var second = await FreshAsync(a.W, 1);
        Assert.Equal("Is this one urgent?", second.OfferText);
        await PressAskAsync(a.W, second);

        var row = Assert.Single(await a.W.W.ThreadsAsync());
        Assert.NotNull(row.ConversationId);
        Assert.Equal(2, (await a.W.W.ConversationsAsync()).Count);
        Assert.EndsWith("\n\nIs this one urgent?", (await a.W.W.TurnsAsync()).Last().Prompt);
    }

    [Fact]
    public async Task ALaterPress_OnTheItem_LetsTheConversationGo()
    {
        var a = await OfferedAsync();
        var item = await FreshAsync(a.W);
        await PressAskAsync(a.W, item);

        await a.W.PressAsync(item, ChatRunAction.Later);

        Assert.Empty(await a.W.W.ThreadsAsync());
        Assert.Equal(EfHatchChatWaitingRunItem.Passed, (await FreshAsync(a.W)).State);
    }

    // ---- the clock: the runner's wait is not the person's ----

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static async Task<EfHatchChatWaitingRun> TheRunAsync(Asked a) => Assert.Single(await a.W.RunsAsync());

    /// <summary>A turn written by hand into the thread's conversation, as a runner leaves one that failed or was cut off.</summary>
    private static async Task AddTurnAsync(Asked a, DateTimeOffset created, DateTimeOffset? ended, string? outcome = EfHatchConversationTurn.Done)
    {
        var conversation = Assert.Single(await a.W.W.ConversationsAsync());
        a.W.Db.ConversationTurns.Add(new EfHatchConversationTurn
        {
            ConversationId = conversation.Id, Prompt = "more", CreatedAt = created,
            State = ended is null ? EfHatchConversationTurn.Claimed : EfHatchConversationTurn.Ended,
            Outcome = ended is null ? null : outcome, EndedAt = ended,
        });
        await a.W.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ALongAnswer_DoesNotEndTheRun_WhenLaterIsPressed()
    {
        var a = await OfferedAsync(time: "ten minutes");
        var first = (await TheRunAsync(a)).EndsAt;
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(11 * Minute);
        await a.W.W.EndTurnsAsync();

        await a.W.PressAsync(await FreshAsync(a.W), ChatRunAction.Later);

        var run = await TheRunAsync(a);
        Assert.Null(run.EndedAt);
        Assert.Equal(first + 11 * Minute, run.EndsAt);
        Assert.Equal(3, a.W.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task ALongAnswer_DoesNotEndTheRun_WhenNextIsSaid()
    {
        var a = await OfferedAsync(time: "ten minutes");
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(11 * Minute);
        await a.W.W.EndTurnsAsync();

        await a.W.SayAsync("next", thread: a.Thread);

        Assert.Null((await TheRunAsync(a)).EndedAt);
        Assert.Equal(3, a.W.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task OnlyTheWait_IsTakenOff_ReadingStillCounts()
    {
        var a = await OfferedAsync(time: "ten minutes");
        var first = (await TheRunAsync(a)).EndsAt;
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(Minute);
        await a.W.W.EndTurnsAsync();
        a.W.W.Time.Advance(9 * Minute);

        await a.W.PressAsync(await FreshAsync(a.W), ChatRunAction.Later);

        var run = await TheRunAsync(a);
        Assert.Null(run.EndedAt);
        Assert.Equal(first + Minute, run.EndsAt);

        // Eleven more minutes of reading is the person's own time.
        a.W.W.Time.Advance(11 * Minute);
        await a.W.PressAsync(await FreshAsync(a.W, 1), ChatRunAction.Later);
        Assert.Equal(EfHatchChatWaitingRun.TimeUp, (await TheRunAsync(a)).EndedBecause);
    }

    [Fact]
    public async Task TurnsWaitingAtOnce_AreCountedOnce_AndAFurtherReplyAddsItsOwnSpan()
    {
        var a = await OfferedAsync(time: "ten minutes");
        var first = (await TheRunAsync(a)).EndsAt;
        var start = a.W.W.Time.GetUtcNow();
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(4 * Minute);
        await a.W.W.EndTurnsAsync();

        // A second turn that overlapped the first, then a further reply after two minutes of reading.
        await AddTurnAsync(a, start.AddMinutes(2), start.AddMinutes(6));
        a.W.W.Time.Advance(2 * Minute);
        await a.W.SayAsync("And what if I say no?", thread: a.Thread);
        a.W.W.Time.Advance(Minute);
        await a.W.W.EndTurnsAsync();

        await a.W.PressAsync(await FreshAsync(a.W), ChatRunAction.Later);

        // 0 to 6 once, and 6 to 7 for the reply: seven minutes, not the two minutes of reading between.
        Assert.Equal(first + 7 * Minute, (await TheRunAsync(a)).EndsAt);
    }

    [Fact]
    public async Task MovingOn_WithTheTurnOpen_TakesOffTheWaitSoFar_AndNothingAfter()
    {
        var a = await OfferedAsync(time: "ten minutes");
        var first = (await TheRunAsync(a)).EndsAt;
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(3 * Minute);

        await a.W.PressAsync(await FreshAsync(a.W), ChatRunAction.Later);
        Assert.Equal(first + 3 * Minute, (await TheRunAsync(a)).EndsAt);

        // The turn goes on and ends; the conversation is gone, so nothing more is added.
        a.W.W.Time.Advance(5 * Minute);
        await a.W.W.EndTurnsAsync();
        await a.W.PressAsync(await FreshAsync(a.W, 1), ChatRunAction.Later);
        Assert.Equal(first + 3 * Minute, (await TheRunAsync(a)).EndsAt);
    }

    [Theory]
    [InlineData(EfHatchConversationTurn.Failed)]
    [InlineData(EfHatchConversationTurn.Stopped)]
    public async Task ATurnThatFailedOrWasStopped_TakesOffTheWaitUpToItsEnd(string outcome)
    {
        var a = await OfferedAsync(time: "ten minutes");
        var first = (await TheRunAsync(a)).EndsAt;
        await PressAskAsync(a.W, await FreshAsync(a.W));
        var turn = await a.W.Db.ConversationTurns.SingleAsync();
        (turn.State, turn.Outcome, turn.EndedAt) = (EfHatchConversationTurn.Ended, outcome, turn.CreatedAt.AddMinutes(2));
        await a.W.Db.SaveChangesAsync();
        a.W.W.Time.Advance(8 * Minute);

        await a.W.PressAsync(await FreshAsync(a.W), ChatRunAction.Later);

        Assert.Equal(first + 2 * Minute, (await TheRunAsync(a)).EndsAt);
    }

    [Fact]
    public async Task ATurnCutOff_WithNoEndedAt_IsCountedToWhenItWasClaimed()
    {
        var a = await OfferedAsync(time: "ten minutes");
        var first = (await TheRunAsync(a)).EndsAt;
        await PressAskAsync(a.W, await FreshAsync(a.W));
        var turn = await a.W.Db.ConversationTurns.SingleAsync();
        (turn.State, turn.Outcome, turn.EndedAt, turn.ClaimedAt) =
            (EfHatchConversationTurn.Ended, EfHatchConversationTurn.Failed, null, turn.CreatedAt.AddMinutes(1));
        await a.W.Db.SaveChangesAsync();
        a.W.W.Time.Advance(8 * Minute);

        await a.W.PressAsync(await FreshAsync(a.W), ChatRunAction.Later);

        Assert.Equal(first + Minute, (await TheRunAsync(a)).EndsAt);
    }

    [Fact]
    public async Task ABareStop_PastTheFirstEnd_FindsTheRun_WhileTheRunnerAnswers()
    {
        var a = await OfferedAsync(time: "ten minutes");
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(12 * Minute);

        await a.W.SayAsync("stop");

        Assert.Equal(EfHatchChatWaitingRun.Stopped, (await TheRunAsync(a)).EndedBecause);
    }

    [Fact]
    public async Task ABareStop_PastTheFirstEnd_FindsTheRun_OnceTheTurnHasEnded_AndIsNotReleased()
    {
        var a = await OfferedAsync(time: "ten minutes");
        await PressAskAsync(a.W, await FreshAsync(a.W));
        a.W.W.Time.Advance(12 * Minute);
        await a.W.W.EndTurnsAsync();

        var decision = await a.W.W.Router.DecideAsync(a.W.W.Workspace, a.W.W.Said("stop"), default);

        Assert.Equal(ChatConversationRoute.RunStop, decision.Route);
    }

    [Fact]
    public async Task ABareStop_PastTheEnd_WithNoConversation_IsNotFound()
    {
        var w = await RunWorld.NewAsync(database: true);
        await w.AskAsync("Which?");
        await w.SayAsync("ten minutes");
        w.W.Time.Advance(12 * Minute);

        var decision = await w.W.Router.DecideAsync(w.W.Workspace, w.W.Said("stop"), default);

        Assert.False(decision.Takes);
    }
}
