using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
