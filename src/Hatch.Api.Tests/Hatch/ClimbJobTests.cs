using Hatch.Api.Ef;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ClimbJob"/> against a board: what one firing writes, and that a second writes it no twice. The
/// rule itself is <see cref="ClimbVerdictTests"/>'s and the words <see cref="ClimbSpecificationTests"/>'.
/// </summary>
public class ClimbJobTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Clock { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required int ProjectId { get; init; }
        public required int Todo { get; init; }
        public required Guid PersonId { get; init; }
        public required AppDbContext AppDb { get; init; }
        public bool AnyPerson { get; set; }

        public Task RunAsync() => new ClimbJob(
            Db, new Dispatch(Db, Actors, TestClaims.With(), Clock), TestClaims.With(), Actors, new RankService(Db), Clock,
            RosterSeed.For(Db, AppDb, anyPerson: AnyPerson),
            NullLogger<ClimbJob>.Instance).RunAsync(CancellationToken.None);

        /// <summary>An area with a goal and an open climb on it.</summary>
        public async Task<long> AreaAsync(string name, int goal, bool keyRaised = false, string? summary = null, Guid? raisedBy = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = ProjectId, Position = await Db.Areas.CountAsync() + 1, Name = name, Summary = summary, GoalLevel = goal,
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Areas.Add(area);
            await Db.SaveChangesAsync();
            Db.AreaClimbs.Add(new EfHatchAreaClimb
            {
                Id = Guid.CreateVersion7(), ProjectId = ProjectId, AreaId = area.Id,
                RaisedBy = keyRaised ? null : raisedBy ?? PersonId, RaisedByName = "a person", StartedAt = Start,
            });
            await Db.SaveChangesAsync();
            return area.Id;
        }

        public async Task<long> CapabilityAsync(long areaId, int level, string statement, string? name = null, bool holds = false)
        {
            var row = new EfHatchCapability
            {
                ProjectId = ProjectId, AreaId = areaId, Level = level, Position = null, Statement = statement, HowToTell = "look", Name = name,
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Capabilities.Add(row);
            await Db.SaveChangesAsync();
            if (holds)
            {
                Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
                {
                    CapabilityId = row.Id, Verdict = EfHatchCapabilityVerdict.Holds, LookedAt = "it", Sha = "abc", Author = "a person", CreatedAt = Start,
                });
                await Db.SaveChangesAsync();
            }

            return row.Id;
        }

        public async Task<int?> LevelAsync(long areaId)
        {
            var own = await Db.Capabilities.AsNoTracking().Where(c => c.AreaId == areaId).ToListAsync();
            var newest = await CapabilityWrites.NewestVerdictsAsync(Db, own.Select(c => c.Id), CancellationToken.None);
            return AreaLevel.OfAreaDrafts(
                own.Select(c => (c.Level!.Value, newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds, c.PlacedByKey)), false);
        }

        public Task<List<EfHatchIssue>> Epics() =>
            Db.Issues.AsNoTracking().Include(i => i.Events).Where(i => i.Type == "epic" && i.CreatedBy == ReflectionCadenceJob.Actor)
                .OrderBy(i => i.Number).ToListAsync();
    }

    private static LadderLevelDto Files(
        string files = LadderFiles.Epic, string? name = null, bool design = false, bool preApproved = false,
        params LadderCapabilityDto[] capabilities) =>
        new(Name: name, Files: files, Design: design ? true : null, PreApproved: preApproved ? true : null,
            Capabilities: capabilities.Length == 0 ? null : capabilities);

    private static async Task<Board> NewBoardAsync(
        Dictionary<string, LadderLevelDto> levels, int? epicLimit = null, bool approver = false,
        DbContextOptions<HatchContext>? options = null)
    {
        var db = new HatchContext(options ?? new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var todo = new EfHatchStatus { Name = "climb todo", SortOrder = 10, IsWip = epicLimit is not null };
        var doing = new EfHatchStatus { Name = "climb doing", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "climb done", SortOrder = 30, IsTerminal = true };
        db.AddRange(todo, doing, done);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Start };
        db.Add(project);
        if (epicLimit is { } limit) db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.Epics, Limit = limit });
        await db.SaveChangesAsync();

        db.Playbooks.Add(new EfHatchPlaybook
        {
            FromStatusId = todo.Id, ToStatusId = doing.Id, Types = "epic", Shape = EfHatchPlaybook.AnyShape,
            Model = "sonnet", Effort = "medium", CreatedAt = Start, UpdatedAt = Start,
        });
        db.ProjectLadders.Add(new EfHatchProjectLadder
        {
            ProjectId = project.Id, Stages = "{}", Levels = JsonSerializer.Serialize(levels, LadderWrites.Json),
            Version = 1, UpdatedAt = Start, UpdatedBy = "a person",
        });

        var actors = new StubActorDirectory();
        var person = actors.AddPerson("a person");
        if (approver) db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = person.Id, Role = ProjectMemberRole.Approver, CreatedAt = Start });
        await db.SaveChangesAsync();

        return new Board
        {
            Db = db, Clock = new FakeTimeProvider(Start), Actors = actors, ProjectId = project.Id, Todo = todo.Id, PersonId = person.Id, AppDb = RosterSeed.NewAppDb(),
        };
    }

    private static Dictionary<string, LadderLevelDto> Two(LadderLevelDto level) => new() { ["2"] = level };

    [Fact]
    public async Task ADueLevel_IsFiledOnce_HoweverOftenTheJobRuns()
    {
        var board = await NewBoardAsync(Two(Files(name: "Proved", design: true, capabilities: new LadderCapabilityDto("Routing", "An alert reaches its owner.", null))));
        var area = await board.AreaAsync("Alerts", 4, summary: "Who is told what.");
        await board.CapabilityAsync(area, 1, "The need is written.", holds: true);

        await board.RunAsync();
        board.Clock.Advance(TimeSpan.FromMinutes(1));
        await board.RunAsync();

        var epic = Assert.Single(await board.Epics());
        Assert.Equal("Alerts to Proved", epic.Title);
        Assert.False(epic.TitleStandIn);
        Assert.Null(epic.ParentId);
        Assert.Equal(board.Todo, epic.StatusId);
        Assert.True(epic.Design);
        Assert.Equal(Start, epic.DesignedAt);
        Assert.Null(epic.PreApproval);
        Assert.Contains("Who is told what.", epic.Specification);
        Assert.Contains("- TRL 2: Routing: An alert reaches its owner.", epic.Specification);
        Assert.Equal(
            [EfHatchIssueEvent.Created, EfHatchIssueEvent.DesignChanged, EfHatchIssueEvent.ServesChanged],
            epic.Events.OrderBy(e => e.Id).Select(e => e.Kind));

        var written = await board.Db.Capabilities.AsNoTracking().SingleAsync(c => c.Level == 2);
        Assert.Equal(("", true, ReflectionCadenceJob.Actor), (written.HowToTell, written.PlacedByKey, written.CreatedBy));
        var link = await board.Db.CapabilityLinks.AsNoTracking().SingleAsync();
        Assert.Equal((written.Id, epic.Id), (link.CapabilityId, link.IssueId));

        var filed = await board.Db.AreaClimbIssues.AsNoTracking().SingleAsync();
        Assert.Equal((epic.Id, area, 2), (filed.IssueId, filed.AreaId, filed.Level));
        Assert.Equal(Start, (await board.Db.AreaClimbs.AsNoTracking().SingleAsync()).PlacedAt);

        var history = await board.Db.ProjectEvents.AsNoTracking().SingleAsync(e => e.Kind == EfHatchProjectEvent.LevelFiled);
        Assert.Equal(area, history.AreaId);
        var payload = JsonDocument.Parse(history.Payload!).RootElement;
        Assert.Equal(2, payload.GetProperty("level").GetInt32());
        Assert.Equal($"AER-{epic.Number}", payload.GetProperty("issueKey").GetString());
    }

    [Fact]
    public async Task AStandardTheAreaAlreadyHolds_ByNameOrStatement_IgnoringCase_IsNotWrittenAgain()
    {
        var board = await NewBoardAsync(Two(Files(capabilities:
        [
            new LadderCapabilityDto("Routing", "An alert reaches its owner.", "Send one."),
            new LadderCapabilityDto("Quiet", "Nothing is sent at night.", "Wait."),
            new LadderCapabilityDto("Digest", "A day is summed up.", "Read it."),
        ])));
        var area = await board.AreaAsync("Alerts", 2);
        await board.CapabilityAsync(area, 1, "The need is written.", holds: true);
        await board.CapabilityAsync(area, 2, "Owners are told.", name: "ROUTING");
        await board.CapabilityAsync(area, 2, "NOTHING IS SENT AT NIGHT.", name: "Silence");

        await board.RunAsync();

        var statements = await board.Db.Capabilities.AsNoTracking().Where(c => c.Level == 2).OrderBy(c => c.Id).Select(c => c.Statement).ToListAsync();
        Assert.Equal(["Owners are told.", "NOTHING IS SENT AT NIGHT.", "A day is summed up."], statements);
    }

    [Fact]
    public async Task StandardsAreWrittenOnlyAboveTheAreasLevel_AndLeaveItWhereItWas()
    {
        var board = await NewBoardAsync(new()
        {
            ["1"] = Files(capabilities: new LadderCapabilityDto(null, "Below.", null)),
            ["4"] = Files(capabilities: new LadderCapabilityDto(null, "Far above.", null)),
        });
        var area = await board.AreaAsync("Alerts", 5);
        await board.CapabilityAsync(area, 1, "The need is written.", holds: true);

        await board.RunAsync();

        var statements = await board.Db.Capabilities.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Statement).ToListAsync();
        Assert.Equal(["The need is written.", "Far above."], statements);
        // Nothing is written at 2 or 3, so a person's capability at 4 would have lifted the area to 3.
        Assert.Equal(1, await board.LevelAsync(area));
        Assert.Single(await board.Epics());
    }

    [Fact]
    public async Task ACapabilityWithWorkBehindIt_OrThatHolds_IsNotServed()
    {
        var board = await NewBoardAsync(Two(Files()));
        var area = await board.AreaAsync("Alerts", 2);
        await board.CapabilityAsync(area, 1, "The need is written.", holds: true);
        var loose = await board.CapabilityAsync(area, 2, "Nobody has it.");
        var served = await board.CapabilityAsync(area, 2, "An epic has it.");
        var other = new EfHatchIssue
        {
            ProjectId = board.ProjectId, Number = 100, Type = "epic", Title = "Earlier", StatusId = board.Todo, Rank = 1,
            CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
        };
        board.Db.Issues.Add(other);
        await board.Db.SaveChangesAsync();
        board.Db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = served, IssueId = other.Id, Actor = "a person", At = Start });
        await board.Db.SaveChangesAsync();

        await board.RunAsync();

        var epic = Assert.Single(await board.Epics());
        var link = await board.Db.CapabilityLinks.AsNoTracking().SingleAsync(l => l.IssueId == epic.Id);
        Assert.Equal(loose, link.CapabilityId);
    }

    [Fact]
    public async Task AnEpicThatServesNothing_IsStillFiled()
    {
        var board = await NewBoardAsync(Two(Files()));
        await board.AreaAsync("Alerts", 2);

        await board.RunAsync();

        var epic = Assert.Single(await board.Epics());
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(epic.Events).Kind);
    }

    [Fact]
    public async Task AFourthArea_Waits_AndTakesAPlaceWhenAClimbEnds()
    {
        var board = await NewBoardAsync(Two(Files()));
        var first = await board.AreaAsync("One", 2);
        foreach (var name in new[] { "Two", "Three", "Four" }) await board.AreaAsync(name, 2);

        await board.RunAsync();

        Assert.Equal(["One to TRL 2", "Two to TRL 2", "Three to TRL 2"], (await board.Epics()).Select(e => e.Title));
        Assert.Equal(1, await board.Db.AreaClimbs.AsNoTracking().CountAsync(c => c.PlacedAt == null));

        await board.CapabilityAsync(first, 2, "Now it holds.", holds: true);
        await board.RunAsync();

        Assert.Equal("Four to TRL 2", (await board.Epics())[^1].Title);
    }

    [Fact]
    public async Task AnAreaThatMeetsItsGoal_EndsItsClimbMet_AndFilesNothing()
    {
        var board = await NewBoardAsync(Two(Files()));
        var area = await board.AreaAsync("Alerts", 2);
        await board.CapabilityAsync(area, 2, "It holds.", holds: true);

        await board.RunAsync();
        await board.RunAsync();

        var climb = await board.Db.AreaClimbs.AsNoTracking().SingleAsync();
        Assert.Equal((Start, EfHatchAreaClimb.Met), (climb.EndedAt, climb.EndedWhy));
        Assert.Null(climb.PlacedAt);
        Assert.Empty(await board.Epics());
        var ended = await board.Db.ProjectEvents.AsNoTracking().SingleAsync(e => e.Kind == EfHatchProjectEvent.ClimbEnded);
        Assert.Equal("met", JsonDocument.Parse(ended.Payload!).RootElement.GetProperty("why").GetString());
    }

    [Fact]
    public async Task ALevelThatFilesAnAmbition_FilesNothing_AndTheClimbKeepsItsPlace()
    {
        var board = await NewBoardAsync(Two(Files(LadderFiles.Ambition, capabilities: new LadderCapabilityDto(null, "Standard.", null))));
        await board.AreaAsync("Alerts", 2);

        await board.RunAsync();

        Assert.Empty(await board.Db.Issues.ToListAsync());
        Assert.Empty(await board.Db.Capabilities.ToListAsync());
        Assert.NotNull((await board.Db.AreaClimbs.AsNoTracking().SingleAsync()).PlacedAt);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task PreApproval_IsOnlyForARaiserWhoMayApprove(bool approver, bool keyRaised, bool expected)
    {
        var board = await NewBoardAsync(Two(Files(preApproved: true)), approver: approver);
        await board.AreaAsync("Alerts", 2, keyRaised: keyRaised);

        await board.RunAsync();

        var epic = Assert.Single(await board.Epics());
        Assert.Equal(expected ? PreApprovalLevels.PreApproved : (int?)null, epic.PreApproval);
        Assert.Equal(expected ? board.PersonId : (Guid?)null, epic.PreApprovalSetBy);
    }

    [Fact]
    public async Task AFullColumn_FilesNothing_AndTheNextFiringTriesAgain()
    {
        var board = await NewBoardAsync(Two(Files(capabilities: new LadderCapabilityDto(null, "Standard.", null))), epicLimit: 1);
        await board.AreaAsync("One", 2);
        await board.AreaAsync("Two", 2);

        await board.RunAsync();

        // One slot for two climbs: each filing asks the column afresh.
        Assert.Equal("One to TRL 2", Assert.Single(await board.Epics()).Title);
        Assert.Single(await board.Db.Capabilities.ToListAsync());
        Assert.Equal(2, await board.Db.AreaClimbs.AsNoTracking().CountAsync(c => c.PlacedAt != null));

        board.Db.ChangeTracker.Clear();
        (await board.Db.WipLimits.SingleAsync()).Limit = 2;
        await board.Db.SaveChangesAsync();
        await board.RunAsync();

        Assert.Equal(2, (await board.Epics()).Count);
    }

    [Theory]
    [InlineData(ProjectMemberRole.Approver, false, true)]
    [InlineData(ProjectMemberRole.Owner, false, true)]
    [InlineData(null, false, false)]
    [InlineData(ProjectMemberRole.Owner, true, false)]
    public async Task PreApproval_OfTheLocalPersonsClimb_WhichAJobsDirectoryDoesNotList(string? role, bool anyPerson, bool expected)
    {
        var board = await NewBoardAsync(Two(Files(preApproved: true)));
        board.AnyPerson = anyPerson;
        if (role is not null)
        {
            board.Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = board.ProjectId, PersonId = LocalCaller.PersonId, Role = role, CreatedAt = Start,
            });
            await board.Db.SaveChangesAsync();
        }

        await board.AreaAsync("Alerts", 2, raisedBy: LocalCaller.PersonId);

        await board.RunAsync();

        var epic = Assert.Single(await board.Epics());
        Assert.Equal(expected ? PreApprovalLevels.PreApproved : (int?)null, epic.PreApproval);
        Assert.Equal(expected ? LocalCaller.PersonId : (Guid?)null, epic.PreApprovalSetBy);
    }


    [SkippableFact]
    public async Task TwoFiringsAtOnce_AgainstTheDatabase_FileTheLevelOnce()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the transaction and the unique index are the database's. Run `make test-api-db`.");

        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(await HatchDatabase.PrepareAsync()).Options;
        var board = await NewBoardAsync(
            Two(Files(capabilities: new LadderCapabilityDto(null, "Standard.", null))), options: options);
        var area = await board.AreaAsync("Alerts", 2);

        async Task FireAsync()
        {
            await using var db = new HatchContext(options);
            await new ClimbJob(
                db, new Dispatch(db, board.Actors, TestClaims.With(), board.Clock), TestClaims.With(), board.Actors, new RankService(db),
                board.Clock, RosterSeed.For(db, board.AppDb, anyPerson: board.AnyPerson), NullLogger<ClimbJob>.Instance).RunAsync(CancellationToken.None);
        }

        await Task.WhenAll(FireAsync(), FireAsync());
        await FireAsync();

        var epic = Assert.Single(await board.Epics());
        Assert.Equal(area, (await board.Db.AreaClimbIssues.AsNoTracking().SingleAsync()).AreaId);
        Assert.Equal("Standard.", (await board.Db.Capabilities.AsNoTracking().SingleAsync()).Statement);
        Assert.Equal(epic.Id, (await board.Db.CapabilityLinks.AsNoTracking().SingleAsync()).IssueId);
        Assert.Equal(1, await board.Db.ProjectEvents.CountAsync(e => e.Kind == EfHatchProjectEvent.LevelFiled));
    }
}
