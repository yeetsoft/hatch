using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="WipHoldingCheck"/> - HA-3443. Runners idle while a full WIP
/// limit folds ready work open a finding, and the evidence names what fills
/// the limit that no runner can move. The reconciler itself - when a finding
/// opens, refreshes or closes - is <c>GooseFindingsTests</c>'s.
/// </summary>
public class WipHoldingCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    // ---- When it opens ----

    [Fact]
    public async Task ThreeIdleRunners_WhileAFullSliceFoldsAStory_OpenAFindingAtFifteenMinutes()
    {
        var h = await Harness.NewAsync(limit: 2);
        var holderA = h.Story(h.Doing);
        var holderB = h.Story(h.Doing);
        var folded = h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(14));
        await h.SweepAsync();
        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();

        var finding = await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding");
        Assert.Equal("slice:story,bug", finding.Subject);
        Assert.Equal(
            "3 runners idle for 15 minutes while the WIP section's stories, bugs, and work tickets slice is full (2 of 2)",
            finding.Sentence);

        var evidence = GooseFindingEvidence.Read(finding.Evidence);
        Assert.Equal("2 of 2 stories, bugs, and work tickets", Value(evidence, "limit"));
        Assert.Equal($"1: {h.KeyOf(folded)}", Value(evidence, "folded"));
        foreach (var name in new[] { "alder", "birch", "cedar" })
            Assert.Equal("no claim on record", Value(evidence, name));

        // Both holders are clear rows a runner could take.
        Assert.Equal("2", Value(evidence, "movable by a runner"));
        Assert.Equal("0", Value(evidence, "being worked"));
        Assert.DoesNotContain(evidence, e => e.Label == h.KeyOf(holderA) || e.Label == h.KeyOf(holderB));
    }

    [Fact]
    public async Task TwoIdleRunners_OpenNothing()
    {
        var h = await Harness.NewAsync(limit: 1);
        h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromHours(2));
        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());
    }

    [Fact]
    public async Task ARunnerHoldingAClaim_IsNotIdle_AndItsTicketIsCountedAsBeingWorked()
    {
        var h = await Harness.NewAsync(limit: 1);
        var holder = h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");
        h.Claim(holder, "alder");

        // Two idle, so nothing opens however long it stands.
        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(10));
        h.KeepClaimsLive();
        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(10));
        h.KeepClaimsLive();
        await h.SweepAsync();
        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());

        // A fourth runner makes three idle, and the claimed holder is being worked, not stuck.
        await h.AddRunnersAsync("dogwood");
        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        h.KeepClaimsLive();
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding")).Evidence);
        Assert.Equal("1", Value(evidence, "being worked"));
        Assert.Equal("0", Value(evidence, "movable by a runner"));
        Assert.DoesNotContain(evidence, e => e.Label == "alder");
        Assert.Equal("no claim on record", Value(evidence, "dogwood"));
    }

    [Fact]
    public async Task AnIdleRunnersLastClaim_IsInTheEvidence()
    {
        var h = await Harness.NewAsync(limit: 1);
        var holder = h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");
        h.Claim(holder, "alder");
        h.ReleaseClaim(holder);

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding")).Evidence);
        Assert.Equal($"last held a claim at {Now:O}", Value(evidence, "alder"));
        Assert.Equal("no claim on record", Value(evidence, "birch"));
    }

    // ---- What it says about the holders ----

    [Fact]
    public async Task EachHolderNoRunnerCanMove_IsNamedWithTheDispatchersOwnReason()
    {
        // Held and human work are parked (HA-3445): they leave the load, so they
        // neither fill the limit nor appear among its holders.
        var h = await Harness.NewAsync(limit: 3);
        var held = h.Story(h.Doing, e => e.Held = true);
        var stalled = h.Story(h.Doing);
        var human = h.Story(h.Doing, e => e.HumanWork = true);
        var movable = h.Story(h.Doing);
        var working = h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar", "dogwood");
        h.Claim(working, "dogwood");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));

        // Marked just now: a mark older than the board's resume window is let go, not folded.
        (await h.Db.Issues.SingleAsync(i => i.Id == stalled.Id)).StalledAt = h.Time.GetUtcNow() - TimeSpan.FromMinutes(1);
        (await h.Db.Issues.SingleAsync(i => i.Id == stalled.Id)).StalledWhy = "went quiet";
        await h.Db.SaveChangesAsync();
        h.KeepClaimsLive();
        var board = await h.ReadBoardAsync();
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding")).Evidence);

        // The reason is the row's own sentence, never reworded.
        var stalledRow = board.Rows.Single(r => r.Issue.Id == stalled.Id);
        Assert.False(string.IsNullOrEmpty(stalledRow.Blocked));
        Assert.Equal(stalledRow.Blocked, Value(evidence, h.KeyOf(stalled)));
        Assert.Contains("stall", Value(evidence, h.KeyOf(stalled)), StringComparison.OrdinalIgnoreCase);

        // Parked work holds no slot, so it is not named.
        Assert.DoesNotContain(evidence, e => e.Label == h.KeyOf(held));
        Assert.DoesNotContain(evidence, e => e.Label == h.KeyOf(human));
        Assert.DoesNotContain(evidence, e => e.Label == h.KeyOf(movable));
        Assert.Equal("1", Value(evidence, "movable by a runner"));
        Assert.Equal("1", Value(evidence, "being worked"));
    }

    [Fact]
    public async Task AHolderWithAnUnmetDependency_IsNamedWithItsReason_AndOneWithAHoldingQuestion_IsNotNamed()
    {
        // The section is To Do and In Progress here, so a holder stands in To Do
        // and its move into implementation is where a dependency folds. A question
        // that holds parks its ticket (HA-3445), so the asked ticket fills no slot
        // and is not named; `other` fills the slot it gave back.
        var h = await Harness.NewAsync(limit: 2, section: ["todo", "doing"]);
        var asked = h.Story(h.Todo);
        var waiting = h.Story(h.Todo);
        h.Story(h.Todo);
        var folded = h.Story(h.Backlog);
        h.Db.Comments.Add(new EfHatchComment
        {
            IssueId = asked.Id, Author = "runner", Body = "per-node or global?", Kind = EfHatchComment.Question, CreatedAt = Now,
        });
        h.Db.Dependencies.Add(new EfHatchIssueDependency
        {
            IssueId = waiting.Id, DependsOnId = folded.Id, CreatedBy = "test", CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding")).Evidence);
        Assert.DoesNotContain(evidence, e => e.Label == h.KeyOf(asked));
        Assert.Contains($"{h.KeyOf(folded)} is not done", Value(evidence, h.KeyOf(waiting)));
        Assert.Equal($"1: {h.KeyOf(folded)}", Value(evidence, "folded"));
    }

    [Fact]
    public async Task AHolderNoLiveRunnersQueueOffers_IsNamedWithWhyEachRunnerLacksIt()
    {
        var h = await Harness.NewAsync(limit: 1);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var holder = h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersWithRemotesAsync("https://example.com/o/different", "alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding")).Evidence);
        Assert.StartsWith("no live runner's queue offers it - ", Value(evidence, h.KeyOf(holder)));
        Assert.Equal("0", Value(evidence, "movable by a runner"));
    }

    [Fact]
    public async Task APausedHolder_FreesItsSlot_SoNothingIsFolded()
    {
        var h = await Harness.NewAsync(limit: 1);
        var holder = h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();
        Assert.Single(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding" && f.ClosedAt == null).ToListAsync());

        var row = await h.Db.Issues.SingleAsync(i => i.Id == holder.Id);
        row.Priority = PriorityLevels.Paused;
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding" && f.ClosedAt == null).ToListAsync());
    }

    [Fact]
    public async Task ThePastTwentyStuckTickets_AreCountedNotListed()
    {
        var h = await Harness.NewAsync(limit: 22);
        var held = new List<EfHatchIssue>();
        for (var i = 0; i < 22; i++) held.Add(h.Story(h.Doing));
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));

        // Stalled just now, inside the resume window: a held ticket would be parked and hold no slot.
        var ids = held.Select(i => i.Id).ToList();
        foreach (var row in await h.Db.Issues.Where(i => ids.Contains(i.Id)).ToListAsync())
        {
            row.StalledAt = h.Time.GetUtcNow() - TimeSpan.FromMinutes(1);
            row.StalledWhy = "went quiet";
        }

        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        var evidence = GooseFindingEvidence.Read((await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding")).Evidence);
        Assert.Equal(20, evidence.Count(e => held.Any(i => h.KeyOf(i) == e.Label)));
        Assert.Equal("and 2 more", Value(evidence, "more"));
    }

    // ---- When it closes ----

    [Fact]
    public async Task ARunnerTakingAClaim_ClosesItOnTheNextSweep()
    {
        var h = await Harness.NewAsync(limit: 1);
        var holder = h.Story(h.Doing);
        var folded = h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();
        Assert.Single(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding" && f.ClosedAt == null).ToListAsync());

        h.Claim(folded, "alder");
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding" && f.ClosedAt == null).ToListAsync());
        Assert.NotNull(holder);
    }

    [Fact]
    public async Task TheSliceGainingRoom_ClosesItOnTheNextSweep()
    {
        var h = await Harness.NewAsync(limit: 1);
        h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();
        Assert.Single(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding" && f.ClosedAt == null).ToListAsync());

        (await h.Db.WipLimits.SingleAsync()).Limit = 2;
        await h.Db.SaveChangesAsync();
        await h.SweepAsync();

        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding" && f.ClosedAt == null).ToListAsync());
    }

    [Fact]
    public async Task AClaimTakenAndReleasedBetweenSweeps_RestartsTheClock()
    {
        var h = await Harness.NewAsync(limit: 1);
        var holder = h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(10));

        h.Claim(holder, "alder");
        h.ReleaseClaim(holder);

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.SweepAsync();

        // Twenty minutes since the first sighting, but only ten since the claim.
        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.SweepAsync();
        Assert.Single(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());
    }

    // ---- An epic's own limit ----

    [Fact]
    public async Task AnEpicsOwnLimit_IsReportedApartFromTheSlice()
    {
        var h = await Harness.NewAsync(limit: 10);
        var epic = h.Issue("epic", h.Doing, e => e.WipLimit = 1);
        var holder = h.Story(h.Doing, parent: epic);
        h.Story(h.Todo, parent: epic);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();

        var finding = await h.Db.GooseFindings.SingleAsync(f => f.Check == "wip-holding");
        Assert.Equal($"epic:{h.KeyOf(epic)}", finding.Subject);
        Assert.Equal(
            $"3 runners idle for 15 minutes while {h.KeyOf(epic)}'s own limit is full (1 of 1)", finding.Sentence);
        Assert.Equal(
            $"{h.KeyOf(epic)}'s own limit: 1 of 1 of its stories, bugs, and work tickets",
            Value(GooseFindingEvidence.Read(finding.Evidence), "limit"));
        Assert.NotNull(holder);
    }

    [Fact]
    public async Task ABothLimitsFull_OpensOneFindingForEach()
    {
        var h = await Harness.NewAsync(limit: 1);
        var epic = h.Issue("epic", h.Doing, e => e.WipLimit = 1);
        h.Story(h.Doing, parent: epic);
        h.Story(h.Todo, parent: epic);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.SweepAsync();

        var subjects = (await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync())
            .Select(f => f.Subject).Order().ToList();
        Assert.Equal(["epic:" + h.KeyOf(epic), "slice:story,bug"], subjects);
    }

    // ---- The settings ----

    [Theory]
    [InlineData(0, 15)]
    [InlineData(3, 0)]
    public async Task EitherSettingAtZero_TurnsItOff(int runners, int minutes)
    {
        var h = await Harness.NewAsync(limit: 1);
        h.Goose.GooseWipIdleRunners = runners;
        h.Goose.GooseWipIdleMinutes = minutes;
        h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromHours(2));
        var entry = await h.SweepAsync();

        Assert.Equal("turned off", entry.Looked);
        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());
    }

    [Fact]
    public async Task ANegativeSetting_FallsBackToTheDefault()
    {
        var h = await Harness.NewAsync(limit: 1);
        h.Goose.GooseWipIdleRunners = -1;
        h.Goose.GooseWipIdleMinutes = -5;
        h.Story(h.Doing);
        h.Story(h.Todo);
        await h.AddRunnersAsync("alder", "birch", "cedar");

        await h.SweepAsync();
        h.Time.Advance(TimeSpan.FromMinutes(14));
        await h.SweepAsync();
        Assert.Empty(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepAsync();
        Assert.Single(await h.Db.GooseFindings.Where(f => f.Check == "wip-holding").ToListAsync());
    }

    private static string Value(IReadOnlyList<GooseFindingEvidence> evidence, string label) =>
        evidence.Single(e => e.Label == label).Value;

    private sealed class Harness
    {
        public HatchContext Db { get; } = new(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        public FakeTimeProvider Time { get; } = new(Now);

        public HatchOptions Goose { get; } = new();

        public EfHatchStatus Backlog { get; private set; } = null!;
        public EfHatchStatus Todo { get; private set; } = null!;
        public EfHatchStatus Doing { get; private set; } = null!;
        public EfHatchStatus Review { get; private set; } = null!;

        private int projectId;
        private int nextNumber = 1;
        private readonly StubActorDirectory actors = new();
        private readonly IssueClaims claims = TestClaims.With();
        private Dispatch dispatch = null!;
        private Runners runners = null!;
        private readonly Dictionary<long, string> keys = [];

        public static async Task<Harness> NewAsync(int limit, string[]? section = null)
        {
            var h = new Harness();
            await h.SeedAsync(limit, section ?? ["doing", "review"]);
            return h;
        }

        private async Task SeedAsync(int limit, string[] section)
        {
            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
            Db.Projects.Add(project);
            Backlog = new EfHatchStatus { Name = "backlog", SortOrder = 10 };
            Todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            Doing = new EfHatchStatus { Name = "in progress", SortOrder = 30, IsImplementation = true };
            Review = new EfHatchStatus { Name = "review", SortOrder = 35 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
            Db.AddRange(Backlog, Todo, Doing, Review, done);
            await Db.SaveChangesAsync();
            projectId = project.Id;

            var inside = new Dictionary<string, EfHatchStatus> { ["todo"] = Todo, ["doing"] = Doing, ["review"] = Review };
            foreach (var name in section) inside[name].IsWip = true;

            Db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = limit });
            Db.AddRange(Playbook(Backlog.Id, Todo.Id), Playbook(Todo.Id, Doing.Id), Playbook(Doing.Id, Review.Id));
            await Db.SaveChangesAsync();

            dispatch = new Dispatch(Db, actors, claims, Time);
            runners = new Runners(
                Options.Create(new HatchOptions { RunnerGoneAfterSeconds = 3600 }),
                Options.Create(new AuthOptions { Enabled = false }), new StubRevision());
        }

        private static EfHatchPlaybook Playbook(int from, int to) => new()
        {
            FromStatusId = from, ToStatusId = to, Types = "", Shape = "any", Prompt = "do the thing", Model = "sonnet",
            Effort = "high", CreatedAt = Now, UpdatedAt = Now,
        };

        public EfHatchIssue Story(EfHatchStatus status, Action<EfHatchIssue>? set = null, EfHatchIssue? parent = null) =>
            Issue("story", status, set, parent);

        public EfHatchIssue Issue(string type, EfHatchStatus status, Action<EfHatchIssue>? set = null, EfHatchIssue? parent = null)
        {
            var number = nextNumber++;
            var issue = new EfHatchIssue
            {
                ProjectId = projectId, Number = number, Type = type, Title = "a thing", Description = "",
                StatusId = status.Id, Rank = number, ParentId = parent?.Id, CreatedBy = "test",
                CreatedAt = Now, UpdatedAt = Now,
            };
            set?.Invoke(issue);
            Db.Issues.Add(issue);
            Db.SaveChanges();
            keys[issue.Id] = IssueKey.Format("AER", number);
            return issue;
        }

        public string KeyOf(EfHatchIssue issue) => keys[issue.Id];

        public async Task AddRunnersAsync(params string[] names) => await AddRunnersAsync(names, null);

        public async Task AddRunnersWithRemotesAsync(string remotes, params string[] names) =>
            await AddRunnersAsync(names, remotes);

        private async Task AddRunnersAsync(string[] names, string? remotes)
        {
            foreach (var name in names)
            {
                var existing = await Db.LegacyRunners.FirstOrDefaultAsync(r => r.Name == name);
                if (existing is not null)
                {
                    existing.LastSeenAt = Time.GetUtcNow();
                    continue;
                }

                Db.LegacyRunners.Add(new EfHatchRunner
                {
                    Name = name, Kind = EfHatchRunner.LoopKind, State = EfHatchRunner.Running,
                    FirstSeenAt = Time.GetUtcNow(), LastSeenAt = Time.GetUtcNow(), Remotes = remotes, Standing = remotes is null,
                });
            }

            await Db.SaveChangesAsync();
        }

        public async Task BindRepositoryAsync(string remote)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.ProjectRepositories.Add(new EfHatchProjectRepository
            {
                ProjectId = projectId, Remote = remote, Canonical = canonical!, SortOrder = 0, CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public void Claim(EfHatchIssue issue, string runner, string where = "host:/one")
        {
            var row = Db.Issues.Single(i => i.Id == issue.Id);
            var now = Time.GetUtcNow();
            row.ClaimToken = Guid.NewGuid();
            row.ClaimedBy = runner;
            row.ClaimRunner = where;
            row.ClaimedAt = now;
            row.ClaimHeartbeatAt = now;
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = runner, Kind = EfHatchIssueEvent.ClaimTaken, At = now,
            });
            Db.SaveChanges();
        }

        /// <summary>A heartbeat and a line of chatter on every claim, as a session working them would send, so time advancing does not lapse them.</summary>
        public void KeepClaimsLive()
        {
            foreach (var row in Db.Issues.Where(i => i.ClaimToken != null))
            {
                row.ClaimHeartbeatAt = Time.GetUtcNow();
                row.ClaimChatterAt = Time.GetUtcNow();
            }

            Db.SaveChanges();
        }

        public void ReleaseClaim(EfHatchIssue issue)
        {
            var row = Db.Issues.Single(i => i.Id == issue.Id);
            var runner = row.ClaimedBy!;
            row.ClaimToken = null;
            row.ClaimedBy = null;
            row.ClaimRunner = null;
            Db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = issue.Id, Actor = runner, Kind = EfHatchIssueEvent.ClaimReleased, At = Time.GetUtcNow(),
            });
            Db.SaveChanges();
        }

        /// <summary>The board's own scan, for the sentence a row is folded with.</summary>
        public async Task<Scan> ReadBoardAsync() =>
            (await new ReadyWork(dispatch, Db, runners, claims, Time).ReadAsync(CancellationToken.None)).Board!;

        /// <summary>
        /// One sweep: a fresh <see cref="ReadyWork"/> and a fresh check, the way a
        /// new job scope would resolve them.
        /// </summary>
        public async Task<GooseEntry> SweepAsync()
        {
            var work = new ReadyWork(dispatch, Db, runners, claims, Time);
            var check = new WipHoldingCheck(Db, work, Options.Create(Goose), Time);

            var result = await check.RunAsync(CancellationToken.None);
            await Db.SaveChangesAsync();

            return new GooseEntry(check.Name, result.Looked, result.Concluded, false, null);
        }
    }

    private sealed class StubRevision : IHatchRevision
    {
        public string Revision => "dev";
        public int Sequence => 0;
        public DateTimeOffset? BuiltAt => null;
        public bool IsDevelopment => true;
    }
}
