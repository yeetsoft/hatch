using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A picture on a question's option: an image attachment's id, sent bare or as an
/// <c>/api/images/&lt;id&gt;</c> link, stored as a lower-case id and read back on every question read.
/// Four things refuse it with a sentence, and nothing is written when they do.
/// </summary>
public class QuestionPictureTests
{
    // ---- Asking ----

    [Fact]
    public async Task ABareId_AnAbsoluteLinkAndARelativeLink_AreStoredAsLowerCaseIds()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var one = await h.ImageAsync(h.ProjectId);
        var two = await h.ImageAsync(h.ProjectId);
        var three = await h.ImageAsync(h.ProjectId);

        await h.AskAsync(key, [
            new("a", Picture: one.ToString().ToUpperInvariant()),
            new("b", Picture: $"https://board.example/api/images/{two}"),
            new("c", Picture: $"/api/images/{three}"),
        ]);

        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.Equal([one.ToString("D"), two.ToString("D"), three.ToString("D")], read.Options!.Select(o => o.Picture));
        Assert.Contains($"\"picture\":\"{one:D}\"", (await h.Db.Comments.SingleAsync()).Options);
    }

    [Fact]
    public async Task AQuestionWithNoPicture_StoresNullAndReadsNull()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        await h.AskAsync(key, [new("a", Recommended: true), new("b")]);

        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.All(read.Options!, o => Assert.Null(o.Picture));
        Assert.Contains("\"picture\":null", (await h.Db.Comments.SingleAsync()).Options);
    }

    [Fact]
    public async Task OneOptionWithAPicture_AndOneWithout_ReadBackApart()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var image = await h.ImageAsync(h.ProjectId);

        await h.AskAsync(key, [new("a", Picture: image.ToString()), new("b", Picture: "  ")]);

        var read = Value(await h.Questions.GetIssueQuestions(key, true, default)).Single();
        Assert.Equal(image.ToString("D"), read.Options![0].Picture);
        Assert.Null(read.Options[1].Picture);
    }

    [Fact]
    public async Task AnImageStoredUnderNoProject_IsAllowed()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var loose = await h.ImageAsync(null);

        await h.AskAsync(key, [new("a", Picture: loose.ToString()), new("b")]);

        Assert.Equal(loose.ToString("D"), Value(await h.Questions.GetIssueQuestions(key, true, default)).Single().Options![0].Picture);
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("not-an-id")]
    [InlineData("/api/files/00000000-0000-0000-0000-000000000001")]
    [InlineData("https://board.example/api/images/")]
    public async Task AValueThatIsNeitherAnIdNorAnImageLink_Is400(string value)
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(key, [new("a", Picture: value), new("b")]);

        Assert.Equal("an option picture is an image id or an /api/images/<id> link", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AnIdThatNamesNoImage_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();

        var said = await h.RefusedAsync(key, [new("a", Picture: Guid.NewGuid().ToString()), new("b")]);

        Assert.Equal("a picture names no image on this board", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AnAttachmentThatIsNotAnImage_NamesNoImage()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var pdf = await h.ImageAsync(h.ProjectId, "application/pdf");

        var said = await h.RefusedAsync(key, [new("a", Picture: pdf.ToString()), new("b")]);

        Assert.Equal("a picture names no image on this board", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task AnImageStoredUnderAnotherProject_Is400()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var elsewhere = await h.ImageAsync(h.OtherProjectId);

        var said = await h.RefusedAsync(key, [new("a", Picture: elsewhere.ToString()), new("b")]);

        Assert.Equal("a picture is stored under another project", said);
        Assert.Empty(await h.Db.Comments.ToListAsync());
    }

    [Fact]
    public async Task TwoOptionsNamingTheSamePicture_Is400_EvenOneAsALink()
    {
        var h = await NewAsync();
        var key = await h.FileAsync();
        var image = await h.ImageAsync(h.ProjectId);

        var said = await h.RefusedAsync(key, [new("a", Picture: image.ToString()), new("b", Picture: $"/api/images/{image}")]);

        Assert.Equal("two options name the same picture", said);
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
        public required int OtherProjectId { get; init; }

        public async Task<string> FileAsync() =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, "task", "a thing", null, null, null, null), default)).Key;

        public async Task<Guid> ImageAsync(int? projectId, string contentType = "image/png")
        {
            var row = new EfHatchAttachment
            {
                Id = Guid.NewGuid(), Bytes = [1], ContentType = contentType, FileName = "a", Size = 1, ProjectId = projectId, CreatedAt = Now,
            };
            Db.Attachments.Add(row);
            await Db.SaveChangesAsync();
            return row.Id;
        }

        public async Task<long> AskAsync(string key, IReadOnlyList<QuestionOptionDto> options) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest("Which way?", "question", Options: options), default)).Id;

        /// <summary>The sentence a 400 carries. Fails if the request was taken.</summary>
        public async Task<string> RefusedAsync(string key, IReadOnlyList<QuestionOptionDto> options)
        {
            var result = await Thread.AddComment(key, new CommentCreateRequest("Which way?", "question", Options: options), default);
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
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        db.AddRange(project, other);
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
            OtherProjectId = other.Id,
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
