using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Nothing is said outside Hatch about a list's issue: no message, no
/// changelog entry and no goose finding is made for one, and a board's issue
/// beside it is still told.
/// </summary>
/// <remarks>
/// Every read here goes past the query filters, as the outbox, the changelog
/// file and the goose do, so only the board rule keeps a list out. The rows are
/// written on a context no filter reaches.
/// </remarks>
public class ListOutboundTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);

    private const string Remote = "git@example.test:team/repo.git";
    private const string Canonical = "example.test/team/repo";

    // ---- The changelog message ----

    [Fact]
    public async Task AClosingListIssue_QueuesNoMessage_AndABoardIssueBesideItDoes()
    {
        var w = await NewAsync();
        var list = await w.FileAsync(w.ListId, closed: true);
        var board = await w.FileAsync(w.BoardId, closed: true);

        await w.Messages.QueueClosedAsync([list, board], default);
        await w.Db.SaveChangesAsync();

        var rows = await w.MessagesAsync();
        Assert.Equal(["issue:" + board.Id], rows.Select(r => r.Subject));
        Assert.All(rows, r => Assert.Equal(w.BoardId, r.ProjectId));
    }

    [Fact]
    public async Task AReleaseNoteOnAListIssue_QueuesNoMessage()
    {
        var w = await NewAsync();
        var list = await w.FileAsync(w.ListId, closed: true);
        w.Db.ChatSubjects.Add(new EfHatchChatSubject { Kind = "changelog", Subject = $"issue:{list.Id}" });
        await w.Db.SaveChangesAsync();

        await w.Messages.QueueNoteAsync(list, default);
        await w.Db.SaveChangesAsync();

        Assert.Empty(await w.MessagesAsync());
    }

    [Fact]
    public async Task AListProject_ReachesNoRoom()
    {
        var w = await NewAsync();

        await w.Outbox.QueueForProjectsAsync(
            ChatMessageKind.Problem, "trunk:list", [w.ListId], new ChatMessageContent("A problem", null, [], []), default);
        await w.Outbox.QueueForProjectsAsync(
            ChatMessageKind.Problem, "trunk:board", [w.BoardId, w.ListId], new ChatMessageContent("A problem", null, [], []), default);
        await w.Db.SaveChangesAsync();

        var rows = await w.MessagesAsync();
        Assert.Equal(["trunk:board"], rows.Select(r => r.Subject));
        Assert.Equal(w.BoardId, Assert.Single(rows).ProjectId);
    }

    // ---- The changelog file ----

    [Fact]
    public async Task TheChangelogFile_HoldsNoListIssue_AndNoListRepositoryElectsIt()
    {
        var w = await NewAsync();
        var list = await w.FileAsync(w.ListId, closed: true);
        var board = await w.FileAsync(w.BoardId, closed: true);

        var entries = await ChangelogFiles.ProjectAsync(w.Db, Canonical, default);

        Assert.NotNull(entries);
        Assert.Equal([board.Id], entries.Select(e => e.IssueId));
        Assert.DoesNotContain(entries, e => e.IssueId == list.Id);

        // A repository only a list binds elects no file at all.
        w.Db.ProjectRepositories.Add(Repository(w.ListId, "example.test/team/other"));
        await w.Db.SaveChangesAsync();
        Assert.Null(await ChangelogFiles.ProjectAsync(w.Db, "example.test/team/other", default));
    }

    // ---- The goose ----

    [Fact]
    public async Task AFindingOnAListsIssue_IsNotFiledFromAFinding_AndABoardsIs()
    {
        var w = await NewAsync();
        var list = await w.FileAsync(w.ListId);
        var board = await w.FileAsync(w.BoardId);
        await w.FindingAsync(w.ListId, bug: list.Id);
        await w.FindingAsync(w.BoardId, bug: board.Id);

        Assert.False(await GooseFindings.FiledFromAFindingAsync(w.Db, list.Id, default));
        Assert.True(await GooseFindings.FiledFromAFindingAsync(w.Db, board.Id, default));
    }

    [Fact]
    public async Task TheGooseSweep_LeavesAListsFindingBeAndPrunesABoardsOldOne()
    {
        var w = await NewAsync();
        var old = Now.AddDays(-30);
        await w.FindingAsync(w.ListId, closedAt: old);
        await w.FindingAsync(w.BoardId, closedAt: old);

        var job = new GooseJob(
            w.Db, [], new OpenLock(), Options.Create(new HatchOptions { GooseKeepDays = 7 }), w.Time, NullLogger<GooseJob>.Instance);
        await job.RunAsync(CancellationToken.None);

        var left = await w.Db.GooseFindings.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        Assert.Equal(w.ListId, Assert.Single(left).ProjectId);
    }

    // ---- The Statuses page ----

    [Fact]
    public async Task DeletingAColumn_ThatHoldsOnlyAListsIssue_IsRefusedWithTheCount_AndNamesNoIssue()
    {
        var w = await NewAsync();
        var list = await w.FileAsync(w.ListId);

        var result = await w.Statuses.DeleteStatus(w.Doing, default);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal("\"doing\" still holds 1 issue", conflict.Value);
        Assert.DoesNotContain("LST", (string)conflict.Value!);
        Assert.NotNull(await w.Db.Issues.IgnoreQueryFilters().SingleOrDefaultAsync(i => i.Id == list.Id));
    }

    [Fact]
    public async Task DeletingAnEmptyColumn_StillWorks()
    {
        var w = await NewAsync();
        await w.FileAsync(w.BoardId, closed: true);

        Assert.IsType<NoContentResult>(await w.Statuses.DeleteStatus(w.Doing, default));
    }

    [Fact]
    public async Task TickingAColumnTerminal_ClosesAListsIssueInIt_AndUntickingReopensIt_WithNothingSaidOrFiled()
    {
        var w = await NewAsync();
        var list = await w.FileAsync(w.ListId);
        var board = await w.FileAsync(w.BoardId);

        var ticked = await w.Statuses.PatchStatus(w.Doing, new StatusPatchRequest(null, null, true), default);
        Assert.NotNull(ticked.Value);

        Assert.Equal(Now, (await w.ReadAsync(list)).ClosedAt);
        Assert.Equal(Now, (await w.ReadAsync(board)).ClosedAt);

        // Only the board's issue is announced, and only it has a changelog task filed.
        Assert.Equal(["issue:" + board.Id], (await w.MessagesAsync()).Select(m => m.Subject));
        Assert.DoesNotContain(await w.Db.ChangelogTasks.AsNoTracking().ToListAsync(), t => t.SourceIssueId == list.Id);

        var unticked = await w.Statuses.PatchStatus(w.Doing, new StatusPatchRequest(null, null, false), default);
        Assert.NotNull(unticked.Value);

        Assert.Null((await w.ReadAsync(list)).ClosedAt);
        Assert.Null((await w.ReadAsync(board)).ClosedAt);
    }

    // ---- Harness ----

    private static EfHatchProjectRepository Repository(int projectId, string canonical) => new()
    {
        ProjectId = projectId, Remote = Remote, Canonical = canonical, Changelog = true, CreatedAt = Now,
    };

    private static async Task<World> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var board = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var list = new EfHatchProject { Key = "LST", Name = "A list", Kind = ProjectKinds.List, CreatedAt = Now };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(board, list, doing, done);
        await db.SaveChangesAsync();

        db.ProjectRepositories.Add(Repository(board.Id, Canonical));
        db.ProjectRepositories.Add(Repository(list.Id, Canonical));
        await db.SaveChangesAsync();

        // One workspace bound to both, one room that takes every project and every kind.
        var time = new FakeTimeProvider(Now);
        var seed = new ChatOutboxSeed(db, Now);
        var workspace = await seed.WorkspaceAsync("T1", board.Id, list.Id);
        await seed.RoomAsync(workspace, "C1", changelog: true, problems: true);

        var outbox = new ChatOutbox(db, time);

        // The request a caller whose scope names no list makes: the filter hides the list from it.
        var request = ScopeSeed.Request(options, VisibleProjects.Everything, []);
        var chat = new ChangelogMessages(new ChatOutbox(request, time), new ChatLinks(Options.Create(new HatchOptions())), request);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };

        return new World
        {
            Db = db,
            Time = time,
            Outbox = outbox,
            Messages = new ChangelogMessages(outbox, new ChatLinks(Options.Create(new HatchOptions())), db),
            Statuses = new StatusesController(request, new StubActorDirectory(), caller, time, NullLogger<StatusesController>.Instance, chat),
            BoardId = board.Id,
            ListId = list.Id,
            Doing = doing.Id,
            Done = done.Id,
        };
    }

    private sealed class World
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required ChatOutbox Outbox { get; init; }
        public required ChangelogMessages Messages { get; init; }
        public required StatusesController Statuses { get; init; }
        public required int BoardId { get; init; }
        public required int ListId { get; init; }
        public required int Doing { get; init; }
        public required int Done { get; init; }

        public async Task<EfHatchIssue> FileAsync(int projectId, bool closed = false)
        {
            var project = await Db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Id == projectId);
            var issue = new EfHatchIssue
            {
                ProjectId = projectId, Number = project.NextIssueNumber++, Type = "story", Title = "a thing", Description = "",
                StatusId = closed ? Done : Doing, ClosedAt = closed ? Now : null, Rank = 1024,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task FindingAsync(int projectId, long? bug = null, DateTimeOffset? closedAt = null)
        {
            Db.GooseFindings.Add(new EfHatchGooseFinding
            {
                Check = "train-ready", Subject = $"p{projectId}", Token = $"t{projectId}-{bug}", ProjectId = projectId, BugIssueId = bug,
                BeganAt = Now.AddDays(-31), OpenedAt = Now.AddDays(-31), ClosedAt = closedAt,
                Sentence = "The merge train has stood.", Evidence = GooseFindingEvidence.Write([new("head", "AER-12")]),
            });
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchIssue> ReadAsync(EfHatchIssue issue) =>
            await Db.Issues.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Id == issue.Id);

        public Task<List<EfHatchChatMessage>> MessagesAsync() =>
            Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().OrderBy(m => m.Id).ToListAsync();
    }

    /// <summary>A lock that is always free, since in-memory EF has no way to take the advisory one.</summary>
    private sealed class OpenLock : IGooseLock
    {
        public Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct) =>
            Task.FromResult<IAsyncDisposable?>(new Release());

        private sealed class Release : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
