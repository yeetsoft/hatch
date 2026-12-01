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

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The breakdown an issue last had: the description its Specification was
/// written from, the Specification as a session wrote it, and a mark for a
/// person's change since. Set by filing and by a key's edit left of the column
/// where code is written; marked by a person's edit; removed with the text.
/// </summary>
public class IssueBreakdownTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    // ---- Filing ----

    [Fact]
    public async Task AKeyFilingASpecification_RecordsBothTextsAsFiled_Unmarked()
    {
        var h = await NewAsync();
        h.BecomeAKey();

        var filed = await h.FileAsync("", specification: "the brief");

        var row = await h.BreakdownAsync(filed.Key);
        Assert.NotNull(row);
        Assert.Equal("", row.Description);
        Assert.Equal("the brief", row.Specification);
        Assert.False(row.ChangedByPerson);
    }

    [Fact]
    public async Task APersonFilingBothTexts_RecordsBoth_Unmarked()
    {
        var h = await NewAsync();

        var filed = await h.FileAsync("my words", specification: "my brief");

        var row = await h.BreakdownAsync(filed.Key);
        Assert.NotNull(row);
        Assert.Equal("my words", row.Description);
        Assert.Equal("my brief", row.Specification);
        Assert.False(row.ChangedByPerson);
    }

    [Fact]
    public async Task ATaskTheBoardFilesForAChangelog_RecordsItsSpecification()
    {
        var h = await NewAsync();
        await h.FileAsync("shipped words");
        await h.ElectChangelogAsync("github.com/acme/widgets");
        var row = await h.Db.Issues.SingleAsync(i => i.Number == 1);
        row.StatusId = h.Done;
        row.ClosedAt = Now;
        await h.Db.SaveChangesAsync();

        await ChangelogTasks.FileForAsync(h.Db, new StubActorDirectory(), new RankService(h.Db), h.Time, [row], default);

        h.Db.ChangeTracker.Clear();
        var task = await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Title.StartsWith("Record "));
        var breakdown = await h.Db.IssueBreakdowns.AsNoTracking().SingleAsync(b => b.IssueId == task.Id);
        Assert.Equal(task.Specification, breakdown.Specification);
        Assert.Equal("", breakdown.Description);
        Assert.False(breakdown.ChangedByPerson);
    }

    [Fact]
    public async Task FilingWithNoSpecification_RecordsNothing()
    {
        var h = await NewAsync();

        var filed = await h.FileAsync("only words");

        Assert.Null(await h.BreakdownAsync(filed.Key));
    }

    // ---- A key's edit ----

    [Fact]
    public async Task AKeyChangingTheSpecificationLeftOfImplementation_RecordsItAndTheDescriptionAsHeld()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("a person's words");
        Assert.Null(await h.BreakdownAsync(issue.Key));

        h.BecomeAKey();
        await h.PatchAsync(issue.Key, specification: "first breakdown");
        var first = await h.BreakdownAsync(issue.Key);
        Assert.NotNull(first);
        Assert.Equal("a person's words", first.Description);
        Assert.Equal("first breakdown", first.Specification);
        Assert.False(first.ChangedByPerson);

        await h.PatchAsync(issue.Key, specification: "second breakdown");
        var second = await h.BreakdownAsync(issue.Key);
        Assert.Equal("a person's words", second!.Description);
        Assert.Equal("second breakdown", second.Specification);
    }

    [Fact]
    public async Task AKeyHoldingTheClaim_RecordsTheDescriptionFromBeforeAPersonChangedItDuringTheClaim()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("what the session was handed");

        await h.ClaimAsync(issue.Key, "a-runner");

        h.BecomeAPerson();
        await h.PatchAsync(issue.Key, description: "what the person wrote meanwhile");
        h.BecomeAKey();
        await h.PatchAsync(issue.Key, specification: "the breakdown");

        var row = await h.BreakdownAsync(issue.Key);
        Assert.NotNull(row);
        Assert.Equal("what the session was handed", row.Description);
        Assert.Equal("the breakdown", row.Specification);
    }

    [Fact]
    public async Task AKeyWithNoClaim_RecordsTheDescriptionHeldBeforeItsEdit()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("what was filed");

        h.BecomeAPerson();
        await h.PatchAsync(issue.Key, description: "what the person wrote later");
        h.BecomeAKey();
        await h.PatchAsync(issue.Key, specification: "the breakdown");

        var row = await h.BreakdownAsync(issue.Key);
        Assert.Equal("what the person wrote later", row!.Description);
    }

    [Theory]
    [InlineData("doing")]
    [InlineData("review")]
    [InlineData("done")]
    public async Task AKeyChangingTheSpecification_InOrRightOfImplementation_LeavesTheRecordAlone(string column)
    {
        var h = await NewAsync();
        h.BecomeAKey();
        var issue = await h.FileAsync("", specification: "as first written");
        await h.MoveAsync(issue.Key, column);

        await h.PatchAsync(issue.Key, specification: "rewritten while building");

        var row = await h.BreakdownAsync(issue.Key);
        Assert.Equal("as first written", row!.Specification);
        Assert.Equal("", row.Description);
        Assert.False(row.ChangedByPerson);
    }

    [Fact]
    public async Task AKeyAttachingAFile_LeavesTheRecordAlone()
    {
        var h = await NewAsync();
        h.BecomeAKey();
        var issue = await h.FileAsync("", specification: "as first written");

        await h.AttachAsync(issue.Key);

        var row = await h.BreakdownAsync(issue.Key);
        Assert.Equal("as first written", row!.Specification);
        Assert.False(row.ChangedByPerson);
        Assert.Contains("notes.pdf", (await h.ReadAsync(issue.Key)).Specification);
    }

    // ---- A person's edit ----

    [Fact]
    public async Task APersonChangingTheSpecification_KeepsTheTexts_AndSetsTheMark()
    {
        var h = await NewAsync();
        h.BecomeAKey();
        var issue = await h.FileAsync("", specification: "as a session wrote it");

        h.BecomeAPerson();
        await h.PatchAsync(issue.Key, specification: "as a person rewrote it");

        var row = await h.BreakdownAsync(issue.Key);
        Assert.Equal("as a session wrote it", row!.Specification);
        Assert.Equal("", row.Description);
        Assert.True(row.ChangedByPerson);
    }

    [Fact]
    public async Task APersonChangingTheDescription_OrAttachingAFile_LeavesTheRecordAlone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("my words", specification: "my brief");

        await h.PatchAsync(issue.Key, description: "my new words");
        var afterDescription = await h.BreakdownAsync(issue.Key);
        Assert.Equal("my words", afterDescription!.Description);
        Assert.Equal("my brief", afterDescription.Specification);
        Assert.False(afterDescription.ChangedByPerson);

        await h.AttachAsync(issue.Key);
        var afterAttach = await h.BreakdownAsync(issue.Key);
        Assert.Equal("my words", afterAttach!.Description);
        Assert.Equal("my brief", afterAttach.Specification);
        Assert.False(afterAttach.ChangedByPerson);
    }

    [Fact]
    public async Task AKeyWritingAgainAfterAPersonMarkedIt_ClearsTheMark()
    {
        var h = await NewAsync();
        h.BecomeAKey();
        var issue = await h.FileAsync("", specification: "as a session wrote it");
        h.BecomeAPerson();
        await h.PatchAsync(issue.Key, specification: "as a person rewrote it");
        Assert.True((await h.BreakdownAsync(issue.Key))!.ChangedByPerson);

        h.BecomeAKey();
        await h.PatchAsync(issue.Key, specification: "as the session revised it");

        var row = await h.BreakdownAsync(issue.Key);
        Assert.Equal("as the session revised it", row!.Specification);
        Assert.False(row.ChangedByPerson);
    }

    [Fact]
    public async Task APersonSendingTheSpecificationAlreadyHeld_ChangesNothing()
    {
        var h = await NewAsync();
        h.BecomeAKey();
        var issue = await h.FileAsync("", specification: "as a session wrote it");

        h.BecomeAPerson();
        await h.PatchAsync(issue.Key, specification: "as a session wrote it");

        Assert.False((await h.BreakdownAsync(issue.Key))!.ChangedByPerson);
    }

    // ---- Clearing and first writes ----

    [Fact]
    public async Task ClearingTheSpecification_RemovesTheRow()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("my words", specification: "my brief");
        Assert.NotNull(await h.BreakdownAsync(issue.Key));

        await h.PatchAsync(issue.Key, specification: "");

        Assert.Null(await h.BreakdownAsync(issue.Key));
    }

    [Fact]
    public async Task AKeyClearingTheSpecification_RemovesTheRowToo()
    {
        var h = await NewAsync();
        h.BecomeAKey();
        var issue = await h.FileAsync("", specification: "as a session wrote it");

        await h.PatchAsync(issue.Key, specification: "");

        Assert.Null(await h.BreakdownAsync(issue.Key));
    }

    [Fact]
    public async Task APersonWritingAFirstSpecification_LeavesNoRow()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("my words");

        await h.PatchAsync(issue.Key, specification: "a first brief");

        Assert.Null(await h.BreakdownAsync(issue.Key));
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueAttachmentsController Attachments { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }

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

        public async Task PatchAsync(string key, string? description = null, string? specification = null)
        {
            Value(await Issues.PatchIssue(
                key, new IssuePatchRequest(null, description, null, null, null, null, null, null, null, null, Specification: specification), default));
            Db.ChangeTracker.Clear();
        }

        public async Task<IssueDto> ReadAsync(string key)
        {
            Db.ChangeTracker.Clear();
            return Value(await Issues.GetIssue(key, default));
        }

        private static int NumberOf(string key) => int.Parse(key[(key.IndexOf('-') + 1)..]);

        public async Task<EfHatchIssueBreakdown?> BreakdownAsync(string key)
        {
            Db.ChangeTracker.Clear();
            var id = (await Db.Issues.AsNoTracking().SingleAsync(i => i.Number == NumberOf(key))).Id;
            return await Db.IssueBreakdowns.AsNoTracking().SingleOrDefaultAsync(b => b.IssueId == id);
        }

        public async Task MoveAsync(string key, string column)
        {
            var statusId = column switch { "doing" => Doing, "review" => Review, "done" => Done, _ => Todo };
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.StatusId = statusId;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>A live claim held by <paramref name="by"/>, taken a minute ago.</summary>
        public async Task ClaimAsync(string key, string by)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = by;
            issue.ClaimRunner = "a-machine";
            issue.ClaimedAt = Time.GetUtcNow().AddMinutes(-1);
            issue.ClaimHeartbeatAt = Time.GetUtcNow();
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task AttachAsync(string key)
        {
            var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF\n");
            var file = new FormFile(new MemoryStream(pdf), 0, pdf.Length, "file", "notes.pdf")
            {
                Headers = new HeaderDictionary(),
                ContentType = "application/pdf",
            };
            Value(await Attachments.PostIssueAttachment(key, file, default));
            Db.ChangeTracker.Clear();
        }

        public async Task ElectChangelogAsync(string remote)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = ProjectId,
                Remote = remote,
                Canonical = canonical!,
                Changelog = true,
                SortOrder = 0,
                CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, todo, doing, review, done);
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
            Attachments = new IssueAttachmentsController(db, time, caller),
            Time = time,
            ProjectId = project.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Review = review.Id,
            Done = done.Id,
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
