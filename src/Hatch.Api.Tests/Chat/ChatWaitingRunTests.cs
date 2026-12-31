using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A run in a direct message: told how long a person has, it gives out their questions one at a time and each is
/// answered by a press, as them. In memory, with the list built by hand from the board; the lock two presses meet
/// is <see cref="ChatWaitingRunDatabaseTests"/>'s, since only a database locks.
/// </summary>
public class ChatWaitingRunTests
{
    private static string Said(ChatMessageContent content) =>
        string.Join(" | ", new[] { content.Title, content.Body }.Concat(content.Lines).Where(s => !string.IsNullOrEmpty(s)));

    [Fact]
    public async Task FiveMinutes_PostsAFirstItem_WithNoSummaryBeforeIt()
    {
        var w = await RunWorld.NewAsync();
        var (number, _, _) = await w.AskAsync("Which weighting?", "leaf-weighted", "child-weighted");
        await w.AskAsync("Which colour?");

        var said = await w.SayAsync("I have five minutes");

        var post = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(DirectConversationWorld.Channel, post.ChannelId);
        Assert.Equal(said.MessageId, post.ThreadId);
        Assert.Equal($"Pick an option for the question on {w.Key(number)}.", post.Content.Title);
        Assert.Equal("Which weighting?", post.Content.Body);
        Assert.Equal("Holds 1 ticket, about 1 minute", post.Content.Lines[0]);
        Assert.Contains("Which weighting?", post.Content.Lines);
        Assert.Contains("1. leaf-weighted (recommended)", post.Content.Lines);
        Assert.Contains("2. child-weighted", post.Content.Lines);
        Assert.Equal(w.Links.Issue(w.Key(number)), Assert.Single(post.Content.Links).Url);

        // The recommended option first and green, then the other, then Later: every id is this item's.
        var run = Assert.Single(await w.RunsAsync());
        var item = Assert.Single(await w.ItemsAsync());
        Assert.Equal(["a0", "a1", ChatRunAction.Later], RunWorld.Buttons(post.Content).Select(b => b.Verb));
        Assert.All(RunWorld.Buttons(post.Content), b => Assert.Equal(item.Id, b.ItemId));
        Assert.Equal([true, false, false], post.Content.Actions!.Select(a => a.Primary));
        Assert.Equal("leaf-weighted (recommended)", post.Content.Actions![0].Label);

        Assert.Equal(EfHatchChatWaitingRunItem.Sent, item.State);
        Assert.Equal("ts-thread-1", item.MessageId);
        Assert.Equal(w.W.Time.GetUtcNow().AddDays(1), item.ExpiresAt);
        Assert.Equal(w.W.Time.GetUtcNow().AddMinutes(5), run.EndsAt);
        Assert.Equal(w.W.Ann.Id, run.PersonId);
        Assert.Null(run.EndedAt);
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task APress_AnswersInThePersonsName_MarkedSlack_AndTheNextFollows()
    {
        var w = await RunWorld.NewAsync();
        var (first, _, firstQuestion) = await w.AskAsync("Which weighting?", "leaf-weighted", "child-weighted");
        var (second, _, _) = await w.AskAsync("Which colour?");
        await w.SayAsync("5 minutes");
        var item = Assert.Single(await w.ItemsAsync());

        await w.PressAsync(item, "a1");

        var answer = Assert.Single(await w.AnswersAsync());
        Assert.Equal("Ann", answer.Author);
        Assert.Equal(ActorKind.Person, answer.AuthorKind);
        Assert.Equal("child-weighted", answer.Body);
        Assert.Equal(firstQuestion.Id, answer.AnswersId);

        var answered = await w.Db.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.Answered);
        Assert.Equal("Ann", answered.Actor);
        using var payload = JsonDocument.Parse(answered.Payload!);
        Assert.Equal(AnswerVia.Slack, payload.RootElement.GetProperty("via").GetString());

        // The message says what was done and drops its buttons; the next item follows in the thread.
        var edit = Assert.Single(w.Provider.Sends);
        Assert.Equal(("update", "ts-thread-1"), (edit.Kind, edit.MessageId));
        Assert.Null(edit.Content.Actions);
        Assert.Equal($"✅ Picked \"child-weighted\" on {w.Key(first)}.", edit.Content.Title);

        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal($"Pick an option for the question on {w.Key(second)}.", w.Provider.ThreadPosts[1].Content.Title);

        var items = await w.ItemsAsync();
        Assert.Equal([EfHatchChatWaitingRunItem.Done, EfHatchChatWaitingRunItem.Sent], items.Select(i => i.State));
        Assert.NotNull(items[0].FinishedAt);
        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal((1, 1), (run.DoneCount, run.FreedCount));
    }

    [Fact]
    public async Task ATicketsSecondQuestion_FollowsItsFirst_AndItIsFreedOnlyWhenTheLastIsAnswered()
    {
        var w = await RunWorld.NewAsync();
        var (number, issue, _) = await w.AskAsync("First?", "a", "b");
        await w.AddQuestionAsync(issue, "Second?", "c", "d");
        await w.SayAsync("ten minutes");

        var first = Assert.Single(await w.ItemsAsync());
        Assert.Contains("First?", w.Provider.ThreadPosts[0].Content.Lines);

        await w.PressAsync(first, "a0");

        // The same ticket, a different question; the list still holds the ticket, so nothing is freed yet.
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Contains("Second?", w.Provider.ThreadPosts[1].Content.Lines);
        var second = (await w.ItemsAsync())[1];
        Assert.Equal(w.Key(number), second.IssueKey);
        Assert.NotEqual(first.Basis, second.Basis);
        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal((1, 0), (run.DoneCount, run.FreedCount));

        await w.PressAsync(second, "a1");

        run = Assert.Single(await w.RunsAsync());
        Assert.Equal((2, 1, EfHatchChatWaitingRun.Empty), (run.DoneCount, run.FreedCount, run.EndedBecause));
        var last = w.Provider.ThreadPosts[^1].Content;
        Assert.Equal("2 done, 1 ticket can move. Nothing else waits on you.", last.Title);
        Assert.Equal(w.Links.Ballot(), Assert.Single(last.Links).Url);
    }

    [Fact]
    public async Task Later_PassesOverAnItem_AndItsTicketForTheRestOfTheRun()
    {
        var w = await RunWorld.NewAsync();
        var (_, issue, _) = await w.AskAsync("First?");
        await w.AddQuestionAsync(issue, "Same ticket?");
        var (other, _, _) = await w.AskAsync("Other?");
        await w.SayAsync("ten minutes");
        var item = Assert.Single(await w.ItemsAsync());

        await w.PressAsync(item, ChatRunAction.Later);

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal("⏭️ Left for later.", Assert.Single(w.Provider.Sends).Content.Title);
        Assert.Equal($"Pick an option for the question on {w.Key(other)}.", w.Provider.ThreadPosts[1].Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Passed, (await w.ItemsAsync())[0].State);

        // Nothing else fits once the other is passed over too: the ticket's second question is not given.
        await w.PressAsync((await w.ItemsAsync())[1], ChatRunAction.Later);

        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal(EfHatchChatWaitingRun.NothingFits, run.EndedBecause);
        Assert.Equal(2, (await w.ItemsAsync()).Count);
        Assert.Equal("0 done, 0 tickets can move. 2 still wait on you.", w.Provider.ThreadPosts[^1].Content.Title);
    }

    [Fact]
    public async Task AnItemThatTakesTenMinutes_IsNotGivenToAPersonWithFive_ButIsWithTen()
    {
        var w = await RunWorld.NewAsync();
        var (number, _, _) = await w.AskAsync("Which?");
        w.List.Extra.Add(RunWorld.Review(w.Key(99)));

        await w.SayAsync("five minutes");

        Assert.Empty(w.Stub.Offered);
        Assert.Equal($"Pick an option for the question on {w.Key(number)}.", Assert.Single(w.Provider.ThreadPosts).Content.Title);

        await w.SayAsync("10 minutes");

        Assert.Equal([w.Key(99)], w.Stub.Offered);
        // The first run's item, its last message when the second replaced it, then the second run's item.
        var review = w.Provider.ThreadPosts[2].Content;
        Assert.Equal("Review the pull request for " + w.Key(99) + ".", review.Title);
        Assert.Equal("Holds 3 tickets, about 10 minutes", review.Lines[0]);
        Assert.Equal(["ok", ChatRunAction.Later], RunWorld.Buttons(review).Select(b => b.Verb));
    }

    [Fact]
    public async Task APressOnAStubKind_IsFinishedByItsFinisher_Counted_AndEdited()
    {
        var w = await RunWorld.NewAsync();
        w.List.Extra.Add(RunWorld.Review(w.Key(7)));
        await w.SayAsync("an hour");
        var item = Assert.Single(await w.ItemsAsync());

        await w.PressAsync(item, "ok");

        Assert.Equal([w.Key(7)], w.Stub.Finished);
        Assert.Equal($"✅ Approved {w.Key(7)}.", Assert.Single(w.Provider.Sends).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Done, (await w.ItemsAsync())[0].State);
    }

    [Fact]
    public async Task TheTimeBeingUp_EndsTheRunWithItsLastMessage_InsteadOfTheNextItem()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("First?");
        await w.AskAsync("Second?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());

        w.W.Time.Advance(TimeSpan.FromMinutes(5));
        await w.PressAsync(item, "a0");

        // The press still counts; there is no next item, only the last message.
        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal(EfHatchChatWaitingRun.TimeUp, run.EndedBecause);
        Assert.Equal(w.W.Time.GetUtcNow(), run.EndedAt);
        Assert.Single(await w.AnswersAsync());
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal("1 done, 1 ticket can move. 1 still waits on you.", w.Provider.ThreadPosts[1].Content.Title);
        Assert.Equal("That is the time you had.", w.Provider.ThreadPosts[1].Content.Body);
    }

    [Fact]
    public async Task AnEmptyList_EndsTheRunAtOnce_WithTheLastMessage()
    {
        var w = await RunWorld.NewAsync();

        await w.SayAsync("five minutes");

        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal(EfHatchChatWaitingRun.Empty, run.EndedBecause);
        Assert.Empty(await w.ItemsAsync());
        Assert.Equal("0 done, 0 tickets can move. Nothing else waits on you.", Assert.Single(w.Provider.ThreadPosts).Content.Title);
    }

    [Fact]
    public async Task Stop_InTheThread_EndsTheRun_AndASecondStopSaysNothing()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        var start = await w.SayAsync("five minutes");

        await w.SayAsync("stop", thread: start.MessageId);

        var run = Assert.Single(await w.RunsAsync());
        Assert.Equal(EfHatchChatWaitingRun.Stopped, run.EndedBecause);
        var last = w.Provider.ThreadPosts[^1];
        Assert.Equal(start.MessageId, last.ThreadId);
        Assert.Equal("0 done, 0 tickets can move. 1 still waits on you.", last.Content.Title);

        var posts = w.Provider.ThreadPosts.Count;
        await w.SayAsync("stop", thread: start.MessageId);
        Assert.Equal(posts, w.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task Stop_OutsideTheThread_EndsTheRunWithTimeLeft_ButOnlyThen()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        var start = await w.SayAsync("five minutes");

        await w.SayAsync("Stop");

        Assert.Equal(EfHatchChatWaitingRun.Stopped, Assert.Single(await w.RunsAsync()).EndedBecause);
        Assert.Equal(start.MessageId, w.Provider.ThreadPosts[^1].ThreadId);

        // No run to end: the router leaves it where it always went.
        var other = await w.W.Router.DecideAsync(w.W.Workspace, w.W.Said("stop"), default);
        Assert.False(other.Takes);
    }

    [Fact]
    public async Task ARunWhoseTimeHasGone_IsNotStoppedByABareStop()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        await w.SayAsync("five minutes");
        w.W.Time.Advance(TimeSpan.FromMinutes(6));

        var decision = await w.W.Router.DecideAsync(w.W.Workspace, w.W.Said("stop"), default);

        Assert.False(decision.Takes);
        Assert.Null((await w.RunsAsync())[0].EndedAt);
    }

    [Fact]
    public async Task ASecondRun_EndsTheFirst_WithItsLastMessageInItsOwnThread()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("First?");
        await w.AskAsync("Second?");
        var one = await w.SayAsync("five minutes");
        var two = await w.SayAsync("ten minutes");

        var runs = await w.RunsAsync();
        Assert.Equal([EfHatchChatWaitingRun.Replaced, null], runs.Select(r => r.EndedBecause));
        Assert.Equal(w.W.Time.GetUtcNow().AddMinutes(10), runs[1].EndsAt);

        var posts = w.Provider.ThreadPosts;
        Assert.Equal([one.MessageId, one.MessageId, two.MessageId], posts.Select(p => p.ThreadId));
        Assert.Equal("0 done, 0 tickets can move. 2 still wait on you.", posts[1].Content.Title);
        Assert.Equal("You started another run, so this one ends here.", posts[1].Content.Body);
    }

    [Fact]
    public async Task TheSameMessageTwice_StartsOneRun()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");

        await w.SayAsync("five minutes", id: "1.500");
        await w.SayAsync("five minutes", id: "1.500");

        Assert.Single(await w.RunsAsync());
        Assert.Single(w.Provider.ThreadPosts);
        Assert.Single(await w.ItemsAsync());
    }

    [Fact]
    public async Task AMessageWithMoreToSay_StartsNoRun_AndGoesWhereItAlwaysDid()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");

        await w.SayAsync("I have five minutes of downtime on the login page");

        Assert.Empty(await w.RunsAsync());
        Assert.Empty(await w.ItemsAsync());

        // It was filed as a ticket, as a message to the app is.
        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.Contains("I have five minutes of downtime on the login page", post.Title);
        Assert.DoesNotContain(post.Actions ?? [], a => a.Id.StartsWith(ChatRunAction.Prefix, StringComparison.Ordinal));
    }

    [Fact]
    public async Task APersonWithNoRunner_GetsARun()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        Assert.Empty(await w.W.Db.RunnerSessions.ToListAsync());

        await w.SayAsync("got an hour?");

        Assert.Single(await w.RunsAsync());
        Assert.Single(w.Provider.ThreadPosts);
        Assert.Empty(await w.W.ConversationsAsync());
    }

    [Fact]
    public async Task AnotherMembersPress_AndAnUnlinkedOnes_ChangeNothing_AndAreToldInAReply()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());
        await w.W.OtherLinkAsync();

        await w.PressAsync(item, "a0", member: "U3");
        await w.PressAsync(item, "a0", member: "U9");

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
        Assert.Empty(w.Provider.Sends);
        Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal(["This run is not yours", "Link your Slack account to do this from here"], w.Provider.Replies.Select(r => r.Content.Title));
        Assert.All(w.Provider.Replies, r => Assert.Equal(RunWorld.Reply, r.Url));
        Assert.All(w.Provider.ReplaceOriginals, replaced => Assert.False(replaced));
    }

    [Fact]
    public async Task APressOnAMessageThatIsNotTheItems_IsDroppedWithoutAWord()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());

        await w.Press.HandleAsync(w.W.Workspace, w.Pressed(item, "a0", message: "ts-other"), default);
        await w.Press.HandleAsync(
            w.W.Workspace, new ChatPress("U1", "D1", item.MessageId!, ChatRunAction.Write(item.Id + 100, "a0"), null, RunWorld.Reply), default);
        await w.Press.HandleAsync(w.W.Workspace, new ChatPress("U1", "D-else", item.MessageId!, ChatRunAction.Write(item.Id, "a0"), null, RunWorld.Reply), default);
        await w.Press.HandleAsync(w.W.Workspace, new ChatPress("U1", "D1", item.MessageId!, ChatPressAction.Write(1, 0), null, RunWorld.Reply), default);

        Assert.Empty(await w.AnswersAsync());
        Assert.Empty(w.Provider.Replies);
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task APressAfterThePersonsScopeIsSetToNone_ChangesNothing_AndIsToldTheyCannotSeeIt()
    {
        var w = await RunWorld.NewAsync(wall: true);
        await w.AskAsync("Which?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());
        w.Db.PersonScopes.Add(new EfHatchPersonScope
        {
            PersonId = w.W.Ann.Id, Mode = PersonScopeMode.None, UpdatedBy = "an admin", UpdatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "a0");

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
        Assert.Equal("Your Hatch account cannot see this project", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Empty(w.Provider.Sends);
        Assert.Single(w.Provider.ThreadPosts);
    }

    [Fact]
    public async Task TheSamePressTwice_AnswersOnce_AndTheSecondIsToldItIsDone()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("First?");
        await w.AskAsync("Second?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());

        await w.PressAsync(item, "a0");
        await w.PressAsync(item, "a1");

        Assert.Single(await w.AnswersAsync());
        Assert.Equal("This one is already done", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal(1, Assert.Single(await w.RunsAsync()).DoneCount);
    }

    [Fact]
    public async Task APressAfterTheQuestionWasSetAside_SaysSo_AndWritesNoAnswer()
    {
        var w = await RunWorld.NewAsync();
        var (first, issue, question) = await w.AskAsync("First?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());

        await QuestionSetAsideTests.SetAsideAsync(w.Db, question.Id, issue.Id);
        await w.PressAsync(item, "a0");

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal($"☑️ Not decided now. Asked again on {w.Key(first)}.", Assert.Single(w.Provider.Sends).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, (await w.ItemsAsync())[0].State);
    }

    [Fact]
    public async Task TypedWordsForASetAsideQuestion_AreNotSent()
    {
        var w = await RunWorld.NewAsync();
        var (first, issue, question) = await w.AskAsync("First?");
        await w.SayAsync("five minutes");
        var item = await w.Db.ChatWaitingRunItems.SingleAsync();
        item.OfferText = "my words";
        await w.Db.SaveChangesAsync();
        await QuestionSetAsideTests.SetAsideAsync(w.Db, question.Id, issue.Id);

        var answers = new QuestionAnswers(w.Db, w.W.Time);
        var typed = new RunTypedWords(
            w.Db, answers, RosterSeed.For(w.Db, w.W.AppDb, false),
            Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = false }), w.Links, w.W.Time);
        var outcome = await typed.SendAsync(item, w.W.Ann.Id, default);

        var written = Assert.IsType<TypedOutcome.Written>(outcome);
        Assert.Equal($"☑️ Not sent. Not decided now. Asked again on {w.Key(first)}.", written.OfferEdit.Title);
        Assert.Empty(await w.AnswersAsync());
    }

    [Fact]
    public async Task AnAnswerGivenElsewhere_SaysSo_AndTheNextFollows()
    {
        var w = await RunWorld.NewAsync();
        var (first, _, question) = await w.AskAsync("First?");
        var (second, _, _) = await w.AskAsync("Second?");
        await w.SayAsync("five minutes");
        var item = Assert.Single(await w.ItemsAsync());

        // Somebody answered it on the page while the message sat there.
        w.Db.Comments.Add(new EfHatchComment
        {
            IssueId = question.IssueId, Author = "Bob", AuthorKind = ActorKind.Person, Body = "no", Kind = EfHatchComment.Answer,
            AnswersId = question.Id, CreatedAt = w.W.Time.GetUtcNow(),
        });
        await w.Db.SaveChangesAsync();

        await w.PressAsync(item, "a0");

        var answers = await w.AnswersAsync();
        Assert.Equal("Bob", Assert.Single(answers).Author);
        var edit = Assert.Single(w.Provider.Sends).Content;
        Assert.Equal($"☑️ Already answered on {w.Key(first)}. Bob answered: no", edit.Title);
        Assert.Null(edit.Actions);
        Assert.Equal(EfHatchChatWaitingRunItem.Cleared, (await w.ItemsAsync())[0].State);
        Assert.Equal($"Pick an option for the question on {w.Key(second)}.", w.Provider.ThreadPosts[1].Content.Title);

        // Not a thing the person did: it is not counted.
        Assert.Equal((0, 0), (Assert.Single(await w.RunsAsync()).DoneCount, Assert.Single(await w.RunsAsync()).FreedCount));
    }

    [Fact]
    public async Task WithNoAppToken_TheThreadSaysSoOnce_LinksFiveTickets_AndTheRunEnds()
    {
        var w = await RunWorld.NewAsync(appToken: false);
        for (var i = 0; i < 7; i++) await w.AskAsync($"Question {i}?");

        await w.SayAsync("an hour", id: "1.700");

        var post = Assert.Single(w.Provider.ThreadPosts);
        Assert.Equal("Buttons are not set up here", post.Content.Title);
        Assert.Equal(5, post.Content.Links.Count);
        Assert.Equal(w.Links.Issue(w.Key(1)), post.Content.Links[0].Url);
        Assert.Null(post.Content.Actions);
        Assert.Empty(await w.ItemsAsync());
        Assert.Equal(EfHatchChatWaitingRun.NoButtons, Assert.Single(await w.RunsAsync()).EndedBecause);

        // The same message again is the service's: nothing more is said.
        await w.SayAsync("an hour", id: "1.700");
        Assert.Single(w.Provider.ThreadPosts);
        Assert.Single(await w.RunsAsync());
    }

    [Fact]
    public async Task APressAfterADay_IsRefused_AndChangesNothing()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        await w.SayAsync("an hour");
        var item = Assert.Single(await w.ItemsAsync());
        w.W.Time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));

        await w.PressAsync(item, "a0");

        Assert.Empty(await w.AnswersAsync());
        Assert.Equal("These buttons have expired", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Equal(EfHatchChatWaitingRunItem.Sent, (await w.ItemsAsync())[0].State);
        Assert.Empty(w.Provider.Sends);
    }

    [Fact]
    public async Task APressAfterTheRunEnded_FinishesTheItem_EditsItsMessage_AndSendsNothingNew()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("First?");
        await w.AskAsync("Second?");
        var start = await w.SayAsync("an hour");
        var item = Assert.Single(await w.ItemsAsync());
        await w.SayAsync("stop", thread: start.MessageId);
        var posts = w.Provider.ThreadPosts.Count;

        await w.PressAsync(item, "a0");

        Assert.Single(await w.AnswersAsync());
        Assert.Equal(EfHatchChatWaitingRunItem.Done, (await w.ItemsAsync())[0].State);
        Assert.Single(w.Provider.Sends);
        Assert.Equal(posts, w.Provider.ThreadPosts.Count);
        Assert.Equal(EfHatchChatWaitingRun.Stopped, Assert.Single(await w.RunsAsync()).EndedBecause);
    }

    [Fact]
    public async Task AMessageThatCannotBePosted_TakesItsRowBack_AndEndsTheRun()
    {
        var w = await RunWorld.NewAsync();
        await w.AskAsync("Which?");
        w.Provider.ThreadScript = content => ChatSendResult.Failed(ChatSendOutcome.RoomRefused, "no");

        await w.SayAsync("an hour");

        Assert.Empty(await w.ItemsAsync());
        Assert.Equal(EfHatchChatWaitingRun.NotPosted, Assert.Single(await w.RunsAsync()).EndedBecause);
    }

    [Fact]
    public async Task ALongQuestionsButtons_AreCut_AndItsOptionsAreInFull()
    {
        var w = await RunWorld.NewAsync();
        var long1 = new string('x', 120);
        await w.AskAsync("Which?", long1, "short");

        await w.SayAsync("an hour");

        var post = Assert.Single(w.Provider.ThreadPosts).Content;
        Assert.All(post.Actions!, a => Assert.True(a.Label.Length <= QuestionFinisher.MaxLabelLength));
        Assert.Contains($"1. {long1} (recommended)", post.Lines);
    }
}
