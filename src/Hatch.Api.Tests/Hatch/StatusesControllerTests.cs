using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="StatusesController.PutProtected"/> and
/// <see cref="StatusesController.PutMergesPullRequest"/>: who may tick each,
/// the order they must be ticked in, the refusal a deferred or terminal
/// column gives either, and the fields <see cref="StatusCreateRequest"/> and
/// <see cref="StatusPatchRequest"/> deliberately do not carry.
/// </summary>
public class StatusesControllerTests
{
    // ---- Closed to a key ----

    [Fact]
    public async Task AKey_Is403OnBothRoutes()
    {
        var h = await NewAsync(program: true);
        var status = await h.SeedAsync();

        var protected_ = await h.Statuses.PutProtected(status.Id, new ProtectedRequest(true), default);
        Assert.Equal(403, ((ObjectResult)protected_.Result!).StatusCode);

        var merges = await h.Statuses.PutMergesPullRequest(status.Id, new MergesPullRequestRequest(true), default);
        Assert.Equal(403, ((ObjectResult)merges.Result!).StatusCode);

        var row = await h.RowAsync(status.Id);
        Assert.False(row.IsProtected);
        Assert.False(row.MergesPullRequest);
    }

    // ---- The happy path, in order ----

    [Fact]
    public async Task APersonTicksProtectedThenMerges_BothSucceed()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();

        var protected_ = Value(await h.Statuses.PutProtected(status.Id, new ProtectedRequest(true), default));
        Assert.True(protected_.IsProtected);

        var merges = Value(await h.Statuses.PutMergesPullRequest(status.Id, new MergesPullRequestRequest(true), default));
        Assert.True(merges.MergesPullRequest);
    }

    // ---- The order the other way round ----

    [Fact]
    public async Task MergesBeforeProtected_IsRefused()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();

        var result = await h.Statuses.PutMergesPullRequest(status.Id, new MergesPullRequestRequest(true), default);

        Assert.Contains("not protected", BadRequestMessage(result.Result!));
        Assert.False((await h.RowAsync(status.Id)).MergesPullRequest);
    }

    [Fact]
    public async Task UntickingProtectedOnAMergeColumn_IsRefused()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        Value(await h.Statuses.PutProtected(status.Id, new ProtectedRequest(true), default));
        Value(await h.Statuses.PutMergesPullRequest(status.Id, new MergesPullRequestRequest(true), default));

        var result = await h.Statuses.PutProtected(status.Id, new ProtectedRequest(false), default);

        Assert.Contains("merges the pull request", BadRequestMessage(result.Result!));
        Assert.True((await h.RowAsync(status.Id)).IsProtected);
    }

    // ---- Deferred and terminal columns ----

    [Theory]
    [InlineData(true, false, "is a done column")]
    [InlineData(false, true, "is deferred")]
    public async Task EitherFlagOnATerminalOrDeferredColumn_IsRefused(bool isTerminal, bool isDeferred, string phrase)
    {
        var h = await NewAsync();
        var status = await h.SeedAsync(isTerminal: isTerminal, isDeferred: isDeferred);

        var protectedResult = await h.Statuses.PutProtected(status.Id, new ProtectedRequest(true), default);
        Assert.Contains(phrase, BadRequestMessage(protectedResult.Result!));

        // Protect it first (out of band for the test, before it became terminal/deferred),
        // then try the merge route against the same terminal/deferred state.
        status.IsTerminal = false;
        status.IsDeferred = false;
        status.IsProtected = true;
        await h.Db.SaveChangesAsync();
        status.IsTerminal = isTerminal;
        status.IsDeferred = isDeferred;
        await h.Db.SaveChangesAsync();

        var mergesResult = await h.Statuses.PutMergesPullRequest(status.Id, new MergesPullRequestRequest(true), default);
        Assert.Contains(phrase, BadRequestMessage(mergesResult.Result!));
    }

    // ---- PatchStatus refuses naming the flag ----

    [Theory]
    [InlineData(true, false, true, false, "protected")]
    [InlineData(true, false, false, true, "protected")]
    [InlineData(false, true, true, false, "merges the pull request")]
    [InlineData(false, true, false, true, "merges the pull request")]
    public async Task PatchMakingAProtectedOrMergingColumnDoneOrDeferred_IsRefusedNamingTheFlag(
        bool isProtected, bool mergesPullRequest, bool patchTerminal, bool patchDeferred, string phrase)
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        status.IsProtected = isProtected;
        status.MergesPullRequest = mergesPullRequest;
        await h.Db.SaveChangesAsync();

        var request = new StatusPatchRequest(
            null, null, IsTerminal: patchTerminal ? true : null, null, IsDeferred: patchDeferred ? true : null);

        var result = await h.Statuses.PatchStatus(status.Id, request, default);

        Assert.Contains(phrase, BadRequestMessage(result.Result!));
        var row = await h.RowAsync(status.Id);
        Assert.False(row.IsTerminal);
        Assert.False(row.IsDeferred);
    }

    // ---- PatchStatus's own terminal flip stamps and clears ClosedAt ----

    [Fact]
    public async Task PatchingIsTerminalFromFalseToTrue_StampsIssuesInThatColumnAndLeavesOthersAlone()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        var other = await h.SeedAsync(name: "doing");
        var inColumn = await h.FileIssueAsync(status.Id);
        var elsewhere = await h.FileIssueAsync(other.Id);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var now = h.Time.GetUtcNow();

        var result = Value(await h.Statuses.PatchStatus(status.Id, new StatusPatchRequest(null, null, true), default));

        Assert.True(result.IsTerminal);
        Assert.Equal(now, await h.ClosedAtAsync(inColumn));
        Assert.Null(await h.ClosedAtAsync(elsewhere));
    }

    [Fact]
    public async Task PatchingIsTerminalFromTrueToFalse_ClearsClosedAtOnIssuesInThatColumn()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        var issueId = await h.FileIssueAsync(status.Id);
        Value(await h.Statuses.PatchStatus(status.Id, new StatusPatchRequest(null, null, true), default));
        Assert.NotNull(await h.ClosedAtAsync(issueId));

        var result = Value(await h.Statuses.PatchStatus(status.Id, new StatusPatchRequest(null, null, false), default));

        Assert.False(result.IsTerminal);
        Assert.Null(await h.ClosedAtAsync(issueId));
    }

    [Fact]
    public async Task PatchingIsTerminalToItsCurrentValue_TouchesNoIssue()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync(isTerminal: true);
        var issueId = await h.FileIssueAsync(status.Id);
        Value(await h.Statuses.PatchStatus(status.Id, new StatusPatchRequest(null, null, true), default));
        var stampedAt = await h.ClosedAtAsync(issueId);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        Value(await h.Statuses.PatchStatus(status.Id, new StatusPatchRequest(null, null, true), default));

        Assert.Equal(stampedAt, await h.ClosedAtAsync(issueId));
    }

    // ---- Ticking a column lands what stands in it, and the todos that waited come back (HA-3064) ----

    [Fact]
    public async Task TickingAColumnDone_SendsBackTheTodoThatWaitedOnAnIssueInIt_AndOnlyWhenTheLastOneLands()
    {
        var h = await NewAsync();
        var column = await h.SeedAsync();
        var openColumn = await h.SeedAsync(name: "todo");
        var other = await h.SeedAsync(name: "doing");
        var inColumn = await h.FileIssueAsync(column.Id);
        var elsewhere = await h.FileIssueAsync(other.Id);
        var onOne = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [inColumn]);
        var onTwo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [inColumn, elsewhere]);
        var onNeither = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [elsewhere]);
        h.Time.Advance(TimeSpan.FromMinutes(5));

        Value(await h.Statuses.PatchStatus(column.Id, new StatusPatchRequest(null, null, true), default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, onOne, h.Time.GetUtcNow(), "landed", "Nathan");
        await TodoReturnsFixture.AssertStayedAsync(h.Db, onTwo);
        await TodoReturnsFixture.AssertStayedAsync(h.Db, onNeither);

        // The second ticket lands too: now the todo that waited on both comes back.
        Value(await h.Statuses.PatchStatus(other.Id, new StatusPatchRequest(null, null, true), default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, onTwo, h.Time.GetUtcNow(), "landed");
        await TodoReturnsFixture.AssertReturnedAsync(h.Db, onNeither, h.Time.GetUtcNow(), "landed");
    }

    [Fact]
    public async Task TickingAColumnDeferred_SendsTheTodoBackAsShelved_AndSetsNoClosedAt()
    {
        var h = await NewAsync();
        var column = await h.SeedAsync();
        var openColumn = await h.SeedAsync(name: "todo");
        var issue = await h.FileIssueAsync(column.Id);
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [issue]);

        Value(await h.Statuses.PatchStatus(column.Id, new StatusPatchRequest(null, null, null, null, IsDeferred: true), default));

        await TodoReturnsFixture.AssertReturnedAsync(h.Db, todo, Now, "shelved");
        Assert.Null(await h.ClosedAtAsync(issue));
    }

    [Fact]
    public async Task TickingAColumnThatHadLanded_OrNeitherFlag_SendsNothingBack()
    {
        var h = await NewAsync();
        var shelf = await h.SeedAsync(isDeferred: true);
        var plain = await h.SeedAsync(name: "doing");
        var openColumn = await h.SeedAsync(name: "todo");
        var shelved = await h.FileIssueAsync(shelf.Id);
        var doing = await h.FileIssueAsync(plain.Id);
        var onShelved = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [shelved]);
        var onDoing = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [doing]);

        // The column was deferred already, so a ticket in it had landed; ticking it done lands nothing new.
        Value(await h.Statuses.PatchStatus(shelf.Id, new StatusPatchRequest(null, null, true), default));
        // A rename, and a tick that does not change the flag.
        Value(await h.Statuses.PatchStatus(plain.Id, new StatusPatchRequest("renamed", null, false), default));

        await TodoReturnsFixture.AssertStayedAsync(h.Db, onShelved);
        await TodoReturnsFixture.AssertStayedAsync(h.Db, onDoing);
    }

    // ---- A ticket marked to be split ----

    [Theory]
    [InlineData(true, "finished")]
    [InlineData(false, "deferred")]
    public async Task TickingAColumn_EndsTheMarkToSplitOfEveryTicketStandingInIt(bool terminal, string reason)
    {
        var h = await NewAsync();
        var column = await h.SeedAsync();
        var other = await h.SeedAsync(name: "todo");
        var first = await h.FileIssueAsync(column.Id);
        var second = await h.FileIssueAsync(column.Id);
        var elsewhere = await h.FileIssueAsync(other.Id);
        foreach (var id in new[] { first, second, elsewhere }) await h.MarkToSplitAsync(id);

        Value(await h.Statuses.PatchStatus(
            column.Id,
            terminal
                ? new StatusPatchRequest(null, null, true)
                : new StatusPatchRequest(null, null, null, null, IsDeferred: true),
            default));

        h.Db.ChangeTracker.Clear();
        foreach (var id in new[] { first, second })
        {
            Assert.Null(await h.SplitAskedAtAsync(id));
            var ended = Assert.Single(await h.SplitUnaskedAsync(id));
            Assert.Equal($"{{\"reason\":\"{reason}\"}}", ended.Payload);
        }

        Assert.NotNull(await h.SplitAskedAtAsync(elsewhere));
        Assert.Empty(await h.SplitUnaskedAsync(elsewhere));
    }

    [Fact]
    public async Task TickingAColumnThatHadLanded_OrNeitherFlag_EndsNoMarkToSplit()
    {
        var h = await NewAsync();
        var shelf = await h.SeedAsync(isDeferred: true);
        var plain = await h.SeedAsync(name: "doing");
        var shelved = await h.FileIssueAsync(shelf.Id);
        var doing = await h.FileIssueAsync(plain.Id);
        await h.MarkToSplitAsync(shelved);
        await h.MarkToSplitAsync(doing);

        Value(await h.Statuses.PatchStatus(shelf.Id, new StatusPatchRequest(null, null, true), default));
        Value(await h.Statuses.PatchStatus(plain.Id, new StatusPatchRequest("renamed", null, false), default));

        h.Db.ChangeTracker.Clear();
        Assert.NotNull(await h.SplitAskedAtAsync(shelved));
        Assert.NotNull(await h.SplitAskedAtAsync(doing));
    }

    [Fact]
    public async Task ATodoStandingInTheColumnBeingTicked_IsClosingWithIt_SoItIsNotSentBack()
    {
        var h = await NewAsync();
        var column = await h.SeedAsync();
        var issue = await h.FileIssueAsync(column.Id);
        var inColumn = await TodoReturnsFixture.TodoWaitingAsync(h.Db, column.Id, [issue]);

        Value(await h.Statuses.PatchStatus(column.Id, new StatusPatchRequest(null, null, true), default));

        await TodoReturnsFixture.AssertStayedAsync(h.Db, inColumn);
    }

    [Fact]
    public async Task UntickingAColumn_WritesNothingOnTheTodo_AndTickingItAgainSendsItBackAgain()
    {
        var h = await NewAsync();
        var column = await h.SeedAsync();
        var openColumn = await h.SeedAsync(name: "todo");
        var issue = await h.FileIssueAsync(column.Id);
        var todo = await TodoReturnsFixture.TodoWaitingAsync(h.Db, openColumn.Id, [issue]);
        h.Time.Advance(TimeSpan.FromMinutes(5));
        var first = h.Time.GetUtcNow();
        Value(await h.Statuses.PatchStatus(column.Id, new StatusPatchRequest(null, null, true), default));
        await TodoReturnsFixture.AssertReturnedAsync(h.Db, todo, first);

        // The person puts the todo back in the list, as a person does.
        h.Time.Advance(TimeSpan.FromMinutes(5));
        Value(await h.Statuses.PatchStatus(column.Id, new StatusPatchRequest(null, null, false), default));
        var after = await TodoReturnsFixture.ReadAsync(h.Db, todo);
        Assert.Single(after.Events);
        Assert.Equal(first, after.Row.InboxAt);
        Assert.Equal(1, after.Waits);

        var row = await h.Db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == todo);
        row.InboxAt = null;
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromMinutes(5));
        var again = h.Time.GetUtcNow();
        Value(await h.Statuses.PatchStatus(column.Id, new StatusPatchRequest(null, null, true), default));

        var read = await TodoReturnsFixture.ReadAsync(h.Db, todo);
        Assert.Equal(again, read.Row.InboxAt);
        Assert.Equal(2, read.Events.Count);
    }

    // ---- POST and PATCH have no such fields ----

    [Fact]
    public void CreateAndPatchRequests_HaveNoSuchFields()
    {
        Assert.Null(typeof(StatusCreateRequest).GetProperty("IsProtected"));
        Assert.Null(typeof(StatusCreateRequest).GetProperty("MergesPullRequest"));
        Assert.Null(typeof(StatusPatchRequest).GetProperty("IsProtected"));
        Assert.Null(typeof(StatusPatchRequest).GetProperty("MergesPullRequest"));
    }

    // ---- The edge that is cut ----

    [Theory]
    [InlineData(nameof(StatusesController.PutProtected))]
    [InlineData(nameof(StatusesController.PutMergesPullRequest))]
    public void SettingEither_IsClosedToAnApiKey(string actionName)
    {
        var guard = typeof(StatusesController)
            .GetMethod(actionName)!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

        Assert.NotNull(guard);
        Assert.False(guard.AcceptKey);

        Assert.Empty(typeof(StatusesController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    // ---- RunnerTags ----

    [Fact]
    public async Task ANewColumn_ReadsRunnerTagsAsEmpty()
    {
        var h = await NewAsync();
        await h.SeedAsync();

        var statuses = Value(await h.Statuses.GetStatuses(default));

        Assert.Empty(Assert.Single(statuses).RunnerTags);
    }

    [Fact]
    public async Task AColumnsStoredRunnerTags_AreReadBack()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        status.RunnerTags = RunnerTagColumn.Write(["macos", "xcode"]);
        await h.Db.SaveChangesAsync();

        var statuses = Value(await h.Statuses.GetStatuses(default));

        Assert.Equal(["macos", "xcode"], Assert.Single(statuses).RunnerTags);
    }

    [Fact]
    public async Task AKey_Is403OnPutRunnerTagsAndWritesNothing()
    {
        var h = await NewAsync(program: true);
        var status = await h.SeedAsync();

        var result = await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(["gpu"]), default);

        var refusal = (ObjectResult)result.Result!;
        Assert.Equal(403, refusal.StatusCode);
        Assert.Contains("operator's to set", refusal.Value?.ToString());
        Assert.Equal("[]", (await h.RowAsync(status.Id)).RunnerTags);
    }

    [Fact]
    public async Task APersonSettingRunnerTags_StoresCaseFoldedAndDeduplicated()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();

        var written = Value(await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(["GPU", "gpu", "Windows"]), default));

        Assert.Equal(["gpu", "windows"], written.RunnerTags);
    }

    [Fact]
    public async Task ATagBreakingTheRule_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();

        var result = await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(["needs gpu"]), default);

        Assert.Contains("no space or comma", BadRequestMessage(result.Result!));
        Assert.Equal("[]", (await h.RowAsync(status.Id)).RunnerTags);
    }

    [Fact]
    public async Task TooManyRunnerTags_IsRefused400AndWritesNothing()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        var tags = Enumerable.Range(1, RunnerTags.MaxCount + 1).Select(i => $"tag{i}").ToArray();

        var result = await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(tags), default);

        Assert.Contains("at most 8", BadRequestMessage(result.Result!));
        Assert.Equal("[]", (await h.RowAsync(status.Id)).RunnerTags);
    }

    [Fact]
    public async Task ANullRunnerTagsBody_IsRefused400()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();

        var result = await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(null!), default);

        Assert.Contains("tags is required", BadRequestMessage(result.Result!));
        Assert.Equal("[]", (await h.RowAsync(status.Id)).RunnerTags);
    }

    [Fact]
    public async Task ResendingTheSameRunnerTags_WritesNothing()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(["gpu", "windows"]), default);
        // The same tags, spaced the way RunnerTagColumn.Write never writes them: a rewrite
        // would replace this string, a no-op leaves it.
        const string Sentinel = "[\"gpu\", \"windows\"]";
        var row = await h.Db.Statuses.FindAsync(status.Id);
        row!.RunnerTags = Sentinel;
        await h.Db.SaveChangesAsync();

        var result = Value(await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(["gpu", "windows"]), default));

        Assert.Equal(Sentinel, (await h.RowAsync(status.Id)).RunnerTags);
        Assert.Equal(["gpu", "windows"], result.RunnerTags);
    }

    [Fact]
    public async Task APutOfAnEmptyList_ClearsTheStoredTags()
    {
        var h = await NewAsync();
        var status = await h.SeedAsync();
        await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest(["gpu"]), default);

        var written = Value(await h.Statuses.PutRunnerTags(status.Id, new StatusRunnerTagsWriteRequest([]), default));

        Assert.Empty(written.RunnerTags);
        Assert.Equal("[]", (await h.RowAsync(status.Id)).RunnerTags);
    }

    [Fact]
    public async Task AnUnknownColumnId_Is404OnPutRunnerTags()
    {
        var h = await NewAsync();

        var result = await h.Statuses.PutRunnerTags(-1, new StatusRunnerTagsWriteRequest(["gpu"]), default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StatusesController Statuses { get; init; }
        public required FakeTimeProvider Time { get; init; }

        private int _nextSortOrder = 10;
        private int _nextIssueNumber = 1;
        private int? _projectId;

        public async Task<EfHatchStatus> SeedAsync(string name = "review", bool isTerminal = false, bool isDeferred = false)
        {
            var status = new EfHatchStatus
            {
                Name = $"{name}-{_nextSortOrder}",
                SortOrder = _nextSortOrder,
                IsTerminal = isTerminal,
                IsDeferred = isDeferred,
            };
            _nextSortOrder += 10;
            Db.Add(status);
            await Db.SaveChangesAsync();
            return status;
        }

        public async Task<EfHatchStatus> RowAsync(int id) => await Db.Statuses.AsNoTracking().FirstAsync(s => s.Id == id);

        /// <summary>A minimal issue standing in a column, the shape <c>IssueClaimTests.FileAsync</c> uses.</summary>
        public async Task<long> FileIssueAsync(int statusId)
        {
            if (_projectId is null)
            {
                var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
                Db.Add(project);
                await Db.SaveChangesAsync();
                _projectId = project.Id;
            }

            var number = _nextIssueNumber++;
            var issue = new EfHatchIssue
            {
                ProjectId = _projectId.Value,
                Number = number,
                Type = "task",
                Title = "a thing to do",
                StatusId = statusId,
                Rank = 1024 * number,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Add(issue);
            await Db.SaveChangesAsync();
            return issue.Id;
        }

        public async Task<DateTimeOffset?> ClosedAtAsync(long issueId) =>
            (await Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issueId)).ClosedAt;

        public async Task MarkToSplitAsync(long issueId)
        {
            (await Db.Issues.SingleAsync(i => i.Id == issueId)).SplitAskedAt = Now;
            await Db.SaveChangesAsync();
        }

        public async Task<DateTimeOffset?> SplitAskedAtAsync(long issueId) =>
            (await Db.Issues.AsNoTracking().FirstAsync(i => i.Id == issueId)).SplitAskedAt;

        public Task<List<EfHatchIssueEvent>> SplitUnaskedAsync(long issueId) =>
            Db.IssueEvents.AsNoTracking()
                .Where(e => e.IssueId == issueId && e.Kind == EfHatchIssueEvent.SplitUnasked)
                .ToListAsync();
    }

    private static async Task<Harness> NewAsync(bool program = false)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var caller = program
            ? new StubCallerIdentity
            {
                Key = new EfApiKey
                {
                    Name = "hatch",
                    Hash = [1],
                    Prefix = "hatch_ak_x",
                    CreatedAt = Now,
                },
            }
            : new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };

        var time = new FakeTimeProvider(Now);

        return new Harness
        {
            Db = db,
            Statuses = new StatusesController(db, new StubActorDirectory(), caller, time, NullLogger<StatusesController>.Instance),
            Time = time,
        };
    }

    /// <summary>Whoever is holding the phone: a person, or the key an agent carries.</summary>
    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; init; }

        public EfApiKey? Key { get; init; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(Key is not null);

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException("expected a value");

    private static string BadRequestMessage(ActionResult result) => result switch
    {
        BadRequestObjectResult bad => bad.Value?.ToString() ?? "",
        _ => throw new InvalidOperationException($"expected a 400, got {result.GetType().Name}"),
    };
}
