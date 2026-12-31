using System.Runtime.CompilerServices;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the claim tests share: a real Postgres, a harness over it, and the
/// stubs and answer readers its cases use. The cases live in
/// <see cref="IssueClaimTests"/> and the classes beside it, split from one class
/// so they run side by side (HA-3595). Each of those is a file of its own, so
/// each gets its own scratch database: <see cref="NewAsync"/> hands the calling
/// file's path to <see cref="HatchDatabase.PrepareAsync"/>.
/// </summary>
public abstract class IssueClaimTestBase
{
    internal static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The transient id <see cref="Dispatch"/> gives a repo-sourced project's first file row - never on the table.</summary>
    internal const int FileRowId = -1_000_000_000;

    internal static PlaybookFileRow FileRow(int from, int to, int? quietLimitSeconds = null, int? maxRunSeconds = null) =>
        new(from, to, [], "any", "do the thing", "sonnet", "high", null, null, [], false, quietLimitSeconds, maxRunSeconds);

    // ---- The harness ----

    internal sealed class Harness : IAsyncDisposable
    {
        public required string ConnectionString { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required int ProjectId { get; init; }
        public required int StatusId { get; init; }
        public required int DoingStatusId { get; init; }
        public required int PlaybookId { get; init; }

        private readonly List<HatchContext> open = [];
        private int next = 1;

        /// <summary>The rule this harness's controllers are built against - overridable per test, for the lapse window above all.</summary>
        public IssueClaims Rule { get; set; } = TestClaims.With();

        /// <summary>
        /// Who <see cref="Dispatch"/>'s scan may ask about - empty by default,
        /// since these tests are not about assignment or a <c>--mine</c> pass.
        /// </summary>
        public StubActorDirectory Actors { get; } = new();

        /// <summary>
        /// The runner horizon <see cref="Preemption"/>'s rule 5 is judged
        /// against - short enough that a test crosses it by advancing
        /// <see cref="Time"/> rather than waiting out the shipped default.
        /// </summary>
        public const int RunnerGoneAfterSeconds = 60;

        public Runners RunnersRule { get; } =
            new(Options.Create(new HatchOptions { RunnerGoneAfterSeconds = RunnerGoneAfterSeconds }), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());

        /// <summary>
        /// A controller on a context of its own, because that is what an HTTP
        /// request is. It matters more here than anywhere else in these tests:
        /// the claim's writes run outside the change tracker, so a controller
        /// handed a context that already materialised the row would read a
        /// version of it the database stopped having - and a suite that shared
        /// one would be testing the tracker rather than the SQL.
        ///
        /// <para><see cref="Preemption"/> and the <see cref="Dispatch"/> it
        /// decides alongside share that same context, the way DI hands them
        /// the same scoped one in a real request - not a connection of their
        /// own.</para>
        /// </summary>
        public IssueClaimController Claims
        {
            get => ClaimsOn(Connect());
        }

        /// <summary>
        /// The same controller on a context the caller supplies - the one a
        /// <see cref="ReadCounter"/> hands over, so a test can count what a
        /// heartbeat sends.
        /// </summary>
        public IssueClaimController ClaimsOn(HatchContext db)
        {
            var dispatch = new Dispatch(db, Actors, Rule, Time);
            var preemption = new Preemption(db, dispatch, Rule, RunnersRule, Time, Keys);
            return new IssueClaimController(db, Actors, Rule, Caller, Time, preemption, RunnersRule, dispatch, new RunnerSessions(RunnersRule), Keys, new RunnerStateLog(RunnersRule),
                global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, Time));
        }

        /// <summary>
        /// <paramref name="count"/> more normal issues in one write, then
        /// settles the database's statistics so the planner has the same
        /// statistics on every run, as <see cref="ReadCostSeed"/> does.
        /// </summary>
        public async Task FillAsync(int count)
        {
            var db = Connect();
            for (var i = 0; i < count; i++)
            {
                var number = next++;
                db.Issues.Add(new EfHatchIssue
                {
                    ProjectId = ProjectId,
                    Number = number,
                    Type = "story",
                    Title = "filler",
                    StatusId = StatusId,
                    Rank = 1024 * number,
                    CreatedBy = "operator",
                    CreatedAt = Now,
                    UpdatedAt = Now,
                });
            }

            await db.SaveChangesAsync();
            await SettledStatistics.SettleAsync(db);
        }

        public IssueThreadController Thread => new(Connect(), Caller, Time);

        /// <summary>A controller on a connection of its own, for the one test that lifts a pause mid-sequence - see <see cref="Claims"/>.</summary>
        public RunnersController Runners
        {
            get
            {
                var db = Connect();
                var dispatch = new Dispatch(db, Actors, Rule, Time);
                return new RunnersController(
                    db, RunnersRule, Rule, Caller, Actors, Time, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()),
                    new StubSiteSettings(), Keys, new RunnerSessions(RunnersRule), dispatch, new StubHatchRevision(), new StubRunnerBuilds(),
                    new RunnerStateLog(RunnersRule), global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(db, Time), new RunnerTakeovers(db, new RunnerSessions(RunnersRule), Time), NullLogger<RunnersController>.Instance);
            }
        }

        /// <summary>The keys the account's reading is mapped to an owner through.</summary>
        public StubAuthService Keys { get; } = new();

        public UtilizationController Utilization => new(Connect(), Actors, Time, Keys, RunnersRule, new RunnerSessions(RunnersRule));

        /// <summary>A connection of its own, disposed with the harness.</summary>
        public HatchContext Connect()
        {
            var db = new HatchContext(
                new DbContextOptionsBuilder<HatchContext>().UseNpgsql(ConnectionString).Options);

            open.Add(db);
            return db;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }

        /// <summary>An issue, placed directly - the create path is not under test here.</summary>
        public async Task<string> FileAsync(
            string? parent = null, int? priority = null, string title = "a thing to do",
            bool express = false, string type = "story", bool? onePr = null,
            int? projectId = null, string projectKey = "AER")
        {
            var number = next++;
            var db = Connect();

            long? parentId = null;
            if (parent is not null)
            {
                IssueKey.TryParse(parent, out var parentProject, out var parentNumber);
                parentId = (await db.Issues.AsNoTracking().WithKey(parentProject, parentNumber).FirstAsync()).Id;
            }

            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = projectId ?? ProjectId,
                Number = number,
                Type = type,
                OnePullRequest = onePr,
                Title = title,
                StatusId = StatusId,
                ParentId = parentId,
                Rank = 1024 * number,
                Priority = priority,
                PreApproval = express ? PreApprovalLevels.Express : null,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            });

            await db.SaveChangesAsync();
            return IssueKey.Format(projectKey, number);
        }

        /// <summary>The project's level, written straight onto the row - see <see cref="ProjectPriorities"/>.</summary>
        public async Task SetProjectLevelAsync(int projectId, string level)
        {
            var db = Connect();
            await db.Projects.Where(p => p.Id == projectId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Priority, level));
        }

        /// <summary>
        /// This issue's own place in board order - the rank
        /// <see cref="Preemption"/>'s rule 3 reads through the dispatcher's
        /// scan - moved without refiling it.
        /// </summary>
        public async Task RerankAsync(string key, long rank)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var db = Connect();
            await db.Issues.WithKey(projectKey, number).ExecuteUpdateAsync(s => s.SetProperty(i => i.Rank, rank));
        }

        /// <summary>
        /// A runner row, written straight to the table the way
        /// <c>RunnersControllerTests.cs</c> does - these tests are about what a
        /// claim heartbeat does with a row, not about how one is created.
        /// </summary>
        public async Task AddRunnerAsync(
            string name, DateTimeOffset lastSeenAt, Guid? forPersonId = null,
            DateTimeOffset? usageReadAt = null, RunnerUsageWindowDto[]? usage = null,
            string? where = null, DateTimeOffset? firstSeenAt = null, string? remotes = null)
        {
            var db = Connect();
            db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name,
                Where = where ?? name,
                Kind = EfHatchRunner.LoopKind,
                FirstSeenAt = firstSeenAt ?? lastSeenAt,
                LastSeenAt = lastSeenAt,
                State = EfHatchRunner.Running,
                ForPersonId = forPersonId,
                UsageReadAt = usageReadAt,
                Usage = usage is null ? null : JsonSerializer.Serialize(usage),
                Remotes = remotes,
            });
            await db.SaveChangesAsync();
        }

        private int nextRepoOrder;

        /// <summary>A remote bound to the shared project, written straight to the table - RunnersControllerTests's own pattern.</summary>
        public async Task BindRepositoryAsync(string remote)
        {
            var db = Connect();
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = ProjectId,
                Remote = remote,
                Canonical = canonical!,
                SortOrder = nextRepoOrder++,
                CreatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// A runner session, written straight to the table like
        /// <see cref="AddRunnerAsync"/> - these tests are about what a claim
        /// heartbeat does with one, not about how a loop opens it.
        /// </summary>
        public async Task<int> AddSessionAsync(
            Guid apiKeyId, string where, DateTimeOffset lastSeenAt, DateTimeOffset? endedAt = null,
            RunnerUsageWindowDto[]? usage = null, DateTimeOffset? usageReadAt = null,
            bool standing = false, DateTimeOffset? startedAt = null)
        {
            var db = Connect();
            var session = new EfHatchRunnerSession
            {
                ApiKeyId = apiKeyId,
                Where = where,
                Kind = EfHatchRunner.LoopKind,
                State = EfHatchRunner.Running,
                StartedAt = startedAt ?? lastSeenAt,
                LastSeenAt = lastSeenAt,
                EndedAt = endedAt,
                Standing = standing ? true : null,
                UsageReadAt = usageReadAt,
                Usage = usage is null ? null : JsonSerializer.Serialize(usage),
            };
            db.RunnerSessions.Add(session);
            await db.SaveChangesAsync();
            return session.Id;
        }

        public Task<EfHatchRunnerSession> SessionAsync(int id) =>
            Connect().RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == id);

        public Task<EfHatchRunner> RunnerAsync(string name) =>
            Connect().LegacyRunners.AsNoTracking().SingleAsync(r => r.Name == name);

        public async Task<Guid> TakeAsync(string key, string runner = "somewhere:/checkouts/one", int? playbookId = null) =>
            Value(await Claims.TakeClaim(key, new ClaimRequest(runner, playbookId), default)).Token;

        public async Task<int> AddProjectAsync(string key)
        {
            var db = Connect();
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            db.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>
        /// Makes a project repo-sourced, binds one repository to it, and has a
        /// runner report that repository's <c>.hatch/playbooks.yaml</c> as
        /// carrying <paramref name="rows"/> - the shape <see cref="DispatchTests"/>
        /// builds, so a row's transient id is the one <c>GET work/{key}</c> hands out.
        /// </summary>
        public async Task RepoSourceWithRowsAsync(params PlaybookFileRow[] rows) =>
            await RepoSourceWithRowsAsync(ProjectId, "https://example.com/o/r", rows);

        public async Task RepoSourceWithRowsAsync(int projectId, string remote, params PlaybookFileRow[] rows)
        {
            var db = Connect();
            var (canonical, _) = RemoteIdentity.Canonical(remote);

            var project = await db.Projects.SingleAsync(p => p.Id == projectId);
            project.RepoSourced = true;
            db.Add(new EfHatchProjectRepository
            {
                ProjectId = projectId,
                Remote = remote,
                Canonical = canonical!,
                BaseBranch = "main",
                SortOrder = 0,
                CreatedAt = Now,
            });
            db.PlaybookFiles.Add(new EfHatchPlaybookFile
            {
                Remote = remote,
                Canonical = canonical!,
                Trunk = "main",
                Sha = new string('a', 40),
                State = EfHatchPlaybookFile.ParsedState,
                Rows = EfHatchPlaybookFile.WriteRows(rows),
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });
            await db.SaveChangesAsync();
        }

        /// <summary>A second playbook, distinct from <see cref="PlaybookId"/> - for a test about one overwriting the other.</summary>
        public async Task<int> AddPlaybookAsync(int? quietLimitSeconds = null, int? maxRunSeconds = null)
        {
            var db = Connect();
            var playbook = new EfHatchPlaybook
            {
                FromStatusId = StatusId,
                ToStatusId = DoingStatusId,
                Types = "",
                Shape = "any",
                Prompt = "do the other thing",
                Model = "sonnet",
                Effort = "medium",
                QuietLimitSeconds = quietLimitSeconds,
                MaxRunSeconds = maxRunSeconds,
                CreatedAt = Time.GetUtcNow(),
                UpdatedAt = Time.GetUtcNow(),
            };
            db.Playbooks.Add(playbook);
            await db.SaveChangesAsync();
            return playbook.Id;
        }

        /// <summary>
        /// Paused, written straight to the row - a person setting a ticket
        /// aside takes effect between increments, not mid-one, so these tests
        /// are about what a live heartbeat does once the level changes under
        /// it, not about the route that sets it (<see cref="IssueExpediteControllerTests"/>).
        /// </summary>
        public async Task PauseAsync(string key)
        {
            var db = Connect();
            IssueKey.TryParse(key, out var projectKey, out var number);
            var issue = await db.Issues.WithKey(projectKey, number).FirstAsync();
            issue.Priority = PriorityLevels.Paused;
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// The row as the database has it, read past the change tracker -
        /// which every write here runs outside of.
        /// </summary>
        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var db = Connect();
            return await db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind.StartsWith("claim_"))
                .Reverse()
                .ToList();

        /// <summary>Every event on the issue, oldest first - unlike <see cref="EventsAsync"/>, not narrowed to the claim's own kinds.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAllAsync(string key) =>
            Value(await Thread.GetEvents(key, default)).Reverse().ToList();

        public async Task<IReadOnlyList<string>> EventKindsAsync(string key) =>
            (await EventsAsync(key)).Select(e => e.Kind).ToList();

        public async Task<IReadOnlyList<CommentDto>> CommentsAsync(string key) =>
            Value(await Thread.GetComments(key, default));

        /// <summary>A question asked in prose - no options, and never a stall question however long it waits.</summary>
        public async Task<long> AskProseAsync(string key, DateTimeOffset at, string body)
        {
            var issue = await RowAsync(key);
            var db = Connect();

            var comment = new EfHatchComment
            {
                IssueId = issue.Id,
                Author = "hatch-agent",
                Body = body,
                Kind = EfHatchComment.Question,
                CreatedAt = at,
            };
            db.Comments.Add(comment);
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id,
                Actor = "hatch-agent",
                Kind = EfHatchIssueEvent.Asked,
                At = at,
            });

            await db.SaveChangesAsync();
            return comment.Id;
        }
    }

    internal static async Task<Harness> NewAsync([CallerFilePath] string owner = "")
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the claim's writes are conditional UPDATEs, which EF's in-memory " +
            "provider cannot execute. Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync(owner);

        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
        db.AddRange(project, status, doing);
        await db.SaveChangesAsync();

        // A playbook covering every type, so a Dispatch.ScanAsync scan reads
        // an issue filed straight into "todo" as actionable rather than
        // folding it with "no playbook covers this" - Preemption's own rule 1
        // and rule 3 both walk a scan, not a bare row.
        var playbook = new EfHatchPlaybook
        {
            FromStatusId = status.Id,
            ToStatusId = doing.Id,
            Types = "",
            Shape = "any",
            Prompt = "do the thing",
            Model = "sonnet",
            Effort = "medium",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        db.Playbooks.Add(playbook);
        await db.SaveChangesAsync();

        return new Harness
        {
            ConnectionString = connectionString,
            Time = new FakeTimeProvider(Now),
            Caller = new StubCallerIdentity
            {
                Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now },
            },
            ProjectId = project.Id,
            StatusId = status.Id,
            DoingStatusId = doing.Id,
            PlaybookId = playbook.Id,
        };
    }

    /// <summary>Whoever the test says is calling: a person, or a key wearing one's clothes.</summary>
    internal sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        /// <summary>Local mode's third lane: the person at the machine, or a runner that named itself. Null is every install with a wall.</summary>
        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    /// <summary>A key wearing a caller's clothes - what a dispatcher's requests arrive as.</summary>
    internal static EfApiKey AKey() => new()
    {
        Name = "hatch",
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
    };

    internal static (string? From, string? To) Payload(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        return (payload.GetProperty("from").GetString(), payload.GetProperty("to").GetString());
    }

    internal static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    internal static string? Conflict<T>(ActionResult<T> result) =>
        Sentence(Assert.IsType<ConflictObjectResult>(result.Result).Value);

    internal static string? Conflict(IActionResult result) =>
        Sentence(Assert.IsType<ConflictObjectResult>(result).Value);

    internal static string? Sentence(object? value) => value is ClaimRefusedDto r ? r.Error : value?.ToString();

    internal static string ConflictReason<T>(ActionResult<T> result) =>
        Assert.IsType<ClaimRefusedDto>(Assert.IsType<ConflictObjectResult>(result.Result).Value).Reason;

    internal static string ConflictReason(IActionResult result) =>
        Assert.IsType<ClaimRefusedDto>(Assert.IsType<ConflictObjectResult>(result).Value).Reason;

    internal static string? BadRequest<T>(ActionResult<T> result) =>
        Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString();

    internal static string? BadRequest(IActionResult result) =>
        Assert.IsType<BadRequestObjectResult>(result).Value?.ToString();

    internal static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };

    // ---- Helpers more than one class uses ----

    internal static Task<ActionResult<ClaimPreemptedDto>> BeatAsync(
        Harness h, string issue, Guid token, RunnerUsageWindowDto[]? usage, DateTimeOffset? readAt,
        string? source = null, string? probeOff = null) =>
        h.Claims.Heartbeat(issue, new ClaimHeartbeatRequest(token, null, null, usage, readAt, source, probeOff), default);

    internal const string SharedWhere = "somewhere:/checkouts/shared";

    internal static EfApiKey KeyOf(string name, Guid? owner = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Prefix = "hatch_ak_x",
        Hash = [1],
        CreatedAt = Now,
        OwnerPersonId = owner,
    };

    internal static async Task SeedRowAsync(
        Harness h, string issue, string sessionId, DateTimeOffset? createdAt = null, string? outcome = null)
    {
        var db = h.Connect();
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = (await h.RowAsync(issue)).Id,
            SessionId = sessionId,
            StartedAt = Now,
            EndedAt = Now,
            DurationMs = 1,
            CreatedAt = createdAt ?? Now,
            Outcome = outcome,
        });
        await db.SaveChangesAsync();
    }

    internal static async Task WorkLogRowAsync(Harness h, string issue, long tokens, bool isError)
    {
        var db = h.Connect();
        var at = h.Time.GetUtcNow();
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = (await h.RowAsync(issue)).Id,
            SessionId = Guid.NewGuid().ToString("N"),
            StartedAt = at,
            EndedAt = at,
            DurationMs = 0,
            CreatedAt = at,
            InputTokens = tokens,
            IsError = isError,
        });
        await db.SaveChangesAsync();
    }

    internal static async Task<JsonElement> ReleasePayloadAsync(Harness h, string issue) =>
        (await h.EventsAsync(issue)).Single(e => e.Kind == EfHatchIssueEvent.ClaimReleased).Payload!.Value;

    internal static async Task<int> LetGoCountAsync(Harness h, string issue) =>
        await LetGo.ForIssueAsync(h.Connect(), (await h.RowAsync(issue)).Id, default);

    internal const string Declared = "nothing to change";

    internal sealed record ReviewColumns(int Review, int Done, int Shelved);

    internal static async Task<ReviewColumns> AddReviewColumnsAsync(Harness h)
    {
        var review = new EfHatchStatus { Name = "review", SortOrder = 40 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 50, IsTerminal = true };
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 60, IsDeferred = true };
        var db = h.Connect();
        db.AddRange(review, done, shelved);
        await db.SaveChangesAsync();
        return new ReviewColumns(review.Id, done.Id, shelved.Id);
    }

    /// <summary>The row's column and declaration, written straight - a move or a declare is not what is under test.</summary>
    internal static async Task StandAsync(Harness h, string key, int statusId, bool declared)
    {
        var id = (await h.RowAsync(key)).Id;
        await h.Connect().Issues.Where(i => i.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.StatusId, statusId)
            .SetProperty(i => i.NoCode, declared ? Declared : null)
            .SetProperty(i => i.NoCodeAt, declared ? Now : null));
    }

    internal const string PauseWhere = "host-one:/work/tree";

    internal static async Task<(Harness H, int SessionId)> PausableAsync(
        int pauseAfter = 3, int pauseMinutes = 60, [CallerFilePath] string owner = "")
    {
        var h = await NewAsync(owner);
        h.Rule = TestClaims.With(runnerPauseAfter: pauseAfter, runnerPauseMinutes: pauseMinutes);
        h.Caller.Person = null;
        h.Caller.Key = KeyOf("runner-one");
        return (h, await h.AddSessionAsync(h.Caller.Key.Id, PauseWhere, Now));
    }

    /// <summary>One claim, a work-log row of the given kind (none for null tokens), and a release.</summary>
    internal static async Task DropAsync(
        Harness h, string issue, string where = PauseWhere, long? tokens = 0, bool isError = true,
        string? outcome = ClaimOutcomes.Dropped)
    {
        var token = await h.TakeAsync(issue, where);
        if (tokens is { } spent) await WorkLogRowAsync(h, issue, spent, isError);
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, outcome, default));
        h.Time.Advance(TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// A claim that made a split - a <c>split_off</c> event of role <c>made</c>, by this same caller, at or
    /// after the claim was taken - then a dropped release. See <see cref="SpentNothing.MadeASplitAsync"/>.
    /// </summary>
    internal static async Task DropWithSplitAsync(Harness h, string issue, string where = PauseWhere)
    {
        var token = await h.TakeAsync(issue, where);
        var db = h.Connect();
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = (await h.RowAsync(issue)).Id,
            Actor = h.Caller.Key!.Name,
            Kind = EfHatchIssueEvent.SplitOff,
            Payload = "{\"role\":\"made\",\"from\":\"AER-1\",\"to\":\"AER-2\"}",
            At = h.Time.GetUtcNow(),
        });
        await db.SaveChangesAsync();
        Assert.IsType<NoContentResult>(await h.Claims.ReleaseClaim(issue, token, ClaimOutcomes.Dropped, default));
        h.Time.Advance(TimeSpan.FromSeconds(1));
    }
}
