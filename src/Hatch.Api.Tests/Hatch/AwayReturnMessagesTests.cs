using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// One message on return (HA-3984): <see cref="AwayReturnJob"/> builds it from <see cref="AwayReturnReader"/>,
/// <see cref="AwayReturnContent"/> words it, and a press of <em>Keep all</em> is answered by
/// <see cref="AwayReturnPressHandler"/>. Nothing calls Slack.
/// </summary>
public class AwayReturnMessagesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Until = Start.AddHours(48);

    private static string Direct => ChatOutbox.KindName(ChatMessageKind.Direct);

    [Fact]
    public async Task TwoDaysAway_OneMessageListsEachDecisionLandingAndOpenItemOnce_AndKeepAllKeepsThemInHerName()
    {
        var w = await World.NewAsync();
        var (decidedIssue, decided) = await w.SeedDecidedAsync();
        var landed = await w.SeedLandedAsync();
        var waits = await w.SeedStillWaitingAsync();
        await w.SeedFailingRunnerAsync();

        await w.JobAsync();

        var message = Assert.Single(await w.DirectAsync());
        Assert.Equal(AwayReturnJob.SubjectOf(w.Ada, Until), message.Subject);
        var content = ChatMessageContent.Read(message.Content)!;
        var text = string.Concat(content.Rich!.SelectMany(l => l).Select(s => s.Text));

        Assert.Contains("Decided without you", text);
        Assert.Contains($"went ahead on \"red\", the question clock decided", text);
        Assert.Contains(w.KeyOf(decidedIssue), text);
        Assert.Contains("Landed", text);
        Assert.Contains(w.KeyOf(landed), text);
        Assert.Contains("Still waits", text);
        Assert.Contains(w.KeyOf(waits), text);
        Assert.Contains("Fix the runner ada-laptop.", text);
        Assert.Single(content.Actions!);
        Assert.Equal("Keep all", content.Actions![0].Label);

        var row = await w.H.Db.ChatMessages.SingleAsync(m => m.Kind == Direct);
        row.ExternalId = "1700000000.000300";
        row.SentRevision = row.Revision;
        await w.H.Db.SaveChangesAsync();

        var press = new ChatPress("U1", "D-U1", row.ExternalId, content.Actions![0].Id, null, "https://hooks.example/reply");
        await w.PressAsync(press);

        var standing = await Questions.StandingAsync(w.H.Db, decided.Id, default, ignoreFilters: true);
        Assert.Equal(QuestionStand.Answered, standing!.Stand);
        Assert.Equal("Ada", standing.LatestAuthor);
        Assert.Equal(ActorKind.Person, standing.LatestAuthorKind);

        var edited = ChatMessageContent.Read(Assert.Single(await w.DirectAsync()).Content)!;
        Assert.Null(edited.Actions);
        Assert.Contains(edited.Rich!.SelectMany(l => l), s => s.Text == "Kept 1 of 1 decisions.");

        // A repeated press - the button is gone, but a slow double-click could still fire it - keeps nothing twice.
        await w.PressAsync(press);
        Assert.Contains(
            ChatMessageContent.Read(Assert.Single(await w.DirectAsync()).Content)!.Rich!.SelectMany(l => l),
            s => s.Text == "Kept 1 of 1 decisions.");
    }

    [Fact]
    public async Task ADecisionOverturnedBeforeKeepAll_IsNotKept()
    {
        var w = await World.NewAsync();
        var (_, decided) = await w.SeedDecidedAsync();
        await w.JobAsync();

        (await w.H.Db.Comments.SingleAsync(c => c.Id == decided.Id)).OverturnedAt = Until.AddMinutes(1);
        await w.H.Db.SaveChangesAsync();

        var row = await w.H.Db.ChatMessages.SingleAsync(m => m.Kind == Direct);
        row.ExternalId = "1700000000.000301";
        row.SentRevision = row.Revision;
        await w.H.Db.SaveChangesAsync();
        var content = ChatMessageContent.Read(row.Content)!;
        var press = new ChatPress("U1", "D-U1", row.ExternalId, content.Actions![0].Id, null, "https://hooks.example/reply");

        await w.PressAsync(press);

        // Overturned, so the press left it alone: still no answer, and the stored row was never marked kept.
        var standing = await Questions.StandingAsync(w.H.Db, decided.Id, default, ignoreFilters: true);
        Assert.Equal(QuestionStand.LookBack, standing!.Stand);
        Assert.Null((await w.H.Db.AwayReturnDecisions.AsNoTracking().SingleAsync()).KeptAt);

        var edited = ChatMessageContent.Read(Assert.Single(await w.DirectAsync()).Content)!;
        Assert.Contains(edited.Rich!.SelectMany(l => l), s => s.Text == "Kept 0 of 1 decisions.");
    }

    [Fact]
    public async Task ADecisionSetAsideWhileAway_IsNotListed()
    {
        var w = await World.NewAsync();
        var (issue, decided) = await w.SeedDecidedAsync();
        var waits = await w.SeedStillWaitingAsync();
        await QuestionSetAsideTests.SetAsideAsync(w.H.Db, decided.Id, waits.Id);

        await w.JobAsync();

        var content = ChatMessageContent.Read(Assert.Single(await w.DirectAsync()).Content)!;
        Assert.DoesNotContain("Decided without you", string.Concat(content.Rich!.SelectMany(l => l).Select(s => s.Text)));
        Assert.Empty(content.Actions ?? []);
    }

    [Fact]
    public async Task ADecisionSetAsideBeforeKeepAll_IsNotKept()
    {
        var w = await World.NewAsync();
        var (_, decided) = await w.SeedDecidedAsync();
        var waits = await w.SeedStillWaitingAsync();
        await w.JobAsync();
        await QuestionSetAsideTests.SetAsideAsync(w.H.Db, decided.Id, waits.Id);

        var row = await w.H.Db.ChatMessages.SingleAsync(m => m.Kind == Direct);
        row.ExternalId = "1700000000.000302";
        row.SentRevision = row.Revision;
        await w.H.Db.SaveChangesAsync();
        var content = ChatMessageContent.Read(row.Content)!;

        await w.PressAsync(new ChatPress("U1", "D-U1", row.ExternalId, content.Actions![0].Id, null, "https://hooks.example/reply"));

        Assert.False(await w.H.Db.Comments.AnyAsync(c => c.Kind == EfHatchComment.Answer));
        Assert.Null((await w.H.Db.AwayReturnDecisions.AsNoTracking().SingleAsync()).KeptAt);
    }

    [Fact]
    public async Task NothingHappenedWhileAway_NoMessage_AndReturnToldAtIsStamped()
    {
        var w = await World.NewAsync();

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
        var row = await w.H.Db.PersonAways.AsNoTracking().SingleAsync(a => a.PersonId == w.Ada);
        Assert.Equal(Until, row.ReturnToldAt);
    }

    [Fact]
    public async Task WithNoConfirmedLink_NoMessage_ButReturnToldAtIsStamped()
    {
        var w = await World.NewAsync(withLink: false);
        await w.SeedDecidedAsync();

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
        Assert.NotNull((await w.H.Db.PersonAways.AsNoTracking().SingleAsync(a => a.PersonId == w.Ada)).ReturnToldAt);
    }

    [Fact]
    public async Task ASecondRun_SendsNothingMore()
    {
        var w = await World.NewAsync();
        await w.SeedDecidedAsync();
        await w.JobAsync();

        await w.JobAsync();

        Assert.Single(await w.DirectAsync());
    }

    [Fact]
    public void MoreThanTwentyDecisions_ShowsTwentyAndSaysHowManyMore()
    {
        var decided = Enumerable.Range(1, 25)
            .Select(i => new AwayReturnDecided(i, $"AER-{i}", "a thing", "red", "the question clock", true))
            .ToList();
        var read = new AwayReturnRead(decided, [], []);

        var content = AwayReturnContent.Build(new ChatLinks(Options.Create(new HatchOptions())), "return:x:1", read);

        var lines = content.Rich!.Where(l => l.Any(s => s.Text.StartsWith("AER-", StringComparison.Ordinal))).ToList();
        Assert.Equal(20, lines.Count);
        Assert.Contains(content.Rich!, l => l.Any(s => s.Text.Contains("and 5 more")));
    }

    /// <summary>The scaffolding: a board with one owner away, a workspace and a confirmed link, built from scratch
    /// for this story rather than borrowed from the stuck check's own harness.</summary>
    private sealed class World
    {
        public Harness H { get; }
        public ChatOutboxSeed Seed { get; private init; } = null!;
        public int Workspace { get; private set; }
        public Guid Ada { get; private set; }

        public static async Task<World> NewAsync(bool withLink = true)
        {
            var h = new Harness();
            var w = new World(h) { Seed = new ChatOutboxSeed(h.Db, Start) };
            w.Ada = Guid.NewGuid();
            h.AppDb.People.Add(new EfPerson { Id = w.Ada, Name = "Ada", Role = PersonRole.User, CreatedAt = Start, UpdatedAt = Start });
            await h.AppDb.SaveChangesAsync();
            h.Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = h.ProjectId, PersonId = w.Ada, Role = ProjectMemberRole.Owner, CreatedAt = Start });
            h.Db.PersonAways.Add(new EfHatchPersonAway { PersonId = w.Ada, Until = Until, SetAt = Start, SpellStartedAt = Start });
            await h.Db.SaveChangesAsync();

            w.Workspace = await w.Seed.WorkspaceAsync("TACME", h.ProjectId);
            if (withLink) await w.Seed.LinkAsync(w.Workspace, w.Ada, "U1");

            return w;
        }

        private World(Harness h) => H = h;

        public string KeyOf(EfHatchIssue issue) => IssueKey.Format("AER", issue.Number);

        /// <summary>An issue the clock settled at merge, with no answer, while Ada was away.</summary>
        public async Task<(EfHatchIssue Issue, EfHatchComment Question)> SeedDecidedAsync()
        {
            var issue = await IssueAsync(H.InProgress);
            var question = new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch", Body = "Which way?", Kind = EfHatchComment.Question,
                Level = QuestionLevels.MergeName, SettledAt = Start.AddHours(10), SettledOn = "red", CreatedAt = Start,
            };
            H.Db.Comments.Add(question);
            await H.Db.SaveChangesAsync();
            return (issue, question);
        }

        /// <summary>An issue that reached Done, with a merge recorded in the window.</summary>
        public async Task<EfHatchIssue> SeedLandedAsync()
        {
            var issue = await IssueAsync(H.InProgress);
            var at = Start.AddHours(20);
            issue.StatusId = H.Done;
            issue.ClosedAt = at;
            H.Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = "hatch", Kind = EfHatchIssueEvent.StatusChanged, At = at,
                Payload = System.Text.Json.JsonSerializer.Serialize(
                    IssueEventPayload.StatusChanged(await H.Db.Statuses.FindAsync(H.InProgress), await H.Db.Statuses.FindAsync(H.Done)!, ("merged", true))),
            });
            await H.Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>An unanswered question, still holding, at hold level - left for the Ballot.</summary>
        public async Task<EfHatchIssue> SeedStillWaitingAsync()
        {
            var issue = await IssueAsync(H.InProgress);
            H.Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch", Body = "Still open?", Kind = EfHatchComment.Question, CreatedAt = Start,
            });
            await H.Db.SaveChangesAsync();
            return issue;
        }

        public async Task SeedFailingRunnerAsync()
        {
            var keys = new AuthService(H.AppDb, Options.Create(H.Auth), H.Time, NullLogger<AuthService>.Instance);
            var created = await keys.CreateApiKeyAsync("ada-laptop", Ada, default);
            H.Db.RunnerFailures.Add(new EfHatchRunnerFailure
            {
                ApiKeyId = created!.Key.Id, Where = "host:/checkout", Kind = RunnerFailureKinds.All[0], Why = "trouble",
                BeganAt = Start.AddHours(5), LastReportedAt = Start.AddHours(5),
            });
            await H.Db.SaveChangesAsync();
        }

        private async Task<EfHatchIssue> IssueAsync(int statusId)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = H.ProjectId, Number = H.NextNumber(), Type = "task", Title = "a thing", Description = "",
                StatusId = statusId, Rank = H.NextNumber(), CreatedBy = "test", CreatedAt = Start, UpdatedAt = Start,
            };
            H.Db.Issues.Add(issue);
            await H.Db.SaveChangesAsync();
            return issue;
        }

        public Task JobAsync()
        {
            H.Time.SetUtcNow(Until);
            return H.NewJob().RunAsync(default);
        }

        public Task PressAsync(ChatPress press) => H.NewPressHandler().HandleAsync(Workspace, press, default);

        public Task<List<EfHatchChatMessage>> DirectAsync() =>
            H.Db.ChatMessages.AsNoTracking().Where(m => m.Kind == Direct).OrderBy(m => m.Id).ToListAsync();
    }

    private sealed class Harness
    {
        public HatchContext Db { get; }
        public AppDbContext AppDb { get; } = RosterSeed.NewAppDb();
        public FakeTimeProvider Time { get; } = new(Start);
        public AuthOptions Auth { get; } = new() { Enabled = false };
        public int ProjectId { get; }
        public int Todo { get; }
        public int InProgress { get; }
        public int Done { get; }

        private readonly StubActorDirectory actors = new();
        private readonly Runners runners;
        private readonly Dispatch dispatch;
        private readonly TestClaimsHolder claims = new();
        private int next = 1;

        public Harness()
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            Db = new(options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Start };
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
            Db.AddRange(project, todo, doing, done);
            Db.SaveChanges();

            ProjectId = project.Id;
            Todo = todo.Id;
            InProgress = doing.Id;
            Done = done.Id;

            runners = new Runners(Options.Create(new HatchOptions()), Options.Create(new AuthOptions { Enabled = false }), new StubRevision());
            dispatch = new Dispatch(Db, actors, claims.Claims, Time);
        }

        public int NextNumber() => next++;

        public ChatLinks Links => new(Options.Create(new HatchOptions()));

        public IAuthService NewKeys() => new AuthService(AppDb, Options.Create(Auth), Time, NullLogger<AuthService>.Instance);

        public Waiting NewWaiting()
        {
            var keys = NewKeys();
            var caller = new StubCallerIdentity();
            var backup = new BackupService(
                Options.Create(new HatchOptions()), new ConfigurationBuilder().Build(),
                new AttentionControllerTests.FakeBackupProcess(), new BackupStatus(Time), Time, NullLogger<BackupService>.Instance);
            var sessions = new RunnerSessions(runners);
            var attention = new AttentionRead(
                Db, actors, runners, Time, dispatch, backup, keys, new GooseWatch(Time), Options.Create(new HatchOptions()), caller,
                sessions, Options.Create(Auth));
            var work = new ReadyWork(dispatch, Db, runners, claims.Claims, Time);
            return new Waiting(Db, actors, Time, dispatch, attention, new StuckList(Db, work, Time), caller, keys);
        }

        public AwayReturnReader NewReader() => new(Db, NewWaiting(), NewKeys(), Links);

        public AwayReturnJob NewJob() => new(
            Db, Time, new ChatOutbox(Db, Time), Links, RosterSeed.For(Db, AppDb, Auth.Enabled), NewReader(),
            Options.Create(Auth), NullLogger<AwayReturnJob>.Instance);

        public AwayReturnPressHandler NewPressHandler() => new(
            Db, RosterSeed.For(Db, AppDb, Auth.Enabled), new QuestionAnswers(Db, Time), new ChatOutbox(Db, Time),
            Options.Create(Auth), Time, NullLogger<AwayReturnPressHandler>.Instance);

        private sealed class StubRevision : IHatchRevision
        {
            public string Revision => "dev";
            public int Sequence => 0;
            public DateTimeOffset? BuiltAt => null;
            public bool IsDevelopment => true;
        }

        /// <summary>Boxes <see cref="TestClaims.With"/>'s result so it is built once per harness.</summary>
        private sealed class TestClaimsHolder
        {
            public IssueClaims Claims { get; } = TestClaims.With();
        }
    }
}
