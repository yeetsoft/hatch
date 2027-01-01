using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The half of splitting an epic the database owns: one transaction over everything, the lock that makes two splits
/// queue, and a pause that holds against a real dispatch. Skips without a Postgres; run it with
/// <c>make test-api-db API_FILTER=IssueSplitWriteDatabaseTests</c>.
/// </summary>
public class IssueSplitWriteDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task AFailingSecondSave_LeavesNoRow()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedAsync();
        var before = await w.CountsAsync();

        // The first save makes the epic and its ids; the second writes the rest. Fail the second.
        var fail = new FailOnSave(2);
        await using var db = w.Context(fail);
        var result = await w.Controller(db).PostSplit(w.Epic.Key, await w.RequestAsync("which?"), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(2, fail.Saves);
        Assert.Equal(before, await w.CountsAsync());
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestionAlreadyAsked_IsSetAsideOrKept_AgainstTheRealKeys(bool onTheOriginal)
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedAsync();
        long questionId;
        await using (var seed = w.Context())
        {
            var question = new EfHatchComment
            {
                IssueId = onTheOriginal ? w.Epic.Id : w.Blocked.Id, Author = "runner", Body = "which one?",
                Kind = EfHatchComment.Question, Level = QuestionLevels.HoldName, CreatedAt = Now,
            };
            seed.Comments.Add(question);
            await seed.SaveChangesAsync();
            questionId = question.Id;
        }

        var plan = await w.RequestAsync("ignored");
        await using var db = w.Context();
        var result = await w.Controller(db).PostSplit(w.Epic.Key, plan with { Question = null, QuestionId = questionId }, default);

        Assert.IsType<CreatedResult>(result.Result);
        await using var read = w.Context();
        var epic = await read.Issues.AsNoTracking().SingleAsync(i => i.Title == "Payments, part 2");
        var old = await read.Comments.AsNoTracking().SingleAsync(c => c.Id == questionId);
        if (onTheOriginal)
        {
            Assert.NotNull(old.AskedAgainId);
            Assert.Equal(old.AskedAgainId, epic.WaitsForQuestionId);
        }
        else
        {
            Assert.Null(old.AskedAgainId);
            Assert.Equal(questionId, epic.WaitsForQuestionId);
        }
    }

    [SkippableFact]
    public async Task TwoSplitsAtOnce_WriteOne_AndRefuseTheOtherAsStale()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedAsync();
        var request = await w.RequestAsync("which?");

        await using var one = w.Context();
        await using var two = w.Context();
        var results = await Task.WhenAll(
            w.Controller(one).PostSplit(w.Epic.Key, request, default),
            w.Controller(two).PostSplit(w.Epic.Key, request, default));

        Assert.Equal(1, results.Count(r => r.Result is CreatedResult));
        var refused = Assert.Single(results, r => r.Result is ConflictObjectResult);
        Assert.Contains("changed since the plan was read", (string)((ConflictObjectResult)refused.Result!).Value!);

        await using var read = w.Context();
        Assert.Equal(1, await read.Issues.AsNoTracking().CountAsync(i => i.Title == "Payments, part 2"));
        Assert.Equal(1, await read.IssueEvents.AsNoTracking().CountAsync(e => e.Kind == EfHatchIssueEvent.SplitOff && e.IssueId == w.Epic.Id));
    }

    [SkippableFact]
    public async Task ADispatch_OffersNothingUnderTheNewEpic_BeforeAndAfterTheQuestionIsAnswered()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedAsync();

        // Before the split the blocked story is ready to be worked.
        Assert.Null((await w.ScanRowAsync(w.Blocked.Id))!.Blocked);

        await using (var db = w.Context())
            Assert.IsType<CreatedResult>((await w.Controller(db).PostSplit(w.Epic.Key, await w.RequestAsync("which?"), default)).Result);

        await using var read = w.Context();
        var newEpic = await read.Issues.AsNoTracking().SingleAsync(i => i.Title == "Payments, part 2");
        var under = await read.Issues.AsNoTracking().Where(i => i.ParentId == newEpic.Id).Select(i => i.Id).ToListAsync();
        Assert.Equal(new[] { w.Blocked.Id, w.Waiting.Id }.Order(), under.Order());

        async Task AssertNothingOfferedAsync()
        {
            foreach (var id in under)
            {
                var row = await w.ScanRowAsync(id);
                Assert.True(row is { Blocked: not null }, $"a ticket under the new epic is offered ({id})");
                Assert.Equal(PriorityLevels.Paused, row.EffectivePriority);
            }
        }

        await AssertNothingOfferedAsync();

        // Answering the question does not lift the pause: only a person does.
        var question = await read.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question);
        await using (var db = w.Context())
        {
            db.Comments.Add(new EfHatchComment { IssueId = newEpic.Id, Author = "Sam", Body = "this one", AnswersId = question.Id, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        await AssertNothingOfferedAsync();
    }

    /// <summary>
    /// HA-4256's own version of the test below: the same eight-done epic, split by a key's own claim rather than a
    /// person. The original still closes by itself, and the parked half is never offered, before or after the
    /// question is answered.
    /// </summary>
    [SkippableFact]
    public async Task AKeysSplit_ClosesByItself_AndTheParkedHalfIsNeverOffered()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForClosingAsync();
        await w.ClaimAsync(w.Epic, "a-session");

        await using (var db = w.Context())
        {
            var request = await w.RequestAsync("ignored");
            var question = await db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question);
            var split = await w.ControllerForKey(db, "a-session")
                .PostSplit(w.Epic.Key, request with { Question = null, QuestionId = question.Id }, default);
            Assert.IsType<CreatedResult>(split.Result);
        }

        // The session that made the split lets go, the way a real one does once its increment ends.
        await w.ReleaseClaimAsync(w.Epic);

        await using var read = w.Context();
        var newEpic = await read.Issues.AsNoTracking().SingleAsync(i => i.Title == "Payments, part 2");
        Assert.Null(newEpic.PrioritySetBy);
        var parked = await read.Issues.AsNoTracking()
            .Where(i => i.Id == newEpic.Id || i.ParentId == newEpic.Id).Select(i => i.Id).ToListAsync();
        Assert.Equal(3, parked.Count);

        async Task AssertParkedAsync()
        {
            foreach (var id in parked)
            {
                var row = await w.ScanRowAsync(id);
                Assert.True(row is { Blocked: not null }, $"a parked ticket is offered ({id})");
            }
        }

        await AssertParkedAsync();

        // The closeout: the epic as any epic, with what left named and nothing to press again.
        var key = IssueKey.Format("AER", (await read.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Epic.Id)).Number);
        await using (var db = w.Context())
        {
            var work = (await w.Work(db).GetWork(key, null, default)).Value!;
            Assert.Null(work.Blocked);
            Assert.False(work.Hop);
            Assert.Equal("review", work.ToStatus!.Name);
            var split = Assert.Single(work.SplitOff!);
            Assert.Equal("which processor?", split.Question);
            Assert.Equal(IssueKey.Format("AER", newEpic.Number), split.NewKey);
            Assert.Equal([w.Blocked.Key, w.Waiting.Key], split.Moved);
        }

        // The session's own move to review.
        await using (var db = w.Context())
        {
            var epic = await db.Issues.SingleAsync(i => i.Id == w.Epic.Id);
            epic.StatusId = (await db.Statuses.SingleAsync(s => s.Name == "review")).Id;
            await db.SaveChangesAsync();
        }

        var closing = await w.ScanRowAsync(w.Epic.Id);
        Assert.Equal((null, HopKinds.Close), (closing!.Blocked, closing.HopKind));

        await using (var db = w.Context())
        {
            var hopped = await w.Work(db).HopWork(key, ct: default);
            Assert.True(hopped.Result is null or OkObjectResult, $"the hop was refused: {(hopped.Result as ObjectResult)?.Value}");
        }

        var closed = await read.Issues.AsNoTracking().Include(i => i.Status).SingleAsync(i => i.Id == w.Epic.Id);
        Assert.Equal("done", closed.Status!.Name);
        await AssertParkedAsync();

        // Answering the question lifts nothing: only a person does.
        await using (var db = w.Context())
        {
            var asked = await db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question && c.AskedAgainId == null);
            db.Comments.Add(new EfHatchComment { IssueId = newEpic.Id, Author = "Sam", Body = "this one", AnswersId = asked.Id, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        await AssertParkedAsync();
    }

    /// <summary>
    /// The first of HA-4134's two tests: eight stories done, one blocked and one waiting on it. Once a person splits
    /// them off, the original goes to review and closes by itself, and nothing offers the parked half.
    /// </summary>
    [SkippableFact]
    public async Task AnOriginalSplit_ClosesByItself_AndTheParkedHalfIsNeverOffered()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForClosingAsync();

        await using (var db = w.Context())
        {
            var request = await w.RequestAsync("ignored");
            var question = await db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question);
            var split = await w.Controller(db).PostSplit(w.Epic.Key, request with { Question = null, QuestionId = question.Id }, default);
            Assert.IsType<CreatedResult>(split.Result);
        }

        await using var read = w.Context();
        var newEpic = await read.Issues.AsNoTracking().SingleAsync(i => i.Title == "Payments, part 2");
        var parked = await read.Issues.AsNoTracking()
            .Where(i => i.Id == newEpic.Id || i.ParentId == newEpic.Id).Select(i => i.Id).ToListAsync();
        Assert.Equal(3, parked.Count);

        async Task AssertParkedAsync()
        {
            foreach (var id in parked)
            {
                var row = await w.ScanRowAsync(id);
                Assert.True(row is { Blocked: not null }, $"a parked ticket is offered ({id})");
            }
        }

        await AssertParkedAsync();

        // The closeout: the epic as any epic, with what left named and nothing to press again.
        var key = IssueKey.Format("AER", (await read.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Epic.Id)).Number);
        await using (var db = w.Context())
        {
            var work = (await w.Work(db).GetWork(key, null, default)).Value!;
            Assert.Null(work.Blocked);
            Assert.False(work.Hop);
            Assert.Equal("review", work.ToStatus!.Name);
            var split = Assert.Single(work.SplitOff!);
            Assert.Equal("which processor?", split.Question);
            Assert.Equal(IssueKey.Format("AER", newEpic.Number), split.NewKey);
            Assert.Equal([w.Blocked.Key, w.Waiting.Key], split.Moved);
        }

        // The session's own move to review.
        await using (var db = w.Context())
        {
            var epic = await db.Issues.SingleAsync(i => i.Id == w.Epic.Id);
            epic.StatusId = (await db.Statuses.SingleAsync(s => s.Name == "review")).Id;
            await db.SaveChangesAsync();
        }

        var closing = await w.ScanRowAsync(w.Epic.Id);
        Assert.Equal((null, HopKinds.Close), (closing!.Blocked, closing.HopKind));

        await using (var db = w.Context())
        {
            var hopped = await w.Work(db).HopWork(key, ct: default);
            Assert.True(hopped.Result is null or OkObjectResult, $"the hop was refused: {(hopped.Result as ObjectResult)?.Value}");
        }

        var closed = await read.Issues.AsNoTracking().Include(i => i.Status).SingleAsync(i => i.Id == w.Epic.Id);
        Assert.Equal("done", closed.Status!.Name);
        await AssertParkedAsync();

        // Answering the question lifts nothing: only a person does.
        await using (var db = w.Context())
        {
            var asked = await db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Question && c.AskedAgainId == null);
            db.Comments.Add(new EfHatchComment { IssueId = newEpic.Id, Author = "Sam", Body = "this one", AnswersId = asked.Id, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        await AssertParkedAsync();
    }

    // ---- A cut ----

    private const string FiveCriteria = "Quotes show live terms.\n\n## Acceptance criteria\n\n- first\n- second\n- third\n- fourth\n- fifth\n";

    private static SplitCutRequest CutOf(int[] stays, int[] moves) => new(
        new SplitHalfRequest(null, "Body.\n\n## Acceptance criteria\n\n" + string.Join("\n", stays.Select(n => $"- criterion {n}")) + "\n", stays),
        new SplitHalfRequest("Quotes, live terms", "Body.\n\n## Acceptance criteria\n\n" + string.Join("\n", moves.Select(n => $"- criterion {n}")) + "\n", moves),
        "the page works with sample quotes", null, null);

    /// <summary>
    /// HA-4160: a person marks the ticket, naming a new question, and a session cuts it. The mark ends in the cut's own
    /// save, for <c>split</c>, and the half made from it starts unmarked.
    /// </summary>
    [SkippableFact]
    public async Task ARequestThenACut_EndsTheMark_ForSplit_AndTheHalfStartsUnmarked()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForCutAsync();
        await w.ClaimAsync(w.Blocked, "a-session");
        await using (var db = w.Context())
        {
            var marked = await w.Requests(db).PutSplitRequest(w.Blocked.Key, new SplitRequestBody(Words: "where does it come apart?"), default);
            Assert.NotNull(marked.Value!.SplitAskedAt);
        }

        await using (var db = w.Context())
        {
            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            var stamp = (await new IssueSplitController(db, actors, claims, new Dispatch(db, actors, claims, time), time)
                .GetSplit(w.Blocked.Key, null, null, default, true, null)).Value!.Stamp;
            Assert.IsType<CreatedResult>((await w.ControllerForKey(db, "a-session").PostSplit(
                w.Blocked.Key, new SplitRequest(null, null, null, "which terms?", null, stamp, null, false, Cut: CutOf([1, 2, 3], [4, 5])), default)).Result);
        }

        await using var read = w.Context();
        var original = await read.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id);
        Assert.Null(original.SplitAskedAt);
        Assert.Null(original.SplitAskedQuestionId);
        var ended = await read.IssueEvents.AsNoTracking().SingleAsync(e => e.IssueId == w.Blocked.Id && e.Kind == EfHatchIssueEvent.SplitUnasked);
        Assert.Equal("split", System.Text.Json.JsonDocument.Parse(ended.Payload!).RootElement.GetProperty("reason").GetString());
        var half = await read.Issues.AsNoTracking().SingleAsync(i => i.Title == "Quotes, live terms");
        Assert.Null(half.SplitAskedAt);
        // The question the person filed is still there, and still open.
        Assert.Equal(1, await read.Comments.CountAsync(c => c.Body == "where does it come apart?" && c.AskedAgainId == null));
    }

    /// <summary>
    /// HA-4160: a person marks the ticket and the session that holds its claim declines. One comment, one event, the mark
    /// clear, and the question still open - against the real foreign key.
    /// </summary>
    [SkippableFact]
    public async Task ARequestThenADecline_CommentsClearsTheMark_AndLeavesTheQuestionOpen()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForCutAsync();
        await w.ClaimAsync(w.Blocked, "a-session");
        long questionId;
        await using (var db = w.Context())
        {
            var marked = await w.Requests(db).PutSplitRequest(w.Blocked.Key, new SplitRequestBody(Words: "where does it come apart?"), default);
            questionId = marked.Value!.SplitAskedQuestionId!.Value;
        }

        Guid token;
        await using (var db = w.Context())
            token = (await db.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id)).ClaimToken!.Value;

        await using (var db = w.Context())
        {
            var declined = await w.Requests(db, "a-session").PostSplitDeclined(w.Blocked.Key, new SplitDeclinedRequest("it is one change"), token, default);
            Assert.Null(declined.Value!.SplitAskedAt);
        }

        await using var read = w.Context();
        var row = await read.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id);
        Assert.Null(row.SplitAskedAt);
        Assert.Null(row.SplitAskedQuestionId);
        Assert.Equal(1, await read.IssueEvents.CountAsync(e => e.IssueId == w.Blocked.Id && e.Kind == EfHatchIssueEvent.SplitDeclined));
        Assert.Equal(0, await read.IssueEvents.CountAsync(e => e.IssueId == w.Blocked.Id && e.Kind == EfHatchIssueEvent.SplitUnasked));
        Assert.Equal("it is one change", (await read.Comments.AsNoTracking().SingleAsync(c => c.IssueId == w.Blocked.Id && c.Kind == EfHatchComment.Note && c.Author == "a-session")).Body);
        var question = await read.Comments.AsNoTracking().SingleAsync(c => c.Id == questionId);
        Assert.Null(question.AskedAgainId);
        Assert.False(await read.Comments.AnyAsync(c => c.AnswersId == questionId));
    }

    /// <summary>
    /// HA-4156's own case: five criteria cut three and two by a key holding its claim. Placing four is refused and
    /// names the fifth; the claim stands; the original records a pull request and goes to review; and no runner is
    /// offered the new half.
    /// </summary>
    [SkippableFact]
    public async Task AKeysCut_IsRefusedForAMissingCriterion_ThenMade_AndTheOriginalGoesToReview_WhileTheHalfIsNeverOffered()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForCutAsync();
        await w.ClaimAsync(w.Blocked, "a-session");
        var before = await w.CountsAsync();

        async Task<ActionResult<SplitResultDto>> CutAsync(SplitCutRequest cut)
        {
            await using var db = w.Context();
            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            var stamp = (await new IssueSplitController(db, actors, claims, new Dispatch(db, actors, claims, time), time)
                .GetSplit(w.Blocked.Key, null, null, default, true, null)).Value!.Stamp;
            return await w.ControllerForKey(db, "a-session").PostSplit(
                w.Blocked.Key, new SplitRequest(null, null, null, "which terms?", null, stamp, null, false, Cut: cut), default);
        }

        var refused = await CutAsync(CutOf([1, 2, 3], [4]));

        Assert.Equal("criterion 5 is on neither side: \"fifth\"", Assert.IsType<ConflictObjectResult>(refused.Result).Value);
        Assert.Equal(before, await w.CountsAsync());
        await using (var read = w.Context())
            Assert.Equal("a-session", (await read.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id)).ClaimedBy);

        var made = Assert.IsType<SplitResultDto>(Assert.IsType<CreatedResult>((await CutAsync(CutOf([1, 2, 3], [4, 5]))).Result).Value);

        await using var db2 = w.Context();
        var original = await db2.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id);
        Assert.Equal("a-session", original.ClaimedBy);
        Assert.NotNull(original.ClaimToken);
        var half = await db2.Issues.AsNoTracking().SingleAsync(i => i.Title == "Quotes, live terms");
        Assert.Equal(made.Half, IssueKey.Format("AER", half.Number));

        // The session goes on: it opens its pull request and moves the original to review, untouched by the cut.
        await using (var db = w.Context())
        {
            var row = await db.Issues.SingleAsync(i => i.Id == w.Blocked.Id);
            row.PullRequestUrl = "https://example.test/pull/1";
            row.StatusId = (await db.Statuses.SingleAsync(s => s.Name == "review")).Id;
            await db.SaveChangesAsync();
        }

        var parked = await db2.Issues.AsNoTracking().Where(i => i.Id == half.Id || i.Id == half.ParentId).Select(i => i.Id).ToListAsync();
        Assert.Equal(2, parked.Count);
        foreach (var id in parked)
        {
            var row = await w.ScanRowAsync(id);
            Assert.True(row is { Blocked: not null }, $"the new half is offered ({id})");
        }

        Assert.Equal("https://example.test/pull/1", (await db2.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id)).PullRequestUrl);
    }

    [SkippableFact]
    public async Task AFailingSecondSave_OfACut_LeavesNoRow_AndTheOriginalKeepsItsText()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForCutAsync();
        await using var plan = w.Context();
        var actors = new StubActorDirectory();
        var claims = TestClaims.With();
        var time = new FakeTimeProvider(Now);
        var stamp = (await new IssueSplitController(plan, actors, claims, new Dispatch(plan, actors, claims, time), time)
            .GetSplit(w.Blocked.Key, null, null, default, true, null)).Value!.Stamp;
        var before = await w.CountsAsync();

        var fail = new FailOnSave(2);
        await using var db = w.Context(fail);
        var result = await w.Controller(db).PostSplit(
            w.Blocked.Key, new SplitRequest(null, null, null, "which terms?", null, stamp, null, false, Cut: CutOf([1, 2, 3], [4, 5])), default);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(2, fail.Saves);
        Assert.Equal(before, await w.CountsAsync());
        await using var read = w.Context();
        Assert.Equal(FiveCriteria, (await read.Issues.AsNoTracking().SingleAsync(i => i.Id == w.Blocked.Id)).Specification);
        Assert.Empty(await read.IssueEvents.AsNoTracking().Where(e => e.IssueId == w.Blocked.Id && e.Kind == EfHatchIssueEvent.Respecified).ToListAsync());
    }

    [SkippableFact]
    public async Task TwoCutsAtOnce_WriteOne_AndRefuseTheOtherAsStale()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var w = await World.SeedForCutAsync();
        await using var plan = w.Context();
        var actors = new StubActorDirectory();
        var claims = TestClaims.With();
        var time = new FakeTimeProvider(Now);
        var stamp = (await new IssueSplitController(plan, actors, claims, new Dispatch(plan, actors, claims, time), time)
            .GetSplit(w.Blocked.Key, null, null, default, true, null)).Value!.Stamp;
        var request = new SplitRequest(null, null, null, "which terms?", null, stamp, null, false, Cut: CutOf([1, 2, 3], [4, 5]));

        await using var one = w.Context();
        await using var two = w.Context();
        var results = await Task.WhenAll(
            w.Controller(one).PostSplit(w.Blocked.Key, request, default),
            w.Controller(two).PostSplit(w.Blocked.Key, request, default));

        Assert.Equal(1, results.Count(r => r.Result is CreatedResult));
        Assert.Equal(1, results.Count(r => r.Result is ConflictObjectResult));
        await using var read = w.Context();
        Assert.Equal(1, await read.Issues.AsNoTracking().CountAsync(i => i.Title == "Quotes, live terms"));
    }

    // ---- Harness ----

    private sealed record Seeded(long Id, string Key);

    private sealed class World
    {
        public required string Connection { get; init; }
        public required Seeded Epic { get; init; }
        public required Seeded Blocked { get; init; }
        public required Seeded Waiting { get; init; }

        public HatchContext Context(params IInterceptor[] interceptors) =>
            new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(Connection).AddInterceptors(interceptors).Options);

        public IssueSplitWriteController Controller(HatchContext db)
        {
            var actors = new StubActorDirectory();
            var me = actors.AddPerson("Sam");
            actors.Me = me;
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            return new IssueSplitWriteController(
                db, actors, claims, new Dispatch(db, actors, claims, time), new RankService(db),
                new StubCallerIdentity { Local = me }, time);
        }

        /// <summary>The mark's own controller: as the person Sam, or as the key <paramref name="keyName"/> where one is named.</summary>
        public IssueSplitRequestController Requests(HatchContext db, string? keyName = null)
        {
            var actors = new StubActorDirectory();
            var me = keyName is null ? actors.AddPerson("Sam") : actors.AddKey(keyName);
            actors.Me = me;
            return new IssueSplitRequestController(
                db, actors, TestClaims.With(), new StubCallerIdentity { Local = me }, new FakeTimeProvider(Now));
        }

        /// <summary>A live claim on <paramref name="issue"/>, held by <paramref name="by"/>.</summary>
        public async Task ClaimAsync(Seeded issue, string by)
        {
            await using var db = Context();
            var row = await db.Issues.SingleAsync(i => i.Id == issue.Id);
            row.ClaimToken = Guid.NewGuid();
            row.ClaimedBy = by;
            row.ClaimRunner = "runner-1";
            row.ClaimedAt = Now;
            row.ClaimHeartbeatAt = Now;
            await db.SaveChangesAsync();
        }

        /// <summary>The session lets go, the way a real one does once its own increment ends.</summary>
        public async Task ReleaseClaimAsync(Seeded issue)
        {
            await using var db = Context();
            var row = await db.Issues.SingleAsync(i => i.Id == issue.Id);
            row.ClaimToken = null;
            row.ClaimedBy = null;
            row.ClaimRunner = null;
            row.ClaimedAt = null;
            row.ClaimHeartbeatAt = null;
            await db.SaveChangesAsync();
        }

        /// <summary>The board's own write controller, as a key named <paramref name="keyName"/> reaches it.</summary>
        public IssueSplitWriteController ControllerForKey(HatchContext db, string keyName)
        {
            var actors = new StubActorDirectory();
            var key = actors.AddKey(keyName);
            actors.Me = key;
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            return new IssueSplitWriteController(
                db, actors, claims, new Dispatch(db, actors, claims, time), new RankService(db),
                new StubCallerIdentity { Local = key }, time);
        }

        public async Task<SplitRequest> RequestAsync(string question)
        {
            await using var db = Context();
            var actors = new StubActorDirectory();
            var claims = TestClaims.With();
            var time = new FakeTimeProvider(Now);
            var read = new IssueSplitController(db, actors, claims, new Dispatch(db, actors, claims, time), time);
            var plan = (await read.GetSplit(Epic.Key, [Blocked.Key], null, default)).Value!;
            return new SplitRequest([Blocked.Key], null, null, question, null, plan.Stamp, null, false);
        }

        /// <summary>The board's own dispatcher, as a runner's key reaches it.</summary>
        public WorkController Work(HatchContext db)
        {
            var time = new FakeTimeProvider(Now);
            var caller = new WorkControllerTests.StubCallerIdentity
            {
                Key = new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now },
            };
            var runners = new Runners(
                Options.Create(new HatchOptions()), Options.Create(new AuthOptions()), new StubHatchRevision());
            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var keys = new AuthService(coreDb, Options.Create(new AuthOptions()), time, NullLogger<AuthService>.Instance);

            return new WorkController(
                db, new StubActorDirectory(), TestClaims.With(), time, Options.Create(new HatchOptions()),
                new RankService(db), caller, runners, keys, new RunnerSessions(runners));
        }

        /// <summary>
        /// Eight stories done, one blocked and one waiting on it, under a pre-approved epic in progress that has a
        /// question open, on a board with a review column.
        /// </summary>
        public static async Task<World> SeedForClosingAsync()
        {
            var connection = await HatchDatabase.PrepareAsync();
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20 };
            var review = new EfHatchStatus { Name = "review", SortOrder = 25 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
            db.AddRange(project, todo, doing, review, done);
            await db.SaveChangesAsync();
            foreach (var (from, to) in new[] { (todo, doing), (doing, review) })
            {
                db.Playbooks.Add(new EfHatchPlaybook
                {
                    FromStatusId = from.Id, ToStatusId = to.Id, Types = "", Shape = "any", Prompt = "do the thing",
                    Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
                });
            }

            var number = 0;
            EfHatchIssue Issue(string type, string title, EfHatchStatus status, EfHatchIssue? parent) => new()
            {
                ProjectId = project.Id, Number = ++number, Type = type, Title = title, StatusId = status.Id,
                Parent = parent, Rank = number * RankService.Gap, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
            };

            var epic = Issue("epic", "Payments", doing, null);
            epic.PreApproval = PreApprovalLevels.PreApproved;
            epic.StartedAt = Now.AddDays(-1);
            db.Issues.Add(epic);
            for (var n = 1; n <= 8; n++) db.Issues.Add(Issue("story", $"done {n}", done, epic));
            var blocked = Issue("story", "the charge", todo, epic);
            var waiting = Issue("story", "the receipt", todo, epic);
            db.Issues.AddRange(blocked, waiting);
            project.NextIssueNumber = number + 1;
            await db.SaveChangesAsync();
            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = blocked.Id, CreatedBy = "a person", CreatedAt = Now });
            db.Comments.Add(new EfHatchComment
            {
                IssueId = epic.Id, Author = "runner", Body = "which processor?",
                Kind = EfHatchComment.Question, Level = QuestionLevels.HoldName, CreatedAt = Now,
            });
            await db.SaveChangesAsync();

            return new World
            {
                Connection = connection,
                Epic = new Seeded(epic.Id, $"AER-{epic.Number}"),
                Blocked = new Seeded(blocked.Id, $"AER-{blocked.Number}"),
                Waiting = new Seeded(waiting.Id, $"AER-{waiting.Number}"),
            };
        }

        /// <summary>
        /// An epic in progress with one story in progress under it, whose Specification holds five criteria, on a
        /// board with a review column. <see cref="Blocked"/> is the story.
        /// </summary>
        public static async Task<World> SeedForCutAsync()
        {
            var connection = await HatchDatabase.PrepareAsync();
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20 };
            var review = new EfHatchStatus { Name = "review", SortOrder = 25 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
            db.AddRange(project, todo, doing, review, done);
            await db.SaveChangesAsync();
            foreach (var (from, to) in new[] { (todo, doing), (doing, review) })
            {
                db.Playbooks.Add(new EfHatchPlaybook
                {
                    FromStatusId = from.Id, ToStatusId = to.Id, Types = "", Shape = "any", Prompt = "do the thing",
                    Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
                });
            }

            var number = 0;
            EfHatchIssue Issue(string type, string title, EfHatchStatus status, EfHatchIssue? parent) => new()
            {
                ProjectId = project.Id, Number = ++number, Type = type, Title = title, StatusId = status.Id,
                Parent = parent, Rank = number * RankService.Gap, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
            };

            var epic = Issue("epic", "Payments", doing, null);
            var story = Issue("story", "Quotes", doing, epic);
            story.Specification = FiveCriteria;
            story.StartedAt = Now.AddHours(-1);
            db.Issues.AddRange(epic, story);
            project.NextIssueNumber = number + 1;
            await db.SaveChangesAsync();

            return new World
            {
                Connection = connection,
                Epic = new Seeded(epic.Id, $"AER-{epic.Number}"),
                Blocked = new Seeded(story.Id, $"AER-{story.Number}"),
                Waiting = new Seeded(story.Id, $"AER-{story.Number}"),
            };
        }

        public async Task<ScanRow?> ScanRowAsync(long id)
        {
            await using var db = Context();
            var actors = new StubActorDirectory();
            var dispatch = new Dispatch(db, actors, TestClaims.With(), new FakeTimeProvider(Now));
            var scan = await dispatch.ScanAsync(ScanCaller.Next, 0, null, null, RepositoryDeclaration.Undeclared, false, default);
            return scan.Rows.FirstOrDefault(r => r.Issue.Id == id);
        }

        /// <summary>Every row a split writes, as text, so "no row" is one comparison.</summary>
        public async Task<string> CountsAsync()
        {
            await using var db = Context();
            return string.Join(
                '|',
                await db.Issues.AsNoTracking().CountAsync(), await db.IssueEvents.AsNoTracking().CountAsync(),
                await db.Comments.AsNoTracking().CountAsync(), await db.Dependencies.AsNoTracking().CountAsync(),
                await db.IssueBreakdowns.AsNoTracking().CountAsync(),
                string.Join(',', await db.Issues.AsNoTracking().OrderBy(i => i.Id).Select(i => $"{i.Id}:{i.ParentId}:{i.Priority}").ToListAsync()),
                string.Join(',', await db.Projects.AsNoTracking().Select(p => p.NextIssueNumber).ToListAsync()));
        }

        public static async Task<World> SeedAsync()
        {
            var connection = await HatchDatabase.PrepareAsync();
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
            db.AddRange(project, todo, doing, done);
            await db.SaveChangesAsync();
            db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = todo.Id, ToStatusId = doing.Id, Types = "", Shape = "any", Prompt = "do the thing",
                Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
            });

            var number = 0;
            EfHatchIssue Issue(string type, string title, EfHatchStatus status, EfHatchIssue? parent) => new()
            {
                ProjectId = project.Id, Number = ++number, Type = type, Title = title, StatusId = status.Id,
                Parent = parent, Rank = number * RankService.Gap, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
            };

            var epic = Issue("epic", "Payments", todo, null);
            var finished = Issue("story", "the form", done, epic);
            var blocked = Issue("story", "the charge", todo, epic);
            var waiting = Issue("story", "the receipt", todo, epic);
            db.Issues.AddRange(epic, finished, blocked, waiting);
            project.NextIssueNumber = number + 1;
            await db.SaveChangesAsync();
            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = blocked.Id, CreatedBy = "a person", CreatedAt = Now });
            await db.SaveChangesAsync();

            return new World
            {
                Connection = connection,
                Epic = new Seeded(epic.Id, $"AER-{epic.Number}"),
                Blocked = new Seeded(blocked.Id, $"AER-{blocked.Number}"),
                Waiting = new Seeded(waiting.Id, $"AER-{waiting.Number}"),
            };
        }
    }

    /// <summary>Throws a database error on the Nth save, as a constraint would.</summary>
    private sealed class FailOnSave(int nth) : SaveChangesInterceptor
    {
        public int Saves { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (++Saves == nth) throw new DbUpdateException("the second save failed");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
