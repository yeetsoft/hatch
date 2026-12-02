using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A locked title refuses a key: a person who locks an issue's title finds it
/// as they left it, whatever a session tries. Only at locked - at rewrite and
/// tidy a key retitles as before - and never a person.
/// </summary>
public class IssueTitleRefusalTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private const string Sentence = "this issue's title is locked - changing it is a person's call, not an agent's";

    [Theory]
    [InlineData("a new title")]
    [InlineData("  a new title  ")]
    [InlineData("a thing!")]
    public async Task AKeyRetitlingALockedIssue_IsRefused_AndNothingIsWritten(string sent)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(TitleLevels.Locked);
        h.BecomeAKey();
        var before = await h.ReadAsync(issue.Key);
        var eventsBefore = await h.Db.IssueEvents.CountAsync();

        h.Time.Advance(TimeSpan.FromHours(1));
        var result = await h.TryPatchAsync(issue.Key, title: sent, specification: "a key's specification", type: "task");

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(Sentence, refused.Value);

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal(before.Title, after.Title);
        Assert.Equal(before.Specification, after.Specification);
        Assert.Equal(before.Type, after.Type);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal("locked", after.TitleLevel);
        Assert.Equal(eventsBefore, await h.Db.IssueEvents.CountAsync());
    }

    [Theory]
    [InlineData("a thing")]
    [InlineData("  a thing  ")]
    public async Task AKeySendingTheHeldTitle_IsNotRefused_AndTheRestOfItsEditGoesThrough(string sent)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(TitleLevels.Locked);
        h.BecomeAKey();
        var eventsBefore = await h.Db.IssueEvents.CountAsync();

        await h.PatchAsync(issue.Key, title: sent, specification: "a key's specification");

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal("a thing", after.Title);
        Assert.Equal("a key's specification", after.Specification);
        Assert.Equal(1, await h.Db.IssueEvents.CountAsync() - eventsBefore);
        Assert.Empty(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Retitled).ToListAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AKeySendingABlankTitle_IsNotRefused(string sent)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(TitleLevels.Locked);
        h.BecomeAKey();

        await h.PatchAsync(issue.Key, title: sent, specification: "a key's specification");

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal("a thing", after.Title);
        Assert.Equal("a key's specification", after.Specification);
    }

    [Fact]
    public async Task APersonRetitlingALockedIssue_IsNotRefused_AndTheLevelStaysLocked()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(TitleLevels.Locked);

        await h.PatchAsync(issue.Key, title: "my own title");

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal("my own title", after.Title);
        Assert.Equal("locked", after.TitleLevel);
        var retitled = Assert.Single(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Retitled).ToListAsync());
        Assert.Equal("Nathan", retitled.Actor);
    }

    [Theory]
    [InlineData(TitleLevels.Rewrite)]
    [InlineData(TitleLevels.Tidy)]
    public async Task AKeyRetitlingBelowLocked_GoesThrough_WithItsRetitledEvent(int level)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(level);
        h.BecomeAKey();

        await h.PatchAsync(issue.Key, title: "a session's title");

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal("a session's title", after.Title);
        Assert.Equal(TitleLevels.Name(level), after.TitleLevel);
        var retitled = Assert.Single(await h.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Retitled).ToListAsync());
        Assert.Equal("a-runner", retitled.Actor);
    }

    [Fact]
    public async Task ALockedStandIn_StillRefusesAKey_AndKeepsItsMark()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync(TitleLevels.Locked);
        await h.MarkStandInAsync(issue.Key);
        h.BecomeAKey();

        var result = await h.TryPatchAsync(issue.Key, title: "a session's title");

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(Sentence, refused.Value);

        var after = await h.ReadAsync(issue.Key);
        Assert.Equal("a thing", after.Title);
        Assert.True(after.TitleStandIn);
    }

    [Fact]
    public async Task AKeyThatCannotSeeTheIssue_StillGetsNotFound()
    {
        var h = await NewAsync();
        h.BecomeAKey();

        var result = await h.TryPatchAsync("AER-404", title: "a session's title");

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssuesController Issues { get; init; }
        public required int ProjectId { get; init; }
        public required FakeTimeProvider Time { get; init; }

        public void BecomeAKey()
        {
            Caller.Person = null;
            Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");
        }

        /// <summary>Files an issue as a person, then sets its level on the stored row.</summary>
        public async Task<IssueDto> FileAsync(int level)
        {
            var filed = Created(await Issues.CreateIssue(
                new IssueCreateRequest(ProjectId, "story", "a thing", "", null, null, null), default));
            Db.ChangeTracker.Clear();

            var row = await Db.Issues.SingleAsync(i => i.Number == int.Parse(filed.Key.Split('-')[1]));
            row.TitleLevel = level;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();

            return filed;
        }

        public async Task MarkStandInAsync(string key)
        {
            var row = await Db.Issues.SingleAsync(i => i.Number == int.Parse(key.Split('-')[1]));
            row.TitleStandIn = true;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task PatchAsync(string key, string? title = null, string? specification = null, string? type = null)
        {
            Value(await TryPatchAsync(key, title, specification, type));
            Db.ChangeTracker.Clear();
        }

        public async Task<ActionResult<IssueDto>> TryPatchAsync(string key, string? title = null, string? specification = null, string? type = null)
        {
            var result = await Issues.PatchIssue(
                key, new IssuePatchRequest(title, null, type, null, null, null, null, null, null, null, Specification: specification), default);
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
