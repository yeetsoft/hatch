using System.Text;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The left-whole mark: two columns no route sets, read on the issue, and taken
/// off the first time a person changes the description - through the edit, a
/// file they attach or a principle they promote. A key never changes the
/// description, and nothing else a person changes touches the mark. The mark is
/// seeded through the context, as the stand-in tests seed a stand-in, since only
/// the upgrade writes one.
/// </summary>
public class IssueLeftWholeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF\n");

    // ---- Reading ----

    [Fact]
    public async Task ANewIssue_FiledByAPerson_IsNotLeftWhole()
    {
        var h = await NewAsync();

        var issue = await h.FileAsync();

        Assert.Null(issue.LeftWholeReason);
        Assert.Null(issue.LeftWholeName);
        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.LeftWholeReason);
        Assert.Null(row.LeftWholeName);
        var read = await h.ReadAsync(issue.Key);
        Assert.Null(read.LeftWholeReason);
        Assert.Null(read.LeftWholeName);
    }

    [Fact]
    public async Task ANewIssue_FiledByAKey_IsNotLeftWhole()
    {
        var h = await NewAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var issue = await h.FileAsync();

        Assert.Null(issue.LeftWholeReason);
        Assert.Null(issue.LeftWholeName);
        Assert.Null((await h.RowAsync(issue.Key)).LeftWholeReason);
    }

    [Fact]
    public async Task ARowNeverAssignedTheColumns_IsNotLeftWhole()
    {
        var h = await NewAsync();
        h.Db.Add(new EfHatchIssue
        {
            ProjectId = h.ProjectId,
            Number = 900,
            Type = "task",
            Title = "made up by the board",
            StatusId = h.Db.Statuses.First().Id,
            Rank = 1000,
            CreatedBy = "the board",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var read = await h.ReadAsync("AER-900");

        Assert.Null(read.LeftWholeReason);
        Assert.Null(read.LeftWholeName);
    }

    [Theory]
    [InlineData(LeftWholeReasons.UnknownWriter, "ghost")]
    [InlineData(LeftWholeReasons.SharedName, "Nathan")]
    [InlineData(LeftWholeReasons.PersonAfterSession, null)]
    [InlineData(LeftWholeReasons.BrokenHistory, null)]
    public async Task AMarkedIssue_ReadsItsReasonAndName(string reason, string? name)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MarkAsync(issue.Key, reason, name);

        var read = await h.ReadAsync(issue.Key);

        Assert.Equal(reason, read.LeftWholeReason);
        Assert.Equal(name, read.LeftWholeName);
    }

    [Fact]
    public void TheReasons_AreExactlyTheFourWords()
    {
        Assert.All(
            new[] { "unknown_writer", "shared_name", "person_after_session", "broken_history" },
            word => Assert.True(LeftWholeReasons.IsReason(word)));
        Assert.False(LeftWholeReasons.IsReason(null));
        Assert.False(LeftWholeReasons.IsReason(""));
        Assert.False(LeftWholeReasons.IsReason("Unknown_Writer"));
        Assert.False(LeftWholeReasons.IsReason("whole"));
    }

    // ---- Clearing: a person changes the description ----

    [Fact]
    public async Task APersonsDescriptionChange_ClearsTheMark_InTheSameSaveAsTheRedescribedEvent()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(description: "before");
        await h.MarkAsync(issue.Key, LeftWholeReasons.SharedName, "Nathan");

        var patched = Value(await h.Issues.PatchIssue(issue.Key, h.Patch(description: "after"), default));

        Assert.Null(patched.LeftWholeReason);
        Assert.Null(patched.LeftWholeName);
        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.LeftWholeReason);
        Assert.Null(row.LeftWholeName);
        Assert.Equal("after", row.Description);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Redescribed));
    }

    [Fact]
    public async Task TheSameDescriptionSentBack_ClearsNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(description: "same");
        await h.MarkAsync(issue.Key, LeftWholeReasons.BrokenHistory, null);

        var patched = Value(await h.Issues.PatchIssue(issue.Key, h.Patch(description: "same"), default));

        Assert.Equal(LeftWholeReasons.BrokenHistory, patched.LeftWholeReason);
        Assert.Equal(LeftWholeReasons.BrokenHistory, (await h.RowAsync(issue.Key)).LeftWholeReason);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Redescribed));
    }

    [Fact]
    public async Task ATitleChange_KeepsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MarkAsync(issue.Key, LeftWholeReasons.UnknownWriter, "ghost");

        Value(await h.Issues.PatchIssue(issue.Key, h.Patch(title: "a new title"), default));

        var row = await h.RowAsync(issue.Key);
        Assert.Equal("a new title", row.Title);
        Assert.Equal(LeftWholeReasons.UnknownWriter, row.LeftWholeReason);
        Assert.Equal("ghost", row.LeftWholeName);
    }

    [Fact]
    public async Task ASpecificationChange_KeepsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.MarkAsync(issue.Key, LeftWholeReasons.PersonAfterSession, null);

        Value(await h.Issues.PatchIssue(issue.Key, h.Patch(specification: "a plan"), default));

        var row = await h.RowAsync(issue.Key);
        Assert.Equal("a plan", row.Specification);
        Assert.Equal(LeftWholeReasons.PersonAfterSession, row.LeftWholeReason);
    }

    [Fact]
    public async Task ATypeChange_KeepsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story");
        await h.MarkAsync(issue.Key, LeftWholeReasons.SharedName, "Nathan");

        Value(await h.Issues.PatchIssue(issue.Key, h.Patch(type: "task"), default));

        var row = await h.RowAsync(issue.Key);
        Assert.Equal("task", row.Type);
        Assert.Equal(LeftWholeReasons.SharedName, row.LeftWholeReason);
        Assert.Equal("Nathan", row.LeftWholeName);
    }

    [Fact]
    public async Task AKeysDescriptionChange_IsRefused_AndKeepsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(description: "before");
        await h.MarkAsync(issue.Key, LeftWholeReasons.UnknownWriter, "ghost");
        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var result = await h.Issues.PatchIssue(issue.Key, h.Patch(description: "after"), default);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        var row = await h.RowAsync(issue.Key);
        Assert.Equal("before", row.Description);
        Assert.Equal(LeftWholeReasons.UnknownWriter, row.LeftWholeReason);
        Assert.Equal("ghost", row.LeftWholeName);
        Assert.Empty(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Redescribed));
    }

    // ---- Clearing: an attachment, a promotion ----

    [Fact]
    public async Task APersonsAttachment_ClearsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(description: "text");
        await h.MarkAsync(issue.Key, LeftWholeReasons.BrokenHistory, null);

        Value(await h.Attachments.PostIssueAttachment(issue.Key, FileOf(Pdf, "report.pdf", "application/pdf"), default));

        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.LeftWholeReason);
        Assert.Null(row.LeftWholeName);
        Assert.Contains("report.pdf", row.Description);
        Assert.Single(await h.EventsAsync(issue.Key, EfHatchIssueEvent.Redescribed));
    }

    [Fact]
    public async Task AKeysAttachment_WritesTheSpecification_AndKeepsTheMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(description: "text");
        await h.MarkAsync(issue.Key, LeftWholeReasons.SharedName, "Nathan");
        h.Caller.Person = null;
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        Value(await h.Attachments.PostIssueAttachment(issue.Key, FileOf(Pdf, "report.pdf", "application/pdf"), default));

        var row = await h.RowAsync(issue.Key);
        Assert.Equal("text", row.Description);
        Assert.Contains("report.pdf", row.Specification);
        Assert.Equal(LeftWholeReasons.SharedName, row.LeftWholeReason);
        Assert.Equal("Nathan", row.LeftWholeName);
    }

    [Fact]
    public async Task APrincipleInTheDescription_ClearsTheMark()
    {
        var h = await NewAsync();
        var ambition = (await h.FileAsync("ambition", description: "the ambition")).Key;
        await h.MarkAsync(ambition, LeftWholeReasons.PersonAfterSession, null);
        var id = await h.AskAsync(ambition, "Which way?");
        await h.AnswerAsync(ambition, id, "least surprise");

        Value(await h.Promote.Promote(ambition, id, new QuestionPromoteRequest(null), default));

        var row = await h.RowAsync(ambition);
        Assert.Contains("- least surprise", row.Description);
        Assert.Null(row.LeftWholeReason);
        Assert.Null(row.LeftWholeName);
        Assert.Single(await h.EventsAsync(ambition, EfHatchIssueEvent.Redescribed));
    }

    [Fact]
    public async Task APrincipleInTheSpecification_KeepsTheMark()
    {
        var h = await NewAsync();
        var ambition = (await h.FileAsync("ambition", description: "the ambition")).Key;
        Value(await h.Issues.PatchIssue(ambition, h.Patch(specification: "a plan"), default));
        await h.MarkAsync(ambition, LeftWholeReasons.UnknownWriter, "ghost");
        var id = await h.AskAsync(ambition, "Which way?");
        await h.AnswerAsync(ambition, id, "least surprise");

        Value(await h.Promote.Promote(ambition, id, new QuestionPromoteRequest(null), default));

        var row = await h.RowAsync(ambition);
        Assert.Contains("- least surprise", row.Specification);
        Assert.Equal("the ambition", row.Description);
        Assert.Equal(LeftWholeReasons.UnknownWriter, row.LeftWholeReason);
        Assert.Equal("ghost", row.LeftWholeName);
    }

    // ---- No route sets it ----

    [Fact]
    public async Task APatchBodyCarryingTheMark_IsTreatedAsIfItDidNot()
    {
        var h = await NewAsync();
        var plain = await h.FileAsync();
        var marked = await h.FileAsync();
        await h.MarkAsync(marked.Key, LeftWholeReasons.BrokenHistory, null);

        const string body = """{"title":"retitled","leftWholeReason":"shared_name","leftWholeName":"Nathan"}""";
        var request = JsonSerializer.Deserialize<IssuePatchRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Value(await h.Issues.PatchIssue(plain.Key, request, default));
        Value(await h.Issues.PatchIssue(marked.Key, request, default));

        var plainRow = await h.RowAsync(plain.Key);
        Assert.Equal("retitled", plainRow.Title);
        Assert.Null(plainRow.LeftWholeReason);
        Assert.Null(plainRow.LeftWholeName);
        var markedRow = await h.RowAsync(marked.Key);
        Assert.Equal(LeftWholeReasons.BrokenHistory, markedRow.LeftWholeReason);
        Assert.Null(markedRow.LeftWholeName);
    }

    [Fact]
    public void NoRequest_CarriesTheMark()
    {
        foreach (var request in new[] { typeof(IssuePatchRequest), typeof(IssueBulkEditRequest), typeof(IssueCreateRequest) })
            Assert.DoesNotContain(
                request.GetProperties(),
                p => p.Name.Contains("LeftWhole", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueAttachmentsController Attachments { get; init; }
        public required QuestionPromoteController Promote { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required int ProjectId { get; init; }

        public async Task<IssueDto> FileAsync(string type = "task", string title = "a thing", string? description = null, string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, type, title, description, parentKey, null, null), default));

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        public IssuePatchRequest Patch(string? title = null, string? description = null, string? type = null, string? specification = null) =>
            new(title, description, type, null, null, null, null, null, null, null, Specification: specification);

        public async Task<long> AskAsync(string key, string body) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest(body, "question"), default)).Id;

        public async Task<long> AnswerAsync(string key, long questionId, string body) =>
            Created(await Thread.AddComment(key, new CommentCreateRequest(body, "answer", questionId), default)).Id;

        /// <summary>Marks the issue as the upgrade would, through the context: no route sets it.</summary>
        public async Task MarkAsync(string key, string reason, string? name)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.LeftWholeReason = reason;
            row.LeftWholeName = name;
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        public async Task<IReadOnlyList<EfHatchIssueEvent>> EventsAsync(string key, string kind)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var id = await Db.Issues.AsNoTracking().WithKey(projectKey, number).Select(i => i.Id).FirstAsync();
            return await Db.IssueEvents.AsNoTracking().Where(e => e.IssueId == id && e.Kind == kind).ToListAsync();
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
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Attachments = new IssueAttachmentsController(db, time, caller),
            Promote = new QuestionPromoteController(db, caller, time),
            Thread = new IssueThreadController(db, caller, time),
            ProjectId = project.Id,
        };
    }

    private static FormFile FileOf(byte[] bytes, string name, string contentType) =>
        new(new MemoryStream(bytes), 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };

    /// <summary>Whoever the test says is holding the phone. Their name is the audit actor.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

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
