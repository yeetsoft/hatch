using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a project with a decisions limit owes: a waiting question counts one,
/// and so does a pull request the review judge says waits on an approver - see
/// <see cref="DecisionsOwed"/>.
/// </summary>
public class DecisionsOwedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private const string Canonical = "example.test/acme/aerie";

    [Fact]
    public async Task AWaitingQuestion_AddsOne()
    {
        var h = await NewAsync();
        var asked = await h.IssueAsync(h.InProgress);
        await h.QuestionAsync(asked);

        var owed = (await h.ReadAsync())[h.ProjectId];

        Assert.Equal(1, owed.Owed);
        Assert.Equal(["AER-1"], owed.Questions);
        Assert.Empty(owed.PullRequests);
    }

    [Fact]
    public async Task TwoQuestionsOnOneIssue_AddTwo()
    {
        var h = await NewAsync();
        var asked = await h.IssueAsync(h.InProgress);
        await h.QuestionAsync(asked);
        await h.QuestionAsync(asked);

        var owed = (await h.ReadAsync())[h.ProjectId];

        Assert.Equal(2, owed.Owed);
        Assert.Equal(["AER-1", "AER-1"], owed.Questions);
    }

    [Fact]
    public async Task TheQuestionASplitNames_AddsNothing()
    {
        var h = await NewAsync();
        var asked = await h.IssueAsync(h.InProgress);
        var named = await h.QuestionAsync(asked);
        await h.QuestionAsync(asked);
        var row = await h.Db.Issues.FirstAsync(i => i.Id == asked.Id);
        row.SplitAskedAt = Now;
        row.SplitAskedQuestionId = named.Id;
        await h.Db.SaveChangesAsync();

        Assert.Equal(1, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task AnAnsweredQuestion_AddsNothing()
    {
        var h = await NewAsync();
        var asked = await h.IssueAsync(h.InProgress);
        var question = await h.QuestionAsync(asked);
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = asked.Id, Author = "Nathan", AuthorKind = ActorKind.Person, Body = "yes",
            Kind = EfHatchComment.Answer, AnswersId = question.Id, CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task AQuestionOnAnIssueInATerminalColumn_IsLeftOut()
    {
        var h = await NewAsync();
        await h.QuestionAsync(await h.IssueAsync(h.Done));

        // The same rule Questions.WaitingAsync gives every other count.
        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task AQuestionInAProjectWithNoLimit_AddsNothingAnywhere()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH", limit: null);
        await h.QuestionAsync(await h.IssueAsync(h.InProgress, projectId: other));

        var read = await h.ReadAsync();

        Assert.Equal(h.ProjectId, Assert.Single(read.Keys));
        Assert.Equal(0, read[h.ProjectId].Owed);
    }

    [Fact]
    public async Task TheScansTree_GivesTheSameCountAsTheReadersTree()
    {
        var h = await NewAsync();
        await h.QuestionAsync(await h.IssueAsync(h.InProgress));
        var waiting = await h.IssueAsync(h.InReview, pullRequest: true);
        await h.CleanAndGreenAsync(waiting);

        // The dispatcher's scan builds its tree with filters ignored, the board's reader with the reader's own.
        var scanTree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default, ignoreFilters: true);
        var scan = await DecisionsOwed.ReadAsync(h.Db, scanTree, default, limitsFromTree: true);
        var reader = await h.ReadAsync();

        Assert.Equal(2, scan[h.ProjectId].Owed);
        Assert.Equal(reader[h.ProjectId].Questions, scan[h.ProjectId].Questions);
        Assert.Equal(reader[h.ProjectId].PullRequests, scan[h.ProjectId].PullRequests);
    }

    [Fact]
    public async Task ACleanGreenPullRequestBelowPreApproved_AddsOne()
    {
        var h = await NewAsync();
        var waiting = await h.IssueAsync(h.InReview, pullRequest: true);
        await h.CleanAndGreenAsync(waiting);

        var owed = (await h.ReadAsync())[h.ProjectId];

        Assert.Equal(1, owed.Owed);
        Assert.Equal(["AER-1"], owed.PullRequests);
        Assert.Empty(owed.Questions);
    }

    [Fact]
    public async Task APreApprovedPullRequest_AddsNothing()
    {
        var h = await NewAsync();
        var carried = await h.IssueAsync(h.InReview, pullRequest: true, preApproval: PreApprovalLevels.PreApproved);
        await h.CleanAndGreenAsync(carried);

        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task APullRequestWhoseBuildFailed_AddsNothing()
    {
        var h = await NewAsync();
        var failing = await h.IssueAsync(h.InReview, pullRequest: true);
        await h.CleanAndGreenAsync(failing, build: BuildVerdicts.Failed);

        // It is build work for an agent, not a decision for a person.
        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task AReviewIssueInAnUnlimitedProject_AddsNothing()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH", limit: null);
        var waiting = await h.IssueAsync(h.InReview, pullRequest: true, projectId: other);
        await h.CleanAndGreenAsync(waiting);

        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task ATaskThatRidesAStorysPullRequest_AddsNothing_AndOneWithItsOwnAddsOne()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync(h.InProgress, type: "story", onePullRequest: true);
        var rider = await h.IssueAsync(h.InReview, type: "task", parent: story);
        await h.CleanAndGreenAsync(rider);

        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);

        rider.PullRequestUrl = "https://example.test/acme/aerie/pull/9";
        await h.Db.SaveChangesAsync();

        var owed = (await h.ReadAsync())[h.ProjectId];
        Assert.Equal(1, owed.Owed);
        Assert.Equal(["AER-2"], owed.PullRequests);
    }

    [Fact]
    public async Task AQuestionAndAPullRequestTogether_AreAtTheLimit()
    {
        var h = await NewAsync(limit: 2);
        await h.QuestionAsync(await h.IssueAsync(h.InProgress));
        Assert.False((await h.ReadAsync())[h.ProjectId].AtLimit);

        await h.CleanAndGreenAsync(await h.IssueAsync(h.InReview, pullRequest: true));

        var owed = (await h.ReadAsync())[h.ProjectId];
        Assert.Equal(2, owed.Owed);
        Assert.True(owed.AtLimit);
    }

    [Fact]
    public async Task WithNoLimitedProject_ReadsNothingBeyondTheProjects()
    {
        var h = await NewAsync(limit: null);
        await h.QuestionAsync(await h.IssueAsync(h.InProgress));

        // A null tree would throw if the read went on to use it.
        var read = await DecisionsOwed.ReadAsync(h.Db, null!, default);

        Assert.Empty(read);
    }

    [Theory]
    [InlineData("own")]
    [InlineData("inherited")]
    [InlineData("project")]
    public async Task AParkedTicket_OwesNothing_AndOwesAgainWhenItComesBack(string pause)
    {
        var h = await NewAsync();
        var epic = await h.IssueAsync(h.InProgress, type: "epic");
        var asked = await h.IssueAsync(h.InProgress, parent: epic);
        await h.QuestionAsync(asked);
        var waiting = await h.IssueAsync(h.InReview, pullRequest: true, parent: epic);
        await h.CleanAndGreenAsync(waiting);
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);

        async Task SetPausedAsync(bool paused)
        {
            int? level = paused ? PriorityLevels.Paused : null;
            if (pause == "own") asked.Priority = waiting.Priority = level;
            else if (pause == "inherited") epic.Priority = level;
            else project.Priority = paused ? ProjectPriorities.Paused : ProjectPriorities.Normal;
            await h.Db.SaveChangesAsync();
        }

        Assert.Equal(2, (await h.ReadAsync())[h.ProjectId].Owed);

        await SetPausedAsync(true);
        Assert.Equal(0, (await h.ReadAsync())[h.ProjectId].Owed);

        await SetPausedAsync(false);
        Assert.Equal(2, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    [Fact]
    public async Task APausedTicketInADoneColumn_IsNotParked()
    {
        var h = await NewAsync();
        var done = await h.IssueAsync(h.Done);
        done.Priority = PriorityLevels.Paused;
        var question = await h.QuestionAsync(done);
        question.Level = QuestionLevels.MergeName;
        await h.Db.SaveChangesAsync();

        Assert.Equal(1, (await h.ReadAsync())[h.ProjectId].Owed);
    }

    // ---- Against Postgres ----

    /// <summary>
    /// The same reads over a real database, since the in-memory provider
    /// translates none of the SQL: the union under <see cref="Questions.WaitingAsync"/>,
    /// the unfiltered reads and the review judge's joins.
    /// </summary>
    [SkippableFact]
    public async Task AgainstPostgres_AQuestionAndAPullRequestAreOwed_AndAPreApprovedRowIsNot()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - run `make test-api-db`, or point the variable at a scratch database.");
        var connection = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

        // The board's own columns where the migrations seeded them, else four of the test's own.
        if (!await db.Statuses.AnyAsync())
        {
            db.Statuses.AddRange(
                new EfHatchStatus { Name = "To Do", SortOrder = 10 }, new EfHatchStatus { Name = "In Review", SortOrder = 30 },
                new EfHatchStatus { Name = "Done", SortOrder = 40, IsTerminal = true });
            await db.SaveChangesAsync();
        }

        var statuses = await db.Statuses.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();
        var review = Columns.AwaitingReview(statuses)!;
        var open = statuses.First(x => !x.IsTerminal && !x.IsDeferred && !x.IsProtected);
        var done = statuses.First(x => x.IsTerminal);

        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now, DecisionsLimit = 4 };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var h = new Harness { Db = db, ProjectId = project.Id, ToDo = open.Id, InProgress = open.Id, InReview = review.Id, Done = done.Id };

        var asked = await h.IssueAsync(h.InProgress);
        await h.QuestionAsync(asked);
        await h.QuestionAsync(asked);
        var waiting = await h.IssueAsync(h.InReview, pullRequest: true);
        await h.CleanAndGreenAsync(waiting);
        var carried = await h.IssueAsync(h.InReview, pullRequest: true, preApproval: PreApprovalLevels.PreApproved);
        await h.CleanAndGreenAsync(carried);

        var owed = (await h.ReadAsync())[h.ProjectId];

        Assert.Equal(3, owed.Owed);
        Assert.Equal(["AER-1", "AER-1"], owed.Questions);
        Assert.Equal(["AER-2"], owed.PullRequests);
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required int ProjectId { get; init; }
        public required int ToDo { get; init; }
        public required int InProgress { get; init; }
        public required int InReview { get; init; }
        public required int Done { get; init; }

        public async Task<Dictionary<int, DecisionsOwed.ProjectDecisions>> ReadAsync() =>
            await DecisionsOwed.ReadAsync(Db, await PriorityTree.ForReaderAsync(Db, new StubActorDirectory(), default), default);

        public async Task<int> AddProjectAsync(string key, int? limit)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now, DecisionsLimit = limit };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        public async Task<EfHatchIssue> IssueAsync(
            int statusId, string type = "story", int? projectId = null, bool pullRequest = false, int? preApproval = null,
            bool onePullRequest = false, EfHatchIssue? parent = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            var issue = new EfHatchIssue
            {
                ProjectId = project.Id,
                Number = project.NextIssueNumber++,
                Type = type,
                Title = $"a {type}",
                StatusId = statusId,
                Rank = 100,
                ParentId = parent?.Id,
                PreApproval = preApproval,
                OnePullRequest = onePullRequest ? true : null,
                PullRequestUrl = pullRequest ? "https://example.test/acme/aerie/pull/1" : null,
                CreatedBy = "hatch",
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<EfHatchComment> QuestionAsync(EfHatchIssue issue)
        {
            var question = new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch", AuthorKind = ActorKind.Key, Body = "which way?",
                Kind = EfHatchComment.Question, CreatedAt = Now,
            };
            Db.Comments.Add(question);
            await Db.SaveChangesAsync();
            return question;
        }

        /// <summary>A branch that merges cleanly into the trunk, with a build on it that has the given verdict.</summary>
        public async Task CleanAndGreenAsync(EfHatchIssue issue, string build = BuildVerdicts.Passed)
        {
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = Canonical, Canonical = Canonical, Trunk = "main", TrunkSha = "t1",
                Branch = "ha-1", BranchSha = "b1", Verdict = MergeVerdicts.Clean,
                CheckedAt = Now, Runner = "somewhere", CheckedBy = "hatch",
            });
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = Canonical, Canonical = Canonical, Branch = "ha-1", Sha = "b1",
                ShaSince = Now, Verdict = build, CheckedAt = Now, Runner = "somewhere", CheckedBy = "hatch",
            });
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync(int? limit = 3)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now, DecisionsLimit = limit };
        var todo = new EfHatchStatus { Name = "To Do", SortOrder = 10 };
        var inProgress = new EfHatchStatus { Name = "In Progress", SortOrder = 20 };
        var inReview = new EfHatchStatus { Name = "In Review", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, todo, inProgress, inReview, done);
        await db.SaveChangesAsync();

        return new Harness
        {
            Db = db,
            ProjectId = project.Id,
            ToDo = todo.Id,
            InProgress = inProgress.Id,
            InReview = inReview.Id,
            Done = done.Id,
        };
    }
}
