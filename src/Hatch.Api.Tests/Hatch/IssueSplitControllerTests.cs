using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Reading how a ticket would be split at its blocker: which ticket is split, what the
/// answer holds, what is refused, and that nothing is written.
/// </summary>
public class IssueSplitControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    // ---- What the answer holds ----

    [Fact]
    public async Task TheBlockedTicketAndWhatWaitsOnIt_Move_AndTheDoneOnesStay()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "Payments", h.Open);
        var done = await h.SeedAsync("story", "the form", h.Closed, epic);
        var blocked = await h.SeedAsync("story", "the charge", h.Open, epic);
        var waiting = await h.SeedAsync("story", "the receipt", h.Open, epic);
        await h.DependAsync(waiting, blocked);
        await h.DependAsync(waiting, done);

        var plan = await h.PlanAsync(epic, blocked: [blocked]);

        Assert.Equal(epic.Key, plan.Key);
        Assert.Equal(
            [
                new SplitTicketDto(blocked.Key, "story", "the charge", epic.Key, "working", null),
                new SplitTicketDto(waiting.Key, "story", "the receipt", epic.Key, "working", blocked.Key),
            ],
            plan.Moves);
        Assert.Empty(plan.Cuts);
        Assert.Empty(plan.Stays);
        Assert.Equal(1, plan.Done);
        Assert.False(plan.Whole);
        Assert.Equal("Payments, part 2", plan.Title);
        Assert.Equal($"{epic.Key} has nothing left to finish.", plan.Closes);
        Assert.Null(plan.Refusal);
        Assert.Equal(64, plan.Stamp.Length);
        Assert.Equal(0, plan.Hidden);
    }

    [Fact]
    public async Task ACutStory_ListsWhatGoesToEachHalf()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var story = await h.SeedAsync("story", "a story", h.Open, epic);
        var done = await h.SeedAsync("task", "done", h.Closed, story);
        var blocked = await h.SeedAsync("task", "blocked", h.Open, story);
        var other = await h.SeedAsync("task", "free", h.Open, story);
        var shelved = await h.SeedAsync("story", "shelved", h.Shelf, epic);

        var plan = await h.PlanAsync(epic, blocked: [blocked]);

        var cut = Assert.Single(plan.Cuts);
        Assert.Equal(story.Key, cut.Key);
        Assert.Equal([blocked.Key], cut.Goes);
        Assert.Equal([done.Key, other.Key], cut.Stays);
        Assert.Equal([other.Key, shelved.Key], plan.Stays.Select(t => t.Key));
        Assert.Equal(1, plan.Done);
        // The story and its free task are the two open tickets that stay; the shelved one is not counted.
        Assert.Equal($"{epic.Key} can close once the 2 open tickets that stay are done.", plan.Closes);
    }

    [Fact]
    public async Task OneOpenTicketStaying_IsNamed()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        var other = await h.SeedAsync("story", "free", h.Open, epic);

        var plan = await h.PlanAsync(epic, blocked: [blocked]);

        Assert.Equal($"{epic.Key} can close once {other.Key} is done.", plan.Closes);
    }

    [Fact]
    public async Task WaitersElsewhereAndOnTheEpic_AreListed_UnlessTheyAreFinished()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        var free = await h.SeedAsync("story", "free", h.Open, epic);
        var elsewhere = await h.SeedAsync("story", "elsewhere", h.Open);
        var onEpic = await h.SeedAsync("story", "after the epic", h.Open);
        var finished = await h.SeedAsync("story", "finished", h.Closed);
        var onFree = await h.SeedAsync("story", "after the free one", h.Open);
        await h.DependAsync(elsewhere, blocked);
        await h.DependAsync(onEpic, epic);
        await h.DependAsync(finished, blocked);
        await h.DependAsync(onFree, free);

        var plan = await h.PlanAsync(epic, blocked: [blocked]);

        Assert.Equal([new SplitWaiterDto(elsewhere.Key, "elsewhere", blocked.Key)], plan.Elsewhere);
        Assert.Equal([new SplitWaiterDto(onEpic.Key, "after the epic", epic.Key)], plan.WaitOnEpic);
    }

    [Fact]
    public async Task ATaskWaitingOnItsStorysPullRequest_CountsAsDone()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var story = await h.SeedAsync("story", "a story", h.Open, epic, onePr: true);
        var built = await h.SeedAsync("task", "built", h.Review, story);
        var next = await h.SeedAsync("task", "blocked", h.Open, story);
        await h.DependAsync(next, built);

        var plan = await h.PlanAsync(epic, blocked: [next]);

        Assert.Equal(1, plan.Done);
        Assert.Equal([next.Key], plan.Moves.Select(t => t.Key));
        Assert.Equal(story.Key, Assert.Single(plan.Cuts).Key);
    }

    [Fact]
    public async Task NothingDoneAndNothingStaying_IsWhole_WithNoTitle()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);

        var plan = await h.PlanAsync(epic, blocked: [blocked]);

        Assert.True(plan.Whole);
        Assert.Null(plan.Title);
        Assert.Equal("Nothing would stay to close.", plan.Closes);
    }

    [Theory]
    [InlineData("Payments", "Payments, part 2")]
    [InlineData("Payments, part 2", "Payments, part 3")]
    [InlineData("Payments, part 9", "Payments, part 10")]
    [InlineData("Payments, part two", "Payments, part two, part 2")]
    public async Task TheTitle_CountsThePartsOn(string title, string expected)
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", title, h.Open);
        await h.SeedAsync("story", "done", h.Closed, epic);

        Assert.Equal(expected, (await h.PlanAsync(epic)).Title);
    }

    [Fact]
    public async Task ALongTitle_IsCutToFit()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", new string('a', EfHatchIssue.MaxTitleLength), h.Open);
        await h.SeedAsync("story", "done", h.Closed, epic);

        var title = (await h.PlanAsync(epic)).Title!;

        Assert.Equal(EfHatchIssue.MaxTitleLength, title.Length);
        Assert.EndsWith("a, part 2", title);
    }

    // ---- Which ticket is split ----

    [Fact]
    public async Task ATicketUnderAnEpic_SplitsTheEpic_AndIsBlocked()
    {
        var h = await NewAsync();
        var above = await h.SeedAsync("ambition", "above", h.Open);
        var epic = await h.SeedAsync("epic", "an epic", h.Open, above);
        var story = await h.SeedAsync("story", "a story", h.Open, epic);
        var task = await h.SeedAsync("task", "a task", h.Open, story);
        await h.SeedAsync("story", "done", h.Closed, epic);

        var plan = await h.PlanAsync(task);

        Assert.Equal(epic.Key, plan.Key);
        Assert.Equal([story.Key, task.Key], plan.Moves.Select(t => t.Key));
        Assert.Empty(plan.Stuck);
    }

    [Fact]
    public async Task ATicketWithNoEpicAbove_SplitsTheTopmostOne()
    {
        var h = await NewAsync();
        var story = await h.SeedAsync("story", "a story", h.Open);
        var task = await h.SeedAsync("task", "a task", h.Open, story);
        await h.SeedAsync("task", "done", h.Closed, story);

        var plan = await h.PlanAsync(task);

        Assert.Equal(story.Key, plan.Key);
        Assert.Equal([task.Key], plan.Moves.Select(t => t.Key));
    }

    [Fact]
    public async Task AKeyNoBoardHas_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Controller.GetSplit("AER-99", null, null, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.GetSplit("nonsense", null, null, default)).Result);
    }

    // ---- Stuck ----

    [Fact]
    public async Task WithNothingNamed_TheStuckTicketsAreListed_AndWhy()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var human = await h.SeedAsync("story", "by hand", h.Open, epic);
        var held = await h.SeedAsync("story", "held", h.Open, epic);
        var asked = await h.SeedAsync("story", "asked", h.Open, epic);
        var under = await h.SeedAsync("task", "under the asked one", h.Open, asked);
        await h.SeedAsync("story", "free", h.Open, epic);
        await h.MutateAsync(human, i => i.HumanWork = true);
        await h.MutateAsync(held, i => i.Held = true);
        await h.AskAsync(asked);

        var plan = await h.PlanAsync(epic);

        Assert.Equal(
            [
                new SplitStuckDto(human.Key, "by hand", Wip.WhyHumanWork),
                new SplitStuckDto(held.Key, "held", Wip.WhyHeld),
                new SplitStuckDto(asked.Key, "asked", Wip.WhyQuestion),
            ],
            plan.Stuck);
        Assert.Empty((await h.PlanAsync(epic, blocked: [under])).Stuck);
    }

    [Fact]
    public async Task AReasonTheEpicPassesDown_IsNotListed()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        await h.SeedAsync("story", "a story", h.Open, epic);
        await h.AskAsync(epic);

        Assert.Empty((await h.PlanAsync(epic)).Stuck);
    }

    [Fact]
    public async Task ATicketARunnerIsOn_IsNotStuck()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var story = await h.SeedAsync("story", "a story", h.Open, epic);
        await h.MutateAsync(story, i =>
        {
            i.HumanWork = true;
            i.ClaimToken = Guid.NewGuid();
            i.ClaimedBy = "a runner";
            i.ClaimRunner = "somewhere";
            i.ClaimedAt = Now;
            i.ClaimHeartbeatAt = Now;
        });

        Assert.Empty((await h.PlanAsync(epic)).Stuck);
    }

    // ---- Refusals ----

    [Fact]
    public async Task AKeptTicketLeftWaiting_IsARefusal_NamingBoth()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        var waiting = await h.SeedAsync("story", "waiting", h.Open, epic);
        await h.DependAsync(waiting, blocked);

        var plan = await h.PlanAsync(epic, blocked: [blocked], stays: [waiting]);

        Assert.Equal($"{waiting.Key} waits on {blocked.Key}, which moves.", plan.Refusal);
        Assert.Null(plan.Closes);
        Assert.Equal([blocked.Key], plan.Moves.Select(t => t.Key));
    }

    [Fact]
    public async Task AKeptTicketUnderAMovedOne_IsARefusal()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        var task = await h.SeedAsync("task", "a task", h.Open, blocked);

        var plan = await h.PlanAsync(epic, blocked: [blocked], stays: [task]);

        Assert.Equal($"{task.Key} is part of {blocked.Key}, which moves whole.", plan.Refusal);
    }

    [Theory]
    [InlineData("finished", "is finished, so there is nothing to split.")]
    [InlineData("shelved", "is set aside, so there is nothing to split.")]
    [InlineData("approved", "is in \"approved\", a protected column, so it cannot be split.")]
    public async Task AnEpicThatCannotBeSplit_AnswersTheSentenceAlone(string column, string sentence)
    {
        var h = await NewAsync();
        var held = await h.Db.Statuses.SingleAsync(s => s.Name == column);
        var epic = await h.SeedAsync("epic", "an epic", held);
        var story = await h.SeedAsync("story", "a story", h.Open, epic);

        // A key that is under nothing is not looked at: the refusal comes first.
        var plan = await h.PlanAsync(epic, blocked: [new Seeded(0, "AER-99"), story]);

        Assert.Equal($"{epic.Key} {sentence}", plan.Refusal);
        Assert.Equal(epic.Key, plan.Key);
        Assert.Empty(plan.Moves);
        Assert.Null(plan.Title);
        Assert.Null(plan.Closes);
    }

    [Fact]
    public async Task AKeyThatCannotBeNamed_IsABadRequest()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var story = await h.SeedAsync("story", "a story", h.Open, epic);
        var done = await h.SeedAsync("story", "done", h.Closed, epic);
        var shelved = await h.SeedAsync("story", "shelved", h.Shelf, epic);
        var stranger = await h.SeedAsync("story", "elsewhere", h.Open);

        async Task<object?> RefusedAsync(string[] blocked, string[] stays) =>
            Assert.IsType<BadRequestObjectResult>((await h.Controller.GetSplit(epic.Key, blocked, stays, default)).Result).Value;

        Assert.Equal($"{stranger.Key} is not under {epic.Key}", await RefusedAsync([stranger.Key], []));
        Assert.Equal($"{epic.Key} is not under {epic.Key}", await RefusedAsync([], [epic.Key]));
        Assert.Equal($"{done.Key} is not open", await RefusedAsync([done.Key], []));
        Assert.Equal($"{shelved.Key} is not open", await RefusedAsync([shelved.Key], []));
        Assert.Equal($"{story.Key} is named as blocked and as staying", await RefusedAsync([story.Key], [story.Key]));
    }

    // ---- A ticket the reader may not see ----

    [Fact]
    public async Task AHiddenTicketThatStays_IsCountedAndNotNamed()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        var hidden = await h.SeedAsync("story", "secret", h.Open, epic, hidden: true);
        var outside = await h.SeedAsync("story", "secret waiter", h.Open, hidden: true);
        await h.DependAsync(outside, blocked);

        var plan = await h.ScopedPlanAsync(epic, blocked: [blocked]);

        Assert.Null(plan.Refusal);
        Assert.Equal(2, plan.Hidden);
        Assert.Empty(plan.Stays);
        Assert.Empty(plan.Elsewhere);
        Assert.Equal($"{epic.Key} can close once the 1 open ticket that stays is done.", plan.Closes);
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(plan));
        Assert.DoesNotContain(hidden.Key, System.Text.Json.JsonSerializer.Serialize(plan));
    }

    [Fact]
    public async Task AHiddenTicketThatWouldMove_IsARefusalThatDoesNotNameIt()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        var hidden = await h.SeedAsync("story", "secret", h.Open, epic, hidden: true);
        await h.DependAsync(hidden, blocked);
        var outside = await h.SeedAsync("story", "waits on the secret one", h.Open);
        await h.DependAsync(outside, hidden);

        var plan = await h.ScopedPlanAsync(epic, blocked: [blocked]);

        Assert.Equal("A ticket in a project you cannot see would move, so you cannot make this split.", plan.Refusal);
        Assert.Equal([blocked.Key], plan.Moves.Select(t => t.Key));
        // The visible ticket outside waits only on the hidden one, so it is not listed under that key.
        Assert.Empty(plan.Elsewhere);
        Assert.Equal(1, plan.Hidden);
        Assert.DoesNotContain(hidden.Key, System.Text.Json.JsonSerializer.Serialize(plan));
    }

    [Fact]
    public async Task AHiddenTicketNamedAsBlocked_ReadsAsNotUnder()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var hidden = await h.SeedAsync("story", "secret", h.Open, epic, hidden: true);

        var result = await h.Scoped().GetSplit(epic.Key, [hidden.Key], null, default);

        Assert.Equal($"{hidden.Key} is not under {epic.Key}", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task AHiddenEpicAbove_IsARefusalWithNoKey()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "secret", h.Open, hidden: true);
        var story = await h.SeedAsync("story", "a story", h.Open, epic);

        var plan = await h.ScopedPlanAsync(story);

        Assert.Null(plan.Key);
        Assert.NotNull(plan.Refusal);
        Assert.Empty(plan.Moves);
    }

    // ---- The stamp, and writing nothing ----

    [Fact]
    public async Task TheStamp_HoldsOnATextEdit_AndChangesWithTheTreeAndItsDependencies()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var one = await h.SeedAsync("story", "one", h.Open, epic);
        var two = await h.SeedAsync("story", "two", h.Open, epic);
        var elsewhere = await h.SeedAsync("story", "elsewhere", h.Open);
        async Task<string> StampAsync() => (await h.PlanAsync(epic)).Stamp;
        var first = await StampAsync();

        await h.MutateAsync(one, i => { i.Title = "renamed"; i.Specification = "rewritten"; });
        await h.MutateAsync(epic, i => i.Title = "renamed");
        await h.DependAsync(elsewhere, one);
        Assert.Equal(first, await StampAsync());

        await h.DependAsync(two, one);
        var edged = await StampAsync();
        Assert.NotEqual(first, edged);

        await h.MutateAsync(one, i => i.StatusId = h.Closed.Id);
        var finished = await StampAsync();
        Assert.NotEqual(edged, finished);

        await h.SeedAsync("story", "three", h.Open, epic);
        var added = await StampAsync();
        Assert.NotEqual(finished, added);

        await h.MutateAsync(two, i => i.ParentId = null);
        Assert.NotEqual(added, await StampAsync());
    }

    [Fact]
    public async Task ReadingThePlan_WritesNothing()
    {
        var h = await NewAsync();
        var epic = await h.SeedAsync("epic", "an epic", h.Open);
        var blocked = await h.SeedAsync("story", "blocked", h.Open, epic);
        await h.SeedAsync("story", "done", h.Closed, epic);
        var before = await h.Db.Issues.AsNoTracking().OrderBy(i => i.Id).Select(i => new { i.Id, i.ParentId, i.UpdatedAt }).ToListAsync();

        await h.PlanAsync(epic, blocked: [blocked]);

        Assert.False(h.Db.ChangeTracker.HasChanges());
        Assert.Equal(before, await h.Db.Issues.AsNoTracking().OrderBy(i => i.Id).Select(i => new { i.Id, i.ParentId, i.UpdatedAt }).ToListAsync());
        Assert.Empty(await h.Db.IssueEvents.ToListAsync());
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    // ---- Harness ----

    private sealed record Seeded(long Id, string Key);

    private sealed class Harness
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required HatchContext Db { get; init; }
        public required IssueSplitController Controller { get; init; }
        public required int ProjectId { get; init; }
        public required int HiddenProjectId { get; init; }
        public required EfHatchStatus Open { get; init; }
        public required EfHatchStatus Review { get; init; }
        public required EfHatchStatus Closed { get; init; }
        public required EfHatchStatus Shelf { get; init; }

        private int next;

        public async Task<Seeded> SeedAsync(
            string type, string title, EfHatchStatus status, Seeded? parent = null, bool hidden = false, bool? onePr = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = hidden ? HiddenProjectId : ProjectId,
                Number = ++next,
                Type = type,
                Title = title,
                StatusId = status.Id,
                ParentId = parent?.Id,
                OnePullRequest = onePr,
                Rank = next * RankService.Gap,
                CreatedBy = "a person",
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return new Seeded(issue.Id, $"{(hidden ? "BBB" : "AER")}-{issue.Number}");
        }

        public async Task DependAsync(Seeded waiting, Seeded on)
        {
            Db.Dependencies.Add(new EfHatchIssueDependency
            {
                IssueId = waiting.Id, DependsOnId = on.Id, CreatedBy = "a person", CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task MutateAsync(Seeded issue, Action<EfHatchIssue> change)
        {
            change(await Db.Issues.SingleAsync(i => i.Id == issue.Id));
            await Db.SaveChangesAsync();
        }

        public async Task AskAsync(Seeded issue)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "runner", Body = "which one?", Kind = EfHatchComment.Question,
                Level = QuestionLevels.HoldName, CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public Task<SplitPlanDto> PlanAsync(Seeded issue, Seeded[]? blocked = null, Seeded[]? stays = null) =>
            ReadAsync(Controller, issue, blocked, stays);

        /// <summary>The same board, read by somebody who sees AER and not BBB.</summary>
        public IssueSplitController Scoped() => On(new HatchContext(
            Options,
            new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
            {
                Current = new VisibleProjects(false, new HashSet<int> { ProjectId }),
            }));

        public Task<SplitPlanDto> ScopedPlanAsync(Seeded issue, Seeded[]? blocked = null) =>
            ReadAsync(Scoped(), issue, blocked, null);

        private static async Task<SplitPlanDto> ReadAsync(IssueSplitController controller, Seeded issue, Seeded[]? blocked, Seeded[]? stays)
        {
            var result = await controller.GetSplit(
                issue.Key, blocked?.Select(s => s.Key).ToArray(), stays?.Select(s => s.Key).ToArray(), default);
            return result.Value ?? throw new InvalidOperationException($"expected a plan, got {result.Result}");
        }

        public static IssueSplitController On(HatchContext db)
        {
            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            return new IssueSplitController(db, actors, claims, new Dispatch(db, actors, claims, time), time);
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "BBB", Name = "Other", CreatedAt = Now };
        db.AddRange(project, other);
        var open = new EfHatchStatus { Name = "working", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 30, IsProtected = true };
        var closed = new EfHatchStatus { Name = "finished", SortOrder = 40, IsTerminal = true };
        var shelf = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        db.AddRange(open, review, approved, closed, shelf);
        await db.SaveChangesAsync();

        return new Harness
        {
            Options = options,
            Db = db,
            Controller = Harness.On(db),
            ProjectId = project.Id,
            HiddenProjectId = other.Id,
            Open = open,
            Review = review,
            Closed = closed,
            Shelf = shelf,
        };
    }
}
