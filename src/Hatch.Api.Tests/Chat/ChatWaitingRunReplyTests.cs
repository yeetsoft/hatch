using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A reply in a run's thread about the item it just sent: quoted back with one button, written to the ticket only
/// when the button is pressed, in the person's own name. A question takes the words as its answer, human work takes
/// them as a comment and stays as it was, and any other kind takes the comment and is passed over.
/// </summary>
public class ChatWaitingRunReplyTests
{
    private const string Words = "Neither: use the second approach, but keep the old name.";

    /// <summary>A run is started in a thread, which is returned with the first message's thread id.</summary>
    private static async Task<string> StartAsync(RunWorld w) => (await w.SayAsync("an hour")).ThreadId;

    private static Task<ChatMessagePosted> ReplyAsync(RunWorld w, string thread, string words = Words, string? id = null) =>
        w.SayAsync(words, thread: thread, id: id);

    private static async Task<EfHatchChatWaitingRunItem> ItemAsync(RunWorld w, int index = 0) => (await w.ItemsAsync())[index];

    private static ChatPress SendPress(RunWorld w, EfHatchChatWaitingRunItem item, string member = "U1") =>
        w.Pressed(item, ChatRunAction.Send, member, item.OfferMessageId);

    private static Task PressSendAsync(RunWorld w, EfHatchChatWaitingRunItem item, string member = "U1") =>
        w.Press.HandleAsync(w.W.Workspace, SendPress(w, item, member), default);

    private static Task<List<EfHatchComment>> NotesAsync(RunWorld w) =>
        w.Db.Comments.AsNoTracking().Where(c => c.Kind == EfHatchComment.Note).OrderBy(c => c.Id).ToListAsync();

    // ---- 1: the offer ----

    [Fact]
    public async Task AReply_GetsOneOffer_QuotingTheWordsAndTheKey_AndWritesNothing()
    {
        var w = await RunWorld.NewAsync();
        var (number, _, _) = await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);

        await ReplyAsync(w, thread);

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        var offer = w.Provider.ThreadPosts[1].Content;
        Assert.Contains(w.Key(number), offer.Title);
        Assert.Contains(Words, string.Join('\n', offer.Lines));
        Assert.Equal(w.Key(number), Assert.Single(offer.Links).Label);

        var button = Assert.Single(offer.Actions!);
        Assert.Equal("Send as my answer", button.Label);
        Assert.True(button.Primary);
        var target = ChatRunAction.Read(button.Id)!;
        var item = await ItemAsync(w);
        Assert.Equal((item.Id, ChatRunAction.Send), (target.ItemId, target.Verb));

        Assert.Equal(Words, item.OfferText);
        Assert.Equal("ts-thread-2", item.OfferMessageId);
        Assert.Empty(await w.AnswersAsync());
        Assert.Empty(await NotesAsync(w));
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, item.State);
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task AnOfferQuotesAtMost600Characters_ButSendsTheWholeReply()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        var long1 = new string('x', 2000);

        await ReplyAsync(w, thread, long1);

        var shown = string.Join('\n', w.Provider.ThreadPosts[1].Content.Lines);
        Assert.True(shown.Length < 700);
        Assert.Equal(long1, (await ItemAsync(w)).OfferText);

        await PressSendAsync(w, await ItemAsync(w));
        Assert.Equal(long1, Assert.Single(await w.AnswersAsync()).Body);
    }

    // ---- 2: a question ----

    [Fact]
    public async Task PressingTheButton_OnAQuestionWithOptions_WritesTheWordsAsTheAnswer_AndTheNextItemFollows()
    {
        var w = await RunWorld.NewAsync();
        var (first, _, question) = await w.AskAsync("Which?", "first", "second");
        var (second, _, _) = await w.AskAsync("And then?", "yes", "no");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);

        await PressSendAsync(w, await ItemAsync(w));

        var answer = Assert.Single(await w.AnswersAsync());
        Assert.Equal(Words, answer.Body);
        Assert.Equal("Ann", answer.Author);
        Assert.Equal(ActorKind.Person, answer.AuthorKind);
        Assert.Equal(question.Id, answer.AnswersId);

        var answered = await w.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Answered);
        using var payload = System.Text.Json.JsonDocument.Parse(answered.Payload!);
        Assert.Equal(AnswerVia.Slack, payload.RootElement.GetProperty("via").GetString());

        var items = await w.ItemsAsync();
        Assert.Equal([EfHatchChatWaitingRunItem.Done, EfHatchChatWaitingRunItem.Sent], items.Select(i => i.State));
        Assert.Null(items[0].OfferText);
        Assert.Equal(1, Assert.Single(await w.RunsAsync()).DoneCount);

        // The offer and the item's own message are both edited, and the next question is given out.
        var edits = w.Provider.Sends.Where(s => s.Kind == "update").ToList();
        Assert.Equal([items[0].OfferMessageId, items[0].MessageId], edits.Select(e => e.MessageId));
        Assert.Contains($"Sent as your answer on {w.Key(first)}.", edits[0].Content.Title);
        Assert.Empty(edits[0].Content.Actions ?? []);
        Assert.Equal(3, w.Provider.ThreadPosts.Count);
        Assert.Contains(w.Key(second), w.Provider.ThreadPosts[2].Content.Links.Select(l => l.Label));
    }

    [Fact]
    public async Task APlainQuestion_IsGivenWithNoButton_AndTheReplyIsItsAnswer()
    {
        var w = await RunWorld.NewAsync();
        var (number, issue, question) = await w.AskProseAsync("What should it be called?");
        w.ProseItem(issue, question);
        var thread = await StartAsync(w);

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Equal([ChatRunAction.Later], RunWorld.Buttons(post).Select(b => b.Verb));
        Assert.Contains("What should it be called?", post.Lines);
        Assert.Contains("Reply in this thread with your answer.", post.Lines);
        var item = await ItemAsync(w);
        Assert.Equal(question.Id.ToString(), item.Basis);

        await ReplyAsync(w, thread, "Call it Hatch.");
        await PressSendAsync(w, await ItemAsync(w));

        var answer = Assert.Single(await w.AnswersAsync());
        Assert.Equal("Call it Hatch.", answer.Body);
        Assert.Equal(question.Id, answer.AnswersId);
        Assert.Equal(EfHatchChatWaitingRunItem.Done, (await ItemAsync(w)).State);
        Assert.Equal(w.Key(number), (await ItemAsync(w)).IssueKey);
    }

    [Fact]
    public async Task AQuestionAnsweredMeanwhile_GetsNoSecondAnswer_AndIsSettledAsAlreadyAnswered()
    {
        var w = await RunWorld.NewAsync();
        var (number, issue, question) = await w.AskAsync("Which?", "first", "second");
        await w.AskAsync("And then?", "yes", "no");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);
        w.Db.Comments.Add(new EfHatchComment
        {
            IssueId = issue.Id, Author = "Bob", AuthorKind = ActorKind.Person, Body = "first", Kind = EfHatchComment.Answer,
            AnswersId = question.Id, CreatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();

        await PressSendAsync(w, await ItemAsync(w));

        Assert.Equal("Bob", Assert.Single(await w.AnswersAsync()).Author);
        var item = await ItemAsync(w);
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, item.State);
        Assert.Null(item.OfferText);
        Assert.Contains("already", w.Provider.Sends.Last(s => s.MessageId == item.MessageId).Content.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(w.Key(number), w.Provider.Sends.First(s => s.MessageId == item.OfferMessageId).Content.Title);
    }

    // ---- 3: human work ----

    [Fact]
    public async Task OnHumanWork_TheButtonWritesAComment_AndTheItemAndItsDoneButtonAreUnchanged()
    {
        var w = await RunWorld.NewAsync(moves: true);
        await w.GiveAnnAsync(ProjectMemberRole.Owner);
        var issue = await w.TicketAsync(w.InProgress);
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.HumanWork, w.Key(issue.Number), 2));
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);

        await PressSendAsync(w, await ItemAsync(w));

        var note = Assert.Single(await NotesAsync(w));
        Assert.Equal(Words, note.Body);
        Assert.Equal("Ann", note.Author);
        Assert.Equal(ActorKind.Person, note.AuthorKind);
        Assert.Equal(issue.Id, note.IssueId);
        Assert.Equal(1, await w.Db.IssueEvents.CountAsync(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.Commented));
        Assert.Equal(w.InProgress, await w.Db.Issues.AsNoTracking().Where(i => i.Id == issue.Id).Select(i => i.StatusId).SingleAsync());

        var item = await ItemAsync(w);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, item.State);
        Assert.Null(item.OfferText);

        // The item's own message is not edited, the run does not go on, and the offer says it was sent.
        Assert.DoesNotContain(w.Provider.Sends, s => s.MessageId == item.MessageId);
        Assert.Equal(item.OfferMessageId, Assert.Single(w.Provider.Sends).MessageId);
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal(0, Assert.Single(await w.RunsAsync()).DoneCount);

        // Its own Done button still works.
        await w.PressAsync(item, "d0");
        Assert.Equal(w.Done, await w.Db.Issues.AsNoTracking().Where(i => i.Id == issue.Id).Select(i => i.StatusId).SingleAsync());
    }

    // ---- 4: any other kind ----

    [Fact]
    public async Task OnAnyOtherKind_TheButtonWritesTheSameComment_PassesTheItemOver_AndSendsTheNext()
    {
        var w = await RunWorld.NewAsync();
        var (first, _, _) = await w.AskAsync("Ask one?");
        w.List.Extra.Add(RunWorld.Review(w.Key(first), 1));
        var thread = await StartAsync(w);
        Assert.Equal(WaitingKinds.Review, (await ItemAsync(w)).Kind);
        await ReplyAsync(w, thread);

        var item = await ItemAsync(w);
        await PressSendAsync(w, item);

        var note = Assert.Single(await NotesAsync(w));
        Assert.Equal((Words, "Ann"), (note.Body, note.Author));
        Assert.Empty(await w.AnswersAsync());
        item = await ItemAsync(w);
        Assert.Equal(EfHatchChatWaitingRunItem.Passed, item.State);
        Assert.Empty(w.W.Provider.Sends.Where(s => s.Content.Title.Contains("Approved")));
        Assert.Empty(w.Stub.Finished);

        // Nothing else on the ticket changed: one comment and its event, and no move or answer.
        var events = await w.Db.IssueEvents.AsNoTracking().Where(e => e.IssueId == note.IssueId).Select(e => e.Kind).ToListAsync();
        Assert.Equal([EfHatchIssueEvent.Commented], events);
        Assert.Equal(3, w.Provider.ThreadPosts.Count);

        // The ticket's own question is the next item, as it was before the reply.
        Assert.Contains("Ask one?", w.Provider.ThreadPosts[2].Content.Lines.Concat([w.Provider.ThreadPosts[2].Content.Body ?? ""]));
        Assert.Equal(0, Assert.Single(await w.RunsAsync()).DoneCount);
    }

    // ---- 5: only a press writes, and it works once ----

    [Fact]
    public async Task TheButtonWorksOnce_OnAQuestion_AndOnHumanWork()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);
        var item = await ItemAsync(w);

        await PressSendAsync(w, item);
        await PressSendAsync(w, item);

        Assert.Single(await w.AnswersAsync());
        Assert.Equal("This one is already done", Assert.Single(w.Provider.Replies).Content.Title);

        var human = await RunWorld.NewAsync(moves: true);
        await human.GiveAnnAsync(ProjectMemberRole.Owner);
        var issue = await human.TicketAsync(human.InProgress);
        human.List.Extra.Add(RunWorld.Item(WaitingKinds.HumanWork, human.Key(issue.Number), 2));
        var humanThread = await StartAsync(human);
        await ReplyAsync(human, humanThread);
        var humanItem = await ItemAsync(human);

        await PressSendAsync(human, humanItem);
        await PressSendAsync(human, humanItem);

        Assert.Single(await NotesAsync(human));
        Assert.Equal("This one is already sent", Assert.Single(human.Provider.Replies).Content.Title);
    }

    [Fact]
    public async Task APressOnTheItemsOwnMessage_WithTheSendVerb_IsDropped_AndSoIsALaterPressOnTheOffer()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);
        var item = await ItemAsync(w);

        await w.Press.HandleAsync(w.W.Workspace, w.Pressed(item, ChatRunAction.Send), default);
        await w.Press.HandleAsync(w.W.Workspace, w.Pressed(item, ChatRunAction.Later, message: item.OfferMessageId), default);

        Assert.Empty(await w.AnswersAsync());
        Assert.Empty(w.Provider.Replies);
        Assert.Empty(w.Provider.Sends);
        Assert.Equal(Words, (await ItemAsync(w)).OfferText);
    }

    // ---- 6: the same reply twice, and a different one ----

    [Fact]
    public async Task TheSameReplySentTwice_GivesOneOffer()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);

        await ReplyAsync(w, thread, id: "1.900");
        await ReplyAsync(w, thread, id: "1.900");

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Empty(w.Provider.Sends);
        Assert.Equal("1.900", (await ItemAsync(w)).ReplyMessageId);
    }

    [Fact]
    public async Task ADifferentSecondReply_UpdatesTheOffer_AndTheButtonSendsWhatIsQuoted()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread, "First words.");
        var offerId = (await ItemAsync(w)).OfferMessageId;

        await ReplyAsync(w, thread, "Second words.");

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        var edit = Assert.Single(w.Provider.Sends);
        Assert.Equal(("update", offerId), (edit.Kind, edit.MessageId));
        Assert.Contains("Second words.", string.Join('\n', edit.Content.Lines));
        Assert.Equal(offerId, (await ItemAsync(w)).OfferMessageId);

        await PressSendAsync(w, await ItemAsync(w));

        Assert.Equal("Second words.", Assert.Single(await w.AnswersAsync()).Body);
    }

    [Fact]
    public async Task AReplyAfterTheOfferWasSent_GetsAnOfferOfItsOwn_OnAnItemThatStaysOpen()
    {
        var w = await RunWorld.NewAsync(moves: true);
        await w.GiveAnnAsync(ProjectMemberRole.Owner);
        var issue = await w.TicketAsync(w.InProgress);
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.HumanWork, w.Key(issue.Number), 2));
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread, "One.");
        await PressSendAsync(w, await ItemAsync(w));
        var firstOffer = (await ItemAsync(w)).OfferMessageId;

        await ReplyAsync(w, thread, "Two.");
        await PressSendAsync(w, await ItemAsync(w));

        Assert.Equal(["One.", "Two."], (await NotesAsync(w)).Select(n => n.Body));
        Assert.NotEqual(firstOffer, (await ItemAsync(w)).OfferMessageId);
        Assert.Equal(3, w.Provider.ThreadPosts.Count);
    }

    // ---- 7: anybody but the run's person ----

    [Fact]
    public async Task APressByAnybodyButTheRunsPerson_ChangesNothing_AndSaysWhy()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);
        await w.W.OtherLinkAsync();
        var item = await ItemAsync(w);

        await PressSendAsync(w, item, "U3");
        await PressSendAsync(w, item, "U9");

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal(["This run is not yours", "Link your Slack account to do this from here"], w.Provider.Replies.Select(r => r.Content.Title));
        Assert.Empty(w.Provider.Sends);
        item = await ItemAsync(w);
        Assert.Equal((EfHatchChatWaitingRunItem.Sent, Words), (item.State, item.OfferText));

        // The person it was for can still press it.
        await PressSendAsync(w, item);
        Assert.Single(await w.AnswersAsync());
    }

    [Fact]
    public async Task APressFromAPersonWhoLostTheProject_WritesNothing_AndSaysSo()
    {
        var w = await RunWorld.NewAsync(wall: true);
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        await ReplyAsync(w, thread);
        w.Db.PersonScopes.Add(new EfHatchPersonScope
        {
            PersonId = w.W.Ann.Id, Mode = PersonScopeMode.None, UpdatedBy = "an admin", UpdatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();

        await PressSendAsync(w, await ItemAsync(w));

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal("You cannot see this project", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(Words, (await ItemAsync(w)).OfferText);
    }

    // ---- 8: no button ----

    [Fact]
    public async Task GroupedHumanWork_GetsALineSayingWhy_AndNoButton()
    {
        var w = await RunWorld.NewAsync(moves: true);
        await w.GiveAnnAsync(ProjectMemberRole.Owner);
        var first = await w.TicketAsync(w.InProgress);
        var second = await w.TicketAsync(w.InProgress);
        var tickets = new[] { first, second }.Select(t => new WaitingTicketDto(w.Key(t.Number), t.Title, "Do it", 1)).ToList();
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.HumanWork, w.Key(first.Number), 2, tickets));
        var thread = await StartAsync(w);

        await ReplyAsync(w, thread);

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        var said = w.Provider.ThreadPosts[1].Content;
        Assert.Empty(said.Actions ?? []);
        Assert.Contains("several tickets", said.Body);
        Assert.Null((await ItemAsync(w)).OfferText);
        Assert.Empty(await NotesAsync(w));
    }

    [Fact]
    public async Task AnItemNamingNoTicket_GetsALineSayingWhy_AndNoButton()
    {
        var w = await RunWorld.NewAsync();
        w.List.Extra.Add(RunWorld.Item(WaitingKinds.Review, null!, 1) with { Key = null });
        var thread = await StartAsync(w);
        Assert.Null((await ItemAsync(w)).IssueKey);

        await ReplyAsync(w, thread);

        var said = w.Provider.ThreadPosts[1].Content;
        Assert.Empty(said.Actions ?? []);
        Assert.Contains("no ticket", said.Body);
        Assert.Null((await ItemAsync(w)).OfferText);
    }

    [Fact]
    public async Task WordsOverOneCommentsLimit_GetALineSayingWhy_AndNoButton()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);

        await ReplyAsync(w, thread, new string('x', EfHatchComment.MaxBodyLength + 1));

        var said = w.Provider.ThreadPosts[1].Content;
        Assert.Empty(said.Actions ?? []);
        Assert.Contains("longer than one comment", said.Body);
        Assert.Null((await ItemAsync(w)).OfferText);

        // The limit itself is fine.
        await ReplyAsync(w, thread, new string('y', EfHatchComment.MaxBodyLength));
        Assert.Equal(EfHatchComment.MaxBodyLength, (await ItemAsync(w)).OfferText!.Length);
    }

    // ---- What a reply is not ----

    [Fact]
    public async Task AReplyOnceTheRunHasEnded_OrInAThreadWithNoRun_IsNotOffered()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?", "first", "second");
        var thread = await StartAsync(w);
        (await w.Db.ChatWaitingRuns.SingleAsync()).EndedAt = w.W.Time.GetUtcNow();
        await w.Db.SaveChangesAsync();

        await ReplyAsync(w, thread);

        Assert.Single(w.Provider.ThreadPosts);
        Assert.Null((await ItemAsync(w)).OfferText);
    }
}
