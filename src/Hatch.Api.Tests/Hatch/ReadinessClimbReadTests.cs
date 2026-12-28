using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <c>GET /api/readiness</c> says of each area's climb. The rule is <see cref="ClimbVerdictTests"/>' and what the
/// job writes is <see cref="ClimbJobTests"/>'; this is the read's words for the rows as they stand.
/// </summary>
public class ReadinessClimbReadTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required int Todo { get; init; }
        public required int Done { get; init; }
        public required int Later { get; init; }
        private int number = 100;

        public async Task<EfHatchProject> ProjectAsync(string key, Dictionary<string, LadderLevelDto>? levels, int atOnce = 3)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Start, AreasClimbingAtOnce = atOnce };
            Db.Add(project);
            await Db.SaveChangesAsync();
            if (levels is not null)
            {
                Db.ProjectLadders.Add(new EfHatchProjectLadder
                {
                    ProjectId = project.Id, Stages = "{}", Levels = JsonSerializer.Serialize(levels, LadderWrites.Json),
                    Version = 1, UpdatedAt = Start, UpdatedBy = "a person",
                });
                await Db.SaveChangesAsync();
            }

            return project;
        }

        public async Task<EfHatchArea> AreaAsync(EfHatchProject project, string name, int? goal, long? parent = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = project.Id, ParentId = parent, Position = await Db.Areas.CountAsync() + 1, Name = name, GoalLevel = goal,
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Areas.Add(area);
            await Db.SaveChangesAsync();
            return area;
        }

        public async Task<EfHatchAreaClimb> ClimbAsync(EfHatchArea area, bool placed = true, string? endedWhy = null, int minutes = 0)
        {
            var climb = new EfHatchAreaClimb
            {
                Id = Guid.CreateVersion7(), ProjectId = area.ProjectId, AreaId = area.Id, RaisedByName = "a person",
                StartedAt = Start.AddMinutes(minutes), PlacedAt = placed ? Start : null,
                EndedAt = endedWhy is null ? null : Start.AddMinutes(minutes), EndedWhy = endedWhy,
            };
            Db.AreaClimbs.Add(climb);
            await Db.SaveChangesAsync();
            return climb;
        }

        public async Task<EfHatchIssue> IssueAsync(int projectId, int status, string type = "epic")
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId, Number = ++number, Type = type, Title = "work", StatusId = status, Rank = number,
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<EfHatchIssue> FiledAsync(EfHatchAreaClimb climb, int level, int status)
        {
            var issue = await IssueAsync(climb.ProjectId, status);
            Db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
            {
                ClimbId = climb.Id, IssueId = issue.Id, ProjectId = climb.ProjectId, AreaId = climb.AreaId, Level = level, FiledAt = Start,
            });
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<EfHatchCapability> CapabilityAsync(EfHatchArea area, int level, string statement, bool holds = false, long? ambition = null)
        {
            var row = new EfHatchCapability
            {
                ProjectId = area.ProjectId, AreaId = area.Id, Level = level, IssueId = ambition, Position = ambition is null ? null : 1,
                Statement = statement, HowToTell = "look", CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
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

            return row;
        }

        public async Task ServesAsync(EfHatchCapability capability, EfHatchIssue epic)
        {
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capability.Id, IssueId = epic.Id, Actor = "a person", At = Start });
            await Db.SaveChangesAsync();
        }

        public async Task<ReadinessDto> ReadAsync()
        {
            Db.ChangeTracker.Clear();
            var read = await new ReadinessController(Db, new StubActorDirectory(), new StubCallerIdentity(), new FakeTimeProvider(Start), RosterSeed.For(Db, RosterSeed.NewAppDb()))
                .Get(null, null, default);
            // The read saves nothing, though the job's standing read tracks the climbs.
            Assert.False(Db.ChangeTracker.HasChanges());
            return read.Value!;
        }

        public async Task<ReadinessClimbDto?> ClimbOfAsync(EfHatchArea area) => (await ReadAsync()).Area(area.Id).Climb;
    }

    private static async Task<Board> NewBoardAsync()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var todo = new EfHatchStatus { Name = "climb todo", SortOrder = 10 };
        var done = new EfHatchStatus { Name = "climb done", SortOrder = 30, IsTerminal = true };
        var later = new EfHatchStatus { Name = "climb later", SortOrder = 40, IsDeferred = true };
        db.AddRange(todo, done, later);
        await db.SaveChangesAsync();
        db.Playbooks.Add(new EfHatchPlaybook
        {
            FromStatusId = todo.Id, ToStatusId = done.Id, Types = "epic", Shape = EfHatchPlaybook.AnyShape,
            Model = "sonnet", Effort = "medium", CreatedAt = Start, UpdatedAt = Start,
        });
        await db.SaveChangesAsync();
        return new Board { Db = db, Todo = todo.Id, Done = done.Id, Later = later.Id };
    }

    private static Dictionary<string, LadderLevelDto> Levels(string files, params string[] standards)
    {
        var capabilities = standards.Select(s => new LadderCapabilityDto(null, s, null)).ToArray();
        return new()
        {
            ["2"] = new(Files: files, Capabilities: capabilities.Length == 0 ? null : capabilities),
            ["3"] = new(Files: files),
        };
    }

    private static string Keys(IReadOnlyList<string>? keys) => keys is null ? "-" : string.Join(",", keys);

    [Fact]
    public async Task AnAreaWithAnOpenIssue_IsClimbingItsLevel_AndNamesIt()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Epic));
        var area = await board.AreaAsync(project, "Alerts", 3);
        await board.CapabilityAsync(area, 2, "Owners are told.");
        var climb = await board.ClimbAsync(area);
        var epic = await board.FiledAsync(climb, 2, board.Todo);

        var said = await board.ClimbOfAsync(area);

        Assert.Equal(new ReadinessClimbDto("climbing", Open: true, Level: 2, IssueKey: $"AER-{epic.Number}"), said);
    }

    [Fact]
    public async Task ADueLevelNotFiledYet_IsClimbing_WithNoIssue()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Epic, "Standard."));
        var area = await board.AreaAsync(project, "Alerts", 3);
        await board.ClimbAsync(area, placed: false);

        // Nothing is written, so the area stands below level 2, the first that files anything.
        Assert.Equal(new ReadinessClimbDto("climbing", Open: true, Level: 2), await board.ClimbOfAsync(area));
    }

    [Fact]
    public async Task AnAmbitionLevelWhoseCapabilitiesAllHaveWork_NamesThatWork_TheAmbitionElseTheEpics()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Ambition));
        var area = await board.AreaAsync(project, "Alerts", 2);
        var ambition = await board.IssueAsync(project.Id, board.Todo, "ambition");
        var epic = await board.IssueAsync(project.Id, board.Todo);
        await board.CapabilityAsync(area, 2, "Driven.", ambition: ambition.Id);
        await board.CapabilityAsync(area, 2, "Also driven.", ambition: ambition.Id);
        var served = await board.CapabilityAsync(area, 2, "Served.");
        await board.ServesAsync(served, epic);
        await board.ClimbAsync(area);

        var said = await board.ClimbOfAsync(area);

        Assert.Equal(("climbing", 2, null, $"AER-{ambition.Number},AER-{epic.Number}"), (said!.State, said.Level, said.IssueKey, Keys(said.WorkKeys)));
    }

    [Theory]
    [InlineData("a capability has nothing behind it")]
    [InlineData("a standard is still to be written")]
    public async Task AnAmbitionLevelTheJobHasSomethingToFileFor_IsNotFiledYet(string why)
    {
        var board = await NewBoardAsync();
        var standards = why.StartsWith("a standard") ? new[] { "Standard." } : [];
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Ambition, standards));
        var area = await board.AreaAsync(project, "Alerts", 2);
        var ambition = await board.IssueAsync(project.Id, board.Todo, "ambition");
        await board.CapabilityAsync(area, 2, "Driven.", ambition: ambition.Id);
        if (why.StartsWith("a capability")) await board.CapabilityAsync(area, 2, "Nobody has it.");
        await board.ClimbAsync(area);

        Assert.Equal(new ReadinessClimbDto("climbing", Open: true, Level: 2), await board.ClimbOfAsync(area));
    }

    [Fact]
    public async Task AClimbWaitingItsTurn_SaysItsPlaceInTheProjectsLine_1First()
    {
        var board = await NewBoardAsync();
        var first = await board.ProjectAsync("AER", Levels(LadderFiles.Epic, "Standard."), atOnce: 1);
        var second = await board.ProjectAsync("BEE", Levels(LadderFiles.Epic, "Standard."), atOnce: 1);
        var areas = new List<EfHatchArea>();
        foreach (var (project, name) in new[] { (first, "One"), (first, "Two"), (first, "Three"), (second, "Four"), (second, "Five") })
        {
            var area = await board.AreaAsync(project, name, 3);
            await board.ClimbAsync(area, placed: false);
            areas.Add(area);
        }

        var read = await board.ReadAsync();
        var said = areas.Select(a => read.Area(a.Id).Climb!).Select(c => (c.State, c.Place)).ToList();

        Assert.Equal(
            [("climbing", null), ("waiting", 1), ("waiting", 2), ("climbing", null), ("waiting", 1)],
            said);
        Assert.All(areas, a => Assert.Null(read.Area(a.Id).Climb!.Reason));
    }

    [Fact]
    public async Task AClimbWaitingForAnotherReason_SaysTheSentence()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Epic));
        var area = await board.AreaAsync(project, "Alerts", 3);
        await board.ClimbAsync(area);

        var said = await board.ClimbOfAsync(area);

        Assert.Equal(new ReadinessClimbDto("waiting", Open: true, Reason: "Level 2 needs shaping first: write a capability there."), said);
    }

    [Fact]
    public async Task AClimbAboutToEnd_IsAtRest_AndStillOpen()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Epic));
        var area = await board.AreaAsync(project, "Alerts", 1);
        await board.CapabilityAsync(area, 1, "The need is written.", holds: true);
        await board.ClimbAsync(area);

        Assert.Equal(new ReadinessClimbDto("at_rest", Open: true), await board.ClimbOfAsync(area));
    }

    [Theory]
    [InlineData(EfHatchAreaClimb.Lowered)]
    [InlineData(EfHatchAreaClimb.Cleared)]
    public async Task AnAreaAtRest_AfterALoweredOrClearedGoal_NamesWhatIsStillOpen_ByLevelThenNumber(string why)
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Epic));
        var area = await board.AreaAsync(project, "Alerts", null);
        var older = await board.ClimbAsync(area, endedWhy: why, minutes: -60);
        await board.FiledAsync(older, 2, board.Todo);
        var climb = await board.ClimbAsync(area, endedWhy: why);
        var four = await board.FiledAsync(climb, 4, board.Todo);
        var three = await board.FiledAsync(climb, 3, board.Todo);
        await board.FiledAsync(climb, 5, board.Done);
        await board.FiledAsync(climb, 6, board.Later);

        var said = await board.ClimbOfAsync(area);

        // The newest climb only, in its open columns, the lower level first.
        Assert.Equal(("at_rest", false, $"AER-{three.Number},AER-{four.Number}"), (said!.State, said.Open, Keys(said.LeftOpen)));
    }

    [Theory]
    [InlineData(EfHatchAreaClimb.Met)]
    [InlineData(EfHatchAreaClimb.NothingLeft)]
    [InlineData(null)]
    public async Task AnAreaAtRestAnyOtherWay_NamesNothing(string? why)
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER", Levels(LadderFiles.Epic));
        var area = await board.AreaAsync(project, "Alerts", null);
        if (why is not null)
        {
            var lowered = await board.ClimbAsync(area, endedWhy: EfHatchAreaClimb.Lowered, minutes: -60);
            await board.FiledAsync(lowered, 2, board.Todo);
            var climb = await board.ClimbAsync(area, endedWhy: why);
            await board.FiledAsync(climb, 3, board.Todo);
        }

        Assert.Equal(new ReadinessClimbDto("at_rest"), await board.ClimbOfAsync(area));
    }

    [Fact]
    public async Task AHeading_AndAProjectWithNoLadder_CarryNone()
    {
        var board = await NewBoardAsync();
        var laddered = await board.ProjectAsync("AER", Levels(LadderFiles.Epic));
        var bare = await board.ProjectAsync("BEE", null);
        var heading = await board.AreaAsync(laddered, "Stations", null);
        var under = await board.AreaAsync(laddered, "Power", null, heading.Id);
        var other = await board.AreaAsync(bare, "Alerts", 3);
        await board.ClimbAsync(other);

        var read = await board.ReadAsync();

        Assert.Null(read.Area(heading.Id).Climb);
        Assert.Equal(new ReadinessClimbDto("at_rest"), read.Area(under.Id).Climb);
        Assert.Null(read.Area(other.Id).Climb);
        Assert.DoesNotContain("\"climb\"", JsonSerializer.Serialize(read.Projects.Single(p => p.Key == "BEE"), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}
