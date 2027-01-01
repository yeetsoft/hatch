using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the nav strip is told is waiting on a person.
///
/// The rules pinned here are the ones a widget cannot recover from getting
/// wrong. A control that lights up for a ticket nobody can act on is one nobody
/// reads after a week, so an issue in review with no pull request is counted and
/// never listed. And the review column is measured off the board's shape rather
/// than off its name, so renaming or reordering columns has to change nothing -
/// which is the whole reason <see cref="Columns"/> exists as a shared static.
/// </summary>
public class AttentionControllerTests : IDisposable
{
    // The folder the backup tests point the service at; the other tests leave
    // the path empty, so the row is null for them and nothing is read.
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hatch-attention-backup-" + Guid.NewGuid().ToString("N"));

    public AttentionControllerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    // ---- The pull request half ----

    [Fact]
    public async Task Attention_ListsTheReviewColumnsIssuesThatHaveAPullRequest()
    {
        var h = await NewAsync();
        var up = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.FileAsync("story", "still being written", h.InProgress, pullRequestUrl: "https://forge.example/pulls/2");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(Key(up), row.Key);
        Assert.Equal("delivered", row.Title);
        Assert.Equal("story", row.Type);
        Assert.Equal("https://forge.example/pulls/1", row.PullRequestUrl);
    }

    [Fact]
    public async Task Attention_KeepsTheColumnsOwnOrder()
    {
        var h = await NewAsync();
        var second = await h.FileAsync("story", "below", h.Review, rank: 2048, pullRequestUrl: "https://forge.example/pulls/2");
        var first = await h.FileAsync("story", "top", h.Review, rank: 1024, pullRequestUrl: "https://forge.example/pulls/1");

        // The board's own (Rank, Id), so a row sits where the eye already found
        // it - not in the order the issues were filed.
        Assert.Equal(
            [Key(first), Key(second)],
            Value(await h.Attention.GetAttention(default)).Reviews.Select(r => r.Key));
    }

    [Fact]
    public async Task Attention_CountsAnIssueInReviewWithNoPullRequestRatherThanListingIt()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "a phase story nobody will open a branch for", h.Review);
        await h.FileAsync("story", "another", h.Review);
        await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");

        var attention = Value(await h.Attention.GetAttention(default));

        // Never a row, so it never makes the control loud - and never silently
        // dropped either, so a ticket whose agent forgot `hatch pr` is visible.
        Assert.Single(attention.Reviews);
        Assert.Equal(2, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_TreatsABlankPullRequestUrlAsNoneAtAll()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "cleared, badly", h.Review, pullRequestUrl: "   ");

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_SaysNothingIsInReviewWhenNothingIs()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "underway", h.InProgress, pullRequestUrl: "https://forge.example/pulls/1");

        var attention = Value(await h.Attention.GetAttention(default));

        // The two emptinesses the panel tells apart: none at all, versus some
        // with no link. This is the first, and the count is what says so.
        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutACloseHopRowFromInReviewWithoutPullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close itself", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "a done child", h.Done, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutAWorkTicketCloseHopRowWithADoneAndADeferredChild()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var issue = await h.FileAsync("work", "ready to close itself", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "a done child", h.Done, parentId: issue.Id);
        await h.FileAsync("story", "a deferred child", shelf, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutATaskWaitingOnItsStorysPullRequest_FromInReviewWithoutPullRequest()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "shares one pull request", h.InProgress);
        story.OnePullRequest = true;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("task", "pushed to the story's branch", h.Review, parentId: story.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_StillCountsATaskInReviewWithNoPullRequest_WhereTheStoryDoesNotShareOne()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "does not share", h.InProgress);
        await h.FileAsync("task", "has nowhere to be reviewed", h.Review, parentId: story.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_ListsADeclaredNoCodeRowInNoCodeHeld_NotInReviewsOrTheWithoutPullRequestCount()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        issue.NoCode = "the setting was already right";
        issue.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.NoCodeHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("needed no change", row.Title);
        Assert.Equal("task", row.Type);
        Assert.Equal("the setting was already right", row.Reason);
        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    /// <summary>An emptied ticket keeps its pull request, and a build that failed before the declaration is still stored.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Attention_ListsADeclaredNoCodeRowWithAPullRequestOnce(bool failedBuild)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "an empty pull request", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.NoCode = "pull request #1 changes no files: everything on ha-1-thing is already in main";
        issue.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        if (failedBuild) await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(Key(issue), Assert.Single(attention.NoCodeHeld!).Key);
        Assert.Empty(attention.Reviews);
        Assert.Empty(attention.FailingBuilds!);
        Assert.Equal(0, attention.ReviewsHeldBack);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesAPreApprovedDeclaredNoCodeRowOutOfNoCodeHeld_ItIsTheCloseHops()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        issue.NoCode = "the setting was already right";
        issue.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.NoCodeHeld!);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_ListsANotPreApprovedDeclaredNoCodeRowInNoCodeHeld_WhenTheProjectsSettingIsOff()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        issue.NoCode = "the setting was already right";
        issue.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.NoCodeHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesADeclaredNoCodeRowOutOfNoCodeHeld_WhenTheProjectsNoCodeClosesIsOn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "needed no change", h.Review);
        issue.NoCode = "the setting was already right";
        issue.NoCodeAt = Now;
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.NoCodeCloses = true;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.NoCodeHeld!);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesARowWithAWaitingPullRequestOutOfTheWithoutPullRequestCount_AndOutOfReviews()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "written, waiting to be opened", h.Review);
        issue.WaitingPrTitle = "Area: what changed";
        issue.WaitingPrBody = "the body";
        issue.WaitingPrBranch = "ha-1-thing";
        issue.WaitingPrSha = "2222222222222222222222222222222222222222";
        issue.WaitingPrRunner = "a runner";
        issue.WaitingPrWhy = "the forge refused the push of a pull request";
        issue.WaitingPrAt = Now;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(0, attention.InReviewWithoutPullRequest);
        Assert.Empty(attention.Reviews);
    }

    [Fact]
    public async Task Attention_StillCountsAnUndeclaredRowWithNoPullRequest_AndListsNoNoCodeHeld()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "no declaration", h.Review);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.NoCodeHeld!);
        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_CountsAChildlessPreApprovedRowWithNoPullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to close itself, but nothing is filed under it", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_CountsAPreApprovedRowWithAnOpenChild()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "not ready, its child is still open", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "an open child", h.Todo, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_CountsAnExpressOnlyRowWithADoneChildAndNoPullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "express is not enough to close itself", h.Review);
        issue.PreApproval = PreApprovalLevels.Express;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "a done child", h.Done, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutAPreApprovedEpicRowWhoseOnlyChildIsDeferred()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var issue = await h.FileAsync("epic", "an epic whose only child is shelved", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "a deferred child", shelf, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        // FamilyGate.EpicFold excludes a deferred child entirely, so this is
        // still a close hop.
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutAPreApprovedReflectionRowWhoseOnlyChildIsDeferred_TheSameAsAnEpic()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var issue = await h.FileAsync("reflection", "a reflection whose only child is shelved", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "a deferred child", shelf, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_CountsAPreApprovedStoryRowWhoseOnlyChildIsDeferred()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var issue = await h.FileAsync("story", "a story whose only child is shelved", h.Review);
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("story", "a deferred child", shelf, parentId: issue.Id);

        var attention = Value(await h.Attention.GetAttention(default));

        // FamilyGate.OpenChildren counts a deferred child as open, so this is
        // not a close hop - the one place the epic and non-epic rules disagree.
        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    // ---- The conflict half ----

    [Fact]
    public async Task Attention_ListsTheReviewColumnsIssuesWhoseBranchConflicts()
    {
        var h = await NewAsync();
        var conflicted = await h.FileAsync("story", "stopped merging", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        var clean = await h.FileAsync("story", "merges fine", h.Review, pullRequestUrl: "https://forge.example/pulls/2");
        var unchecked_ = await h.FileAsync("story", "nobody has looked", h.Review);
        await h.CheckAsync(conflicted, MergeVerdicts.Conflicted, ["a.cs", "b.cs"]);
        await h.CheckAsync(clean, MergeVerdicts.Clean);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Conflicts);

        Assert.Equal(Key(conflicted), row.Key);
        Assert.Equal("stopped merging", row.Title);
        Assert.Equal("story", row.Type);
        Assert.Equal("https://forge.example/pulls/1", row.PullRequestUrl);
        Assert.Equal(["a.cs", "b.cs"], Assert.Single(row.Checks).Files);
        Assert.NotEqual(Key(unchecked_), row.Key);
    }

    [Theory]
    [InlineData(MergeVerdicts.Clean)]
    [InlineData(MergeVerdicts.None)]
    [InlineData(MergeVerdicts.Ambiguous)]
    public async Task Attention_SaysNothingAboutAVerdictThatIsNotConflicted(string verdict)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, verdict);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Conflicts);
    }

    [Fact]
    public async Task Attention_LeavesOutAConflictOnAnIssueThatIsNotInReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "still being written", h.InProgress);
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Conflicts);
    }

    [Fact]
    public async Task Attention_ListsAConflictWithNoPullRequest_AndStillCountsItAsWithoutOne()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a branch and no link", h.Review);
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        // The two halves are separate questions: whether there is somewhere to
        // review it, and whether the branch still merges.
        Assert.Equal(Key(issue), Assert.Single(attention.Conflicts).Key);
        Assert.Empty(attention.Reviews);
        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_ListsConflictsInTheColumnsOwnOrder()
    {
        var h = await NewAsync();
        var second = await h.FileAsync("story", "below", h.Review, rank: 2048);
        var first = await h.FileAsync("story", "top", h.Review, rank: 1024);
        await h.CheckAsync(second, MergeVerdicts.Conflicted, ["a.cs"]);
        await h.CheckAsync(first, MergeVerdicts.Conflicted, ["a.cs"]);

        Assert.Equal(
            [Key(first), Key(second)],
            Value(await h.Attention.GetAttention(default)).Conflicts.Select(c => c.Key));
    }

    [Fact]
    public async Task Attention_ListsAnIssueOnceAndNamesOnlyTheRepositoriesThatConflict()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "two repositories", h.Review);
        await h.CheckAsync(issue, MergeVerdicts.Clean, remote: "forge.example/owner/one");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"], remote: "forge.example/owner/two");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["b.cs"], remote: "forge.example/owner/three");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Conflicts);

        Assert.Equal(["forge.example/owner/three", "forge.example/owner/two"], row.Checks.Select(c => c.Canonical));
    }

    [Fact]
    public async Task Attention_FindsConflictsInTheReviewColumnAfterItIsRenamedAndTheBoardReordered()
    {
        var h = await NewAsync();
        var moved = await h.FileAsync("story", "in the column that is now last before done", h.InProgress);
        var was = await h.FileAsync("story", "in the one that used to be", h.Review);
        await h.CheckAsync(moved, MergeVerdicts.Conflicted, ["a.cs"]);
        await h.CheckAsync(was, MergeVerdicts.Conflicted, ["a.cs"]);

        await h.RenameAsync(h.InProgress, "Waiting on Nathan");
        await h.ReorderAsync(h.InProgress, 36);

        // Measured, not named: whichever column is immediately left of the
        // first terminal one.
        Assert.Equal(Key(moved), Assert.Single(Value(await h.Attention.GetAttention(default)).Conflicts).Key);
    }

    [Fact]
    public async Task Attention_AnswersNoConflictsOnABoardWithNoRoomForAReviewColumn()
    {
        var h = await OneColumnAsync();

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Conflicts);
    }

    // ---- The stalled half ----

    [Fact]
    public async Task Attention_ListsAStalledAndAHeldIssueAndNoOther()
    {
        var h = await NewAsync();
        var stalled = await h.FileAsync("story", "stalled", h.Todo, rank: 1024);
        var held = await h.FileAsync("story", "held", h.Todo, rank: 2048);
        await h.FileAsync("story", "neither", h.Todo, rank: 3072);
        stalled.StalledAt = Now.AddMinutes(-5);
        stalled.StalledWhy = "lapsed";
        held.Held = true;
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Attention.GetAttention(default)).Stalled!;

        Assert.Equal([Key(stalled), Key(held)], rows.Select(r => r.Key));
        Assert.Equal(Now.AddMinutes(-5), rows[0].StalledAt);
        Assert.Equal("lapsed", rows[0].StalledWhy);
        Assert.False(rows[0].Held);
        Assert.Null(rows[1].StalledAt);
        Assert.True(rows[1].Held);
        Assert.Equal(0, rows[1].LetGo);
    }

    [Fact]
    public async Task Attention_AnswersAnEmptyStalledListWhenNothingIsHeldOrStalled()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "plain", h.Todo);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Stalled!);
    }

    [Fact]
    public async Task Attention_LeavesOutAStalledOrHeldIssueInATerminalOrDeferredColumn()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var done = await h.FileAsync("story", "done", h.Done);
        var doneHeld = await h.FileAsync("story", "done and held", h.Done);
        var shelved = await h.FileAsync("story", "shelved", shelf);
        done.StalledAt = Now.AddMinutes(-5);
        doneHeld.Held = true;
        shelved.StalledAt = Now.AddMinutes(-5);
        await h.Db.SaveChangesAsync();

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Stalled!);
    }

    [Fact]
    public async Task Attention_ListsStalledRowsInBoardOrder_ColumnThenRankThenId()
    {
        var h = await NewAsync();
        var review = await h.FileAsync("story", "review", h.Review);
        var doing = await h.FileAsync("story", "doing", h.InProgress);
        var lowerRank = await h.FileAsync("story", "lower rank", h.Todo, rank: 2048);
        var higherRank = await h.FileAsync("story", "higher rank", h.Todo, rank: 1024);
        var tieFirst = await h.FileAsync("story", "tie first", h.Inbox, rank: 1024);
        var tieSecond = await h.FileAsync("story", "tie second", h.Inbox, rank: 1024);
        review.StalledAt = Now.AddMinutes(-5);
        doing.Held = true;
        lowerRank.Held = true;
        higherRank.Held = true;
        tieSecond.Held = true;
        tieFirst.Held = true;
        await h.Db.SaveChangesAsync();

        Assert.Equal(
            [Key(tieFirst), Key(tieSecond), Key(higherRank), Key(lowerRank), Key(doing), Key(review)],
            Value(await h.Attention.GetAttention(default)).Stalled!.Select(r => r.Key));
    }

    [Fact]
    public async Task Attention_NamesWhoAStalledRowWaitsOn()
    {
        var h = await NewAsync(claims: TestClaims.With(stallResumeLimit: 1));
        var held = await h.FileAsync("story", "held", h.Todo, rank: 1);
        var atLimit = await h.FileAsync("story", "at the limit", h.Todo, rank: 2);
        var inside = await h.FileAsync("story", "inside the window", h.Todo, rank: 3);
        held.Held = true;
        atLimit.StalledAt = Now.AddMinutes(-20);
        inside.StalledAt = Now.AddMinutes(-5);
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = atLimit.Id,
            Actor = "runner",
            Kind = EfHatchIssueEvent.ClaimReleased,
            Payload = System.Text.Json.JsonSerializer.Serialize(new { outcome = ClaimOutcomes.Dropped }),
            At = Now.AddMinutes(-25),
        });
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Attention.GetAttention(default)).Stalled!.ToDictionary(r => r.Key);

        Assert.Equal(StalledKinds.Person, rows[Key(held)].Kind);
        Assert.Equal(StalledKinds.Person, rows[Key(atLimit)].Kind);
        Assert.Equal(1, rows[Key(atLimit)].LetGo);
        Assert.Equal(StalledKinds.Loop, rows[Key(inside)].Kind);
        Assert.NotNull(rows[Key(inside)].Sentence);
    }

    [Fact]
    public async Task Attention_NamesAPersonForAStalledRowOnABoardThatNeverResumes()
    {
        var h = await NewAsync(claims: TestClaims.With(stallResumeMinutes: 0));
        var stalled = await h.FileAsync("story", "stalled", h.Todo);
        stalled.StalledAt = Now.AddMinutes(-5);
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(StalledKinds.Person, Assert.Single(attention.Stalled!).Kind);
        Assert.Equal(0, attention.StallResumeSeconds);
    }

    [Fact]
    public async Task Attention_NamesTheLoopForARowStalledPastTheWindowAndUnderTheLimit_WithNoSentence()
    {
        var h = await NewAsync();
        var stalled = await h.FileAsync("story", "stalled", h.Todo);
        stalled.StalledAt = Now.AddMinutes(-20);
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Stalled!);

        Assert.Equal(StalledKinds.Loop, row.Kind);
        Assert.Null(row.Sentence);
    }

    [Fact]
    public async Task Attention_AnswersTheBoardsResumeWindowInSeconds()
    {
        var h = await NewAsync();

        Assert.Equal(TestClaims.StallResumeMinutes * 60, Value(await h.Attention.GetAttention(default)).StallResumeSeconds);
    }

    [Fact]
    public async Task Attention_AnswersTheStalledListOnABoardWithNoReviewColumn()
    {
        var h = await OneColumnAsync();
        var gate = new EfHatchStatus { Name = "gate", SortOrder = 5, IsProtected = true };
        h.Db.Statuses.Add(gate);
        await h.Db.SaveChangesAsync();
        var stalled = await h.FileAsync("story", "stalled", gate.Id);
        stalled.StalledAt = Now.AddMinutes(-5);
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(Key(stalled), Assert.Single(attention.Stalled!).Key);
        Assert.Equal(900, attention.StallResumeSeconds);
    }

    // ---- The failing build half ----

    [Fact]
    public async Task Attention_ListsTheReviewColumnsIssuesWhoseBuildFailed_WithOnlyTheFailedVerdicts()
    {
        var h = await NewAsync();
        var failed = await h.FileAsync("story", "red", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.BuildAsync(failed, BuildVerdicts.Failed, ["api", "CI"], remote: "forge.example/owner/one");
        await h.BuildAsync(failed, BuildVerdicts.Passed, remote: "forge.example/owner/two");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).FailingBuilds!);

        Assert.Equal(Key(failed), row.Key);
        Assert.Equal("red", row.Title);
        Assert.Equal("https://forge.example/pulls/1", row.PullRequestUrl);
        Assert.Equal(["forge.example/owner/one"], row.Checks.Select(c => c.Canonical));
        Assert.Equal(["api", "CI"], row.Checks.Single().Failing.Select(f => f.Name));
    }

    [Theory]
    [InlineData(BuildVerdicts.Passed)]
    [InlineData(BuildVerdicts.Pending)]
    [InlineData(BuildVerdicts.None)]
    public async Task Attention_SaysNothingAboutABuildThatDidNotFail(string verdict)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.BuildAsync(issue, verdict);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).FailingBuilds!);
    }

    [Fact]
    public async Task Attention_LeavesOutAFailingBuildOnAnIssueThatIsNotInReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "still being written", h.InProgress);
        await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).FailingBuilds!);
    }

    // ---- The held-back half ----

    [Fact]
    public async Task Attention_HoldsBackAConflictedIssueFromReviews_AndCountsIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "stopped merging", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        // Held back, not listed: the loop is already on this one, and a
        // control that lit up for it would be one a person cannot act on.
        Assert.Empty(attention.Reviews);
        Assert.Equal(1, attention.ReviewsHeldBack);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
        Assert.Equal(Key(issue), Assert.Single(attention.Conflicts).Key);
    }

    [Fact]
    public async Task Attention_ListsAConflictedContributionInContributionsHeld_WhenTheSettingIsOff()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1", "other.example", "OTH-4");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ContributionsHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("https://forge.example/pulls/1", row.PullRequestUrl);
        Assert.Equal("its branch conflicts with main", row.Sentence);
        Assert.Equal("other.example", row.OriginInstance);
        Assert.Equal("OTH-4", row.OriginKey);
        Assert.Empty(attention.Conflicts);
        Assert.Empty(attention.FailingBuilds!);
        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_ListsAConflictedReplacementPullRequestInConflicts_WhenTheSettingIsOff()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside, replaced", h.Review, pullRequestUrl: "https://forge.example/pulls/2");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.ContributionsHeld!);
        Assert.Equal(Key(issue), Assert.Single(attention.Conflicts).Key);
    }

    [Fact]
    public async Task Attention_KeepsAContributionHeld_WhenItsPullRequestDiffersOnlyInCaseOrASlash()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "HTTPS://FORGE.EXAMPLE/pulls/1/");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(Key(issue), Assert.Single(attention.ContributionsHeld!).Key);
        Assert.Empty(attention.Conflicts);
    }

    [Fact]
    public async Task Attention_ListsAContributionWithAFailedBuildInContributionsHeld_WhenTheSettingIsOff()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ContributionsHeld!);
        Assert.Equal($"its build on {new string('2', 7)} failed", row.Sentence);
        Assert.Null(row.OriginInstance);
        Assert.Null(row.OriginKey);
        Assert.Empty(attention.FailingBuilds!);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_LeavesAContributionOutOfContributionsHeld_WhenTheSettingIsOn()
    {
        var h = await NewAsync();
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).RunnersWorkContributions = true;
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.ContributionsHeld!);
        Assert.Equal(Key(issue), Assert.Single(attention.Conflicts).Key);
        Assert.Equal(1, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_ListsAPreApprovedConflictedContributionUnderConflicts_NotContributionsHeld()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1", preApproved: true);
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.ContributionsHeld!);
        Assert.Equal(Key(issue), Assert.Single(attention.Conflicts).Key);
    }

    [Fact]
    public async Task Attention_ListsAPreApprovedContributionWithAFailedBuildUnderFailingBuilds_NotContributionsHeld()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ContributionAsync(issue, "https://forge.example/pulls/1", preApproved: true);
        await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.ContributionsHeld!);
        Assert.Equal(Key(issue), Assert.Single(attention.FailingBuilds).Key);
    }

    [Fact]
    public async Task Attention_LeavesAConflictedRecordWithNoPullRequestOutOfContributionsHeld()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ContributionAsync(issue, null);
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.ContributionsHeld!);
        Assert.Equal(Key(issue), Assert.Single(attention.Conflicts).Key);
        Assert.Equal(1, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_HoldsBackAnIssueWithAFailedBuild_AndCountsIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "red", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(1, attention.ReviewsHeldBack);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
        Assert.Equal(Key(issue), Assert.Single(attention.FailingBuilds!).Key);
    }

    [Fact]
    public async Task Attention_HoldsBackAnIssueWithAPendingBuildThatAlreadyHasAFailingCheck()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "one check failed, one still running", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.BuildAsync(issue, BuildVerdicts.Pending, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(1, attention.ReviewsHeldBack);
        Assert.Equal(Key(issue), Assert.Single(attention.FailingBuilds!).Key);
    }

    [Fact]
    public async Task Attention_DoesNotHoldBackAPendingBuildWithNothingFailedYet()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "still running, nothing failed", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.BuildAsync(issue, BuildVerdicts.Pending);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(Key(issue), Assert.Single(attention.Reviews).Key);
        Assert.Equal(0, attention.ReviewsHeldBack);
        Assert.Empty(attention.FailingBuilds!);
    }

    [Fact]
    public async Task Attention_ListsAnIssueWithACleanVerdictAndAPassedBuild()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(0, attention.ReviewsHeldBack);
        Assert.Equal(ReviewBuildStates.Success, row.BuildState);
    }

    // ---- The pre-approval half (HA-562) ----

    [Fact]
    public async Task Attention_LeavesOutAPreApprovedReviewRowTheJudgeWouldMerge()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to merge itself", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_LeavesOutAPreApprovedReviewRowTheJudgeWouldUpdate()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready to update itself", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_LeavesOutAPreApprovedReviewRowStillPending()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nobody has run a build yet", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_KeepsAPreApprovedReviewRowTheJudgeHolds_CarryingTheSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "closed without merging", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        issue.PullRequestClosedAt = Now;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("its pull request was closed without merging", row.HeldSentence);
    }

    [Fact]
    public async Task Attention_KeepsAPreApprovedReviewRowChangingDependencyFile_CarryingTheSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "re-adds postgres", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(
            issue, MergeVerdicts.Clean, holdsTrunk: true, dependencyFilePath: ".hatch/dependencies.json",
            dependencyFileContent: "{\"dependencies\":[{\"id\":\"postgres\",\"version\":\"18\"}]}");
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await h.RunnerAsync("host:/one", null, has: ["postgres@18"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(".hatch/dependencies.json", row.DependencyFilePath);
        Assert.Equal(
            "its pull request changes .hatch/dependencies.json - a person merges it on the forge after reading it",
            row.HeldSentence);
    }

    [Fact]
    public async Task Attention_DependencyFileRowNamesWhatTheFleetLacksOnItsSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "re-adds postgres", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(
            issue, MergeVerdicts.Clean, holdsTrunk: true, dependencyFilePath: ".hatch/dependencies.json",
            dependencyFileContent: "{\"dependencies\":[{\"id\":\"postgres\",\"version\":\"18\"}]}");
        await h.BuildAsync(issue, BuildVerdicts.Passed);
        await h.RunnerAsync("host:/one", null, has: ["dotnet@10"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(
            "its pull request changes .hatch/dependencies.json - a person merges it on the forge after reading it - "
            + "no live runner has postgres 18 or newer",
            row.HeldSentence);
    }

    [Fact]
    public async Task Attention_DoesNotAnnotateAnOrdinaryCleanRow()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(0, attention.ReviewsHeldBack);
        Assert.Equal(ReviewBuildStates.Success, row.BuildState);
        Assert.Null(row.HeldSentence);
    }

    // ---- The build and up-to-date half ----

    [Fact]
    public async Task Attention_BuildStateIsUnknownForAPassedBuildOnAnOlderSha()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "stale build", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Passed, sha: new string('3', 40));

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(ReviewBuildStates.Unknown, row.BuildState);
    }

    [Fact]
    public async Task Attention_BuildStateIsUnknownWithNoBuildVerdictAtAll()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nobody has read it", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(ReviewBuildStates.Unknown, row.BuildState);
    }

    [Fact]
    public async Task Attention_BuildStateIsUnknownForAPendingBuildWithNothingFailedYet()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "still running", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean);
        await h.BuildAsync(issue, BuildVerdicts.Pending);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(ReviewBuildStates.Unknown, row.BuildState);
    }

    [Fact]
    public async Task Attention_BuildStateIsUnknownWithNoCleanMergeCheckAtAll()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "no branch read yet", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.None);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(ReviewBuildStates.Unknown, row.BuildState);
        Assert.Null(row.HoldsTrunk);
    }

    [Fact]
    public async Task Attention_BuildStateIsUnknownWhenOneOfTwoRepositoriesHasNotReported()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.test/one");
        await h.BindRepositoryAsync("https://example.test/two");
        var issue = await h.FileAsync("story", "half reported", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, remote: "https://example.test/one");
        await h.BuildAsync(issue, BuildVerdicts.Passed, remote: "https://example.test/one");
        await h.CheckAsync(issue, MergeVerdicts.Clean, remote: "https://example.test/two");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(ReviewBuildStates.Unknown, row.BuildState);
    }

    [Fact]
    public async Task Attention_HoldsTrunkTrueNamesTheTrunk()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "current", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(true, row.HoldsTrunk);
        Assert.Equal("main", row.Trunk);
    }

    [Fact]
    public async Task Attention_HoldsTrunkFalse()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "behind", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(false, row.HoldsTrunk);
        Assert.Equal("main", row.Trunk);
    }

    [Fact]
    public async Task Attention_ADroppedRepositoryDoesNotCountTowardsBuildStateOrHoldsTrunk()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.test/kept");
        var issue = await h.FileAsync("story", "one repo let go", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, remote: "https://example.test/let-go", holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed, remote: "https://example.test/let-go");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);

        Assert.Equal(ReviewBuildStates.Unknown, row.BuildState);
        Assert.Null(row.HoldsTrunk);
    }

    [Fact]
    public async Task Attention_NamesThePlaybookFileAClearCheckFlagged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "rewrites a playbook", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true, playbookFilePath: ".hatch/playbooks.yaml");

        var attention = Value(await h.Attention.GetAttention(default));
        var row = Assert.Single(attention.Reviews);

        Assert.Equal(".hatch/playbooks.yaml", row.PlaybookFilePath);
        Assert.Equal(1, attention.Reviews.Count);
    }

    [Fact]
    public async Task Attention_ListsAnIssueAgainOnceItsConflictClears()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "was stuck", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        Assert.Equal(1, Value(await h.Attention.GetAttention(default)).ReviewsHeldBack);

        await h.CheckAsync(issue, MergeVerdicts.Clean);
        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(Key(issue), Assert.Single(attention.Reviews).Key);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_DoesNotCountAnIssueWithNoPullRequestAsHeldBack()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "a branch and no link", h.Review);
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        // A held-back count is about a pull request the loop is sitting on -
        // an issue with nowhere to review it in the first place is the other
        // emptiness, not this one.
        Assert.Equal(0, attention.ReviewsHeldBack);
        Assert.Equal(1, attention.InReviewWithoutPullRequest);
    }

    // ---- The merges half (HA-438) ----

    [Fact]
    public async Task Attention_HoldsBackAConflictedApprovedIssue()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "conflicted", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("its branch conflicts with the trunk - back to review to fix it", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    [Fact]
    public async Task Attention_HoldsBackAnAmbiguousApprovedIssue()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ambiguous", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Ambiguous);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("more than one branch on origin is named for it - delete the ones that are not its branch", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    [Fact]
    public async Task Attention_HoldsBackAnApprovedIssueWithNoBranch()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "no branch", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.None);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("no branch on origin is named for it", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    [Fact]
    public async Task Attention_HoldsBackAnApprovedIssueWhoseBuildFailed()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "build failed", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("its build on 2222222 failed - back to review to fix it", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    [Fact]
    public async Task Attention_HoldsBackAnApprovedIssueWhosePullRequestClosedWithoutMerging()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "closed", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PullRequestClosedAt = Now;
        await h.Db.SaveChangesAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("its pull request was closed without merging", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    [Fact]
    public async Task Attention_HoldsBackAnApprovedIssuePastTheSettleWindowWithNoChecks()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "stuck", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.None);
        h.Time.Advance(TimeSpan.FromMinutes(11));

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("its branch holds main and no checks ran on it", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    [Fact]
    public async Task Attention_WaitsOnAnApprovedIssuePastTheSettleWindowWhenNoChecksAreRequired()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(checksRequired: false);
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "nothing required", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.None);
        h.Time.Advance(TimeSpan.FromMinutes(11));

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedWaiting!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("merge", row.Kind);
        Assert.Equal("its branch holds main; this project requires no checks", row.Sentence);
        Assert.Empty(attention.ApprovedHeld!);
    }

    [Fact]
    public async Task Attention_DropsAPreApprovedReviewRowTheJudgeMergesForWantOfRequiredChecks()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nothing required", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.None);
        h.Time.Advance(TimeSpan.FromMinutes(11));

        var held = Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews);
        Assert.Equal("its branch holds main and no checks ran on it", held.HeldSentence);

        await h.SetLandingAsync(checksRequired: false);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Reviews);
    }

    [Fact]
    public async Task Attention_DropsAPreApprovedReviewRowTheForgeCallsCleanAtTheCheckedSha()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "forge clean", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        issue.PreApproval = PreApprovalLevels.PreApproved;
        issue.PullRequestMergeState = MergeStates.Clean;
        issue.PullRequestHeadSha = new string('2', 40);
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.None);
        h.Time.Advance(TimeSpan.FromMinutes(11));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Reviews);
    }

    [Fact]
    public async Task Attention_LeavesAnApprovedIssueWithNoChecksPendingInsideTheSettleWindow()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "still settling", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.None);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedWaiting!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("pending", row.Kind);
        Assert.Equal("its branch holds main and no checks ran on it", row.Sentence);
        Assert.Empty(attention.ApprovedHeld!);
    }

    [Fact]
    public async Task Attention_ListsAnUncheckedApprovedIssueAsPending()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "untouched", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedWaiting!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("pending", row.Kind);
        Assert.Equal("no runner has checked its branch against the trunk yet", row.Sentence);
        Assert.Empty(attention.ApprovedHeld!);
    }

    [Fact]
    public async Task Attention_ListsAnApprovedIssueThatDoesNotHoldTrunkAsAnUpdate()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "stale", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedWaiting!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("update", row.Kind);
        Assert.Equal("bringing its branch current from main", row.Sentence);
        Assert.Empty(attention.ApprovedHeld!);
    }

    [Fact]
    public async Task Attention_ListsAnApprovedIssueReadyToMerge()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "ready", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedWaiting!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("merge", row.Kind);
        Assert.Equal("its branch holds main and its build passes", row.Sentence);
        Assert.Empty(attention.ApprovedHeld!);
    }

    [Fact]
    public async Task Attention_ListsAnApprovedIssueBehindTheTrunkAsReadyToMerge_WhereItsProjectMergesWithoutUpdating()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).UpdateBeforeMerge = false;
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("task", "behind", merges.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: false);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedWaiting!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("merge", row.Kind);
        Assert.Equal("its branch merges cleanly with main and its build passes", row.Sentence);
    }

    [Fact]
    public async Task Attention_AnswersEmptyApprovedListsOnABoardWithNoMergesColumn()
    {
        var h = await NewAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.ApprovedHeld!);
        Assert.Empty(attention.ApprovedWaiting!);
    }

    // ---- A check row carrying the move into the merge column (HA-2106) ----

    [Fact]
    public async Task Attention_LeavesOutAReviewRowACheckRowWouldCarryIntoTheMergeColumn()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, merges.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean, green, and a check covers the merge", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
        Assert.Equal(0, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_ListsAReviewRow_WhenNoCheckRowCoversTheMove()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        var issue = await h.FileAsync("story", "clean, green, but no check covers the merge", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("clean, green, but no check covers the merge", row.Title);
        Assert.Equal("story", row.Type);
        Assert.Equal("https://forge.example/pulls/1", row.PullRequestUrl);
        Assert.Equal(ReviewBuildStates.Success, row.BuildState);
    }

    [Fact]
    public async Task Attention_StillHoldsBackAConflictedRow_WithTheSettingOnAndACheckRow()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, merges.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "stopped merging, with a check row waiting", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        var row = Assert.Single(attention.Conflicts);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(1, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_StillHoldsBackAFailingBuildRow_WithTheSettingOnAndACheckRow()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, merges.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "red, with a check row waiting", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Failed, ["api"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        var row = Assert.Single(attention.FailingBuilds);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal(1, attention.ReviewsHeldBack);
    }

    [Fact]
    public async Task Attention_ListsAReviewRow_WhenTheSettingIsOff()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();
        h.Db.Playbooks.Add(Playbook(h.Review, merges.Id, "story", "sonnet", isCheck: true));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "clean, green, a check row exists but the setting is off", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Clean, holdsTrunk: true);
        await h.BuildAsync(issue, BuildVerdicts.Passed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.Reviews);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("clean, green, a check row exists but the setting is off", row.Title);
        Assert.Equal("story", row.Type);
        Assert.Equal("https://forge.example/pulls/1", row.PullRequestUrl);
    }

    // ---- Which column review is ----

    [Fact]
    public async Task Attention_FindsTheReviewColumnAfterItIsRenamed()
    {
        var h = await NewAsync();
        await h.RenameAsync(h.Review, "Waiting on Nathan");
        var up = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");

        // Measured, not named: the column immediately left of the first
        // terminal one, whatever anybody has called it.
        Assert.Equal(Key(up), Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews).Key);
    }

    [Fact]
    public async Task Attention_FollowsTheReviewColumnWhenTheBoardIsReordered()
    {
        var h = await NewAsync();
        var moved = await h.FileAsync("story", "in the column that is now last before done", h.InProgress, pullRequestUrl: "https://forge.example/pulls/1");
        await h.FileAsync("story", "in the one that used to be", h.Review, pullRequestUrl: "https://forge.example/pulls/2");

        // The two columns trade places, so "in progress" is now the one
        // immediately left of terminal - and it is the one that answers.
        await h.ReorderAsync(h.InProgress, 36);

        Assert.Equal(Key(moved), Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews).Key);
    }

    /// <summary>
    /// The landmark is measured off the columns the board draws, so a siding
    /// parked between review and done does not become "the column before
    /// terminal" - which would have the panel hunting for pull requests in a
    /// column nothing is ever dispatched from.
    /// </summary>
    [Fact]
    public async Task Attention_IgnoresADeferredColumnWhenItFindsTheReviewColumn()
    {
        var h = await NewAsync();
        var up = await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");
        await h.ShelfAsync(37);

        Assert.Equal(Key(up), Assert.Single(Value(await h.Attention.GetAttention(default)).Reviews).Key);
    }

    /// <summary>
    /// And a shelved ticket is not in review however the board is shaped: the
    /// column it sits in is not the review column, so it is neither listed nor
    /// counted as one waiting for a link.
    /// </summary>
    [Fact]
    public async Task Attention_SaysNothingAboutAShelvedIssue()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        await h.FileAsync("story", "parked with a branch open", shelf, pullRequestUrl: "https://forge.example/pulls/1");

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_AnswersEmptyOnABoardWithNoRoomForAReviewColumn()
    {
        var h = await OneColumnAsync();

        var attention = Value(await h.Attention.GetAttention(default));

        // A board whose only column is terminal has no column left of it. The
        // section draws its empty state; nothing here throws.
        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    // ---- The question half ----

    [Fact]
    public async Task Attention_ListsEveryOpenQuestionInTheHouseOldestFirst()
    {
        var h = await NewAsync();
        var one = await h.FileAsync("story", "asking about scope", h.Todo);
        var two = await h.FileAsync("story", "asking about a name", h.Inbox);
        await h.AskAsync(two, "what should it be called?", at: Now.AddHours(2));
        await h.AskAsync(one, "per-node or global?", at: Now.AddHours(1));

        var questions = Value(await h.Attention.GetAttention(default)).Questions;

        // Answering order, wherever the issue happens to stand: the question
        // that has waited longest is the one holding something up longest.
        Assert.Equal(["per-node or global?", "what should it be called?"], questions.Select(q => q.Body));
        Assert.Equal(Key(one), questions[0].IssueKey);
        Assert.Equal("asking about scope", questions[0].IssueTitle);
    }

    [Fact]
    public async Task Attention_LeavesOutTheQuestionASplitNames_AndNoOther()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "to be split", h.Todo);
        var named = await h.AskAsync(issue, "where does it come apart?");
        await h.AskAsync(issue, "and which colour?");
        var row = await h.Db.Issues.FirstAsync(i => i.Id == issue.Id);
        row.SplitAskedAt = Now;
        row.SplitAskedQuestionId = named.Id;
        await h.Db.SaveChangesAsync();

        var questions = Value(await h.Attention.GetAttention(default)).Questions;

        Assert.Equal("and which colour?", Assert.Single(questions).Body);
    }

    [Fact]
    public async Task Attention_LeavesOutAQuestionSomebodyHasAnswered()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "settled", h.Todo);
        var question = await h.AskAsync(issue, "per-node or global?");
        await h.AnswerAsync(issue, question, "per-node");

        // Open is computed, not stored - the same call the board badges a card
        // with, so this list and that badge cannot disagree.
        Assert.Empty(Value(await h.Attention.GetAttention(default)).Questions);
    }

    /// <summary>
    /// HA-3265: once a ticket stands in a terminal or a deferred column, no section
    /// of the panel that names a ticket carries it - whatever it still has on it
    /// from before (a pull request, a conflict verdict, a no-code reason, a hold, a
    /// stall, a pre-approval). The goose's own findings close on their check's next
    /// sweep, which the check tests pin.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Attention_NamesNoTicketInATerminalOrDeferredColumn_InAnySection(bool deferred)
    {
        var h = await NewAsync();
        var column = deferred ? await h.ShelfAsync(37) : h.Done;
        var pr = await h.FileAsync("story", "had a pull request", column, pullRequestUrl: "https://forge.example/pulls/1");
        pr.PreApproval = PreApprovalLevels.PreApproved;
        pr.Held = true;
        pr.StalledAt = Now.AddMinutes(-5);
        var noCode = await h.FileAsync("task", "needed no change", column);
        noCode.NoCode = "the setting was already right";
        noCode.NoCodeAt = Now;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(pr, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Empty(attention.Conflicts);
        Assert.Empty(attention.Questions);
        Assert.Empty(attention.NoCodeHeld!);
        Assert.Empty(attention.LandingHeld!);
        Assert.Empty(attention.ApprovedHeld!);
        Assert.Empty(attention.ApprovedWaiting!);
        Assert.Empty(attention.Stalled!);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutAQuestionOnAnIssueInATerminalColumn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "shipped", h.Done);
        await h.AskAsync(issue, "per-node or global?");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Questions);
    }

    [Fact]
    public async Task Attention_LeavesOutAQuestionOnADeferredIssue_AndListsItAgainOnceMovedBack()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var issue = await h.FileAsync("story", "parked", shelf);
        await h.AskAsync(issue, "per-node or global?");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Questions);

        issue.StatusId = h.Todo;
        await h.Db.SaveChangesAsync();

        Assert.Single(Value(await h.Attention.GetAttention(default)).Questions);
    }

    // ---- Runners out of usage ----

    [Fact]
    public async Task Attention_ListsALiveRunnerOutOfUsage()
    {
        var h = await NewAsync();
        await h.RunnerAsync("host:/checkouts/one", h.Time.GetUtcNow().AddHours(2));

        var exhausted = Value(await h.Attention.GetAttention(default)).ExhaustedRunners;

        var row = Assert.Single(exhausted!);
        Assert.Equal("host:/checkouts/one", row.Name);
        Assert.Equal(h.Time.GetUtcNow().AddHours(2), row.ExhaustedUntil);
    }

    [Fact]
    public async Task Attention_DoesNotListOneWhoseResetHasPassed()
    {
        var h = await NewAsync();
        await h.RunnerAsync("host:/checkouts/one", h.Time.GetUtcNow().AddHours(-1));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).ExhaustedRunners!);
    }

    [Fact]
    public async Task Attention_DoesNotListOneThatHasGoneQuiet()
    {
        var h = await NewAsync();
        await h.RunnerAsync(
            "host:/checkouts/one", h.Time.GetUtcNow().AddHours(2), lastSeenAt: h.Time.GetUtcNow().AddDays(-1));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).ExhaustedRunners!);
    }

    [Fact]
    public async Task Attention_OrdersExhaustedRunnersBySoonestResetFirst()
    {
        var h = await NewAsync();
        await h.RunnerAsync("host:/checkouts/late", h.Time.GetUtcNow().AddHours(5));
        await h.RunnerAsync("host:/checkouts/soon", h.Time.GetUtcNow().AddHours(1));

        Assert.Equal(
            ["host:/checkouts/soon", "host:/checkouts/late"],
            Value(await h.Attention.GetAttention(default)).ExhaustedRunners!.Select(r => r.Name));
    }

    [Fact]
    public async Task Attention_ListsExhaustedRunnersEvenOnABoardWithNoReviewColumn()
    {
        var h = await OneColumnAsync();
        await h.RunnerAsync("host:/checkouts/one", h.Time.GetUtcNow().AddHours(2));

        var exhausted = Value(await h.Attention.GetAttention(default)).ExhaustedRunners;

        Assert.Single(exhausted!);
    }

    // ---- Runners that are failing (HA-2706) ----

    private static EfPerson APerson(Guid id, PersonRole role) =>
        new() { Id = id, Name = "Ann", Role = role, CreatedAt = Now, UpdatedAt = Now };

    /// <summary>The wall up, and a signed-in person calling.</summary>
    private static void SignedInAs(Harness h, Guid id, PersonRole role)
    {
        h.Auth.Enabled = true;
        h.Caller.Person = APerson(id, role);
        h.Actors.Principal = new Actor(ActorKind.Person, id, "Ann");
    }

    /// <summary>The wall up, and a key calling - whose owner, if it has one, is who it is sent for.</summary>
    private static void CallingAsKey(Harness h, Guid? owner, PersonRole ownerRole = PersonRole.User)
    {
        h.Auth.Enabled = true;
        h.Caller.ApiKey = new EfApiKey
        {
            Id = Guid.NewGuid(), Name = "reader", Prefix = "p", Hash = [1], CreatedAt = Now,
            OwnerPersonId = owner, Owner = owner is { } id ? APerson(id, ownerRole) : null,
        };
        h.Actors.Principal = owner is { } who ? new Actor(ActorKind.Person, who, "Ann") : null;
    }

    /// <summary>A live runner on a key held by <paramref name="owner"/>, with one open failure of <paramref name="kind"/>.</summary>
    private static async Task<EfApiKey> FailingRunnerAsync(
        Harness h, string name, Guid? owner, string kind = RunnerFailureKinds.Forge, string? why = "gh: not logged in",
        TimeSpan? began = null, bool ended = false)
    {
        var key = await h.AddKeyAsync(name, owner);
        var at = $"host:/checkouts/{name}";
        await h.AddSessionAsync(key, at);
        await h.FailAsync(key, at, kind, why, began ?? TimeSpan.FromMinutes(10), ended);
        return key;
    }

    private static IReadOnlyList<AttentionRunnerFailureDto> Failures(ActionResult<AttentionDto> result) =>
        Value(result).RunnerFailures!;

    [Fact]
    public async Task Attention_SendsTheOwnerTheirRunnersFailure()
    {
        var h = await NewAsync();
        var ann = Guid.NewGuid();
        await FailingRunnerAsync(h, "one", ann);
        SignedInAs(h, ann, PersonRole.User);

        var row = Assert.Single(Failures(await h.Attention.GetAttention(default)));

        Assert.Equal("one", row.Name);
        Assert.Equal("host:/checkouts/one", row.Where);
        Assert.Equal(RunnerFailureKinds.Forge, row.Kind);
        Assert.Equal("gh: not logged in", row.Why);
        Assert.Equal(Now - TimeSpan.FromMinutes(10), row.BeganAt);
    }

    [Fact]
    public async Task Attention_DoesNotSendAnotherPersonTheFailure()
    {
        var h = await NewAsync();
        await FailingRunnerAsync(h, "one", Guid.NewGuid());
        SignedInAs(h, Guid.NewGuid(), PersonRole.User);

        Assert.Empty(Failures(await h.Attention.GetAttention(default)));
    }

    [Fact]
    public async Task Attention_DoesNotSendAnAdminAnotherPersonsRunner()
    {
        var h = await NewAsync();
        await FailingRunnerAsync(h, "one", Guid.NewGuid());
        SignedInAs(h, Guid.NewGuid(), PersonRole.Admin);

        Assert.Empty(Failures(await h.Attention.GetAttention(default)));
    }

    [Fact]
    public async Task Attention_SendsAnAdminAnOwnerlessRunnersFailure()
    {
        var h = await NewAsync();
        await FailingRunnerAsync(h, "one", null);
        SignedInAs(h, Guid.NewGuid(), PersonRole.Admin);

        Assert.Equal("one", Assert.Single(Failures(await h.Attention.GetAttention(default))).Name);
    }

    [Fact]
    public async Task Attention_DoesNotSendAnOrdinaryPersonAnOwnerlessRunner()
    {
        var h = await NewAsync();
        await FailingRunnerAsync(h, "one", null);
        SignedInAs(h, Guid.NewGuid(), PersonRole.User);

        Assert.Empty(Failures(await h.Attention.GetAttention(default)));
    }

    [Fact]
    public async Task Attention_SendsEverybodyEveryFailureWithTheWallOff()
    {
        var h = await NewAsync();
        await FailingRunnerAsync(h, "owned", Guid.NewGuid());
        await FailingRunnerAsync(h, "ownerless", null);

        Assert.Equal(
            ["owned", "ownerless"],
            Failures(await h.Attention.GetAttention(default)).Select(r => r.Name).Order());
    }

    [Fact]
    public async Task Attention_SendsNoneForARunnerThatWentQuiet()
    {
        var h = await NewAsync();
        var ann = Guid.NewGuid();
        await FailingRunnerAsync(h, "one", ann);
        SignedInAs(h, ann, PersonRole.User);
        Assert.Single(Failures(await h.Attention.GetAttention(default)));

        h.Time.Advance(TimeSpan.FromDays(1));

        Assert.Empty(Failures(await h.Attention.GetAttention(default)));
    }

    [Fact]
    public async Task Attention_SendsNoneForAFailureThatEnded()
    {
        var h = await NewAsync();
        var ann = Guid.NewGuid();
        await FailingRunnerAsync(h, "one", ann, ended: true);
        SignedInAs(h, ann, PersonRole.User);

        Assert.Empty(Failures(await h.Attention.GetAttention(default)));
    }

    [Fact]
    public async Task Attention_SendsAKeyWhatItsOwnerWouldBeSent()
    {
        var h = await NewAsync();
        var ann = Guid.NewGuid();
        await FailingRunnerAsync(h, "mine", ann);
        await FailingRunnerAsync(h, "theirs", Guid.NewGuid());
        await FailingRunnerAsync(h, "nobodys", null);
        CallingAsKey(h, ann);

        Assert.Equal(["mine"], Failures(await h.Attention.GetAttention(default)).Select(r => r.Name));
    }

    [Fact]
    public async Task Attention_SendsAKeyWhoseOwnerIsAnAdminTheOwnerlessToo()
    {
        var h = await NewAsync();
        var ann = Guid.NewGuid();
        await FailingRunnerAsync(h, "mine", ann);
        await FailingRunnerAsync(h, "theirs", Guid.NewGuid());
        await FailingRunnerAsync(h, "nobodys", null);
        CallingAsKey(h, ann, PersonRole.Admin);

        Assert.Equal(
            ["mine", "nobodys"],
            Failures(await h.Attention.GetAttention(default)).Select(r => r.Name).Order());
    }

    [Fact]
    public async Task Attention_SendsAKeyThatBelongsToNobodyOnlyTheOwnerlessRunners()
    {
        var h = await NewAsync();
        await FailingRunnerAsync(h, "mine", Guid.NewGuid());
        await FailingRunnerAsync(h, "nobodys", null);
        CallingAsKey(h, null);

        Assert.Equal(["nobodys"], Failures(await h.Attention.GetAttention(default)).Select(r => r.Name));
    }

    [Fact]
    public async Task Attention_AnswersAnEmptyListNotNullWhenNothingFails()
    {
        var h = await NewAsync();

        var none = Failures(await h.Attention.GetAttention(default));

        Assert.NotNull(none);
        Assert.Empty(none);
    }

    [Fact]
    public async Task Attention_SendsFailuresEvenOnABoardWithNoReviewColumn()
    {
        var h = await OneColumnAsync();
        await FailingRunnerAsync(h, "one", null);

        Assert.Single(Failures(await h.Attention.GetAttention(default)));
    }

    [Fact]
    public async Task Attention_ListsSeveralFailuresLongestStandingFirst()
    {
        var h = await NewAsync();
        var ann = Guid.NewGuid();
        var key = await FailingRunnerAsync(h, "one", ann, RunnerFailureKinds.Signing, "no key", TimeSpan.FromMinutes(5));
        await h.FailAsync(key, "host:/checkouts/one", RunnerFailureKinds.Forge, "not logged in", TimeSpan.FromHours(3), false);
        await FailingRunnerAsync(h, "two", ann, RunnerFailureKinds.AgentSignedOut, null, TimeSpan.FromHours(1));
        SignedInAs(h, ann, PersonRole.User);

        var rows = Failures(await h.Attention.GetAttention(default));

        Assert.Equal(
            [("one", RunnerFailureKinds.Forge), ("two", RunnerFailureKinds.AgentSignedOut), ("one", RunnerFailureKinds.Signing)],
            rows.Select(r => (r.Name, r.Kind)));
    }

    // ---- A move no live runner can take (HA-2013) ----

    // The board's three playbooks, the implementation move running on <model>:
    // without them every row folds "no playbook covers it".
    private static async Task WaitingBoardAsync(Harness h, string model)
    {
        h.Db.AddRange(
            Playbook(h.Todo, h.InProgress, "", model),
            Playbook(h.InProgress, h.Review, "", "sonnet"));
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task WaitingOnARunner_ListsAMoveEveryLiveRunnerLacksTheModelFor_UntilOneOffersIt()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        var issue = await h.FileAsync("task", "needs fable", h.Todo);
        await h.RunnerAsync("host:/one", null, models: ["haiku", "sonnet"], agent: "claude");
        await h.RunnerAsync("host:/two", null, models: ["sonnet"], agent: "claude");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(new WaitingOnARunnerDto(Key(issue), "needs fable", "task", "todo", "no live runner offers fable"), row);

        await h.RunnerAsync("host:/three", null, models: ["sonnet", "fable"], agent: "claude");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ARequiredLocalModelNoLiveRunnerLists_SaysSo_UntilOneDoes()
    {
        var h = await NewAsync();
        var row = Playbook(h.Todo, h.InProgress, "", "sonnet");
        row.LocalModel = "alpha:1b";
        h.Db.AddRange(row, Playbook(h.InProgress, h.Review, "", "sonnet"));
        var issue = await h.FileAsync("task", "stays on this machine", h.Todo);
        issue.LocalModel = LocalModelLevels.Require;
        await h.Db.SaveChangesAsync();
        await h.RunnerAsync("host:/cloud", null, models: ["haiku", "sonnet"], agent: "claude");
        await h.RunnerAsync("host:/local", null, models: ["beta:2b"], agent: "ollama");

        var waiting = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(
            new WaitingOnARunnerDto(Key(issue), "stays on this machine", "task", "todo", "requires alpha:1b locally - no live runner lists it"),
            waiting);

        await h.RunnerAsync("host:/local-two", null, models: ["alpha:1b", "beta:2b"], agent: "ollama");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_CountsNoRunnerThatIsStalePausedOrExhausted()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await h.FileAsync("task", "needs fable", h.Todo);
        await h.RunnerAsync("host:/stale", null, lastSeenAt: h.Time.GetUtcNow().AddDays(-1), models: ["sonnet"], agent: "claude");
        await h.RunnerAsync("host:/paused", null, models: ["sonnet"], agent: "claude", state: "paused");
        await h.RunnerAsync("host:/spent", h.Time.GetUtcNow().AddHours(2), models: ["sonnet"], agent: "claude");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);

        // The control: the same runner, live, is what makes it a row.
        await h.RunnerAsync("host:/live", null, models: ["sonnet"], agent: "claude");
        Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_NamesTheDependenciesNoLiveRunnerHas()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", new DeclaredDependency("pwsh", "7"), new DeclaredDependency("playwright-browsers", null));
        // The move into implementation is never folded on a dependency, so the
        // issue stands in progress: its move to review is code-gated.
        var issue = await h.FileAsync("task", "needs a toolchain", h.InProgress);
        await h.RunnerAsync("host:/one", null, has: ["dotnet@10"]);
        await h.RunnerAsync("host:/two", null, has: ["node@22"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("in progress", row.Move);
        Assert.Equal("no live runner has playwright-browsers and pwsh 7 or newer", row.Missing);

        await h.RunnerAsync("host:/three", null, has: ["pwsh@7.4", "playwright-browsers"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ADeclarationWithNoLiveRunnerRaisesNothing()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", new DeclaredDependency("pwsh", "7"));
        await h.FileAsync("task", "needs a toolchain", h.InProgress);

        // Nobody is live, so that is the no-runner condition and not this one.
        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ADeclarationOneOfTwoRunnersMeetsRaisesNothing()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", new DeclaredDependency("pwsh", "7"));
        await h.FileAsync("task", "needs a toolchain", h.InProgress);
        await h.RunnerAsync("host:/lacks", null, has: ["dotnet@10"]);
        await h.RunnerAsync("host:/meets", null, has: ["pwsh@7.4"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_NeverCountsARunnerThatDeclaredNothingAsLackingIt()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await h.FileAsync("task", "needs fable", h.Todo);
        await h.RunnerAsync("host:/profiled", null, models: ["sonnet"], agent: "claude");
        await h.RunnerAsync("host:/unprofiled", null);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ASplitFleetListsNothing()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", new DeclaredDependency("pwsh", "7"));
        await h.FileAsync("task", "needs both", h.Todo);

        // One runner has the tool but not the model, the other the model but not the tool.
        await h.RunnerAsync("host:/tool", null, models: ["sonnet"], agent: "claude", has: ["pwsh@7"]);
        await h.RunnerAsync("host:/model", null, models: ["fable"], agent: "claude", has: ["dotnet@10"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    // ---- ... and one that signs its commits, where the project allows only signed ones ----

    private static async Task SignedOnlyAsync(Harness h)
    {
        foreach (var project in await h.Db.Projects.ToListAsync())
            project.AllowsUnsignedCommits = false;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task WaitingOnARunner_ASignedOnlyProjectNoLiveRunnerSignsFor_SaysSo_UntilOneDoes()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        await SignedOnlyAsync(h);
        var issue = await h.FileAsync("task", "signed only", h.Todo);
        await h.RunnerAsync("host:/one", null, models: ["sonnet"], agent: "claude");
        var off = await h.AddKeyAsync("signs-nothing");
        await h.AddSessionAsync(off, "host:/two", signing: "off");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(
            new WaitingOnARunnerDto(Key(issue), "signed only", "task", "todo", "no live runner signs its commits"), row);

        var works = await h.AddKeyAsync("signs-fine");
        await h.AddSessionAsync(works, "host:/three", signing: "works");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ARunnerThatNeverSaid_CountsAsNotSigning_EvenWhenItDeclaredNothingElse()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        await SignedOnlyAsync(h);
        await h.FileAsync("task", "signed only", h.Todo);

        // An unprofiled fleet is spared the scans, but not where a project asks for signing.
        await h.RunnerAsync("host:/unprofiled", null);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal("no live runner signs its commits", row.Missing);
    }

    [Fact]
    public async Task WaitingOnARunner_ASigningGapJoinsAModelGap_WithASemicolon()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await SignedOnlyAsync(h);
        await h.FileAsync("task", "needs fable and a signature", h.Todo);
        await h.RunnerAsync("host:/one", null, models: ["sonnet"], agent: "claude");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal("no live runner offers fable; no live runner signs its commits", row.Missing);
    }

    [Fact]
    public async Task WaitingOnARunner_ASplitFleetOnSigningAndModelListsNothing()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await SignedOnlyAsync(h);
        await h.FileAsync("task", "needs both", h.Todo);

        // One runner signs but lacks the model, the other has the model but does not sign.
        var signs = await h.AddKeyAsync("signs");
        await h.AddSessionAsync(signs, "host:/signs", agent: "claude", signing: "works");
        await h.RunnerAsync("host:/model", null, models: ["fable"], agent: "claude");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ALoopStoodDownForATakeover_IsNotALiveRunner()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        await SignedOnlyAsync(h);
        await h.FileAsync("task", "signed only", h.Todo);
        await h.RunnerAsync("host:/one", null, models: ["sonnet"], agent: "claude");
        var signs = await h.AddKeyAsync("signs");
        await h.AddSessionAsync(signs, "host:/signs", signing: "works", holding: Guid.NewGuid());

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal("no live runner signs its commits", row.Missing);
    }

    [Fact]
    public async Task WaitingOnARunner_AProjectThatAllowsUnsignedCommits_NeverNamesSigning()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await h.FileAsync("task", "needs fable", h.Todo);
        await h.RunnerAsync("host:/one", null, models: ["sonnet"], agent: "claude");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal("no live runner offers fable", row.Missing);
    }

    // ---- ... and one whose forge works, where a step ends in a pull request ----

    private static async Task ForgeRunnerAsync(Harness h, string name, string? forge, string? forgeWhy = null, string? models = null)
    {
        var key = await h.AddKeyAsync(name);
        await h.AddSessionAsync(key, $"host:/{name}", agent: models is null ? null : "claude", forge: forge, forgeWhy: forgeWhy, models: models);
    }

    [Fact]
    public async Task WaitingOnARunner_AStepEveryLiveRunnerFailsItsForgeFor_SaysSo_UntilOneWorks()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var issue = await h.FileAsync("task", "ends in a pull request", h.InProgress);
        await ForgeRunnerAsync(h, "gh-out-one", "fails", "not logged in");
        await ForgeRunnerAsync(h, "gh-out-two", "fails");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(
            new WaitingOnARunnerDto(Key(issue), "ends in a pull request", "task", "in progress", "no live runner can open a pull request"), row);

        await ForgeRunnerAsync(h, "gh-fine", "works");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ARunnerThatNeverSaidItsForge_EmptiesTheList()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        await h.FileAsync("task", "ends in a pull request", h.InProgress);
        await ForgeRunnerAsync(h, "gh-out", "fails");

        Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);

        // Every runner in service is older than the check: silence is not a failure.
        await h.RunnerAsync("host:/older", null);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_AForgeGapJoinsAModelGap_WithASemicolon()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        await h.FileAsync("task", "needs sonnet and a forge", h.InProgress);
        await ForgeRunnerAsync(h, "gh-out", "fails", models: "haiku");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal("no live runner offers sonnet; no live runner can open a pull request", row.Missing);
    }

    [Fact]
    public async Task WaitingOnARunner_AProjectThatLandsOnItsTrunk_NeverNamesTheForge()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        foreach (var project in await h.Db.Projects.ToListAsync())
            project.Landing = Landings.Trunk;
        await h.Db.SaveChangesAsync();
        await h.FileAsync("task", "lands on the trunk", h.InProgress);
        await ForgeRunnerAsync(h, "gh-out", "fails");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task RunnerCapacity_ARunnerWhoseForgeFails_IsNotATaker_AndItsReasonIsTheForgeSentence()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var issue = await h.FileAsync("task", "one", h.InProgress);
        await ForgeRunnerAsync(h, "gh-out", "fails", "not logged in");
        await ForgeRunnerAsync(h, "gh-fine", "works");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Equal(["gh-fine"], row.Takers);
        Assert.Equal(
            [new RunnerReasonDto("gh-out", $"{Key(issue)} ends in a pull request - gh-out cannot reach its forge (gh said: not logged in)")],
            row.Reasons);
    }

    [Fact]
    public async Task WaitingOnARunner_AnEmptyFleetAnswersEmpty_AndSoDoesABoardWhereEveryGapIsMet()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await h.FileAsync("task", "needs fable", h.Todo);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);

        await h.RunnerAsync("host:/one", null, models: ["fable"], agent: "claude");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_IsOrderedByTierThenRank()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        var late = await h.FileAsync("task", "late normal", h.Todo, rank: 4096);
        var early = await h.FileAsync("task", "early normal", h.Todo, rank: 1024);
        var urgent = await h.FileAsync("task", "urgent", h.Todo, rank: 8192);
        urgent.Priority = PriorityLevels.Expedited;
        await h.Db.SaveChangesAsync();
        await h.RunnerAsync("host:/one", null, models: ["sonnet"], agent: "claude");

        Assert.Equal(
            [Key(urgent), Key(early), Key(late)],
            Value(await h.Attention.GetAttention(default)).WaitingOnARunner!.Select(r => r.Key));
    }

    [Fact]
    public async Task WaitingOnARunner_IsAnsweredEvenOnABoardWithNoReviewColumn()
    {
        var h = await OneColumnAsync();

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    // ---- A runner that refuses the model does not offer it ----

    /// <summary>A live runner whose key refuses <paramref name="refused"/>: the key, its config row and its beat, the join a pass reads.</summary>
    private static async Task RefusingRunnerAsync(
        Harness h, string name, string[] refused, string[]? models = null, string? agent = null, string[]? has = null)
    {
        var key = await h.AddKeyAsync(name);
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig
        {
            ApiKeyId = key.Id, RefusedModels = RunnerTagColumn.Write(refused), UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        await h.RunnerAsync(name, null, models: models, agent: agent, has: has);
    }

    [Fact]
    public async Task WaitingOnARunner_ListsAMoveEveryLiveRunnerRefuses_UntilOneDoesNot()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        var issue = await h.FileAsync("task", "needs fable", h.Todo);
        await RefusingRunnerAsync(h, "refuses-one", ["fable"]);
        await RefusingRunnerAsync(h, "refuses-two", ["fable", "opus"]);

        // Neither declared a model: the refusal alone is what folds the row.
        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(new WaitingOnARunnerDto(Key(issue), "needs fable", "task", "todo", "no live runner offers fable"), row);

        await RefusingRunnerAsync(h, "refuses-another-model", ["opus"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ARunnerThatOffersTheModelButRefusesIt_DoesNotOfferIt()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await h.FileAsync("task", "needs fable", h.Todo);
        await RefusingRunnerAsync(h, "offers-and-refuses", ["fable"], models: ["sonnet", "fable"], agent: "claude");
        await h.RunnerAsync("lacks-it", null, models: ["sonnet"], agent: "claude");

        Assert.Equal(
            "no live runner offers fable",
            Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!).Missing);
    }

    [Fact]
    public async Task WaitingOnARunner_ARunnerThatNeverDeclaredModelsAndRefusesNothing_IsNeverCountedAsLackingThem()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        await h.FileAsync("task", "needs fable", h.Todo);
        await RefusingRunnerAsync(h, "refuses", ["fable"]);
        await h.RunnerAsync("unprofiled", null);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_AnAliasRefusalCoversAPinnedIdOfThatAlias()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "claude-opus-5-5");
        var issue = await h.FileAsync("task", "pinned to opus", h.Todo);
        await RefusingRunnerAsync(h, "refuses", ["opus"], agent: "claude");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("no live runner offers claude-opus-5-5", row.Missing);

        // The wrong agent still keeps the sentence it has always had.
        await h.RunnerAsync("codex-box", null, models: ["haiku"], agent: "codex");
        Assert.Equal(
            "no live runner offers claude-opus-5-5",
            Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!).Missing);
    }

    [Fact]
    public async Task WaitingOnARunner_APinnedIdNoRunnerListsIsWaiting_AndARunnerWithAnEmptyListEmptiesIt()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "alpha:1b");
        var issue = await h.FileAsync("task", "pinned to a pulled model", h.Todo);
        await h.RunnerAsync("has-beta", null, models: ["beta:2b"], agent: "ollama");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("no live runner offers alpha:1b", row.Missing);

        // A runner whose list was never read is not a runner with nothing.
        await h.RunnerAsync("unread", null, models: [], agent: "ollama");
        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ASplitFleetWithARefusalListsNothing()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "fable");
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", new DeclaredDependency("pwsh", "7"));
        await h.FileAsync("task", "needs both", h.Todo);

        // One runner has the tool but refuses the model, the other offers the model but lacks the tool.
        await RefusingRunnerAsync(h, "tool", ["fable"], has: ["pwsh@7"]);
        await h.RunnerAsync("model", null, models: ["fable"], agent: "claude", has: ["dotnet@10"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task RunnerCapacity_ARefusingRunnerIsNotATaker_AndItsReasonIsTheRefusalSentence()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var issue = await h.FileAsync("task", "one", h.InProgress);
        await RefusingRunnerAsync(h, "host-a", ["sonnet"]);
        await h.RunnerAsync("host-b", null);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Equal(["host-b"], row.Takers);
        Assert.Equal(
            [new RunnerReasonDto("host-a", ModelFamilies.Refused(Key(issue), "in progress", "sonnet", "host-a"))],
            row.Reasons);
    }

    [Fact]
    public async Task RunnerCapacity_EveryRunnerRefusing_ListsNoTakerAndBothReasons()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var issue = await h.FileAsync("task", "one", h.InProgress);
        await RefusingRunnerAsync(h, "host-a", ["sonnet"]);
        await RefusingRunnerAsync(h, "host-b", ["claude-sonnet-5-5", "sonnet"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Empty(row.Takers);
        Assert.Equal(
            [
                new RunnerReasonDto("host-a", ModelFamilies.Refused(Key(issue), "in progress", "sonnet", "host-a")),
                new RunnerReasonDto("host-b", ModelFamilies.Refused(Key(issue), "in progress", "sonnet", "host-b")),
            ],
            row.Reasons);
    }

    // ---- A session-only peer, and a beat beside a session of one key (HA-2036) ----

    [Fact]
    public async Task WaitingOnARunner_ASessionOnlyRunnerWithTheWrongAgent_ListsTheRow_AndASecondWithTheRightOneEmptiesIt()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "claude-opus-5");
        var issue = await h.FileAsync("task", "pinned to claude", h.Todo);

        var key = await h.AddKeyAsync("session-only");
        await h.AddSessionAsync(key, "here:/one", agent: "codex");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("pinned to claude-opus-5 - no live runner's agent is claude", row.Missing);

        await h.AddSessionAsync(key, "here:/two", agent: "claude");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    [Fact]
    public async Task WaitingOnARunner_ABeatAndASessionOfOneKey_AreTwoPeersNeverOne()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "claude-opus-5");
        var issue = await h.FileAsync("task", "pinned to claude", h.Todo);

        // The beat is paused, so it is not itself a live peer - but its row
        // still exists under the same key, and a live session of that key
        // is judged on its own, not folded away by the beat beside it.
        var key = await h.AddKeyAsync("mixed");
        await h.RunnerAsync(key.Name, null, state: "paused");
        await h.AddSessionAsync(key, "here:/one", agent: "codex");

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
        Assert.Equal(Key(issue), row.Key);

        await h.AddSessionAsync(key, "here:/two", agent: "claude");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).WaitingOnARunner!);
    }

    // ---- Runner capacity: projects whose clear steps one runner, or none, can take ----

    private static string NeedsSentence(EfHatchIssue issue, string needs, string canonicals, string has) =>
        $"{Key(issue)} needs {needs} ({canonicals}'s {DependencyDeclaration.Path}) - this runner has {has}";

    private static async Task<EfHatchProjectRepository> NeedingDotnetTenAsync(Harness h)
    {
        await WaitingBoardAsync(h, "sonnet");
        var repo = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(repo, "main", new DeclaredDependency("dotnet", "10"));
        return repo;
    }

    [Fact]
    public async Task RunnerCapacity_ListsAProjectOneRunnerCanTake_WithTheOtherRunnersReason()
    {
        var h = await NewAsync();
        var repo = await NeedingDotnetTenAsync(h);
        var first = await h.FileAsync("task", "one", h.InProgress, rank: 3000);
        var third = await h.FileAsync("task", "two", h.InProgress, rank: 1000);
        var second = await h.FileAsync("task", "three", h.InProgress, rank: 2000);
        await h.RunnerAsync("host:/a", null, has: ["dotnet@8"]);
        await h.RunnerAsync("host:/b", null, has: ["dotnet@10"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Equal("AER", row.ProjectKey);
        Assert.Equal(3, row.Steps);
        Assert.Equal([Key(third), Key(second), Key(first)], row.Keys);
        Assert.Equal(["host:/b"], row.Takers);
        Assert.Equal(
            [new RunnerReasonDto("host:/a", NeedsSentence(third, "dotnet 10 or newer", repo.Canonical, "dotnet 8"))],
            row.Reasons);
    }

    [Fact]
    public async Task RunnerCapacity_DoesNotCountARunnerWhoseLoopHasStoodDownForATakeover()
    {
        var h = await NewAsync();
        await NeedingDotnetTenAsync(h);
        await h.FileAsync("task", "one", h.InProgress);
        var first = await h.AddKeyAsync("host:/a");
        var second = await h.AddKeyAsync("host:/b");
        await h.AddSessionAsync(first, "host:/a", has: ["dotnet@10"], clones: true);
        await h.AddSessionAsync(second, "host:/b", has: ["dotnet@10"], clones: true);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        // The second loop still beats as running, but a conversation holds its machine.
        var session = await h.Db.RunnerSessions.SingleAsync(x => x.ApiKeyId == second.Id);
        session.HoldingTakeoverId = Guid.NewGuid();
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);
        Assert.Equal(["host:/a"], row.Takers);
    }

    [Fact]
    public async Task RunnerCapacity_ListsAProjectNoRunnerCanTake_NamingBoth()
    {
        var h = await NewAsync();
        var repo = await NeedingDotnetTenAsync(h);
        var issue = await h.FileAsync("task", "one", h.InProgress);
        await h.RunnerAsync("host:/b", null, has: ["dotnet@8"]);
        await h.RunnerAsync("host:/a", null, has: ["dotnet@8"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Empty(row.Takers);
        var sentence = NeedsSentence(issue, "dotnet 10 or newer", repo.Canonical, "dotnet 8");
        Assert.Equal([new RunnerReasonDto("host:/a", sentence), new RunnerReasonDto("host:/b", sentence)], row.Reasons);
    }

    [Fact]
    public async Task RunnerCapacity_IsEmptyNotNull_WhenTwoRunnersCanTakeIt()
    {
        var h = await NewAsync();
        await NeedingDotnetTenAsync(h);
        await h.FileAsync("task", "one", h.InProgress);
        await h.RunnerAsync("host:/a", null, has: ["dotnet@10"]);
        await h.RunnerAsync("host:/b", null, has: ["dotnet@10"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);
    }

    [Fact]
    public async Task RunnerCapacity_ListsOnlyTheProjectTheRunnersCannotServe()
    {
        var h = await NewAsync();
        await WaitingBoardAsync(h, "sonnet");
        var aer = await h.BindRepositoryAsync("https://example.com/o/r", "main");
        await h.DependencyFileAsync(aer, "main");
        var other = await h.AddProjectAsync("OTH");
        var oth = await h.BindRepositoryAsync("https://example.com/o/other", "main", other);
        await h.DependencyFileAsync(oth, "main", new DeclaredDependency("dotnet", "10"));
        await h.FileAsync("task", "fine anywhere", h.InProgress);
        await h.FileAsync("task", "needs dotnet 10", h.InProgress, projectId: other);
        await h.RunnerAsync("host:/a", null, has: ["dotnet@8"]);
        await h.RunnerAsync("host:/b", null, has: ["dotnet@8"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Equal("OTH", row.ProjectKey);
        Assert.Equal(1, row.Steps);
    }

    [Fact]
    public async Task RunnerCapacity_IsEmpty_WhereNoRunnerIsLive()
    {
        var h = await NewAsync();
        await NeedingDotnetTenAsync(h);
        await h.FileAsync("task", "one", h.InProgress);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);
    }

    [Fact]
    public async Task RunnerCapacity_DoesNotCountAStepStillInTodo()
    {
        var h = await NewAsync();
        await NeedingDotnetTenAsync(h);
        await h.FileAsync("task", "not started", h.Todo);
        await h.RunnerAsync("host:/a", null, has: ["dotnet@8"]);
        await h.RunnerAsync("host:/b", null, has: ["dotnet@8"]);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);
    }

    [Fact]
    public async Task RunnerCapacity_NamesTheFirstTenSteps_AndCountsAll()
    {
        var h = await NewAsync();
        await NeedingDotnetTenAsync(h);
        for (var i = 0; i < 12; i++)
            await h.FileAsync("task", $"step {i}", h.InProgress, rank: 1000 + i);
        await h.RunnerAsync("host:/a", null, has: ["dotnet@8"]);
        await h.RunnerAsync("host:/b", null, has: ["dotnet@10"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).RunnerCapacity!);

        Assert.Equal(12, row.Steps);
        Assert.Equal(10, row.Keys.Count);
    }

    // ---- The trunk half (HA-95) ----

    [Fact]
    public async Task Attention_ListsAFailedTrunkBuild()
    {
        var h = await NewAsync();
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api", "CI"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).TrunkBuilds!);

        Assert.Equal("main", row.Trunk);
        Assert.Equal("forge.example/owner/repo", row.Canonical);
        Assert.Equal(["api", "CI"], row.Failing.Select(f => f.Name));
        Assert.Null(row.BugIssueKey);
    }

    [Fact]
    public async Task Attention_NamesTheProjectThatBindsAFailedTrunk_AndNoneWhereNoneDoes()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://forge.example/owner/repo");
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"], remote: "forge.example/owner/unbound");

        var rows = Value(await h.Attention.GetAttention(default)).TrunkBuilds!;

        Assert.Equal("AER", Assert.Single(rows, r => r.Canonical == "forge.example/owner/repo").ProjectKey);
        Assert.Null(Assert.Single(rows, r => r.Canonical == "forge.example/owner/unbound").ProjectKey);
    }

    [Fact]
    public async Task Attention_ListsAPendingTrunkBuildThatAlreadyCarriesAFailingCheck()
    {
        var h = await NewAsync();
        await h.TrunkAsync(BuildVerdicts.Pending, failing: ["api"]);

        Assert.Single(Value(await h.Attention.GetAttention(default)).TrunkBuilds!);
    }

    [Theory]
    [InlineData(BuildVerdicts.Passed)]
    [InlineData(BuildVerdicts.None)]
    public async Task Attention_DoesNotListAPassedOrANoneTrunkBuild(string verdict)
    {
        var h = await NewAsync();
        await h.TrunkAsync(verdict);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).TrunkBuilds!);
    }

    [Fact]
    public async Task Attention_DoesNotListAPendingTrunkBuildWithNothingFailedYet()
    {
        var h = await NewAsync();
        await h.TrunkAsync(BuildVerdicts.Pending);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).TrunkBuilds!);
    }

    [Fact]
    public async Task Attention_CarriesTheAttachedBugsKey()
    {
        var h = await NewAsync();
        var bug = await h.FileAsync("bug", "Build failing on main", h.Inbox);
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"], bugIssueId: bug.Id);

        Assert.Equal(Key(bug), Assert.Single(Value(await h.Attention.GetAttention(default)).TrunkBuilds!).BugIssueKey);
    }

    [Fact]
    public async Task Attention_OrdersTrunkBuildsByCanonicalThenTrunk()
    {
        var h = await NewAsync();
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["a"], remote: "forge.example/owner/repo", trunk: "release");
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["a"], remote: "forge.example/owner/repo", trunk: "main");
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["a"], remote: "forge.example/owner/another");

        var rows = Value(await h.Attention.GetAttention(default)).TrunkBuilds!;

        Assert.Equal(
            [("forge.example/owner/another", "main"), ("forge.example/owner/repo", "main"), ("forge.example/owner/repo", "release")],
            rows.Select(r => (r.Canonical, r.Trunk)));
    }

    [Fact]
    public async Task Attention_ListsAFailedTrunkBuild_EvenOnABoardWithNoRoomForAReviewColumn()
    {
        var h = await OneColumnAsync();
        await h.TrunkAsync(BuildVerdicts.Failed, failing: ["api"]);

        Assert.Single(Value(await h.Attention.GetAttention(default)).TrunkBuilds!);
    }

    // ---- The trunk-landing half ----

    private static readonly string Landed = new('2', 40);

    /// <summary>A trunk-landing issue in review whose landing the trunk's build, in the given verdict, is read on.</summary>
    private static async Task<EfHatchIssue> LandedAsync(Harness h, string? verdict, string? sha = null)
    {
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "landed", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: sha ?? Landed);
        if (verdict is not null) await h.TrunkAsync(verdict);
        return issue;
    }

    [Fact]
    public async Task Attention_ListsALandingWhoseTrunkBuildFailedAfterItLanded()
    {
        var h = await NewAsync();
        var issue = await LandedAsync(h, BuildVerdicts.Failed);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.LandingHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Equal("landed", row.Title);
        Assert.Equal("story", row.Type);
        Assert.Contains("failed after it landed", row.Sentence);
        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);

        // The trunk's own row is a separate list, and stays in it.
        Assert.Single(attention.TrunkBuilds!);
    }

    [Fact]
    public async Task Attention_ListsALandingWhoseTrunkRanNoChecksOnceTheSettleWindowHasPassed()
    {
        var h = await NewAsync();
        var issue = await LandedAsync(h, BuildVerdicts.None);

        // Inside the window the checks may yet start: the loop's, not a person's.
        Assert.Empty(Value(await h.Attention.GetAttention(default)).LandingHeld!);

        h.Time.Advance(TimeSpan.FromMinutes(11));

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).LandingHeld!);
        Assert.Equal(Key(issue), row.Key);
        Assert.Contains("no checks ran there", row.Sentence);
    }

    [Fact]
    public async Task Attention_LeavesOutALandingWithNoChecksOnAProjectThatRequiresNone()
    {
        var h = await NewAsync();
        await LandedAsync(h, BuildVerdicts.None);
        await h.SetLandingAsync(checksRequired: false);
        h.Time.Advance(TimeSpan.FromMinutes(11));

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.LandingHeld!);
        Assert.Empty(attention.Reviews);
    }

    [Fact]
    public async Task Attention_LeavesOutALandingThatPassesAndOneStillPending()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var passed = await h.FileAsync("story", "passed", h.Review);
        var unseen = await h.FileAsync("story", "unseen", h.Review);
        var unread = await h.FileAsync("story", "unread", h.Review);
        var building = await h.FileAsync("story", "building", h.Review);
        await h.LandingAsync(passed, Landed, containedBy: Landed, remote: "forge.example/owner/passed");
        await h.TrunkAsync(BuildVerdicts.Passed, remote: "forge.example/owner/passed");
        await h.LandingAsync(unseen, Landed, remote: "forge.example/owner/unseen");
        await h.LandingAsync(unread, Landed, containedBy: Landed, remote: "forge.example/owner/unread");
        await h.LandingAsync(building, Landed, containedBy: Landed, remote: "forge.example/owner/building");
        await h.TrunkAsync(BuildVerdicts.Pending, remote: "forge.example/owner/building");

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.LandingHeld!);
        Assert.Empty(attention.Reviews);
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
    }

    [Fact]
    public async Task Attention_LeavesOutALandingWhoseBuildIsOfAnotherSha()
    {
        var h = await NewAsync();
        await LandedAsync(h, BuildVerdicts.Failed, sha: new string('3', 40));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).LandingHeld!);
    }

    [Fact]
    public async Task Attention_CountsATrunkLandingWithoutPullRequestOnlyWhileItHasNoLanding()
    {
        var h = await NewAsync();
        await h.SetLandingAsync(Landings.Trunk);
        var issue = await h.FileAsync("story", "to land", h.Review);

        Assert.Equal(1, Value(await h.Attention.GetAttention(default)).InReviewWithoutPullRequest);

        await h.LandingAsync(issue, Landed);

        var attention = Value(await h.Attention.GetAttention(default));
        Assert.Equal(0, attention.InReviewWithoutPullRequest);
        Assert.Empty(attention.LandingHeld!);
    }

    [Fact]
    public async Task Attention_StillCountsAPullRequestProjectsIssueWithNoPullRequest()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "forgot hatch pr", h.Review);
        await h.LandingAsync(issue, Landed, containedBy: Landed);
        await h.TrunkAsync(BuildVerdicts.Failed);

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Equal(1, attention.InReviewWithoutPullRequest);
        Assert.Empty(attention.LandingHeld!);
    }

    [Fact]
    public async Task Attention_HasAnEmptyLandingHeldListWhenNothingIsHeld()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "delivered", h.Review, pullRequestUrl: "https://forge.example/pulls/1");

        Assert.Empty(Value(await h.Attention.GetAttention(default)).LandingHeld!);
    }

    // ---- The deadlocked half (HA-1021) ----

    // A waits on B, B on its open child B1, B1 on A: the ring the work queue
    // marks deadlocked. Written straight to the table, since the controller's
    // ring check walks dependency edges only and the parent edge closes this one.
    private static async Task<(EfHatchIssue A, EfHatchIssue B, EfHatchIssue B1)> DeadlockedRingAsync(Harness h)
    {
        // Without playbooks every row folds "no playbook covers it" and no
        // dependency edge ever gates, so the ring needs the board's three.
        h.Db.AddRange(
            Playbook(h.Todo, h.InProgress, "epic", "opus"),
            Playbook(h.Todo, h.InProgress, "", "sonnet"),
            Playbook(h.InProgress, h.Review, "", "sonnet"));
        await h.Db.SaveChangesAsync();

        var a = await h.FileAsync("story", "story a", h.Todo, rank: 1024);
        var b = await h.FileAsync("story", "story b", h.InProgress, rank: 2048);
        var b1 = await h.FileAsync("task", "task b1", h.Todo, parentId: b.Id);
        await h.DependsAsync(a, b);
        await h.DependsAsync(b1, a);
        return (a, b, b1);
    }

    private static EfHatchPlaybook Playbook(int from, int to, string types, string model, bool isCheck = false) => new()
    {
        FromStatusId = from,
        ToStatusId = to,
        Types = types,
        Shape = "any",
        Prompt = "do the thing",
        Model = model,
        Effort = "high",
        IsCheck = isCheck,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Fact]
    public async Task Attention_ListsEveryDeadlockedIssueInQueueOrder_WithTheQueuesSentence()
    {
        var h = await NewAsync();
        var (a, b, b1) = await DeadlockedRingAsync(h);
        await h.FileAsync("story", "bystander", h.Todo, rank: 4096);

        var deadlocked = Value(await h.Attention.GetAttention(default)).Deadlocked!;

        // The scan's order, not rank order: columns right to left, so B (in
        // progress) leads, then A and B1 in todo, A first on Id.
        Assert.Equal([Key(b), Key(a), Key(b1)], deadlocked.Select(d => d.Key));
        Assert.All(deadlocked, d => Assert.StartsWith("deadlocked - ", d.Sentence));
        Assert.Equal("story b", deadlocked[0].Title);
        Assert.Equal("story", deadlocked[0].Type);
    }

    [Fact]
    public async Task Attention_ListsAReviewDeadEndAndTheStoryWaitingOnIt_WithTheQueuesSentence()
    {
        var h = await NewAsync();
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "holds the pull request", h.InProgress, pullRequestUrl: "https://forge.example/pulls/1");
        var task = await h.FileAsync("task", "pre-approved, no pull request", h.Review, parentId: story.Id);
        task.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(task, MergeVerdicts.Clean);
        await h.BuildAsync(task, BuildVerdicts.Passed);

        var deadlocked = Value(await h.Attention.GetAttention(default)).Deadlocked!;

        // Queue order, columns right to left: review leads, then in progress.
        Assert.Equal([Key(task), Key(story)], deadlocked.Select(d => d.Key));
        var taskRow = deadlocked.Single(d => d.Key == Key(task));
        Assert.StartsWith("deadlocked - ", taskRow.Sentence);
        Assert.Contains($"record its pull request with `hatch pr {Key(task)} <url>`", taskRow.Sentence);
        Assert.Equal("deadlocked - its children are the work, and some are still open", deadlocked.Single(d => d.Key == Key(story)).Sentence);
    }

    [Fact]
    public async Task Attention_ListsAReviewRowWhoseBranchIsAlreadyInTheTrunk_WithTheWayOut()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "its work landed first", h.Review, pullRequestUrl: "https://forge.example/pulls/2");
        task.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(task, MergeVerdicts.None, inTrunkBranch: "ha-9-record-it");

        var deadlocked = Value(await h.Attention.GetAttention(default)).Deadlocked!;

        var row = Assert.Single(deadlocked);
        Assert.Equal(Key(task), row.Key);
        Assert.Equal(
            "deadlocked - everything on its branch `ha-9-record-it` is already in main - declare it finished with no code " +
            $"(`hatch pr {Key(task)} --clear`, then `hatch pr {Key(task)} --none \"why\"`)",
            row.Sentence);
    }

    [Fact]
    public async Task Attention_DoesNotListAReviewRowWithNoBranchOnOrigin()
    {
        var h = await NewAsync();
        var task = await h.FileAsync("task", "no branch", h.Review, pullRequestUrl: "https://forge.example/pulls/2");
        task.PreApproval = PreApprovalLevels.PreApproved;
        await h.Db.SaveChangesAsync();
        await h.CheckAsync(task, MergeVerdicts.None);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).Deadlocked!);
    }

    [Fact]
    public async Task Attention_AnswersAnEmptyDeadlockedListWhenNothingIsDeadlocked()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "alone", h.Todo);

        var deadlocked = Value(await h.Attention.GetAttention(default)).Deadlocked;

        Assert.NotNull(deadlocked);
        Assert.Empty(deadlocked);
    }

    [Fact]
    public async Task Attention_AnswersAnEmptyDeadlockedListOnABoardWithNoRoomForAReviewColumn()
    {
        var h = await OneColumnAsync();

        var deadlocked = Value(await h.Attention.GetAttention(default)).Deadlocked;

        Assert.NotNull(deadlocked);
        Assert.Empty(deadlocked);
    }

    // ---- The stalled merge train (HA-2094) ----

    private const string StalledPayload = """{"passedOver":"here:/one","elected":"here:/two"}""";

    /// <summary>
    /// Records a pass-over the way the train writes one: the event, the latest
    /// driver and the roster. <paramref name="driver"/> is what a reinstatement
    /// clears; <paramref name="roster"/> is what it leaves, and defaults to the
    /// runner the payload passed over.
    /// </summary>
    private static async Task StallAsync(
        Harness h, EfHatchIssue head, string payload, DateTimeOffset at, string? driver = "here:/one", string[]? roster = null)
    {
        var project = await h.Db.Projects.SingleAsync();
        project.TrainStalledDriver = driver;
        project.TrainStalledDrivers = RunnerTagColumn.Write(roster ?? ["here:/one"]);
        h.Db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = head.Id,
            Actor = "Hatch",
            Kind = EfHatchIssueEvent.DriverStalled,
            Payload = payload,
            At = at,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Attention_ListsAStalledTrainWithItsHeadAndBothRunners()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await StallAsync(h, head, StalledPayload, Now);

        var stalled = Value(await h.Attention.GetAttention(default)).TrainStalled;

        Assert.Equal([new TrainStalledDto("AER", "Hatch", "here:/one", "here:/two", Key(head), Now)], stalled);
    }

    [Fact]
    public async Task Attention_ListsAStalledTrainWithNoElectedRunnerAsNull()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await StallAsync(h, head, """{"passedOver":"here:/one","elected":null}""", Now);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!);

        Assert.Equal("here:/one", row.PassedOverRunner);
        Assert.Null(row.ElectedRunner);
    }

    [Fact]
    public async Task Attention_KeepsListingAProjectWhoseDriverWasReinstated()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await StallAsync(h, head, StalledPayload, Now, driver: null);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!);

        Assert.Equal("here:/one", row.PassedOverRunner);
        Assert.Equal(Key(head), row.HeadKey);
    }

    [Fact]
    public async Task Attention_LeavesOutAProjectWithNoRoster()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await StallAsync(h, head, StalledPayload, Now, roster: []);

        var stalled = Value(await h.Attention.GetAttention(default)).TrainStalled;

        Assert.NotNull(stalled);
        Assert.Empty(stalled);
    }

    [Fact]
    public async Task Attention_LeavesOutATrainWhileALiveEligibleRunnerIsUntried()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await h.RunnerAsync("here:/one", null, standing: true);
        await h.RunnerAsync("here:/two", null, standing: true);
        await StallAsync(h, head, StalledPayload, Now, roster: ["here:/one"]);

        var stalled = Value(await h.Attention.GetAttention(default)).TrainStalled;

        Assert.NotNull(stalled);
        Assert.Empty(stalled);
    }

    [Fact]
    public async Task Attention_ListsATrainOnceEveryLiveEligibleRunnerWasPassedOver_WithTheNewestCommentAsItsReason()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await h.RunnerAsync("here:/one", null, standing: true);
        await h.RunnerAsync("here:/two", null, standing: true);
        h.Db.Comments.Add(new EfHatchComment { IssueId = head.Id, Author = "here:/one", Body = "older reason", CreatedAt = Now.AddMinutes(-10) });
        h.Db.Comments.Add(new EfHatchComment { IssueId = head.Id, Author = "here:/two", Body = "newest reason", CreatedAt = Now.AddMinutes(-5) });
        await StallAsync(h, head, StalledPayload, Now, roster: ["here:/one", "here:/two"]);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!);

        Assert.Equal(new TrainStalledDto("AER", "Hatch", "here:/one", "here:/two", Key(head), Now, "newest reason"), row);
    }

    [Fact]
    public async Task Attention_ListsATrainAfterItsFirstRunnerIsReinstated()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await h.RunnerAsync("here:/one", null, standing: true);
        await h.RunnerAsync("here:/two", null, standing: true);
        // ReinstateAsync clears the driver the moment it heartbeats, and leaves the roster.
        await StallAsync(h, head, StalledPayload, Now, driver: null, roster: ["here:/one", "here:/two"]);

        Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!);
    }

    [Fact]
    public async Task Attention_LeavesOutATrainWhenAThirdLiveEligibleRunnerIsNotOnItsRoster()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await h.RunnerAsync("here:/one", null, standing: true);
        await h.RunnerAsync("here:/two", null, standing: true);
        await h.RunnerAsync("here:/three", null, standing: true);
        await StallAsync(h, head, StalledPayload, Now, roster: ["here:/one", "here:/two"]);

        var stalled = Value(await h.Attention.GetAttention(default)).TrainStalled;

        Assert.NotNull(stalled);
        Assert.Empty(stalled);
    }

    [Fact]
    public async Task Attention_ListsAStalledTrainWithNoCommentOnItsHeadWithANullReason()
    {
        var h = await NewAsync();
        var head = await h.FileAsync("story", "head", h.Todo);
        await StallAsync(h, head, StalledPayload, Now);

        Assert.Null(Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!).Reason);
    }

    [Fact]
    public async Task Attention_NamesTheHeadOfTheLaterStall()
    {
        var h = await NewAsync();
        var earlier = await h.FileAsync("story", "earlier head", h.Todo);
        var later = await h.FileAsync("story", "later head", h.Todo);
        await StallAsync(h, later, StalledPayload, Now);
        await StallAsync(h, earlier, StalledPayload, Now.AddHours(-1));

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!);

        Assert.Equal(Key(later), row.HeadKey);
        Assert.Equal(Now, row.At);
    }

    [Fact]
    public async Task Attention_PassesOverAStallEventNamingAnotherDriver()
    {
        var h = await NewAsync();
        var old = await h.FileAsync("story", "old head", h.Todo);
        var head = await h.FileAsync("story", "head", h.Todo);
        await StallAsync(h, head, StalledPayload, Now.AddHours(-1));
        await StallAsync(h, old, """{"passedOver":"here:/three","elected":null}""", Now);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).TrainStalled!);

        Assert.Equal(Key(head), row.HeadKey);
    }

    [Fact]
    public async Task Attention_LeavesOutAStalledProjectWithNoEventToNameAHead()
    {
        var h = await NewAsync();
        (await h.Db.Projects.SingleAsync()).TrainStalledDrivers = RunnerTagColumn.Write(["here:/one"]);
        await h.Db.SaveChangesAsync();

        var stalled = Value(await h.Attention.GetAttention(default)).TrainStalled;

        Assert.NotNull(stalled);
        Assert.Empty(stalled);
    }

    [Fact]
    public async Task Attention_AnswersAnEmptyTrainStalledListOnABoardWithNoRoomForAReviewColumn()
    {
        var h = await OneColumnAsync();

        var stalled = Value(await h.Attention.GetAttention(default)).TrainStalled;

        Assert.NotNull(stalled);
        Assert.Empty(stalled);
    }

    // ---- The train an unelected runner is driving (HA-2950) ----

    private static readonly TimeSpan GoneBound = TimeSpan.FromSeconds(new HatchOptions().RunnerGoneAfterSeconds);

    /// <summary>
    /// The project's last-act fields, written straight as HA-2948 stores them:
    /// who acted, what, on which issue and when, whether they were elected,
    /// and when the unbroken run of unelected acts began.
    /// </summary>
    private static async Task ActAsync(
        Harness h, int projectId, string by, long? issueId, DateTimeOffset at, bool elected, DateTimeOffset? since,
        string kind = TrainActKinds.Merged)
    {
        var project = await h.Db.Projects.SingleAsync(p => p.Id == projectId);
        project.TrainActBy = by;
        project.TrainActKind = kind;
        project.TrainActIssueId = issueId;
        project.TrainActAt = at;
        project.TrainActElected = elected;
        project.TrainOffElectionSince = elected ? null : since;
        await h.Db.SaveChangesAsync();
    }

    private static async Task<IReadOnlyList<UnelectedDriverDto>> UnelectedAsync(Harness h) =>
        Value(await h.Attention.GetAttention(default)).UnelectedDrivers!;

    [Fact]
    public async Task Attention_ListsAProjectWhoseUnelectedRunnerActedAgainAfterTheBound()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        await h.RunnerAsync("here:/two", null, standing: true);
        var since = Now.AddMinutes(-30);
        var at = since + GoneBound + TimeSpan.FromSeconds(1);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, at, elected: false, since);

        var row = Assert.Single(await UnelectedAsync(h));

        Assert.Equal(new UnelectedDriverDto("AER", "Hatch", "here:/one", "here:/two", TrainActKinds.Merged, Key(issue), at, since), row);
    }

    [Fact]
    public async Task Attention_LeavesOutAnUnelectedRunnerInsideTheBound()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        var since = Now.AddMinutes(-30);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, since + GoneBound, elected: false, since);

        Assert.Empty(await UnelectedAsync(h));
    }

    [Fact]
    public async Task Attention_LeavesOutASingleUnelectedAct_HoweverOldItIs()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        var at = Now.AddMinutes(-10);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, at, elected: false, since: at);
        h.Time.Advance(GoneBound + TimeSpan.FromMinutes(5));

        Assert.Empty(await UnelectedAsync(h));
    }

    [Fact]
    public async Task Attention_DropsTheRowOnceTheElectedDriverActs()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        var since = Now.AddMinutes(-30);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, Now.AddMinutes(-1), elected: false, since);
        Assert.Single(await UnelectedAsync(h));

        await ActAsync(h, h.ProjectId, "here:/two", issue.Id, Now, elected: true, since: null);

        Assert.Empty(await UnelectedAsync(h));
    }

    [Fact]
    public async Task Attention_DropsTheRowTwoHoursAfterTheNewestAct()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        var since = Now.AddMinutes(-30);
        var at = Now.AddMinutes(-1);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, at, elected: false, since);

        h.Time.Advance(TimeSpan.FromSeconds(Runners.RetentionSeconds) - TimeSpan.FromMinutes(1));
        var kept = await UnelectedAsync(h);
        h.Time.Advance(TimeSpan.FromSeconds(1));
        var gone = await UnelectedAsync(h);

        Assert.Single(kept);
        Assert.Empty(gone);
    }

    [Fact]
    public async Task Attention_NeverListsAProjectWhoseLastActWasByItsElectedDriver()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, Now, elected: true, since: null);
        await h.RunnerAsync("here:/two", null, standing: true);
        h.Time.Advance(GoneBound + TimeSpan.FromMinutes(5));

        Assert.Empty(await UnelectedAsync(h));
    }

    [Fact]
    public async Task Attention_NamesNoElectedRunnerWhereNoneIsElected()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        var since = Now.AddMinutes(-30);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, Now.AddMinutes(-1), elected: false, since);

        var row = Assert.Single(await UnelectedAsync(h));

        Assert.Equal("here:/one", row.Runner);
        Assert.Null(row.ElectedRunner);
    }

    [Fact]
    public async Task Attention_NamesTheIssueOfTheAct_AndNullWhereItIsGone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "head", h.Todo);
        var other = await h.AddProjectAsync("OTH");
        var since = Now.AddMinutes(-30);
        await ActAsync(h, h.ProjectId, "here:/one", issue.Id, Now.AddMinutes(-1), elected: false, since, TrainActKinds.BroughtCurrent);
        await ActAsync(h, other, "here:/one", 987654, Now.AddMinutes(-1), elected: false, since, TrainActKinds.Landed);

        var rows = await UnelectedAsync(h);

        Assert.Equal(["AER", "OTH"], rows.Select(r => r.ProjectKey));
        Assert.Equal(Key(issue), rows[0].IssueKey);
        Assert.Equal(TrainActKinds.BroughtCurrent, rows[0].Act);
        Assert.Null(rows[1].IssueKey);
        Assert.Equal(TrainActKinds.Landed, rows[1].Act);
    }

    [Fact]
    public async Task Attention_ShowsAScopedReaderOnlyTheUnelectedRowsOfTheirProjects()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var since = Now.AddMinutes(-30);
        await ActAsync(h, h.ProjectId, "here:/one", null, Now.AddMinutes(-1), elected: false, since);
        await ActAsync(h, other, "here:/one", null, Now.AddMinutes(-1), elected: false, since);

        var whole = await UnelectedAsync(h);
        var seen = Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).UnelectedDrivers!;

        Assert.Equal(2, whole.Count);
        Assert.Equal("AER", Assert.Single(seen).ProjectKey);
    }

    [Fact]
    public async Task Attention_AnswersAnEmptyUnelectedList_OnABoardWithNoRoomForAReviewColumn()
    {
        var h = await OneColumnAsync();

        var rows = Value(await h.Attention.GetAttention(default)).UnelectedDrivers;

        Assert.NotNull(rows);
        Assert.Empty(rows);
    }

    // ---- The merges column half (HA-466) ----

    [Fact]
    public async Task Attention_AnApprovedIssueWhoseBranchConflicts_IsHeldNotWaiting()
    {
        var h = await NewAsync();
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync("story", "merging", approved.Id, pullRequestUrl: "https://forge.example/pulls/1");
        await h.CheckAsync(issue, MergeVerdicts.Conflicted, ["a.cs"]);

        var attention = Value(await h.Attention.GetAttention(default));

        var row = Assert.Single(attention.ApprovedHeld);
        Assert.Equal(Key(issue), row.Key);
        Assert.Contains("conflicts", row.Sentence);
        Assert.Empty(attention.ApprovedWaiting);
    }

    // ---- The gate ----

    [Fact]
    public void ReadingAttention_IsOpenToAKey()
    {
        var guard = typeof(AttentionController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        // The same gate /board and /questions carry: it is the same house data,
        // read from the nav strip instead of from a page.
        Assert.True(guard.AcceptKey);
    }

    // ---- Backups ----

    [Fact]
    public async Task Attention_AnswersNoBackupRowWhenNoPathIsConfigured_EvenAfterAFailure()
    {
        var h = await NewAsync();
        h.Status.Record(new BackupAttempt(Now, BackupOutcome.Failed, "boom", null, null));
        h.Time.Advance(TimeSpan.FromHours(100));

        Assert.Null(Value(await h.Attention.GetAttention(default)).Backup);
    }

    [Fact]
    public async Task Attention_SaysWhyTheLastBackupFailed_WithTheNewestCopysOwnStamp()
    {
        var h = await NewAsync(_dir);
        var copy = Now.AddHours(-30);
        Seed(copy);
        h.Status.Record(new BackupAttempt(Now, BackupOutcome.Failed, "pg_dump: connection refused", null, null));

        var row = Value(await h.Attention.GetAttention(default)).Backup;

        Assert.NotNull(row);
        Assert.Equal("pg_dump: connection refused", row.Sentence);
        Assert.Equal(copy, row.LastSuccessfulAt);
    }

    [Fact]
    public async Task Attention_CallsACopyFiftyHoursOldStale()
    {
        var h = await NewAsync(_dir);
        h.Status.Record(new BackupAttempt(Now, BackupOutcome.Ok, null, "x", 1));
        var stale = Now.AddHours(-50);
        Seed(stale);

        var row = Value(await h.Attention.GetAttention(default)).Backup;

        Assert.Equal("no backup in the last 48 hours", row?.Sentence);
        Assert.Equal(stale, row?.LastSuccessfulAt);
    }

    [Fact]
    public async Task Attention_CallsACopyFortySevenHoursOldFine()
    {
        var h = await NewAsync(_dir);
        h.Status.Record(new BackupAttempt(Now, BackupOutcome.Ok, null, "x", 1));
        Seed(Now.AddHours(-47));

        Assert.Null(Value(await h.Attention.GetAttention(default)).Backup);
    }

    [Fact]
    public async Task Attention_GivesAProcessThatJustStartedFiveMinutesBeforeCallingAnEmptyFolderStale()
    {
        var h = await NewAsync(_dir);
        h.Time.Advance(TimeSpan.FromMinutes(1));

        Assert.Null(Value(await h.Attention.GetAttention(default)).Backup);

        h.Time.Advance(TimeSpan.FromMinutes(10));

        var row = Value(await h.Attention.GetAttention(default)).Backup;
        Assert.Equal("no backup in the last 48 hours", row?.Sentence);
        Assert.Null(row?.LastSuccessfulAt);
    }

    [Fact]
    public async Task Attention_SeesASuccessfulBackUpNowOnTheVeryNextRead()
    {
        var h = await NewAsync(_dir);
        h.Time.Advance(TimeSpan.FromMinutes(10));
        h.Process.ExitCode = 1;
        h.Process.Stderr = "boom";
        await h.Backup.RunAsync(default);

        // Lit by the failure - and the empty listing is now cached.
        Assert.Equal("boom", Value(await h.Attention.GetAttention(default)).Backup?.Sentence);

        h.Process.ExitCode = 0;
        h.Process.Stdout = [1];
        await h.Backup.RunAsync(default);

        // No clock advance: without Record clearing the cache this would still
        // read the empty listing, and say the 48-hours sentence.
        Assert.Null(Value(await h.Attention.GetAttention(default)).Backup);
    }

    [Fact]
    public async Task Attention_ReadsTheFolderOnceAMinute()
    {
        var h = await NewAsync(_dir);
        h.Time.Advance(TimeSpan.FromMinutes(10));
        var copy = Now.AddMinutes(10).AddHours(-47);
        Seed(copy);

        Assert.Null(Value(await h.Attention.GetAttention(default)).Backup);

        File.Delete(Path.Combine(_dir, BackupNames.Final(copy)));
        h.Time.Advance(TimeSpan.FromSeconds(30));

        Assert.Null(Value(await h.Attention.GetAttention(default)).Backup);

        h.Time.Advance(TimeSpan.FromSeconds(31));

        var row = Value(await h.Attention.GetAttention(default)).Backup;
        Assert.Equal("no backup in the last 48 hours", row?.Sentence);
        Assert.Null(row?.LastSuccessfulAt);
    }

    [Fact]
    public async Task Attention_CarriesTheBackupRowOnABoardWithNoReviewColumnToo()
    {
        var h = await OneColumnAsync(_dir);
        h.Status.Record(new BackupAttempt(Now, BackupOutcome.Failed, "boom", null, null));

        var attention = Value(await h.Attention.GetAttention(default));

        Assert.Empty(attention.Reviews);
        Assert.Equal("boom", attention.Backup?.Sentence);
    }

    private void Seed(DateTimeOffset at) =>
        File.WriteAllBytes(Path.Combine(_dir, BackupNames.Final(at)), [1]);

    // ---- HeldAtProjectLine: a level or pull from another project the loop does not honour ----

    private static async Task AddApprovedColumnAsync(Harness h)
    {
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A person with a role in the other project only: a setter with no say in AER.</summary>
    private static async Task<Guid> StrangerAsync(Harness h, int other)
    {
        var stranger = h.Actors.AddPerson("Stranger");
        await h.MemberAsync(other, stranger.Id, ProjectMemberRole.Owner);
        return stranger.Id;
    }

    private static async Task<Guid> ApproverAsync(Harness h)
    {
        var approver = h.Actors.AddPerson("Approver");
        await h.MemberAsync(h.ProjectId, approver.Id, ProjectMemberRole.Approver);
        return approver.Id;
    }

    /// <summary>A story in review with a clean, passing branch, under a pre-approved epic in project <paramref name="other"/>.</summary>
    private static async Task<(EfHatchIssue Epic, EfHatchIssue Story)> ReviewStoryUnderOtherEpicAsync(Harness h, int other, Guid? setter)
    {
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, setter);
        var story = await h.FileAsync("story", "in review", h.Review, parentId: epic.Id, pullRequestUrl: "https://example.com/o/r/pull/1");
        await h.CheckAsync(story, MergeVerdicts.Clean);
        await h.BuildAsync(story, BuildVerdicts.Passed);
        return (epic, story);
    }

    public enum Pull { Epic, Under, Parent }

    /// <summary>
    /// A parent running in project <paramref name="other"/> that nobody with a say in AER started, and a
    /// child in AER standing in To Do for the pull to carry: a sub-epic, a story under an express-skipping
    /// column, or a task under a pulling one.
    /// </summary>
    private static async Task<(EfHatchIssue Parent, EfHatchIssue Child)> RunningAcrossTheLineAsync(Harness h, Pull pull, int other)
    {
        // A task is pulled by a running story: a story under a running epic is analysed, not carried.
        var parent = await h.FileAsync(pull == Pull.Parent ? "story" : "epic", "running", h.InProgress, projectId: other);

        switch (pull)
        {
            case Pull.Epic:
                await h.TickAsync(h.InProgress, s => s.IsWip = true);
                await h.TickAsync(h.Review, s => s.IsWip = true);
                var sub = await h.FileAsync("epic", "sub", h.Todo, parentId: parent.Id);
                await h.FileAsync("story", "under sub", h.Todo, parentId: sub.Id);
                return (parent, sub);
            case Pull.Under:
                await h.TickAsync(h.InProgress, s => s.IsWip = true);
                await h.TickAsync(h.Review, s => s.IsWip = true);
                await h.TickAsync(h.Todo, s => s.ExpressSkips = true);
                return (parent, await h.FileAsync("story", "S", h.Todo, parentId: parent.Id));
            default:
                await h.TickAsync(h.Todo, s => s.ParentPulls = true);
                return (parent, await h.FileAsync("task", "T", h.Todo, parentId: parent.Id));
        }
    }

    [Fact]
    public async Task HeldAtProjectLine_ListsAReviewIssueUnderAnAncestorPreApprovedInAnotherProject_UntilAnApproverSetsTheLevelOnIt()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await AddApprovedColumnAsync(h);
        var (epic, story) = await ReviewStoryUnderOtherEpicAsync(h, other, await StrangerAsync(h, other));

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);

        Assert.Equal(
            new ProjectLineHeldDto(
                Key(story), "in review", "story", "AER",
                $"pre-approved on {IssueKey.Format("OTH", epic.Number)}, not honoured in AER - its setter has no say there, so a person moves it"),
            row);

        await h.SetLevelAsync(story, PreApprovalLevels.PreApproved, await ApproverAsync(h));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);
    }

    [Fact]
    public async Task HeldAtProjectLine_ListsAClosableIssueUnderAnAncestorPreApprovedInAnotherProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, await StrangerAsync(h, other));
        var story = await h.FileAsync("story", "all its tasks done", h.Review, parentId: epic.Id);
        await h.FileAsync("task", "done", h.Done, parentId: story.Id);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);

        Assert.Equal(Key(story), row.Key);
        Assert.Equal("AER", row.ProjectKey);
        Assert.Contains("not honoured in AER", row.Sentence);

        await h.SetLevelAsync(story, PreApprovalLevels.PreApproved, await ApproverAsync(h));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);
    }

    [Fact]
    public async Task HeldAtProjectLine_ListsAnIssueInAnExpressColumnUnderAnExpressAncestorInAnotherProject_UntilAnApproverSetsTheLevelOnIt()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickAsync(h.Todo, s => s.ExpressSkips = true);
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        // An express level is honoured for anyone with the project in scope, so the one passed over is
        // a level nobody recorded.
        await h.SetLevelAsync(epic, PreApprovalLevels.Express, null);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);

        Assert.Equal(Key(story), row.Key);
        Assert.Equal("AER", row.ProjectKey);
        Assert.Equal($"express on {IssueKey.Format("OTH", epic.Number)}, not honoured in AER - its setter has no say there, so a person moves it", row.Sentence);

        await h.SetLevelAsync(story, PreApprovalLevels.Express, await ApproverAsync(h));

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);
    }

    [Theory]
    [InlineData(Pull.Epic)]
    [InlineData(Pull.Under)]
    [InlineData(Pull.Parent)]
    public async Task HeldAtProjectLine_ListsAChildLeftOfImplementationUnderAParentInProgressInAnotherProject_UntilItMoves(Pull pull)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var (parent, child) = await RunningAcrossTheLineAsync(h, pull, other);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);

        Assert.Equal(Key(child), row.Key);
        Assert.Equal("AER", row.ProjectKey);
        Assert.Equal($"{IssueKey.Format("OTH", parent.Number)} is in progress, but the person who started it has no say in AER, so a person moves it", row.Sentence);

        child.StatusId = h.InProgress;
        await h.Db.SaveChangesAsync();

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);
    }

    [Fact]
    public async Task HeldAtProjectLine_ListsNoChildInAColumnNoHopLeaves()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickAsync(h.Todo, s => s.ParentPulls = true);
        var parent = await h.FileAsync("story", "running", h.InProgress, projectId: other);

        // Inbox is ticked for nothing, so no hop leaves it: held, but not for the line alone.
        await h.FileAsync("task", "in the inbox", h.Inbox, parentId: parent.Id);
        var pulled = await h.FileAsync("task", "in to do", h.Todo, parentId: parent.Id);

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);

        Assert.Equal(Key(pulled), row.Key);
    }

    [Fact]
    public async Task HeldAtProjectLine_ListsNothingInsideOneProject()
    {
        var h = await NewAsync();
        await AddApprovedColumnAsync(h);
        await h.TickAsync(h.Todo, s => s.ParentPulls = true);
        var person = h.Actors.AddPerson("Ada").Id;

        var epic = await h.FileAsync("epic", "E", h.Todo);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, person);
        var story = await h.FileAsync("story", "in review", h.Review, parentId: epic.Id, pullRequestUrl: "https://example.com/o/r/pull/1");
        await h.CheckAsync(story, MergeVerdicts.Clean);
        await h.BuildAsync(story, BuildVerdicts.Passed);
        var running = await h.FileAsync("story", "running", h.InProgress);
        await h.FileAsync("task", "T", h.Todo, parentId: running.Id);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);
    }

    [Fact]
    public async Task HeldAtProjectLine_IsAnsweredEvenOnABoardWithNoReviewColumn()
    {
        var h = await OneColumnAsync();

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!);
    }

    [Fact]
    public async Task HeldAtProjectLine_ForAReaderWhoCannotSeeTheAncestor_StillListsTheRow_AndNamesNoKeyOfTheOtherProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await AddApprovedColumnAsync(h);
        var (_, reviewed) = await ReviewStoryUnderOtherEpicAsync(h, other, await StrangerAsync(h, other));
        var (_, child) = await RunningAcrossTheLineAsync(h, Pull.Parent, other);

        var whole = Value(await h.Attention.GetAttention(default)).HeldAtProjectLine!;
        var seen = Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).HeldAtProjectLine!;

        Assert.Equal(2, whole.Count);
        Assert.All(whole, r => Assert.Contains("OTH-", r.Sentence));

        Assert.Equal(
            new[] { Key(reviewed), Key(child) }.OrderBy(k => k, StringComparer.Ordinal),
            seen.Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal));
        var level = Assert.Single(seen, r => r.Key == Key(reviewed));
        var pull = Assert.Single(seen, r => r.Key == Key(child));
        Assert.Equal("pre-approved on an ancestor in another project, not honoured in AER - its setter has no say there, so a person moves it", level.Sentence);
        Assert.Equal("its parent in another project is in progress, but the person who started it has no say in AER, so a person moves it", pull.Sentence);
        Assert.All(seen, r => Assert.Equal("AER", r.ProjectKey));
        Assert.DoesNotContain("OTH", System.Text.Json.JsonSerializer.Serialize(seen));
    }

    // ---- HumanWork: every open issue a person does ----

    private static async Task SetHumanWorkAsync(Harness h, EfHatchIssue issue, bool human, bool local = false)
    {
        issue.HumanWork = human;
        issue.HumanWorkLocal = local ? true : null;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task HumanWork_ListsAnIssueSetToHumanAndOneThatInheritsIt_NamingWhereItCameFrom()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("epic", "a person's epic", h.Todo, rank: 1024);
        var child = await h.FileAsync("story", "inherits it", h.Todo, rank: 2048, parentId: parent.Id);
        await h.FileAsync("story", "nobody's", h.Todo, rank: 3072);
        await SetHumanWorkAsync(h, parent, true);

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;

        Assert.Equal([Key(parent), Key(child)], rows.Select(r => r.Key));
        Assert.Equal("a person's epic", rows[0].Title);
        Assert.Equal("epic", rows[0].Type);
        Assert.Null(rows[0].From);
        Assert.Equal("story", rows[1].Type);
        Assert.Equal(Key(parent), rows[1].From);
    }

    [Fact]
    public async Task HumanWork_LeavesOutAChildSetToAgentUnderAHumanParent()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("epic", "a person's epic", h.Todo);
        var child = await h.FileAsync("story", "opts back out", h.Todo, parentId: parent.Id);
        await SetHumanWorkAsync(h, parent, true);
        await SetHumanWorkAsync(h, child, false);

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;

        Assert.Equal([Key(parent)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task HumanWork_LeavesOutADoneIssueAndADeferredOne()
    {
        var h = await NewAsync();
        var shelf = await h.ShelfAsync(37);
        var open = await h.FileAsync("story", "open", h.Todo);
        var done = await h.FileAsync("story", "done", h.Done);
        var shelved = await h.FileAsync("story", "shelved", shelf);
        foreach (var i in new[] { open, done, shelved })
            await SetHumanWorkAsync(h, i, true);

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;

        Assert.Equal([Key(open)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task HumanWork_LeavesOutALocalIssueAndAChildUnderOne()
    {
        var h = await NewAsync();
        var local = await h.FileAsync("epic", "worked locally", h.Todo, rank: 1024);
        await h.FileAsync("story", "under the local one", h.Todo, rank: 2048, parentId: local.Id);
        var human = await h.FileAsync("story", "a person's", h.Todo, rank: 3072);
        await SetHumanWorkAsync(h, local, true, local: true);
        await SetHumanWorkAsync(h, human, true);

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;

        Assert.Equal([Key(human)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task HumanWork_IsInBoardOrder_ColumnThenRankThenId()
    {
        var h = await NewAsync();
        var inReview = await h.FileAsync("story", "in review", h.Review, rank: 1);
        var lateRank = await h.FileAsync("story", "late rank", h.Todo, rank: 4096);
        var tieFirst = await h.FileAsync("story", "tie, filed first", h.Todo, rank: 2048);
        var tieSecond = await h.FileAsync("story", "tie, filed second", h.Todo, rank: 2048);
        var early = await h.FileAsync("story", "early rank", h.Todo, rank: 1024);
        foreach (var i in new[] { inReview, lateRank, tieFirst, tieSecond, early })
            await SetHumanWorkAsync(h, i, true);

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;

        Assert.Equal([Key(early), Key(tieFirst), Key(tieSecond), Key(lateRank), Key(inReview)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task HumanWork_ForAReaderWhoCannotSeeTheAncestor_StillListsTheIssue_AndNamesNothingOfTheOtherProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var parent = await h.FileAsync("epic", "another project's epic", h.Todo, projectId: other);
        var child = await h.FileAsync("story", "inherits across the line", h.Todo, parentId: parent.Id);
        await SetHumanWorkAsync(h, parent, true);

        var whole = Value(await h.Attention.GetAttention(default)).HumanWork!;
        var seen = Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).HumanWork!;

        Assert.Equal(2, whole.Count);
        Assert.Equal(IssueKey.Format("OTH", parent.Number), Assert.Single(whole, r => r.Key == Key(child)).From);

        var row = Assert.Single(seen);
        Assert.Equal(Key(child), row.Key);
        Assert.Null(row.From);
        Assert.DoesNotContain("OTH", System.Text.Json.JsonSerializer.Serialize(seen));
    }

    // ---- Questions: the ambition each one hangs under ----

    [Fact]
    public async Task Questions_NameTheAmbitionTheyHangUnder_AtAnyDepth_AndItselfWhenAskedOnIt()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo, rank: 1024);
        var epic = await h.FileAsync("epic", "under it", h.Todo, rank: 2048, parentId: ambition.Id);
        var task = await h.FileAsync("task", "two levels down", h.Todo, rank: 3072, parentId: epic.Id);
        var loose = await h.FileAsync("story", "under none", h.Todo, rank: 4096);
        await h.AskAsync(task, "on the task", at: Now.AddHours(1));
        await h.AskAsync(loose, "on the loose one", at: Now.AddHours(2));
        await h.AskAsync(ambition, "on the ambition", at: Now.AddHours(3));

        var questions = Value(await h.Attention.GetAttention(default)).Questions;

        Assert.Equal(Key(ambition), Assert.Single(questions, q => q.IssueKey == Key(task)).AmbitionKey);
        Assert.Null(Assert.Single(questions, q => q.IssueKey == Key(loose)).AmbitionKey);
        Assert.Equal(Key(ambition), Assert.Single(questions, q => q.IssueKey == Key(ambition)).AmbitionKey);
    }

    [Fact]
    public async Task Questions_ForAReaderWhoCannotSeeAParentOnTheWay_NameNoAmbition()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo, rank: 1024);
        var epic = await h.FileAsync("epic", "another project's epic", h.Todo, rank: 2048, parentId: ambition.Id, projectId: other);
        var task = await h.FileAsync("task", "asked on", h.Todo, rank: 3072, parentId: epic.Id);
        await h.AskAsync(task, "which way?");

        var whole = Assert.Single(Value(await h.Attention.GetAttention(default)).Questions);
        var seen = Assert.Single(Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).Questions);

        Assert.Equal(Key(ambition), whole.AmbitionKey);
        Assert.Null(seen.AmbitionKey);
    }

    [Fact]
    public async Task HumanWork_IsAnEmptyList_OnABoardWithNone_AndOnABoardWithNoReviewColumn()
    {
        var h = await NewAsync();
        await h.FileAsync("story", "an agent's", h.Todo);
        Assert.Empty(Value(await h.Attention.GetAttention(default)).HumanWork!);

        var bare = await OneColumnAsync();
        var issue = await bare.FileAsync("story", "done and human", bare.Done);
        await SetHumanWorkAsync(bare, issue, true);
        Assert.Empty(Value(await bare.Attention.GetAttention(default)).HumanWork!);
    }

    [Fact]
    public async Task HumanWork_LeavesOutATicketWaitingOnAnOpenOne_UntilTheBlockerIsDone()
    {
        var h = await NewAsync();
        var ticket = await h.FileAsync("story", "a person's", h.Todo);
        var blocker = await h.FileAsync("task", "blocks it", h.Todo);
        await SetHumanWorkAsync(h, ticket, true);
        await h.DependsAsync(ticket, blocker);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HumanWork!);

        blocker.StatusId = h.Done;
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;
        Assert.Equal([Key(ticket)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task HumanWork_LeavesOutATicketWithAStartDateAhead_UntilTimePassesIt()
    {
        var h = await NewAsync();
        var ticket = await h.FileAsync("story", "a person's", h.Todo);
        await SetHumanWorkAsync(h, ticket, true);
        ticket.ReadyAt = h.Time.GetUtcNow().AddDays(1);
        await h.Db.SaveChangesAsync();

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HumanWork!);

        h.Time.Advance(TimeSpan.FromDays(1));

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;
        Assert.Equal([Key(ticket)], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task HumanWork_LeavesOutAChildOfABlockedHumanParent()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("epic", "a person's epic", h.Todo, rank: 1024);
        var child = await h.FileAsync("story", "inherits it", h.Todo, rank: 2048, parentId: parent.Id);
        var blocker = await h.FileAsync("task", "blocks the parent", h.Todo);
        await SetHumanWorkAsync(h, parent, true);
        await h.DependsAsync(parent, blocker);

        Assert.Empty(Value(await h.Attention.GetAttention(default)).HumanWork!);

        blocker.StatusId = h.Done;
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Attention.GetAttention(default)).HumanWork!;
        Assert.Equal(
            new[] { Key(parent), Key(child) }.OrderBy(k => k, StringComparer.Ordinal),
            rows.Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public async Task HumanWork_AReadyTicket_KeepsItsNote()
    {
        var h = await NewAsync();
        var ticket = await h.FileAsync("story", "a person's", h.Todo);
        await SetHumanWorkAsync(h, ticket, true);
        ticket.HumanNoteDo = "call the vendor";
        ticket.HumanNoteMinutes = 15;
        ticket.HumanNoteWith = "the invoice";
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).HumanWork!);
        Assert.Equal(Key(ticket), row.Key);
        Assert.Equal("call the vendor", row.Note!.Do);
        Assert.Equal(15, row.Note.Minutes);
        Assert.Equal("the invoice", row.Note.With);
    }

    // ---- The goose: findings and whether it has stopped ----

    private static async Task<EfHatchGooseFinding> AddFindingAsync(
        Harness h, int? projectId, string token, DateTimeOffset beganAt, string sentence = "a train is standing", DateTimeOffset? closedAt = null)
    {
        var finding = new EfHatchGooseFinding
        {
            Check = "train-ready", Subject = "AER", Token = token, ProjectId = projectId,
            BeganAt = beganAt, OpenedAt = beganAt.AddMinutes(5), ClosedAt = closedAt, Sentence = sentence,
        };
        h.Db.GooseFindings.Add(finding);
        await h.Db.SaveChangesAsync();
        return finding;
    }

    private static async Task AddRunAsync(Harness h, DateTimeOffset lastRanAt)
    {
        h.Db.GooseRuns.Add(new EfHatchGooseRun { FirstRanAt = lastRanAt.AddHours(-1), LastRanAt = lastRanAt, Sweeps = 3 });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Findings_ListOpenOnesLongestStandingFirst_WithTheirIssueAndTheirBug()
    {
        var h = await NewAsync();
        var bug = await h.FileAsync("bug", "bug", h.Inbox);
        var newer = await AddFindingAsync(h, h.ProjectId, "AER-9", Now.AddHours(-1), "newer");
        var older = await AddFindingAsync(h, h.ProjectId, "AER", Now.AddHours(-3), "older");
        older.BugIssueId = bug.Id;
        await AddFindingAsync(h, h.ProjectId, "AER-1", Now.AddHours(-5), "closed", closedAt: Now.AddHours(-4));
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Attention.GetAttention(default)).Findings!;

        Assert.Equal(new[] { "older", "newer" }, rows.Select(r => r.Sentence));
        Assert.Equal(new[] { older.Id, newer.Id }, rows.Select(r => r.Id));
        Assert.Equal(Now.AddHours(-3), rows[0].BeganAt);
        Assert.Equal($"AER-{bug.Number}", rows[0].BugIssueKey);
        Assert.Null(rows[0].IssueKey);
        Assert.Equal("AER-9", rows[1].IssueKey);
        Assert.Null(rows[1].BugIssueKey);
        Assert.All(rows, r => Assert.Equal("AER", r.ProjectKey));
    }

    [Fact]
    public async Task Findings_OfStandingStill_LinkToTheIssueTheirSubjectNames_NotTheirToken()
    {
        var h = await NewAsync();
        var finding = await AddFindingAsync(h, h.ProjectId, "3:41", Now.AddHours(-5), "AER-9 has stood");
        finding.Check = "standing-still";
        finding.Subject = "AER-9";
        var other = await AddFindingAsync(h, h.ProjectId, "3:42", Now.AddHours(-4), "elsewhere");
        other.Check = "standing-still";
        other.Subject = "OTH-9";
        await h.Db.SaveChangesAsync();

        var rows = Value(await h.Attention.GetAttention(default)).Findings!;

        Assert.Equal("AER-9", rows.Single(r => r.Id == finding.Id).IssueKey);
        Assert.Null(rows.Single(r => r.Id == other.Id).IssueKey);
    }

    [Fact]
    public async Task Findings_OfAnotherCheck_StillReadTheirToken_NotTheirSubject()
    {
        var h = await NewAsync();
        var finding = await AddFindingAsync(h, h.ProjectId, "AER-9", Now.AddHours(-1));
        finding.Subject = "AER-4";
        await h.Db.SaveChangesAsync();

        Assert.Equal("AER-9", Assert.Single(Value(await h.Attention.GetAttention(default)).Findings!).IssueKey);
    }

    [Fact]
    public async Task Findings_NameNoIssue_WhenTheTokenBelongsToAnotherProject()
    {
        var h = await NewAsync();
        await AddFindingAsync(h, h.ProjectId, "OTH-9", Now.AddHours(-1));

        var row = Assert.Single(Value(await h.Attention.GetAttention(default)).Findings!);

        Assert.Null(row.IssueKey);
    }

    [Fact]
    public async Task Findings_AreEmptyNotNull_WhenThereAreNone_AndOnABoardWithNoReviewColumn()
    {
        Assert.Empty(Value(await (await NewAsync()).Attention.GetAttention(default)).Findings!);
        Assert.Empty(Value(await (await OneColumnAsync()).Attention.GetAttention(default)).Findings!);
    }

    [Fact]
    public async Task Findings_ForAScopedReader_AreTheirProjectsOnly_AndNeverOneNamingNoProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await AddFindingAsync(h, h.ProjectId, "AER-1", Now.AddHours(-2), "mine");
        await AddFindingAsync(h, other, "OTH-1", Now.AddHours(-3), "theirs");
        await AddFindingAsync(h, null, "none", Now.AddHours(-4), "no project");

        var whole = Value(await h.Attention.GetAttention(default)).Findings!;
        var seen = Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).Findings!;

        Assert.Equal(3, whole.Count);
        Assert.Equal("mine", Assert.Single(seen).Sentence);
    }

    [Fact]
    public async Task Goose_IsStoppedOnlyPastThreeIntervalsSinceTheLastSweep()
    {
        var h = await NewAsync();
        var interval = GooseSettings.IntervalSeconds(new HatchOptions());
        await AddRunAsync(h, Now);

        h.Time.Advance(TimeSpan.FromSeconds(3 * interval - 1));
        var before = Value(await h.Attention.GetAttention(default)).Goose!;
        h.Time.Advance(TimeSpan.FromSeconds(1));
        var exactly = Value(await h.Attention.GetAttention(default)).Goose!;
        h.Time.Advance(TimeSpan.FromSeconds(1));
        var after = Value(await h.Attention.GetAttention(default)).Goose!;

        Assert.False(before.Stopped);
        Assert.False(exactly.Stopped);
        Assert.True(after.Stopped);
        Assert.Equal(Now, after.LastSweepAt);
        Assert.Equal(interval, after.IntervalSeconds);
    }

    [Fact]
    public async Task Goose_JudgesTheNewestRun()
    {
        var h = await NewAsync();
        var interval = GooseSettings.IntervalSeconds(new HatchOptions());
        await AddRunAsync(h, Now.AddDays(-2));
        await AddRunAsync(h, Now.AddSeconds(-interval));

        var goose = Value(await h.Attention.GetAttention(default)).Goose!;

        Assert.False(goose.Stopped);
        Assert.Equal(Now.AddSeconds(-interval), goose.LastSweepAt);
    }

    // ---- The part's state ----

    /// <summary>A part with a live runner, whose last look is <paramref name="looked"/>.</summary>
    private static async Task PartOnAsync(Harness h, DateTimeOffset looked)
    {
        var key = await h.AddKeyAsync("part-runner");
        var part = new EfHatchPart { Name = EfHatchPart.Board, ApiKeyId = key.Id, GlanceModel = "small", LookModel = "large" };
        h.Db.Parts.Add(part);
        await h.Db.SaveChangesAsync();
        h.Db.PartLooks.Add(new EfHatchPartLook { PartId = part.Id, FirstAt = looked, LastAt = looked, Looks = 1 });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Part_IsReadByAnAdminWhoseScopeIsNotNarrowed_AndStopsPastThreeMinutes()
    {
        var h = await NewAsync();
        SignedInAs(h, Guid.NewGuid(), PersonRole.Admin);
        await PartOnAsync(h, Now);

        h.Time.Advance(TimeSpan.FromSeconds(179));
        var running = Value(await h.Attention.GetAttention(default)).Part!;
        h.Time.Advance(TimeSpan.FromSeconds(2));
        var stopped = Value(await h.Attention.GetAttention(default)).Part!;

        Assert.Equal(new PartStateDto(true, false, null, Now, null), running);
        Assert.True(stopped.Stopped);
        Assert.Equal("the job has not looked for 3 minutes", stopped.Why);
    }

    [Fact]
    public async Task Part_IsReadAsOff_ByAnAdmin_WhenThereIsNoPartRow()
    {
        var h = await NewAsync();
        SignedInAs(h, Guid.NewGuid(), PersonRole.Admin);

        Assert.Equal(PartWatch.Off(), Value(await h.Attention.GetAttention(default)).Part);
    }

    [Fact]
    public async Task Part_IsNullForAPersonWhoIsNotAnAdmin()
    {
        var h = await NewAsync();
        SignedInAs(h, Guid.NewGuid(), PersonRole.User);
        await PartOnAsync(h, Now);

        Assert.Null(Value(await h.Attention.GetAttention(default)).Part);
    }

    [Fact]
    public async Task Part_IsNullForAnAdminWhoseScopeIsNarrowed()
    {
        var h = await NewAsync();
        SignedInAs(h, Guid.NewGuid(), PersonRole.Admin);
        await PartOnAsync(h, Now);

        Assert.Null(Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).Part);
    }

    [Fact]
    public async Task Goose_WithNoRunStored_IsStoppedOnceTheServerHasBeenUpThreeIntervals()
    {
        var h = await NewAsync();
        var interval = GooseSettings.IntervalSeconds(new HatchOptions());

        h.Time.Advance(TimeSpan.FromSeconds(3 * interval));
        var within = Value(await h.Attention.GetAttention(default)).Goose!;
        h.Time.Advance(TimeSpan.FromSeconds(1));
        var past = Value(await h.Attention.GetAttention(default)).Goose!;

        Assert.False(within.Stopped);
        Assert.Null(within.LastSweepAt);
        Assert.True(past.Stopped);
        Assert.Null(past.LastSweepAt);
    }

    [Fact]
    public async Task Goose_IsAnsweredToAScopedReader_AndOnABoardWithNoReviewColumn()
    {
        var h = await NewAsync();
        var interval = GooseSettings.IntervalSeconds(new HatchOptions());
        await AddRunAsync(h, Now);
        h.Time.Advance(TimeSpan.FromSeconds(3 * interval + 1));

        Assert.True(Value(await h.AttentionFor(h.ProjectId).GetAttention(default)).Goose!.Stopped);

        var one = await OneColumnAsync();
        one.Time.Advance(TimeSpan.FromSeconds(3 * interval + 1));
        Assert.True(Value(await one.Attention.GetAttention(default)).Goose!.Stopped);
    }

    // ---- Harness ----

    internal static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    // ---- Parked tickets (HA-4128) ----

    [Theory]
    [InlineData("own")]
    [InlineData("inherited")]
    [InlineData("project")]
    public async Task Attention_NamesNoParkedTicket_AndNamesItAgainWhenItComesBack(string pause)
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Statuses.Add(merges);
        await h.Db.SaveChangesAsync();

        var epic = await h.FileAsync("epic", "the epic", h.InProgress);
        var asked = await h.FileAsync("task", "asked", h.Todo, parentId: epic.Id);
        await h.AskAsync(asked, "which?");
        var reviewed = await h.FileAsync("story", "to review", h.Review, parentId: epic.Id, pullRequestUrl: "https://forge.example/pulls/1");
        var declared = await h.FileAsync("task", "no code", h.Review, parentId: epic.Id);
        declared.NoCode = "nothing to change";
        declared.NoCodeAt = Now;
        var nowhere = await h.FileAsync("task", "nowhere to look", h.Review, parentId: epic.Id);
        var approved = await h.FileAsync("story", "approved", merges.Id, parentId: epic.Id, pullRequestUrl: "https://forge.example/pulls/2");
        var stalled = await h.FileAsync("task", "stalled", h.InProgress, parentId: epic.Id);
        stalled.StalledAt = Now.AddMinutes(-5);
        var human = await h.FileAsync("task", "human work", h.Todo, parentId: epic.Id);
        human.HumanWork = true;
        // A dead end nothing will ever clear: pre-approved, clean and green, with no pull request recorded.
        var story = await h.FileAsync("story", "holds the pull request", h.InProgress, parentId: epic.Id, pullRequestUrl: "https://forge.example/pulls/3");
        var stuck = await h.FileAsync("task", "stuck", h.Review, parentId: story.Id);
        stuck.PreApproval = PreApprovalLevels.PreApproved;
        await h.CheckAsync(stuck, MergeVerdicts.Clean);
        await h.BuildAsync(stuck, BuildVerdicts.Passed);
        await h.Db.SaveChangesAsync();

        EfHatchIssue[] all = [epic, asked, reviewed, declared, nowhere, approved, stalled, human, story, stuck];
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);

        async Task SetPausedAsync(bool paused)
        {
            if (pause == "own")
                foreach (var issue in all) issue.Priority = paused ? PriorityLevels.Paused : null;
            else if (pause == "inherited")
                epic.Priority = paused ? PriorityLevels.Paused : null;
            else
                project.Priority = paused ? ProjectPriorities.Paused : ProjectPriorities.Normal;

            await h.Db.SaveChangesAsync();
        }

        static int Listed(AttentionDto a) =>
            a.Questions.Count + a.Reviews.Count + a.NoCodeHeld!.Count + a.InReviewWithoutPullRequest
            + a.ApprovedHeld!.Count + a.ApprovedWaiting!.Count + a.Stalled!.Count + a.HumanWork!.Count + a.Deadlocked!.Count;

        var before = Value(await h.Attention.GetAttention(default));
        Assert.Single(before.Questions);
        Assert.Single(before.Reviews);
        Assert.Single(before.NoCodeHeld!);
        Assert.Equal(2, before.InReviewWithoutPullRequest);
        Assert.Equal(1, before.ApprovedHeld!.Count + before.ApprovedWaiting!.Count);
        Assert.Single(before.Stalled!);
        Assert.Single(before.HumanWork!);
        Assert.Contains(Key(stuck), before.Deadlocked!.Select(d => d.Key));

        await SetPausedAsync(true);
        Assert.Equal(0, Listed(Value(await h.Attention.GetAttention(default))));

        await SetPausedAsync(false);
        Assert.Equal(Listed(before), Listed(Value(await h.Attention.GetAttention(default))));
    }

    [Fact]
    public async Task Attention_KeepsALookBackOnADoneTicket_HoweverItIsPaused()
    {
        var h = await NewAsync();
        var done = await h.FileAsync("task", "built and merged", h.Done);
        done.Priority = PriorityLevels.Paused;
        (await h.AskAsync(done, "was that right?")).Level = QuestionLevels.MergeName;
        (await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId)).Priority = ProjectPriorities.Paused;
        await h.Db.SaveChangesAsync();

        Assert.Equal(Key(done), Assert.Single(Value(await h.Attention.GetAttention(default)).Questions).IssueKey);
    }

    internal sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required IAuthService Keys { get; init; }
        public required AttentionController Attention { get; init; }
        public required Microsoft.Extensions.Time.Testing.FakeTimeProvider Time { get; init; }
        public required BackupService Backup { get; init; }
        public required BackupStatus Status { get; init; }
        public required FakeBackupProcess Process { get; init; }
        public required GooseWatch Watch { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required StubActorDirectory Actors { get; init; }

        /// <summary>Who is calling. Nobody, with the wall off, until a test says otherwise.</summary>
        public required StubCallerIdentity Caller { get; init; }

        /// <summary>The wall's switch, read on every call: a test turns it on by setting <c>Enabled</c>.</summary>
        public required global::Hatch.Api.Services.Auth.AuthOptions Auth { get; init; }
        public required Runners RunnerList { get; init; }
        public required RunnerSessions Sessions { get; init; }
        public required int ProjectId { get; init; }
        public required int Inbox { get; init; }
        public required int Todo { get; init; }
        public required int InProgress { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }

        private int next = 1;
        private int nextRepoOrder = 1;

        /// <summary>A runner row, placed directly - this is not RunnersController's own heartbeat rules to pin.</summary>
        public async Task RunnerAsync(
            string name, DateTimeOffset? exhaustedUntil, DateTimeOffset? lastSeenAt = null, string[]? models = null,
            string[]? has = null, string? agent = null, string state = "running", bool? standing = null)
        {
            Db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name,
                Kind = "loop",
                FirstSeenAt = Time.GetUtcNow(),
                LastSeenAt = lastSeenAt ?? Time.GetUtcNow(),
                State = state,
                Where = $"host:/checkouts/{name}",
                ExhaustedUntil = exhaustedUntil,
                Models = models is null ? null : string.Join('\n', models),
                Has = has is null ? null : string.Join('\n', has),
                Agent = agent,
                Standing = standing,
            });
            await Db.SaveChangesAsync();
        }

        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>A role on a project, written straight to the table.</summary>
        public async Task MemberAsync(int projectId, Guid personId, string role)
        {
            Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = projectId, PersonId = personId, Role = role, CreatedAt = Now });
            await Db.SaveChangesAsync();
        }

        /// <summary>A level and the person who set it, written straight to the row. A null person is a level no one recorded.</summary>
        public async Task SetLevelAsync(EfHatchIssue issue, int? preApproval, Guid? setter)
        {
            issue.PreApproval = preApproval;
            issue.PreApprovalSetBy = preApproval is null ? null : setter;
            await Db.SaveChangesAsync();
        }

        public async Task SetScopeAsync(Guid personId, string mode, params int[] projects)
        {
            Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = personId, Mode = mode, UpdatedBy = "test", UpdatedAt = Now });
            Db.PersonScopeProjects.AddRange(projects.Select(id => new EfHatchPersonScopeProject { PersonId = personId, ProjectId = id }));
            await Db.SaveChangesAsync();
        }

        public async Task TickAsync(int statusId, Action<EfHatchStatus> tick)
        {
            tick(await Db.Statuses.FirstAsync(s => s.Id == statusId));
            await Db.SaveChangesAsync();
        }

        private Waiting? waiting;

        /// <summary>The waiting list's reader, built beside <see cref="Attention"/> and over the same context.</summary>
        public Waiting Waiting => waiting ??= NewWaiting(Db);

        /// <summary>The same reader, for one whose scope holds only <paramref name="projects"/>.</summary>
        public Waiting WaitingFor(params int[] projects) => NewWaiting(ScopeSeed.Request(Options, ScopeSeed.Only(projects)));

        /// <summary>A reader over <paramref name="db"/>, with a dispatch of its own, as a request or a job's scope has one.</summary>
        internal Waiting NewWaiting(HatchContext db)
        {
            var claims = TestClaims.With();
            var dispatch = new Dispatch(db, Actors, claims, Time, Keys, Sessions);
            var options = Microsoft.Extensions.Options.Options.Create(new HatchOptions());
            var attention = new AttentionRead(db, Actors, RunnerList, Time, dispatch, Backup, Keys, Watch, options, Caller, Sessions, Microsoft.Extensions.Options.Options.Create(Auth));
            var stuck = new StuckList(db, new ReadyWork(dispatch, db, RunnerList, claims, Time), Time);

            return new Waiting(db, Actors, Time, dispatch, attention, stuck, Caller, Keys);
        }

        /// <summary>The same controller, for a reader whose scope holds only <paramref name="projects"/>.</summary>
        public AttentionController AttentionFor(params int[] projects)
        {
            var scoped = ScopeSeed.Request(Options, ScopeSeed.Only(projects));
            return new AttentionController(scoped, Actors, RunnerList, Time, new Dispatch(scoped, Actors, TestClaims.With(), Time, Keys, Sessions), Backup, Keys, Watch, Microsoft.Extensions.Options.Options.Create(new HatchOptions()), Caller, Sessions, Microsoft.Extensions.Options.Options.Create(Auth));
        }

        /// <summary>A live key with no beat of its own, minted through <see cref="Keys"/> - the identity a session is held against.</summary>
        public async Task<EfApiKey> AddKeyAsync(string name, Guid? owner = null)
        {
            var created = await Keys.CreateApiKeyAsync(name, owner, default);
            return created!.Key;
        }

        /// <summary>A failure row, placed directly: <paramref name="began"/> is how long before now it began.</summary>
        public async Task FailAsync(EfApiKey key, string where, string kind, string? why, TimeSpan began, bool ended)
        {
            Db.RunnerFailures.Add(new EfHatchRunnerFailure
            {
                ApiKeyId = key.Id, Where = where, Kind = kind, Why = why,
                BeganAt = Time.GetUtcNow() - began, LastReportedAt = Time.GetUtcNow(),
                EndedAt = ended ? Time.GetUtcNow() : null,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A live loop session for a key, placed directly - the session-carrying counterpart to <see cref="RunnerAsync"/>.</summary>
        public async Task AddSessionAsync(
            EfApiKey key, string? where = null, string? agent = null, bool standing = true, string? signing = null,
            string? forge = null, string? forgeWhy = null, string? models = null, string[]? has = null, Guid? holding = null, bool? clones = null)
        {
            Db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                Has = has is null ? null : string.Join('\n', has),
                HoldingTakeoverId = holding,
                Clones = clones,
                ApiKeyId = key.Id,
                Kind = EfHatchRunner.LoopKind,
                State = EfHatchRunner.Running,
                StartedAt = Time.GetUtcNow(),
                LastSeenAt = Time.GetUtcNow(),
                Where = where,
                Standing = standing,
                Agent = agent,
                Signing = signing,
                Forge = forge,
                ForgeWhy = forgeWhy,
                Models = models,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>The state of a repository's <c>.hatch/dependencies.json</c> on a trunk, written straight to the table.</summary>
        public async Task DependencyFileAsync(EfHatchProjectRepository repo, string trunk, params DeclaredDependency[] entries)
        {
            Db.DependencyFiles.Add(new EfHatchDependencyFile
            {
                Remote = repo.Remote,
                Canonical = repo.Canonical,
                Trunk = trunk,
                Sha = new string('a', 40),
                State = EfHatchDependencyFile.ParsedState,
                Entries = EfHatchDependencyFile.WriteEntries(entries),
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A dependency edge, written straight to the table: <paramref name="issue"/> waits on <paramref name="blocker"/>.</summary>
        public async Task DependsAsync(EfHatchIssue issue, EfHatchIssue blocker)
        {
            Db.Dependencies.Add(new EfHatchIssueDependency
            {
                IssueId = issue.Id,
                DependsOnId = blocker.Id,
                CreatedBy = "hatch-agent",
                CreatedAt = Now,
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// An issue placed directly. These tests are about which column an
        /// issue stands in and what it carries, so the column, the rank and the
        /// URL are the inputs; what the routes that write them refuse is
        /// <see cref="IssuesControllerTests"/>' business.
        /// </summary>
        public async Task<EfHatchIssue> FileAsync(
            string type, string title, int statusId, long rank = 1024, string? pullRequestUrl = null,
            long? parentId = null, int? projectId = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId ?? ProjectId,
                Number = next++,
                Type = type,
                Title = title,
                Description = "",
                StatusId = statusId,
                Rank = rank,
                PullRequestUrl = pullRequestUrl,
                ParentId = parentId,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>
        /// A runner's verdict, written straight to the row: these tests are about
        /// who reads it, not about what the route refuses. Replaces any existing
        /// row for the same issue and repository, mirroring what
        /// <c>MergeCheckController</c> does for real, so a second call for the
        /// same issue and remote clears the first rather than leaving both.
        /// </summary>
        public async Task CheckAsync(
            EfHatchIssue issue, string verdict, string[]? files = null, string remote = "forge.example/owner/repo",
            string? branchSha = null, bool? holdsTrunk = null, string? playbookFilePath = null,
            string? dependencyFilePath = null, string? dependencyFileContent = null, string? inTrunkBranch = null)
        {
            Db.MergeChecks.RemoveRange(
                Db.MergeChecks.Where(m => m.IssueId == issue.Id && m.Remote == remote));

            var hasBranch = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted;

            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = remote,
                Trunk = "main",
                TrunkSha = new string('1', 40),
                Verdict = verdict,
                Branch = hasBranch ? "ha-1-thing" : verdict == MergeVerdicts.None ? inTrunkBranch : null,
                BranchSha = hasBranch ? branchSha ?? new string('2', 40) : verdict == MergeVerdicts.None && inTrunkBranch is not null ? new string('2', 40) : null,
                HoldsTrunk = hasBranch ? holdsTrunk : null,
                PlaybookFilePath = hasBranch ? playbookFilePath : null,
                DependencyFilePath = hasBranch ? dependencyFilePath : null,
                DependencyFileContent = hasBranch ? dependencyFileContent : null,
                Files = EfHatchMergeCheck.JoinFiles(files ?? []),
                CheckedAt = Now,
                Runner = "box:/work/repo",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        public async Task ContributionAsync(
            EfHatchIssue issue, string? pullRequestUrl, string? originInstance = null, string? originKey = null, bool preApproved = false)
        {
            Db.Contributions.Add(new EfHatchContribution
            {
                IssueId = issue.Id, PullRequestUrl = pullRequestUrl, HeadBranch = "feature/thing",
                AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
                OriginInstance = originInstance, OriginKey = originKey,
                PreApprovedFor = preApproved ? Guid.NewGuid() : null,
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>Replaces any existing row for the same issue and repository, for the same reason <see cref="CheckAsync"/> does.</summary>
        public async Task BuildAsync(
            EfHatchIssue issue, string verdict, string[]? failing = null, string remote = "forge.example/owner/repo",
            string? sha = null)
        {
            Db.BuildChecks.RemoveRange(
                Db.BuildChecks.Where(b => b.IssueId == issue.Id && b.Remote == remote));

            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = remote,
                Branch = "ha-1-thing",
                Sha = sha ?? new string('2', 40),
                ShaSince = Now,
                Verdict = verdict,
                Failing = EfHatchBuildCheck.WriteFailing((failing ?? []).Select(n => new FailingCheckDto(n)).ToList()),
                CheckedAt = Now,
                Runner = "box:/work/repo",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>A trunk verdict, written straight to the row - the same reason <see cref="BuildAsync"/> is.</summary>
        public async Task<EfHatchTrunkBuild> TrunkAsync(
            string verdict, string[]? failing = null, string remote = "forge.example/owner/repo", string trunk = "main",
            string? sha = null, long? bugIssueId = null)
        {
            var row = new EfHatchTrunkBuild
            {
                Remote = remote,
                Canonical = remote,
                Trunk = trunk,
                Sha = sha ?? new string('2', 40),
                ShaSince = Now,
                Verdict = verdict,
                Failing = EfHatchBuildCheck.WriteFailing((failing ?? []).Select(n => new FailingCheckDto(n)).ToList()),
                CheckedAt = Now,
                Runner = "box:/work/repo",
                CheckedBy = "runner",
                FixIssueId = bugIssueId,
            };

            Db.TrunkBuilds.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        /// <summary>
        /// A project's landing policy and check requirement, written straight
        /// onto the row - what the write route accepts is a separate task's
        /// business.
        /// </summary>
        public async Task SetLandingAsync(string? landing = null, bool? checksRequired = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            if (landing is not null) project.Landing = landing;
            if (checksRequired is not null) project.ChecksRequired = checksRequired.Value;
            await Db.SaveChangesAsync();
        }

        /// <summary>The project's check-approves-merge flag, written straight onto the row.</summary>
        public async Task SetCheckApprovesMergeAsync(bool on = true)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.CheckApprovesMerge = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A landing a runner recorded, written straight to the table, with the
        /// canonical the raw remote - as <see cref="TrunkAsync"/> writes it - so
        /// the two join. Contained by <paramref name="containedBy"/> when given,
        /// and unseen otherwise.
        /// </summary>
        public async Task LandingAsync(
            EfHatchIssue issue, string sha, string? containedBy = null,
            string remote = "forge.example/owner/repo", string trunk = "main")
        {
            Db.Landings.Add(new EfHatchLanding
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = remote,
                Trunk = trunk,
                Sha = sha,
                ContainedBy = containedBy,
                RecordedAt = Now,
                CheckedAt = containedBy is null ? null : Now,
                RecordedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A remote bound to the project, written straight to the table in the
        /// order it is called - every issue <see cref="FileAsync"/> files lands
        /// in the one shared project, so every test binds against the same
        /// list. What the route that writes these accepts and refuses is
        /// <c>ProjectsControllerTests</c>'s business.
        /// </summary>
        public async Task<EfHatchProjectRepository> BindRepositoryAsync(string remote, string? baseBranch = null, int? projectId = null)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            var repo = new EfHatchProjectRepository
            {
                ProjectId = projectId ?? ProjectId,
                Remote = remote,
                Canonical = canonical!,
                BaseBranch = baseBranch,
                SortOrder = nextRepoOrder++,
                CreatedAt = Now,
            };

            Db.ProjectRepositories.Add(repo);
            await Db.SaveChangesAsync();
            return repo;
        }

        /// <summary>What an operator does on the Statuses page, written straight to the row.</summary>
        public async Task RenameAsync(int statusId, string name)
        {
            (await Db.Statuses.SingleAsync(s => s.Id == statusId)).Name = name;
            await Db.SaveChangesAsync();
        }

        /// <summary>The other thing they do there: dragging a column somewhere else.</summary>
        public async Task ReorderAsync(int statusId, int sortOrder)
        {
            (await Db.Statuses.SingleAsync(s => s.Id == statusId)).SortOrder = sortOrder;
            await Db.SaveChangesAsync();
        }

        /// <summary>A deferred column dropped into the board at a given position.</summary>
        public async Task<int> ShelfAsync(int sortOrder)
        {
            var shelf = new EfHatchStatus { Name = "shelved", SortOrder = sortOrder, IsDeferred = true };
            Db.Statuses.Add(shelf);
            await Db.SaveChangesAsync();
            return shelf.Id;
        }

        public async Task<EfHatchComment> AskAsync(EfHatchIssue issue, string body, DateTimeOffset? at = null)
        {
            var comment = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "hatch-agent",
                Body = body,
                Kind = EfHatchComment.Question,
                CreatedAt = at ?? Now,
            };

            Db.Comments.Add(comment);
            await Db.SaveChangesAsync();
            return comment;
        }

        public async Task AnswerAsync(EfHatchIssue issue, EfHatchComment question, string body)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "operator",
                Body = body,
                Kind = EfHatchComment.Answer,
                AnswersId = question.Id,
                CreatedAt = Now,
            });

            await Db.SaveChangesAsync();
        }
    }

    /// <summary>A board with the shape the Playbooks migration leaves behind.</summary>
    internal static async Task<Harness> NewAsync(string backupPath = "", IssueClaims? claims = null)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var actors = new StubActorDirectory();
        var caller = new StubCallerIdentity();
        var auth = new global::Hatch.Api.Services.Auth.AuthOptions();

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, inbox, todo, doing, review, done);
        await db.SaveChangesAsync();

        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now);
        var runners = new Runners(Microsoft.Extensions.Options.Options.Create(new HatchOptions()), Microsoft.Extensions.Options.Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(
            coreDb, Microsoft.Extensions.Options.Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);
        var sessions = new RunnerSessions(runners);

        var (backup, status, process) = NewBackup(time, backupPath);
        var watch = new GooseWatch(time);

        return new Harness
        {
            Db = db,
            Keys = keys,
            Caller = caller,
            Auth = auth,
            Attention = new AttentionController(db, actors, runners, time, new Dispatch(db, actors, claims ?? TestClaims.With(), time, keys, sessions), backup, keys, watch, Microsoft.Extensions.Options.Options.Create(new HatchOptions()), caller, sessions, Microsoft.Extensions.Options.Options.Create(auth)),
            Options = options,
            Actors = actors,
            RunnerList = runners,
            Sessions = sessions,
            Time = time,
            Backup = backup,
            Status = status,
            Process = process,
            Watch = watch,
            ProjectId = project.Id,
            Inbox = inbox.Id,
            Todo = todo.Id,
            InProgress = doing.Id,
            Review = review.Id,
            Done = done.Id,
        };
    }

    /// <summary>
    /// A board too short to have a review column at all: one terminal column,
    /// with nothing to its left. Not a board anybody would keep, but it is one
    /// the Statuses page can be left in halfway through building a new one.
    /// </summary>
    private static async Task<Harness> OneColumnAsync(string backupPath = "")
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var actors = new StubActorDirectory();
        var caller = new StubCallerIdentity();
        var auth = new global::Hatch.Api.Services.Auth.AuthOptions();

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var done = new EfHatchStatus { Name = "done", SortOrder = 10, IsTerminal = true };
        db.AddRange(project, done);
        await db.SaveChangesAsync();

        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now);
        var runners = new Runners(Microsoft.Extensions.Options.Options.Create(new HatchOptions()), Microsoft.Extensions.Options.Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(
            coreDb, Microsoft.Extensions.Options.Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);
        var sessions = new RunnerSessions(runners);

        var (backup, status, process) = NewBackup(time, backupPath);
        var watch = new GooseWatch(time);

        return new Harness
        {
            Db = db,
            Keys = keys,
            Caller = caller,
            Auth = auth,
            Attention = new AttentionController(db, actors, runners, time, new Dispatch(db, actors, TestClaims.With(), time, keys, sessions), backup, keys, watch, Microsoft.Extensions.Options.Options.Create(new HatchOptions()), caller, sessions, Microsoft.Extensions.Options.Options.Create(auth)),
            Options = options,
            Actors = actors,
            RunnerList = runners,
            Sessions = sessions,
            Time = time,
            Backup = backup,
            Status = status,
            Process = process,
            Watch = watch,
            ProjectId = project.Id,
            Inbox = done.Id,
            Todo = done.Id,
            InProgress = done.Id,
            Review = done.Id,
            Done = done.Id,
        };
    }

    /// <summary>
    /// A <see cref="BackupService"/> wired as BackupControllerTests wires it:
    /// the harness's own clock, and a fake process that writes nothing real.
    /// </summary>
    internal static (BackupService Service, BackupStatus Status, FakeBackupProcess Process) NewBackup(
        Microsoft.Extensions.Time.Testing.FakeTimeProvider time, string path)
    {
        var status = new BackupStatus(time);
        var process = new FakeBackupProcess();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hatch"] = "Host=db-test;Port=5433;Username=hatchuser;Password=s3cret;Database=hatchdb",
            })
            .Build();
        var service = new BackupService(
            Microsoft.Extensions.Options.Options.Create(new HatchOptions { BackupPath = path }),
            configuration, process, status, time, NullLogger<BackupService>.Instance);

        return (service, status, process);
    }

    internal sealed class FakeBackupProcess : IBackupProcess
    {
        public byte[] Stdout { get; set; } = [];
        public int ExitCode { get; set; }
        public string Stderr { get; set; } = "";

        public async Task<BackupProcessResult> RunAsync(BackupProcessStart start, Stream stdout, CancellationToken ct)
        {
            await stdout.WriteAsync(Stdout, ct);
            return new BackupProcessResult(ExitCode, Stderr);
        }
    }

    /// <summary>The display key of an issue these tests filed directly.</summary>
    internal static string Key(EfHatchIssue issue) => IssueKey.Format("AER", issue.Number);

    internal static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
