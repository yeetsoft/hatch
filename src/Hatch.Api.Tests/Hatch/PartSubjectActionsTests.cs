using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The three kinds whose subject is not a ticket, in memory: each is proposed and changes nothing, is pressed by a
/// person and makes the change in that person's name (and the project's is put back by an undo), and is refused to a
/// person without the right with the proposal still open. What every kind shares is <see cref="PartProposalsTests"/>'s.
/// </summary>
public class PartSubjectActionsTests
{
    private const string Project = SetProjectPriority.Name;
    private const string Runner = LiftRunnerPause.Name;
    private const string Bug = FileBug.Name;

    private const string Pause = """{"level":"paused"}""";
    private const string Lift = """{"level":"normal"}""";

    // ---- set-project-priority ----

    [Fact]
    public async Task AProjectPause_IsProposed_ChangingNothing_AndAnOwnersPressPausesItInTheirName()
    {
        var w = await World.NewAsync();

        Assert.Null(await w.PlanAsync(Project, "project:AER", Pause));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Open, null, "project:AER", 0L), (row.State, row.IssueId, row.Subject, row.StatusIdAtProposal));
        var untouched = await w.ProjectAsync();
        Assert.Equal((ProjectPriorities.Normal, null, null), (untouched.Priority, untouched.PriorityBy, untouched.PriorityAt));
        Assert.Empty(await w.Db.ProjectEvents.ToListAsync());

        // A route lists it with no ticket, and says what it would do.
        var listed = Assert.Single(await w.ListAsync());
        Assert.Equal((null, "Set the project's level", "Pause project AER, \"Aer\""), (listed.Ticket, listed.Words, listed.Sentence));

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal((PartPressCase.Done, null), (pressed.Case, pressed.Why));
        var paused = await w.ProjectAsync();
        Assert.Equal((ProjectPriorities.Paused, "Ann", World.Now), (paused.Priority, paused.PriorityBy, paused.PriorityAt));
        var changed = Assert.Single(await w.Db.ProjectEvents.ToListAsync());
        Assert.Equal(("Ann", EfHatchProjectEvent.PriorityChanged), (changed.Actor, changed.Kind));
        var ended = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Pressed, "Ann", w.Ann.Id), (ended.State, ended.EndedBy, ended.ActedForId));
    }

    [Fact]
    public async Task AProjectPause_TheOwnersLevelLetsThePartDoAlone_AndAnUndoPutsBackWhoSetItAndWhen()
    {
        var w = await World.NewAsync();
        await w.SetProjectAsync(ProjectPriorities.Low, by: "Sam", at: World.Now.AddDays(-3));
        await w.SetLevelAsync(Project, EfHatchPartLevel.DoAndReport, w.Ann);

        Assert.Null(await w.PlanAsync(Project, "project:AER", Pause));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.DoneAlone, w.Ann.Id), (row.State, row.ActedForId));
        var paused = await w.ProjectAsync();
        Assert.Equal((ProjectPriorities.Paused, PartActions.ActorFor("Ann")), (paused.Priority, paused.PriorityBy));

        var undone = await w.Proposals.UndoAsync(row.Id, w.Ann.Id, "Ann", default);

        Assert.Equal(PartPressCase.Done, undone.Case);
        var back = await w.ProjectAsync();
        Assert.Equal((ProjectPriorities.Low, "Sam", World.Now.AddDays(-3)), (back.Priority, back.PriorityBy, back.PriorityAt));
        var events = await w.Db.ProjectEvents.OrderBy(e => e.Id).ToListAsync();
        Assert.Equal([PartActions.ActorFor("Ann"), "Ann"], events.Select(e => e.Actor));
        Assert.Equal(EfHatchPartProposal.Undone, (await w.RowsAsync()).Single().State);
    }

    [Fact]
    public async Task ALiftOnAProject_IsProposedOnlyWhereItIsPaused_AndPutsItAtNormal()
    {
        var w = await World.NewAsync();

        Assert.Contains("it already is as asked", await w.PlanAsync(Project, "project:AER", Lift));
        await w.SetProjectAsync(ProjectPriorities.Expedited);
        Assert.Contains("it is not paused", await w.PlanAsync(Project, "project:AER", Lift));
        Assert.Empty(await w.RowsAsync());

        await w.SetProjectAsync(ProjectPriorities.Paused);
        Assert.Null(await w.PlanAsync(Project, "project:AER", Lift));
        var row = Assert.Single(await w.RowsAsync());

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, pressed.Case);
        Assert.Equal(ProjectPriorities.Normal, (await w.ProjectAsync()).Priority);
    }

    [Fact]
    public async Task APersonWhoOwnsNothing_MayNotSetAProjectsLevel_AndItStaysOpen()
    {
        var w = await World.NewAsync();
        await w.PlanAsync(Project, "project:AER", Pause);
        var id = (await w.RowsAsync()).Single().Id;

        // A user and an admin who are not owners, and a person not yet let in.
        foreach (var person in new[] { w.Ula, w.Admin, w.Pat })
        {
            var pressed = await w.Proposals.PressAsync(id, person.Id, person.Name, PartProposals.Do, default);

            Assert.Equal(PartPressCase.NotAllowed, pressed.Case);
        }

        Assert.Equal(EfHatchPartProposal.Open, (await w.RowsAsync()).Single().State);
        Assert.Equal(ProjectPriorities.Normal, (await w.ProjectAsync()).Priority);
        Assert.Empty(await w.Db.ProjectEvents.ToListAsync());
    }

    [Fact]
    public async Task AProjectThatIsNotThere_OrAKeyOfTheWrongForm_IsNotProposed()
    {
        var w = await World.NewAsync();

        Assert.Contains("there is no such project", await w.PlanAsync(Project, "project:NOPE", Pause));
        Assert.Empty(await w.RowsAsync());

        // A wrong form refuses the answer whole, before anything is planned.
        foreach (var subject in new[] { "AER", "AER-1", "project:", "project:aer", "finding:1", "runner:a:1" })
        {
            var (answer, refusal) = PartAnswer.Parse(PartAnswerOf(Project, subject, Pause));
            Assert.Null(answer);
            Assert.Contains("propose.ticket:", refusal);
        }
    }

    // ---- lift-runner-pause ----

    [Fact]
    public async Task APauseOnARunner_IsProposed_ChangingNothing_AndTheOwnersPressLiftsIt()
    {
        var w = await World.NewAsync(wallOn: true);
        var session = await w.PausedSessionAsync("runner-a", owner: w.Ann);
        var subject = PartSubjects.OfRunner("runner-a", session.Id);

        Assert.Null(await w.PlanAsync(Runner, subject, "{}"));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Open, null, subject, 0L), (row.State, row.IssueId, row.Subject, row.StatusIdAtProposal));
        Assert.Null(row.ForPersonId);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await w.SessionAsync(session.Id)).AgentDownKind);
        var listed = Assert.Single(await w.ListAsync());
        Assert.Equal((null, "Lift the board's pause on runner-a, session " + session.Id), (listed.Ticket, listed.Sentence));
        Assert.Contains("already proposed", await w.PlanAsync(Runner, subject, "{}"));

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal((PartPressCase.Done, null), (pressed.Case, pressed.Why));
        var lifted = await w.SessionAsync(session.Id);
        Assert.Equal((null, null, null, 0), (lifted.AgentDownUntil, lifted.AgentDownKind, lifted.AgentDownLine, lifted.PauseStreak));
        var ended = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Pressed, "Ann", w.Ann.Id), (ended.State, ended.EndedBy, ended.ActedForId));
    }

    [Fact]
    public async Task AnAdmin_MayLiftAnotherPersonsRunnersPause_ButAUserWhoDoesNotOwnItMayNot()
    {
        var w = await World.NewAsync(wallOn: true);
        var session = await w.PausedSessionAsync("runner-a", owner: w.Ann);
        await w.PlanAsync(Runner, PartSubjects.OfRunner("runner-a", session.Id), "{}");
        var id = (await w.RowsAsync()).Single().Id;

        foreach (var person in new[] { w.Ula, w.Pat })
        {
            Assert.Equal(PartPressCase.NotAllowed, (await w.Proposals.PressAsync(id, person.Id, person.Name, PartProposals.Do, default)).Case);
        }

        Assert.Equal(EfHatchPartProposal.Open, (await w.RowsAsync()).Single().State);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, (await w.SessionAsync(session.Id)).AgentDownKind);

        var pressed = await w.Proposals.PressAsync(id, w.Admin.Id, "Ada", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, pressed.Case);
        Assert.Null((await w.SessionAsync(session.Id)).AgentDownUntil);
    }

    [Fact]
    public async Task OnlyAPauseTheBoardSetAndThatIsInForce_IsProposed_AndThereIsNoUndoNorLevelAboveProposeForIt()
    {
        var w = await World.NewAsync(wallOn: true);
        var session = await w.PausedSessionAsync("runner-a", owner: w.Ann);
        var own = await w.PausedSessionAsync("runner-a", owner: null, kind: RunnerAgentDownKinds.NotStarting);
        var over = await w.PausedSessionAsync("runner-a", owner: null, until: World.Now.AddMinutes(-1));

        Assert.Contains("it already is as asked", await w.PlanAsync(Runner, PartSubjects.OfRunner("runner-a", own.Id), "{}"));
        Assert.Contains("it already is as asked", await w.PlanAsync(Runner, PartSubjects.OfRunner("runner-a", over.Id), "{}"));
        Assert.Contains("there is no such runner session", await w.PlanAsync(Runner, PartSubjects.OfRunner("runner-b", session.Id), "{}"));
        Assert.Contains("there is no such runner session", await w.PlanAsync(Runner, PartSubjects.OfRunner("runner-a", 9999), "{}"));
        Assert.Empty(await w.RowsAsync());

        var action = PartActions.Find(Runner)!;
        Assert.False(action.Undoable);
        Assert.Contains("has no undo", PartActions.LevelRefusal(action, EfHatchPartLevel.Do));
        Assert.Null(PartActions.LevelRefusal(action, EfHatchPartLevel.Propose));

        // A runner's name may hold a colon: the session is what follows the last one.
        Assert.True(PartSubjects.TryRunner("runner:a:b:12", out var name, out var id));
        Assert.Equal(("a:b", 12), (name, id));
    }

    [Fact]
    public async Task APauseThatEndedBeforeThePress_IsStale_AndNothingIsLifted()
    {
        var w = await World.NewAsync(wallOn: true);
        var session = await w.PausedSessionAsync("runner-a", owner: w.Ann);
        await w.PlanAsync(Runner, PartSubjects.OfRunner("runner-a", session.Id), "{}");
        var id = (await w.RowsAsync()).Single().Id;
        w.Time.Advance(TimeSpan.FromMinutes(31));

        var pressed = await w.Proposals.PressAsync(id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Stale, pressed.Case);
        Assert.Equal(EfHatchPartProposal.Stale, (await w.RowsAsync()).Single().State);
    }

    // ---- file-bug ----

    [Fact]
    public async Task ABugForAFinding_IsProposed_ChangingNothing_AndAPersonsPressFilesItInTheirName()
    {
        var w = await World.NewAsync();
        var finding = await w.FindingAsync(project: true);

        Assert.Null(await w.PlanAsync(Bug, PartSubjects.OfFinding(finding.Id), "{}"));

        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Open, null, 0L), (row.State, row.IssueId, row.StatusIdAtProposal));
        Assert.Equal($"finding:{finding.Id}", row.Subject);
        Assert.Equal(w.Ann.Id, row.ForPersonId);
        Assert.Empty(await w.Db.Issues.Where(i => i.Type == "bug").ToListAsync());
        Assert.Null((await w.FindingOfAsync(finding.Id)).BugIssueId);
        var listed = Assert.Single(await w.ListAsync());
        Assert.Equal((null, "File a bug for \"Merge train standing behind AER-9\" in AER"), (listed.Ticket, listed.Sentence));

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ula.Id, "Ula", PartProposals.Do, default);

        Assert.Equal((PartPressCase.Done, null), (pressed.Case, pressed.Why));
        var bug = Assert.Single(await w.Db.Issues.Where(i => i.Type == "bug").ToListAsync());
        Assert.Equal(("Ula", "Merge train standing behind AER-9", PriorityLevels.Expedited), (bug.CreatedBy, bug.Title, bug.Priority));
        Assert.Equal(bug.Id, (await w.FindingOfAsync(finding.Id)).BugIssueId);
        var ended = Assert.Single(await w.RowsAsync());
        Assert.Equal((EfHatchPartProposal.Pressed, "Ula", w.Ula.Id), (ended.State, ended.EndedBy, ended.ActedForId));
    }

    [Fact]
    public async Task ASecondPressOfABug_FilesNothingMore()
    {
        var w = await World.NewAsync();
        var finding = await w.FindingAsync(project: true);
        await w.PlanAsync(Bug, PartSubjects.OfFinding(finding.Id), "{}");
        var id = (await w.RowsAsync()).Single().Id;

        var first = await w.Proposals.PressAsync(id, w.Ann.Id, "Ann", PartProposals.Do, default);
        var second = await w.Proposals.PressAsync(id, w.Ula.Id, "Ula", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, first.Case);
        Assert.Equal(PartPressCase.NotOpen, second.Case);
        Assert.Equal(1, await w.Db.Issues.CountAsync(i => i.Type == "bug"));

        // Even a row that is somehow open again finds the bug there, and ends as stale without filing another.
        await w.ReopenAsync(id);
        var again = await w.Proposals.PressAsync(id, w.Ula.Id, "Ula", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Stale, again.Case);
        Assert.Equal(1, await w.Db.Issues.CountAsync(i => i.Type == "bug"));
    }

    [Fact]
    public async Task AFindingWithABug_IsNotProposed_AndOneThatIsGoneIsNotFound()
    {
        var w = await World.NewAsync();
        var filed = await w.FindingAsync(project: true);
        var issue = await w.AnyIssueAsync();
        filed.BugIssueId = issue.Id;
        await w.Db.SaveChangesAsync();

        Assert.Contains("it already is as asked", await w.PlanAsync(Bug, PartSubjects.OfFinding(filed.Id), "{}"));
        Assert.Contains("there is no such finding", await w.PlanAsync(Bug, "finding:9999", "{}"));
        Assert.Empty(await w.RowsAsync());
    }

    [Fact]
    public async Task AFindingWithNoProject_IsProposedOnlyWithTheProjectItIsFiledIn()
    {
        var w = await World.NewAsync();
        var finding = await w.FindingAsync(project: false);
        var subject = PartSubjects.OfFinding(finding.Id);

        Assert.Contains("names no project", await w.PlanAsync(Bug, subject, "{}"));
        Assert.Contains("is not a project", await w.PlanAsync(Bug, subject, """{"projectKey":"NOPE"}"""));
        Assert.Empty(await w.RowsAsync());

        Assert.Null(await w.PlanAsync(Bug, subject, """{"projectKey":"AER"}"""));
        var row = Assert.Single(await w.RowsAsync());
        Assert.Equal("""{"projectKey":"AER"}""", row.Args);

        var pressed = await w.Proposals.PressAsync(row.Id, w.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, pressed.Case);
        var bug = Assert.Single(await w.Db.Issues.Where(i => i.Type == "bug").Include(i => i.Project).ToListAsync());
        Assert.Equal("AER", bug.Project!.Key);
    }

    [Fact]
    public async Task AFindingThatNamesItsProject_TakesNoOtherInWith()
    {
        var w = await World.NewAsync();
        var finding = await w.FindingAsync(project: true);

        Assert.Contains("leave with out", await w.PlanAsync(Bug, PartSubjects.OfFinding(finding.Id), """{"projectKey":"OTH"}"""));
        Assert.Empty(await w.RowsAsync());

        var (answer, refusal) = PartAnswer.Parse(PartAnswerOf(Bug, PartSubjects.OfFinding(finding.Id), """{"projectKey":"not a key"}"""));
        Assert.Null(answer);
        Assert.Contains("propose.with:", refusal);
    }

    [Fact]
    public async Task APersonWithoutTheRight_MayNotFileABug_AndItStaysOpen()
    {
        var w = await World.NewAsync(wallOn: true);
        var finding = await w.FindingAsync(project: true);
        await w.PlanAsync(Bug, PartSubjects.OfFinding(finding.Id), "{}");
        var id = (await w.RowsAsync()).Single().Id;

        // Pat is not let in; Ula is a user whose scope has no projects, so the finding is hidden from them.
        foreach (var person in new[] { w.Pat, w.Ula })
        {
            var pressed = await w.Proposals.PressAsync(id, person.Id, person.Name, PartProposals.Do, default);

            Assert.Equal(PartPressCase.NotAllowed, pressed.Case);
        }

        Assert.Equal(EfHatchPartProposal.Open, (await w.RowsAsync()).Single().State);
        Assert.Empty(await w.Db.Issues.Where(i => i.Type == "bug").ToListAsync());
        Assert.Null((await w.FindingOfAsync(finding.Id)).BugIssueId);
    }

    [Fact]
    public async Task AFindingWithNoProject_IsHiddenFromAPersonWhoseScopeIsNarrow()
    {
        var w = await World.NewAsync(wallOn: true);
        var finding = await w.FindingAsync(project: false);
        await w.PlanAsync(Bug, PartSubjects.OfFinding(finding.Id), """{"projectKey":"AER"}""");
        var id = (await w.RowsAsync()).Single().Id;

        var narrow = await w.Proposals.PressAsync(id, w.Ula.Id, "Ula", PartProposals.Do, default);

        Assert.Equal(PartPressCase.NotAllowed, narrow.Case);
        Assert.Empty(await w.Db.Issues.Where(i => i.Type == "bug").ToListAsync());
    }

    // ---- what a pass reads ----

    [Fact]
    public void EachKindShowsTheFormOfItsSubject_ToThePass()
    {
        var purpose = PartTexts.Purpose;

        Assert.Contains("\"ticket\": project:KEY", purpose);
        Assert.Contains("\"ticket\": runner:NAME:SESSIONID", purpose);
        Assert.Contains("\"ticket\": finding:ID", purpose);
        Assert.Contains("\"with\": {\"level\":\"paused|normal\"}", purpose);
        Assert.Contains("\"ticket\": a ticket key such as AER-1", purpose);
    }

    // ---- the world ----

    private static string PartAnswerOf(string kind, string ticket, string with) =>
        $$"""{"notebook":[],"say":[],"propose":[{"kind":"{{kind}}","ticket":"{{ticket}}","reason":"because","with":{{with}}}],"read":[]}""";

    /// <summary>
    /// A board with a project, its owner Ann, Ula who is a user, an admin Ada who owns nothing and Pat, not let in, over
    /// the proposals with what the three kinds need. With the wall on, Ann and Ada's scope is everything and Ula's is nothing.
    /// </summary>
    private sealed class World
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        private int number;

        private World(HatchContext db, AppDbContext appDb, bool wallOn)
        {
            (Db, AppDb) = (db, appDb);
            var actors = new StubActorDirectory();
            var auth = Options.Create(new AuthOptions { Enabled = wallOn });
            var runners = new Runners(Options.Create(new HatchOptions()), auth, new StubRevision());
            Proposals = new PartProposals(
                db, Chat.RosterSeed.For(db, appDb, wallOn), auth, Time, PartTestWorld.Moves(db, Time), actors,
                keys: new AuthService(appDb, auth, Time, NullLogger<AuthService>.Instance), stateLog: new RunnerStateLog(runners),
                filer: new FindingBugFiler(db, new RankService(db), actors, TestClaims.With(), Time, Options.Create(new HatchOptions())));
        }

        public HatchContext Db { get; }
        public AppDbContext AppDb { get; }
        public PartProposals Proposals { get; }
        public FakeTimeProvider Time { get; } = new(Now);
        public EfPerson Ann { get; } = Person("Ann", PersonRole.User);
        public EfPerson Ula { get; } = Person("Ula", PersonRole.User);
        public EfPerson Admin { get; } = Person("Ada", PersonRole.Admin);
        public EfPerson Pat { get; } = Person("Pat", PersonRole.Pending);
        public EfHatchProject AerProject { get; } = new() { Key = "AER", Name = "Aer", CreatedAt = Now };

        public static async Task<World> NewAsync(bool wallOn = false)
        {
            var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var world = new World(db, Chat.RosterSeed.NewAppDb(), wallOn);
            world.AppDb.People.AddRange(world.Ann, world.Ula, world.Admin, world.Pat);
            await world.AppDb.SaveChangesAsync();

            db.AddRange(world.AerProject, new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now }, new EfHatchStatus { Name = "to do", SortOrder = 20 });
            await db.SaveChangesAsync();
            db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = world.AerProject.Id, PersonId = world.Ann.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now,
            });
            if (wallOn)
            {
                db.PersonScopes.AddRange(
                    new EfHatchPersonScope { PersonId = world.Ann.Id, Mode = PersonScopeMode.All, UpdatedBy = "test", UpdatedAt = Now },
                    new EfHatchPersonScope { PersonId = world.Admin.Id, Mode = PersonScopeMode.All, UpdatedBy = "test", UpdatedAt = Now },
                    new EfHatchPersonScope { PersonId = world.Ula.Id, Mode = PersonScopeMode.None, UpdatedBy = "test", UpdatedAt = Now });
            }

            await db.SaveChangesAsync();
            return world;
        }

        private static EfPerson Person(string name, PersonRole role) => new() { Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

        public Task<EfHatchProject> ProjectAsync() => Db.Projects.AsNoTracking().SingleAsync(p => p.Key == "AER");

        public async Task SetProjectAsync(string level, string? by = null, DateTimeOffset? at = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Key == "AER");
            (project.Priority, project.PriorityBy, project.PriorityAt) = (level, by, at);
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchRunnerSession> PausedSessionAsync(
            string runner, EfPerson? owner, string kind = RunnerAgentDownKinds.BoardPaused, DateTimeOffset? until = null)
        {
            var key = AppDb.ApiKeys.FirstOrDefault(k => k.Name == runner);
            if (key is null)
            {
                key = new EfApiKey
                {
                    Id = Guid.NewGuid(), Name = runner, Prefix = "hatch_ak_000", Hash = new byte[32], CreatedAt = Now, OwnerPersonId = owner?.Id,
                };
                AppDb.ApiKeys.Add(key);
                await AppDb.SaveChangesAsync();
            }

            var session = new EfHatchRunnerSession
            {
                ApiKeyId = key.Id, Kind = "loop", Where = $"here:/{++number}", State = EfHatchRunner.Running, StartedAt = Now, LastSeenAt = Now,
                AgentDownUntil = until ?? Now.AddMinutes(30), AgentDownKind = kind, AgentDownLine = "3 sessions in a row ended in error", PauseStreak = 2,
            };
            Db.RunnerSessions.Add(session);
            await Db.SaveChangesAsync();
            return session;
        }

        public Task<EfHatchRunnerSession> SessionAsync(int id) => Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == id);

        public async Task<EfHatchGooseFinding> FindingAsync(bool project)
        {
            var finding = new EfHatchGooseFinding
            {
                Check = "train-ready", Subject = "AER", Token = "AER-9", ProjectId = project ? AerProject.Id : null,
                BeganAt = Now.AddHours(-2), OpenedAt = Now.AddHours(-1), Sentence = "A head has stood ready for an hour",
            };
            Db.GooseFindings.Add(finding);
            await Db.SaveChangesAsync();
            return finding;
        }

        public Task<EfHatchGooseFinding> FindingOfAsync(long id) => Db.GooseFindings.AsNoTracking().SingleAsync(f => f.Id == id);

        public async Task<EfHatchIssue> AnyIssueAsync()
        {
            var issue = new EfHatchIssue
            {
                ProjectId = AerProject.Id, Number = 500, Type = "task", Title = "a ticket", Description = "",
                StatusId = (await Db.Statuses.FirstAsync()).Id, Rank = 1, CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task ReopenAsync(long proposalId)
        {
            var row = await Db.PartProposals.IgnoreQueryFilters().SingleAsync(p => p.Id == proposalId);
            (row.State, row.EndedAt, row.EndedBy) = (EfHatchPartProposal.Open, null, null);
            await Db.SaveChangesAsync();
        }

        public Task<string?> PlanAsync(string kind, string subject, string with)
        {
            var (answer, refusal) = PartAnswer.Parse(PartAnswerOf(kind, subject, with));
            Assert.Null(refusal);
            return Proposals.PlanAsync(7, answer!.Propose, Time.GetUtcNow(), default);
        }

        /// <summary>The kind's level, set by <paramref name="by"/>, who must be allowed to do it for the part to act alone.</summary>
        public async Task SetLevelAsync(string kind, string level, EfPerson by)
        {
            Db.PartLevels.Add(new EfHatchPartLevel { Kind = kind, Level = level, SetBy = by.Name, SetById = by.Id, SetAt = Now });
            await Db.SaveChangesAsync();
        }

        public Task<List<EfHatchPartProposal>> RowsAsync() => Db.PartProposals.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.Id).ToListAsync();

        /// <summary>The open proposals as the route lists them, for the person who asks: a caller whose scope is everything.</summary>
        public async Task<IReadOnlyList<PartProposalDto>> ListAsync()
        {
            var route = new PartProposalsController(Db, new StubCallerIdentity { Person = Ann }, Proposals);
            return Assert.IsAssignableFrom<IReadOnlyList<PartProposalDto>>(
                Assert.IsType<OkObjectResult>((await route.List(null, default)).Result).Value);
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
