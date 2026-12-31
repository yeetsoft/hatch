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
/// Why a question is a person's: one of five reasons, stored, read back on every
/// question read, and refused with a sentence when it is unknown or sits on
/// anything but a question - with nothing written when it is. Asking with none
/// is still taken.
/// </summary>
public class QuestionReasonTests
{
    // ---- Asking ----

    [Theory]
    [InlineData("user-sees")]
    [InlineData("money")]
    [InlineData("privacy-law")]
    [InlineData("hard-to-undo")]
    [InlineData("person-only")]
    public async Task EachReason_IsStored_AndReadBackFromEveryRoute(string reason)
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, reason);

        Assert.Equal(reason, (await h.Db.Comments.SingleAsync()).Reason);
        foreach (var read in new[]
        {
            Value(await h.Questions.GetIssueQuestions(key, true, default)).Single(),
            Value(await h.Questions.GetQuestions(true, default)).Single(),
        })
            Assert.Equal(reason, read.Reason);
    }

    [Theory]
    [InlineData("  Money ", "money")]
    [InlineData("PRIVACY-LAW", "privacy-law")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public async Task TheReason_IsTrimmedAndLowerCased_AndBlankIsNone(string? sent, string? stored)
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, sent);

        Assert.Equal(stored, Value(await h.Questions.GetIssueQuestions(key, true, default)).Single().Reason);
        Assert.Equal(stored, (await h.Db.Comments.SingleAsync()).Reason);
    }

    // ---- Refusals ----

    [Fact]
    public async Task AnUnknownReason_Is400WithASentenceNamingAllFive_AndNothingIsWritten()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var events = await h.Db.IssueEvents.CountAsync();

        var said = await h.RefusedAsync(key, "question", "feelings");

        Assert.Equal(
            "\"feelings\" is not a reason a question is a person's - it is \"user-sees\", \"money\", \"privacy-law\", "
            + "\"hard-to-undo\", \"person-only\", or nothing at all",
            said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
        Assert.Equal(events, await h.Db.IssueEvents.CountAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("answer")]
    public async Task AReasonOnAnythingButAQuestion_Is400_AndNothingIsWritten(string? kind)
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var events = await h.Db.IssueEvents.CountAsync();

        var said = await h.RefusedAsync(key, kind, "money");

        Assert.Contains("only a \"question\" says why it is a person's", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
        Assert.Equal(events, await h.Db.IssueEvents.CountAsync());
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

        public async Task<long> AskAsync(string key, string? reason) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest("Which way?", "question", Reason: reason), default)).Id;

        /// <summary>The sentence a 400 carries. Fails if the request was taken.</summary>
        public async Task<string> RefusedAsync(string key, string? kind, string? reason)
        {
            var result = await Thread.AddComment(key, new CommentCreateRequest("Which way?", kind, Reason: reason), default);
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
