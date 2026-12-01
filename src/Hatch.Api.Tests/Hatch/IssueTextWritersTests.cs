using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using System.Text;
using System.Text.Json;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Who last wrote an issue's description and its Specification, and whether a
/// person or a key: set by the routes that write a text, cleared with the text,
/// and null on a row that held text before this was kept.
/// </summary>
public class IssueTextWritersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FilingAsAPerson_NamesThePerson_AndAsAKeyNamesTheKey()
    {
        var h = await NewAsync();

        var byPerson = await h.FileAsync("a person's words");
        h.BecomeAKey();
        var byKey = await h.FileAsync("a key's words");

        var person = await h.ReadAsync(byPerson.Key);
        Assert.Equal("Nathan", person.DescriptionWrittenBy);
        Assert.Equal("person", person.DescriptionWrittenByKind);
        Assert.Null(person.SpecificationWrittenBy);
        Assert.Null(person.SpecificationWrittenByKind);

        var key = await h.ReadAsync(byKey.Key);
        Assert.Equal("a key's words", key.Specification);
        Assert.Equal("a-runner", key.SpecificationWrittenBy);
        Assert.Equal("key", key.SpecificationWrittenByKind);
        Assert.Equal("", key.Description);
        Assert.Null(key.DescriptionWrittenBy);
        Assert.Null(key.DescriptionWrittenByKind);
    }

    [Fact]
    public async Task AKeyFilingWithSpecification_StoresItAsTheSpecification()
    {
        var h = await NewAsync();
        h.BecomeAKey();

        var filed = await h.FileAsync("", specification: "the brief");

        var read = await h.ReadAsync(filed.Key);
        Assert.Equal("the brief", read.Specification);
        Assert.Equal("a-runner", read.SpecificationWrittenBy);
        Assert.Equal("key", read.SpecificationWrittenByKind);
        Assert.Equal("", read.Description);
        Assert.Null(read.DescriptionWrittenBy);
    }

    [Fact]
    public async Task APersonSendingBothTexts_GetsEachInItsOwnField()
    {
        var h = await NewAsync();

        var filed = await h.FileAsync("my words", specification: "my brief");

        var read = await h.ReadAsync(filed.Key);
        Assert.Equal("my words", read.Description);
        Assert.Equal("my brief", read.Specification);
        Assert.Equal("Nathan", read.DescriptionWrittenBy);
        Assert.Equal("person", read.DescriptionWrittenByKind);
        Assert.Equal("Nathan", read.SpecificationWrittenBy);
        Assert.Equal("person", read.SpecificationWrittenByKind);
    }

    [Fact]
    public async Task AKeySendingBothTexts_IsRefused_AndNothingIsFiled()
    {
        var h = await NewAsync();
        h.BecomeAKey();

        var result = await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "story", "a thing", "words", null, null, null, Specification: "brief"), default);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("a key's text is its Specification", refused.Value!.ToString());
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task FilingWithNoDescription_NamesNobody()
    {
        var h = await NewAsync();

        var filed = await h.FileAsync("");

        var read = await h.ReadAsync(filed.Key);
        Assert.Null(read.DescriptionWrittenBy);
        Assert.Null(read.DescriptionWrittenByKind);
    }

    [Fact]
    public async Task TheSpecificationsWriter_FollowsEachWrite_AndTheDescriptionsStaysPut()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("a person's words");

        h.BecomeAKey();
        await h.PatchAsync(issue.Key, specification: "what hatch has to say");
        var afterKey = await h.ReadAsync(issue.Key);
        Assert.Equal("a-runner", afterKey.SpecificationWrittenBy);
        Assert.Equal("key", afterKey.SpecificationWrittenByKind);
        Assert.Equal("Nathan", afterKey.DescriptionWrittenBy);
        Assert.Equal("person", afterKey.DescriptionWrittenByKind);

        h.BecomeAPerson();
        await h.PatchAsync(issue.Key, specification: "a person's rewrite");
        var afterPerson = await h.ReadAsync(issue.Key);
        Assert.Equal("Nathan", afterPerson.SpecificationWrittenBy);
        Assert.Equal("person", afterPerson.SpecificationWrittenByKind);
        Assert.Equal("Nathan", afterPerson.DescriptionWrittenBy);
        Assert.Equal("person", afterPerson.DescriptionWrittenByKind);
    }

    [Theory]
    [InlineData("a person's words", "rewritten")]
    [InlineData("a person's words", "")]
    [InlineData("", "a key's words")]
    public async Task AKeyChangingTheDescription_IsRefused_AndNothingIsWritten(string held, string sent)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(held);
        await h.PatchAsync(issue.Key, specification: "a person's specification");
        var before = await h.ReadAsync(issue.Key);
        var eventsBefore = await h.Db.IssueEvents.CountAsync();

        h.BecomeAKey();
        h.Time.Advance(TimeSpan.FromHours(1));
        var result = await h.TryPatchAsync(issue.Key, title: "a new title", description: sent, specification: "a key's specification");

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(
            "changing an issue's description is a person's call, not an agent's - a session writes \"specification\"",
            refused.Value);

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal(before.Title, after.Title);
        Assert.Equal(before.Description, after.Description);
        Assert.Equal(before.Specification, after.Specification);
        Assert.Equal(before.DescriptionWrittenBy, after.DescriptionWrittenBy);
        Assert.Equal(before.DescriptionWrittenByKind, after.DescriptionWrittenByKind);
        Assert.Equal(before.SpecificationWrittenBy, after.SpecificationWrittenBy);
        Assert.Equal(before.SpecificationWrittenByKind, after.SpecificationWrittenByKind);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(eventsBefore, await h.Db.IssueEvents.CountAsync());
    }

    [Fact]
    public async Task AKeySendingTheHeldDescription_IsNotRefused_AndTheRestOfItsEditGoesThrough()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("a person's words");

        h.BecomeAKey();
        await h.PatchAsync(issue.Key, title: "a new title", description: "a person's words");

        var read = await h.ReadAsync(issue.Key);
        Assert.Equal("a new title", read.Title);
        Assert.Equal("a person's words", read.Description);
        Assert.Equal("Nathan", read.DescriptionWrittenBy);
        Assert.Equal("person", read.DescriptionWrittenByKind);
    }

    [Fact]
    public async Task AKeysSpecification_GoesThrough_AloneOrBesideAnUnchangedDescription()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("a person's words");

        h.BecomeAKey();
        await h.PatchAsync(issue.Key, specification: "first");
        var alone = await h.ReadAsync(issue.Key);
        Assert.Equal("first", alone.Specification);
        Assert.Equal("a-runner", alone.SpecificationWrittenBy);
        Assert.Equal("key", alone.SpecificationWrittenByKind);

        await h.PatchAsync(issue.Key, description: "a person's words", specification: "second");
        var beside = await h.ReadAsync(issue.Key);
        Assert.Equal("second", beside.Specification);
        Assert.Equal("a person's words", beside.Description);
        Assert.Equal("Nathan", beside.DescriptionWrittenBy);
        Assert.Equal("person", beside.DescriptionWrittenByKind);
    }

    [Fact]
    public async Task APersonChangingTheDescription_IsNeverRefused()
    {
        var h = await NewAsync();

        var own = await h.FileAsync("my words");
        await h.PatchAsync(own.Key, description: "my new words");
        var ownRead = await h.ReadAsync(own.Key);
        Assert.Equal("my new words", ownRead.Description);
        Assert.Equal("Nathan", ownRead.DescriptionWrittenBy);
        Assert.Equal("person", ownRead.DescriptionWrittenByKind);

        h.BecomeAKey();
        var byKey = await h.FileAsync("", specification: "a key's brief");
        h.BecomeAPerson();
        await h.PatchAsync(byKey.Key, description: "a person adds words");
        var keyFiledRead = await h.ReadAsync(byKey.Key);
        Assert.Equal("a person adds words", keyFiledRead.Description);
        Assert.Equal("Nathan", keyFiledRead.DescriptionWrittenBy);
        Assert.Equal("a key's brief", keyFiledRead.Specification);
        Assert.Equal("a-runner", keyFiledRead.SpecificationWrittenBy);

        await h.PatchAsync(own.Key, specification: "a brief");
        await h.PatchAsync(own.Key, description: "changed beside a specification");
        var withSpecification = await h.ReadAsync(own.Key);
        Assert.Equal("changed beside a specification", withSpecification.Description);
        Assert.Equal("a brief", withSpecification.Specification);
    }

    [Fact]
    public async Task AnEditThatChangesNeitherText_SetsNoWriter()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("a person's words");
        await h.PatchAsync(issue.Key, specification: "a person's specification");

        h.BecomeAKey();
        await h.PatchAsync(issue.Key, title: "a new title");
        await h.PatchAsync(issue.Key, description: "a person's words", specification: "a person's specification");

        var read = await h.ReadAsync(issue.Key);
        Assert.Equal("Nathan", read.DescriptionWrittenBy);
        Assert.Equal("person", read.DescriptionWrittenByKind);
        Assert.Equal("Nathan", read.SpecificationWrittenBy);
        Assert.Equal("person", read.SpecificationWrittenByKind);
    }

    [Fact]
    public async Task ARowSeededWithTextAndNoWriter_ReadsNullInAllFour()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("old words");
        await h.PatchAsync(issue.Key, specification: "old specification");

        var row = await h.Db.Issues.SingleAsync();
        row.DescriptionWrittenBy = null;
        row.DescriptionWrittenByKind = null;
        row.SpecificationWrittenBy = null;
        row.SpecificationWrittenByKind = null;
        await h.Db.SaveChangesAsync();

        var read = await h.ReadAsync(issue.Key);
        Assert.Equal("old words", read.Description);
        Assert.Equal("old specification", read.Specification);
        Assert.Null(read.DescriptionWrittenBy);
        Assert.Null(read.DescriptionWrittenByKind);
        Assert.Null(read.SpecificationWrittenBy);
        Assert.Null(read.SpecificationWrittenByKind);
    }

    [Fact]
    public async Task ClearingASpecification_ClearsItsWriter_AndClearingADescriptionClearsItsOwn()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("a person's words");
        await h.PatchAsync(issue.Key, specification: "a person's specification");

        await h.PatchAsync(issue.Key, specification: "");
        var specificationCleared = await h.ReadAsync(issue.Key);
        Assert.Null(specificationCleared.SpecificationWrittenBy);
        Assert.Null(specificationCleared.SpecificationWrittenByKind);
        Assert.Equal("Nathan", specificationCleared.DescriptionWrittenBy);

        await h.PatchAsync(issue.Key, description: "");
        var descriptionCleared = await h.ReadAsync(issue.Key);
        Assert.Null(descriptionCleared.DescriptionWrittenBy);
        Assert.Null(descriptionCleared.DescriptionWrittenByKind);
    }

    [Fact]
    public async Task AKeyTryingEveryTextRoute_LeavesAPersonsDescriptionAsTheyWroteIt()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("a person's words");
        var before = await h.ReadAsync(story.Key);
        Assert.Equal("Nathan", before.DescriptionWrittenBy);
        Assert.Equal("person", before.DescriptionWrittenByKind);

        h.BecomeAKey();

        async Task<IssueDto> StillTheirsAsync()
        {
            var after = await h.ReadAsync(story.Key);
            Assert.Equal(before.Description, after.Description);
            Assert.Equal(before.DescriptionWrittenBy, after.DescriptionWrittenBy);
            Assert.Equal(before.DescriptionWrittenByKind, after.DescriptionWrittenByKind);
            Assert.DoesNotContain(await h.Db.IssueEvents.ToListAsync(), e => e.Kind == EfHatchIssueEvent.Redescribed);
            return after;
        }

        // 1. The edit is refused.
        var edit = await h.TryPatchAsync(story.Key, description: "a key's rewrite");
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(edit.Result).StatusCode);
        await StillTheirsAsync();

        // 2. The bulk edit has no description to take: the request binds it away, the rest of it still lands.
        var bulk = JsonSerializer.Deserialize<IssueBulkEditRequest>(
            $$"""{"keys":["{{story.Key}}"],"dueAt":"2026-12-24","description":"a key's bulk words"}""", JsonSerializerOptions.Web)!;
        var bulked = Value(await h.Issues.BulkEdit(bulk, default));
        Assert.Contains(story.Key, bulked.Changed);
        await StillTheirsAsync();

        // 3. The attachment's link ends the Specification.
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF\n");
        var file = new FormFile(new MemoryStream(pdf), 0, pdf.Length, "file", "notes.pdf")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf",
        };
        var attached = Value(await h.Attachments.PostIssueAttachment(story.Key, file, default));
        var withLink = await StillTheirsAsync();
        Assert.EndsWith($"[notes.pdf](/api/attachments/{attached.Id})", withLink.Specification);

        // 4. A child a key files holds a Specification and no description.
        var child = Created(await h.Issues.CreateIssue(
            new IssueCreateRequest(h.ProjectId, "task", "a child", "a key's child words", story.Key, null, null), default));
        var childRead = await h.ReadAsync(child.Key);
        Assert.Equal("a key's child words", childRead.Specification);
        Assert.Equal("", childRead.Description);
        Assert.Null(childRead.DescriptionWrittenBy);
        Assert.Null(childRead.DescriptionWrittenByKind);
        await StillTheirsAsync();

        // 5. A plan a key imports lands the same way, on every row.
        var plan = new ParsedEpic("plan.md", "an imported epic", "epic words", PlanState.Todo,
        [
            new ParsedStory("an imported story", "story words", PlanState.Todo,
                [new ParsedTask("an imported task", "task words", PlanState.Todo)]),
        ]);
        var imported = Value(await h.Import.Import(new ImportRequest(h.ProjectId, [plan]), default));
        Assert.Equal(3, imported.IssueCount);

        h.Db.ChangeTracker.Clear();
        var rows = await h.Db.Issues.AsNoTracking()
            .Where(i => i.Title.StartsWith("an imported")).OrderBy(i => i.Number).ToListAsync();
        Assert.Equal(["epic words", "story words", "task words"], rows.Select(r => r.Specification));
        Assert.All(rows, r =>
        {
            Assert.Equal("", r.Description);
            Assert.Null(r.DescriptionWrittenBy);
            Assert.Null(r.DescriptionWrittenByKind);
        });
        await StillTheirsAsync();
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssuesController Issues { get; init; }
        public required ImportController Import { get; init; }
        public required IssueAttachmentsController Attachments { get; init; }
        public required int ProjectId { get; init; }
        public required FakeTimeProvider Time { get; init; }

        public void BecomeAKey()
        {
            Caller.Person = null;
            Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");
        }

        public void BecomeAPerson()
        {
            Caller.Local = null;
            Caller.Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now };
        }

        public async Task<IssueDto> FileAsync(string description, string? specification = null) =>
            Created(await Issues.CreateIssue(
                new IssueCreateRequest(ProjectId, "story", "a thing", description, null, null, null, Specification: specification), default));

        public async Task PatchAsync(string key, string? title = null, string? description = null, string? specification = null)
        {
            Value(await TryPatchAsync(key, title, description, specification));
            Db.ChangeTracker.Clear();
        }

        public async Task<ActionResult<IssueDto>> TryPatchAsync(string key, string? title = null, string? description = null, string? specification = null)
        {
            var result = await Issues.PatchIssue(
                key, new IssuePatchRequest(title, description, null, null, null, null, null, null, null, null, Specification: specification), default);
            Db.ChangeTracker.Clear();
            return result;
        }

        public async Task<IssueDto> ReadAsync(string key)
        {
            Db.ChangeTracker.Clear();
            return Value(await Issues.GetIssue(key, default));
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        db.AddRange(
            new EfHatchStatus { Name = "todo", SortOrder = 10, IsImplementation = true },
            new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();
        var ranks = new RankService(db);

        return new Harness
        {
            Db = db,
            Caller = caller,
            Issues = new IssuesController(db, ranks, actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Import = new ImportController(db, actors, new PlanImportParser(), ranks, caller, time),
            Attachments = new IssueAttachmentsController(db, time, caller),
            ProjectId = project.Id,
            Time = time,
        };
    }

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
