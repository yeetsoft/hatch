using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a question says about its recommendation: how hard it is to undo, and
/// which options need a person or go on without one. They are stored, read
/// back on every question read, and refused with a sentence when they break
/// the rules - and nothing is written when they do.
/// </summary>
public class QuestionUndoTests
{
    private static readonly QuestionOptionDto[] WithAChore =
    [
        new("run-it", "Run the command by hand", Recommended: true, NeedsPerson: true),
        new("skip", "Leave it out", GoesOn: true),
    ];

    // ---- Asking ----

    [Fact]
    public async Task AQuestionAskedWithAllThree_ReadsThemBackFromEveryRoute()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, WithAChore, "easy");

        foreach (var read in new[]
        {
            Value(await h.Questions.GetIssueQuestions(key, true, default)).Single(),
            Value(await h.Questions.GetQuestions(true, default)).Single(),
        })
        {
            Assert.Equal("easy", read.Undo);
            Assert.Equal(2, read.Options!.Count);
            Assert.True(read.Options[0].Recommended);
            Assert.True(read.Options[0].NeedsPerson);
            Assert.False(read.Options[0].GoesOn);
            Assert.False(read.Options[1].NeedsPerson);
            Assert.True(read.Options[1].GoesOn);
        }
    }

    [Theory]
    [InlineData("hard", "hard")]
    [InlineData("  EASY ", "easy")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public async Task TheGrade_IsTrimmedAndLowerCased_AndBlankIsNothingSaid(string? sent, string? stored)
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, null, sent);

        Assert.Equal(stored, Value(await h.Questions.GetIssueQuestions(key, true, default)).Single().Undo);
        Assert.Equal(stored, (await h.Db.Comments.SingleAsync()).Undo);
    }

    [Fact]
    public async Task AQuestionAskedWithNone_ReadsNullAndFalse()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, [new("one", null, true), new("two")], undo: null);

        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.Null(read.Undo);
        Assert.All(read.Options!, o =>
        {
            Assert.False(o.NeedsPerson);
            Assert.False(o.GoesOn);
        });
    }

    [Fact]
    public async Task AChoreOnTheRecommendation_NeedsNoFallback()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, [new("run-it", null, true, NeedsPerson: true), new("leave-it")], "hard");

        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.Equal("hard", read.Undo);
        Assert.DoesNotContain(read.Options!, o => o.GoesOn);
    }

    [Fact]
    public async Task AQuestionStoredBeforeTheMarksExisted_ReadsNullAndFalse()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        await h.AskAsync(key, [new("one", null, true), new("two")], undo: null);

        var row = await h.Db.Comments.SingleAsync();
        row.Options = """[{"label":"one","detail":null,"recommended":true},{"label":"two","detail":null,"recommended":false}]""";
        await h.Db.SaveChangesAsync();

        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.Null(read.Undo);
        Assert.All(read.Options!, o => Assert.False(o.NeedsPerson || o.GoesOn));
    }

    // ---- Refusals ----

    [Fact]
    public async Task AGradeThatIsNotOne_Is400WithItsSentence()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(key, "question", null, "maybe");

        Assert.Equal("\"maybe\" is not a grade of undo - it is \"easy\", \"hard\", or nothing at all", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("answer")]
    public async Task AGradeOnAnythingButAQuestion_Is400(string? kind)
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(key, kind, null, "easy");

        Assert.Contains("only a \"question\" says how hard its recommendation is to undo", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AFallbackWithNoChoreOnTheRecommendation_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(key, "question", [new("one", null, true), new("skip", GoesOn: true)], "easy");

        Assert.Contains("needs a recommended option that needs one", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AFallbackWithNothingRecommended_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(key, "question", [new("one", NeedsPerson: true), new("skip", GoesOn: true)], null);

        Assert.Contains("needs a recommended option that needs one", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task TwoFallbacks_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(
            key, "question",
            [new("one", null, true, NeedsPerson: true), new("skip", GoesOn: true), new("drop", GoesOn: true)], "hard");

        Assert.Equal("at most one option may go on without a person", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AFallbackThatIsTheRecommendedOne_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(
            key, "question",
            [new("one", null, true, NeedsPerson: true, GoesOn: true), new("two")], "hard");

        Assert.Contains("the recommended option cannot be the one that goes on without a person", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AFallbackThatNeedsAPerson_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(
            key, "question",
            [new("one", null, true, NeedsPerson: true), new("skip", NeedsPerson: true, GoesOn: true)], "hard");

        Assert.Contains("cannot both need a person and go on without one", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required QuestionsController Questions { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required int ProjectId { get; init; }

        public async Task<string> FileAsync() =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, "task", "a thing", null, null, null, null), default)).Key;

        public async Task<long> AskAsync(string key, IReadOnlyList<QuestionOptionDto>? options, string? undo) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest("Which way?", "question", Options: options, Undo: undo), default)).Id;

        /// <summary>The sentence a 400 carries. Fails if the request was taken.</summary>
        public async Task<string> RefusedAsync(string key, string? kind, IReadOnlyList<QuestionOptionDto>? options, string? undo)
        {
            var result = await Thread.AddComment(key, new CommentCreateRequest("Which way?", kind, Options: options, Undo: undo), default);
            return result.Result is BadRequestObjectResult bad
                ? bad.Value!.ToString()!
                : throw new InvalidOperationException("expected a 400");
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCaller { Key = new EfApiKey { Name = "a-key", Prefix = "hatch_ak_t", Hash = [], CreatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Questions = new QuestionsController(db),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            ProjectId = project.Id,
        };
    }

    /// <summary>A key asking, which is how a session asks.</summary>
    private sealed class StubCaller : ICallerIdentity
    {
        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult<EfPerson?>(null);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(Key is not null);

        public Task<string> ActorNameAsync(CancellationToken ct) => Task.FromResult(Key?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException("expected a value");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException("expected a created value");
}
