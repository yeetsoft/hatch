using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A person's mark to split a ticket: what sets it, what refuses it, what takes it back, how a session
/// declines it, and every way it ends by itself.
/// </summary>
public class IssueSplitRequestTests
{
    // ---- Setting ----

    [Fact]
    public async Task WithAQuestionId_MarksTheTicketAndNamesTheQuestion()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var question = await h.AskAsync(issue.Key);

        var marked = await h.SetAsync(issue.Key, new SplitRequestBody(QuestionId: question));

        Assert.Equal(Now, marked.SplitAskedAt);
        Assert.Equal(question, marked.SplitAskedQuestionId);
        Assert.Equal("which half first?", marked.SplitAskedQuestion);
        var only = Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitAsked));
        Assert.Equal("Nathan", only.Actor);
        Assert.Equal(question, only.Payload!.Value.GetProperty("questionId").GetInt64());
    }

    [Fact]
    public async Task WithWords_FilesAnOpenQuestionInTheSameSave_AndTheMarkNamesIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var marked = await h.SetAsync(issue.Key, new SplitRequestBody(Words: "  where does it come apart?  "));

        var asked = await h.Db.Comments.SingleAsync(c => c.Kind == EfHatchComment.Question);
        Assert.Equal("where does it come apart?", asked.Body);
        Assert.Equal(marked.SplitAskedQuestionId, asked.Id);
        Assert.Equal("where does it come apart?", marked.SplitAskedQuestion);
        Assert.Equal(Now, marked.SplitAskedAt);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitAsked));
        Assert.Equal(ActorKind.Person, asked.AuthorKind);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ExactlyOneOfTheTwo_OrA400_AndNothingIsWritten(bool questionId, bool words)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var question = await h.AskAsync(issue.Key);

        var refused = await h.Split.PutSplitRequest(
            issue.Key, new SplitRequestBody(questionId ? question : null, words ? "why" : null), default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Null((await h.RowAsync(issue.Key)).SplitAskedAt);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitAsked));
        Assert.Single(h.Db.Comments);
    }

    [Fact]
    public async Task SettingItTwice_WritesNothing_WhateverTheSecondBodyIs()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var first = await h.SetAsync(issue.Key, new SplitRequestBody(Words: "first"));
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));

        var again = await h.SetAsync(issue.Key, new SplitRequestBody(Words: "second"));
        var nonsense = await h.SetAsync(issue.Key, new SplitRequestBody());

        Assert.Equal(first.SplitAskedQuestionId, again.SplitAskedQuestionId);
        Assert.Equal(first.SplitAskedQuestionId, nonsense.SplitAskedQuestionId);
        Assert.Equal(Now, again.SplitAskedAt);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitAsked));
        Assert.Single(h.Db.Comments);
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task AQuestionThatIsNotOpenOnThisTicket_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var other = await h.FileAsync(title: "another");
        var elsewhere = await h.AskAsync(other.Key);
        var answered = await h.AskAsync(issue.Key);
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = h.Id(issue.Key), Author = "Nathan", AuthorKind = ActorKind.Person, Body = "this one",
            Kind = EfHatchComment.Answer, AnswersId = answered, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        foreach (var id in new[] { elsewhere, answered, 9999 })
            Assert.IsType<BadRequestObjectResult>((await h.Split.PutSplitRequest(issue.Key, new SplitRequestBody(QuestionId: id), default)).Result);

        Assert.Null((await h.RowAsync(issue.Key)).SplitAskedAt);
    }

    [Fact]
    public async Task ATicketThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Split.PutSplitRequest("AER-404", new SplitRequestBody(Words: "x"), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Split.DeleteSplitRequest("AER-404", default)).Result);
    }

    // ---- Refusals: one sentence each, in the split's own words ----

    [Fact]
    public async Task AFinishedTicket_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MoveAsync(issue.Key, h.Done);

        Assert.Equal(SplitRefusals.Finished(issue.Key, "split"), await h.RefusedAsync(issue.Key));
    }

    [Fact]
    public async Task ASetAsideTicket_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MoveAsync(issue.Key, h.Shelf);

        Assert.Equal(SplitRefusals.SetAside(issue.Key, "split"), await h.RefusedAsync(issue.Key));
    }

    [Fact]
    public async Task ATicketInAProtectedColumn_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        // A person may not move work into a protected column through the patch, so the row is put there.
        var row = await h.Db.Issues.FirstAsync(i => i.Id == h.Id(issue.Key));
        row.StatusId = h.Review;
        await h.Db.SaveChangesAsync();

        Assert.Equal(SplitRefusals.Protected(issue.Key, "review", "split"), await h.RefusedAsync(issue.Key));
    }

    [Fact]
    public async Task AParkedTicket_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.PauseAsync(issue.Key);

        Assert.Equal(SplitRefusals.Parked(issue.Key, "split"), await h.RefusedAsync(issue.Key));
    }

    [Fact]
    public async Task ATicketWithChildren_IsRefused()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "the epic");
        await h.FileAsync("story", "the story", epic.Key);

        Assert.Equal(SplitRefusals.HasChildrenToMark(epic.Key), await h.RefusedAsync(epic.Key));
    }

    [Fact]
    public void TheSplitsOwnRefusals_AreTheWordsTheMarkUses()
    {
        Assert.Equal("AER-1 is finished, so there is nothing to split.", SplitRefusals.Finished("AER-1", "split"));
        Assert.Equal("AER-1 is set aside, so there is nothing to cut.", SplitRefusals.SetAside("AER-1", "cut"));
        Assert.Equal("AER-1 is parked, so it cannot be cut.", SplitRefusals.Parked("AER-1", "cut"));
        Assert.Equal("AER-1 is in \"review\", a protected column, so it cannot be split.", SplitRefusals.Protected("AER-1", "review", "split"));
    }

    // ---- Who ----

    [Fact]
    public async Task AKey_GetsA403OnEitherWrite_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));
        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var put = await h.Split.PutSplitRequest(issue.Key, new SplitRequestBody(Words: "y"), default);
        var delete = await h.Split.DeleteSplitRequest(issue.Key, default);

        foreach (var refusal in new[] { put.Result, delete.Result })
            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(refusal).StatusCode);
        Assert.NotNull((await h.RowAsync(issue.Key)).SplitAskedAt);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitUnasked));
    }

    [Fact]
    public void OnlyTheDecline_IsOpenToAKey()
    {
        static bool AcceptsKey(string method) =>
            typeof(IssueSplitRequestController).GetMethod(method)!
                .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
                .Cast<RequireRoleAttribute>().Single().AcceptKey;

        Assert.False(AcceptsKey(nameof(IssueSplitRequestController.PutSplitRequest)));
        Assert.False(AcceptsKey(nameof(IssueSplitRequestController.DeleteSplitRequest)));
        Assert.True(AcceptsKey(nameof(IssueSplitRequestController.PostSplitDeclined)));
        Assert.Empty(typeof(IssueSplitRequestController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    // ---- Taking it back ----

    [Fact]
    public async Task Delete_TakesTheMarkBack_WritesOneEvent_AndLeavesTheQuestion()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var marked = await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));

        var back = Value(await h.Split.DeleteSplitRequest(issue.Key, default));

        Assert.Null(back.SplitAskedAt);
        Assert.Null(back.SplitAskedQuestionId);
        Assert.Null(back.SplitAskedQuestion);
        Assert.Equal("withdrawn", await h.ReasonAsync(issue.Key));
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitUnasked));
        Assert.Equal(1, await h.Db.Comments.CountAsync(c => c.Id == marked.SplitAskedQuestionId));
    }

    [Fact]
    public async Task Delete_OnAnUnmarkedTicket_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));

        Value(await h.Split.DeleteSplitRequest(issue.Key, default));

        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitUnasked));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task AfterTakingItBack_AnotherQuestionMayBeNamed()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "first"));
        await h.Split.DeleteSplitRequest(issue.Key, default);

        var again = await h.SetAsync(issue.Key, new SplitRequestBody(Words: "second"));

        Assert.Equal("second", again.SplitAskedQuestion);
    }

    // ---- Declining ----

    [Fact]
    public async Task ADecline_ByTheClaimHolder_CommentsClearsTheMarkAndLeavesTheQuestionOpen()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var marked = await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));
        var token = Guid.NewGuid();
        await h.ClaimAsync(issue.Key, token);
        h.AsKey();

        var declined = Value(await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("it is one change"), token, default));

        Assert.Null(declined.SplitAskedAt);
        var note = await h.Db.Comments.SingleAsync(c => c.Kind == EfHatchComment.Note);
        Assert.Equal("it is one change", note.Body);
        Assert.Equal("a-runner", note.Author);
        Assert.Equal(ActorKind.Key, note.AuthorKind);
        var only = Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitDeclined));
        Assert.Equal("a-runner", only.Actor);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitUnasked));
        var question = await h.Db.Comments.SingleAsync(c => c.Id == marked.SplitAskedQuestionId);
        Assert.False(await h.Db.Comments.AnyAsync(a => a.AnswersId == question.Id));
        Assert.Null(question.AskedAgainId);
    }

    [Fact]
    public async Task ADecline_WithNoClaim_OrTheWrongToken_OrAnotherKeysClaim_IsRefused_AndTheMarkStands()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));
        h.AsKey();

        var none = await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("no"), Guid.NewGuid(), default);
        await h.ClaimAsync(issue.Key, Guid.NewGuid());
        var wrong = await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("no"), Guid.NewGuid(), default);
        var another = await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("no"), null, default);

        foreach (var r in new[] { none.Result, wrong.Result, another.Result })
            Assert.IsType<ConflictObjectResult>(r);
        Assert.Contains("another key", Assert.IsType<ConflictObjectResult>(another.Result).Value?.ToString());
        Assert.NotNull((await h.RowAsync(issue.Key)).SplitAskedAt);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitDeclined));
    }

    [Fact]
    public async Task ADecline_ByTheClaimHolder_WithNoToken_IsEnough()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));
        await h.ClaimAsync(issue.Key, Guid.NewGuid(), by: "a-runner");
        h.AsKey();

        var declined = Value(await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("one change"), null, default));

        Assert.Null(declined.SplitAskedAt);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitDeclined));
    }

    [Fact]
    public async Task ADecline_OnAnUnmarkedTicket_IsRefused()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        var token = Guid.NewGuid();
        await h.ClaimAsync(issue.Key, token);
        h.AsKey();

        var refused = await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("no"), token, default);

        Assert.IsType<ConflictObjectResult>(refused.Result);
        Assert.Empty(h.Db.Comments);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitDeclined));
    }

    [Fact]
    public async Task ADecline_ByAPerson_IsRefused_ForAPersonHoldsNoClaim()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));
        var token = Guid.NewGuid();
        await h.ClaimAsync(issue.Key, token);

        var refused = await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("no"), token, default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(refused.Result).StatusCode);
        Assert.NotNull((await h.RowAsync(issue.Key)).SplitAskedAt);
    }

    [Fact]
    public async Task ADecline_WithNoReason_Is400()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));
        var token = Guid.NewGuid();
        await h.ClaimAsync(issue.Key, token);
        h.AsKey();

        var refused = await h.Split.PostSplitDeclined(issue.Key, new SplitDeclinedRequest("  "), token, default);

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.NotNull((await h.RowAsync(issue.Key)).SplitAskedAt);
    }

    // ---- It ends by itself ----

    [Fact]
    public async Task FinishingTheTicket_EndsTheMark_ForFinished()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));

        await h.MoveAsync(issue.Key, h.Done);

        await h.AssertEndedAsync(issue.Key, "finished");
    }

    [Fact]
    public async Task SettingTheTicketAside_EndsTheMark_ForDeferred()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));

        await h.MoveAsync(issue.Key, h.Shelf);

        await h.AssertEndedAsync(issue.Key, "deferred");
    }

    [Fact]
    public async Task MovingToAnOrdinaryColumn_LeavesTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));

        await h.MoveAsync(issue.Key, h.Doing);

        Assert.NotNull((await h.RowAsync(issue.Key)).SplitAskedAt);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.SplitUnasked));
    }

    [Fact]
    public async Task ParkingTheTicket_EndsTheMark_ForParked()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));

        await h.PauseAsync(issue.Key);

        await h.AssertEndedAsync(issue.Key, "parked");
    }

    [Fact]
    public async Task ParkingTheTicketByTheBulkEdit_EndsTheMark_ForParked()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "x"));

        Value(await h.Issues.BulkEdit(new IssueBulkEditRequest([issue.Key], Priority: PriorityLevels.PausedName), default));

        await h.AssertEndedAsync(issue.Key, "parked");
    }

    [Fact]
    public async Task FilingAChildUnderTheTicket_EndsTheMark_ForChild()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story");
        await h.SetAsync(story.Key, new SplitRequestBody(Words: "x"));

        await h.FileAsync("task", "its first task", story.Key);

        await h.AssertEndedAsync(story.Key, "child");
    }

    [Fact]
    public async Task MovingATicketUnderIt_EndsTheMark_ForChild()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story");
        var task = await h.FileAsync("task", "a task");
        await h.SetAsync(story.Key, new SplitRequestBody(Words: "x"));

        Value(await h.Issues.PatchIssue(task.Key, new IssuePatchRequest(null, null, null, null, story.Key, null, null, null, null, null), default));

        await h.AssertEndedAsync(story.Key, "child");
    }

    [Fact]
    public async Task FilingUnderAnUnmarkedParent_WritesNoSplitEvent()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "the story");

        await h.FileAsync("task", "its first task", story.Key);

        Assert.Empty(await h.EventsAsync(story.Key, EfHatchIssueEvent.SplitUnasked));
    }

    // ---- Reading ----

    [Fact]
    public async Task TheBoardCardAndTheListCard_CarryTheMarkAndTheQuestionsWords()
    {
        var h = await NewAsync();
        var marked = await h.FileAsync();
        var plain = await h.FileAsync(title: "another");
        var set = await h.SetAsync(marked.Key, new SplitRequestBody(Words: "where?"));

        var board = Value(await h.Board.GetBoard(default));
        var list = Value(await h.Issues.SearchIssues(null, null, null, null, null, null, null, default));

        foreach (var cards in new[] { board.Issues, list })
        {
            var card = cards.Single(c => c.Key == marked.Key);
            Assert.Equal(Now, card.SplitAskedAt);
            Assert.Equal(set.SplitAskedQuestionId, card.SplitAskedQuestionId);
            Assert.Equal("where?", card.SplitAskedQuestion);
            var other = cards.Single(c => c.Key == plain.Key);
            Assert.Null(other.SplitAskedAt);
            Assert.Null(other.SplitAskedQuestion);
        }
    }

    [Fact]
    public async Task AChildDoesNotReadItsParentsMark_AndACopyNeverInheritsIt()
    {
        var h = await NewAsync();
        var read = await h.FileAsync();

        Assert.Null(read.SplitAskedAt);
        Assert.Null(read.SplitAskedQuestionId);
        Assert.Null(read.SplitAskedQuestion);
    }

    // ---- What the single read adds ----

    [Fact]
    public async Task TheSingleRead_SaysWhoAsked_AndThatNoRowSplits_UntilOneDoes()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "where?"));
        var claims = TestClaims.With();
        var actors = new StubActorDirectory();
        var issues = new IssuesController(
            h.Db, new RankService(h.Db), actors, claims, h.Caller, h.Time, new ProjectAccess(h.Db, actors),
            dispatch: new Dispatch(h.Db, actors, claims, h.Time));

        var held = Value(await issues.GetIssue(issue.Key, default));

        Assert.Equal("Nathan", held.SplitAskedBy);
        Assert.Equal($"{issue.Key} is marked to be split, and no row splits here - add one on the Playbooks page, or take the request back", held.SplitHeld);

        h.Db.Playbooks.Add(new EfHatchPlaybook
        {
            FromStatusId = h.Doing, ToStatusId = h.Done, Types = "task", Shape = "leaf", Splits = true,
            Prompt = "split it", Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var taken = Value(await issues.GetIssue(issue.Key, default));
        Assert.Equal("Nathan", taken.SplitAskedBy);
        Assert.Null(taken.SplitHeld);
    }

    [Fact]
    public async Task TheSingleRead_OfATicketThatIsNotMarked_SaysNeither()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var read = Value(await h.Issues.GetIssue(issue.Key, default));

        Assert.Null(read.SplitAskedBy);
        Assert.Null(read.SplitHeld);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    // ---- A hold or a stall already on the ticket ----

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Setting_LiftsAHoldOrAStallMadeBeforeIt_WithOneResumedEvent(bool held, bool stalled)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.HoldAsync(issue.Key, held, stalled);

        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "why"));

        var row = await h.RowAsync(issue.Key);
        Assert.False(row.Held);
        Assert.Null(row.StalledAt);
        Assert.Null(row.StalledWhy);
        Assert.NotNull(row.SplitAskedAt);
        var resumed = Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Resumed));
        Assert.Equal("Nathan", resumed.Actor);
    }

    [Fact]
    public async Task Setting_OnATicketNothingHolds_WritesNoResumedEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "why"));

        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Resumed));
    }

    [Fact]
    public async Task AHoldMadeAfterTheMark_Stands_AndSettingTheMarkAgainDoesNotLiftIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "why"));
        await h.HoldAsync(issue.Key, held: true, stalled: false);

        await h.SetAsync(issue.Key, new SplitRequestBody(Words: "again"));

        Assert.True((await h.RowAsync(issue.Key)).Held);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Resumed));
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCaller Caller { get; init; }
        public required IssueSplitRequestController Split { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueExpediteController Priority { get; init; }
        public required BoardController Board { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public int Doing { get; init; }
        public int Done { get; init; }
        public int Shelf { get; init; }
        public int Review { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing", string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, null, parentKey, null, null), default));

        public async Task<IssueDto> SetAsync(string key, SplitRequestBody body) =>
            Value(await Split.PutSplitRequest(key, body, default));

        public async Task<string?> RefusedAsync(string key)
        {
            var result = await Split.PutSplitRequest(key, new SplitRequestBody(Words: "x"), default);
            var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
            Assert.Null((await RowAsync(key)).SplitAskedAt);
            return (string?)conflict.Value;
        }

        public async Task MoveAsync(string key, int status) =>
            Value(await Issues.PatchIssue(key, new IssuePatchRequest(null, null, null, status, null, null, null, null, null, null), default));

        public async Task PauseAsync(string key) =>
            Value(await Priority.PutIssuePriority(key, new PriorityRequest(PriorityLevels.PausedName), default));

        public long Id(string key) => Db.Issues.AsNoTracking().WithKey(ParseProject(key), ParseNumber(key)).Select(i => i.Id).First();

        /// <summary>A question a person asked on the ticket, left open.</summary>
        public async Task<long> AskAsync(string key)
        {
            var question = new EfHatchComment
            {
                IssueId = Id(key), Author = "Nathan", AuthorKind = ActorKind.Person, Body = "which half first?",
                Kind = EfHatchComment.Question, CreatedAt = Now,
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question.Id;
        }

        public async Task ClaimAsync(string key, Guid token, string by = "a key")
        {
            var issue = await Db.Issues.FirstAsync(i => i.Id == Id(key));
            issue.ClaimToken = token;
            issue.ClaimedBy = by;
            issue.ClaimedAt = Now;
            issue.ClaimHeartbeatAt = Now;
            await Db.SaveChangesAsync();
        }

        public async Task HoldAsync(string key, bool held, bool stalled)
        {
            var issue = await Db.Issues.FirstAsync(i => i.Id == Id(key));
            issue.Held = held;
            issue.StalledAt = stalled ? Now : null;
            issue.StalledWhy = stalled ? "did not move" : null;
            await Db.SaveChangesAsync();
        }

        public void AsKey()
        {
            Caller.Person = null;
            Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");
        }

        public async Task<EfHatchIssue> RowAsync(string key) =>
            await Db.Issues.AsNoTracking().WithKey(ParseProject(key), ParseNumber(key)).FirstAsync();

        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key, string kind) =>
            Value(await Thread.GetEvents(key, default)).Where(e => e.Kind == kind).Reverse().ToList();

        public async Task<string?> ReasonAsync(string key) =>
            (await EventsAsync(key, EfHatchIssueEvent.SplitUnasked)).Single().Payload!.Value.GetProperty("reason").GetString();

        /// <summary>The mark is gone, and exactly one <c>split_unasked</c> says why.</summary>
        public async Task AssertEndedAsync(string key, string reason)
        {
            var row = await RowAsync(key);
            Assert.Null(row.SplitAskedAt);
            Assert.Null(row.SplitAskedQuestionId);
            Assert.Equal(reason, await ReasonAsync(key));
        }

        private static string ParseProject(string key) { IssueKey.TryParse(key, out var p, out _); return p; }

        private static int ParseNumber(string key) { IssueKey.TryParse(key, out _, out var n); return n; }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 15 };
        var review = new EfHatchStatus { Name = "review", SortOrder = 17, IsProtected = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true };
        var shelf = new EfHatchStatus { Name = "shelf", SortOrder = 30, IsDeferred = true };
        db.AddRange(inbox, doing, review, done, shelf);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCaller { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            Split = new IssueSplitRequestController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Priority = new IssueExpediteController(db, actors, TestClaims.With(), caller, time),
            Board = new BoardController(db, actors, TestClaims.With(), time, TestClaims.DoneHorizon()),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = project.Id,
            Doing = doing.Id,
            Done = done.Id,
            Shelf = shelf.Id,
            Review = review.Id,
        };
    }

    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Actor? Local { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
