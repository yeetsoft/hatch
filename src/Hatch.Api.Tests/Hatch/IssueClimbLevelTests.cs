using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="IssueDto.ClimbLevel"/>: the area and level a climb filed an issue for, read off the climb's record at
/// the time of the read. The work read's section is <see cref="WorkControllerTests"/>'.
/// </summary>
public class IssueClimbLevelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required EfHatchArea Area { get; init; }
        public required EfHatchAreaClimb Climb { get; init; }
        public required EfHatchIssue Filed { get; init; }
        public required EfHatchIssue Ordinary { get; init; }

        public Task<IssueDto> ReadAsync(EfHatchIssue issue) =>
            IssueProjection.ToDtoAsync(Db, new StubActorDirectory(), issue, TestClaims.With(), Now, CancellationToken.None);

        public async Task LadderAsync(int level, LadderLevelDto own)
        {
            Db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = Area.ProjectId, Stages = "{}",
                Levels = JsonSerializer.Serialize(new Dictionary<string, LadderLevelDto> { [level.ToString()] = own }, LadderWrites.Json),
                Version = 1, UpdatedAt = Now, UpdatedBy = "a person",
            });
            await Db.SaveChangesAsync();
        }
    }

    /// <summary>An area with a climb that filed one of two issues, for level 2.</summary>
    private static async Task<Board> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "climb todo", SortOrder = 10 };
        db.AddRange(project, status);
        await db.SaveChangesAsync();

        EfHatchIssue Issue(int number) => new()
        {
            ProjectId = project.Id, Project = project, Number = number, Type = "epic", Title = $"an epic {number}",
            StatusId = status.Id, Rank = number * 1000, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
        };
        var filed = Issue(1);
        var ordinary = Issue(2);
        var area = new EfHatchArea
        {
            ProjectId = project.Id, Position = 1, Name = "Alerts", GoalLevel = 4,
            CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
        };
        db.AddRange(filed, ordinary, area);
        await db.SaveChangesAsync();

        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = project.Id, AreaId = area.Id, RaisedByName = "a person", StartedAt = Now,
        };
        db.AreaClimbs.Add(climb);
        db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = filed.Id, ProjectId = project.Id, AreaId = area.Id, Level = 2, FiledAt = Now,
        });
        await db.SaveChangesAsync();

        return new Board { Db = db, Area = area, Climb = climb, Filed = filed, Ordinary = ordinary };
    }

    [Fact]
    public async Task AnIssueAClimbFiled_NamesItsAreaAndLevel()
    {
        var board = await NewAsync();

        var read = await board.ReadAsync(board.Filed);

        Assert.Equal(new IssueClimbLevelDto(board.Area.Id, "Alerts", 2, ReadinessScale.Levels[2].Name), read.ClimbLevel);
    }

    [Fact]
    public async Task AnyOtherIssue_AndAScan_CarryNone()
    {
        var board = await NewAsync();

        var ordinary = await board.ReadAsync(board.Ordinary);
        var scanned = await IssueProjection.ToDtosAsync(
            board.Db, new StubActorDirectory(), [board.Filed], TestClaims.With(), Now, CancellationToken.None);

        Assert.Null(ordinary.ClimbLevel);
        Assert.Null(scanned[board.Filed.Id].ClimbLevel);
    }

    [Fact]
    public async Task AnIssueFiledForAPitchsArea_NamesThePitch_AndAnyOtherNamesNone()
    {
        var board = await NewAsync();
        Assert.Null((await board.ReadAsync(board.Filed)).PitchId);

        var pitch = new EfHatchPitch
        {
            ProjectId = board.Area.ProjectId, Title = "Alerts", Body = "b", SourceKind = PitchSourceKinds.Person, Source = "ann",
            FiledBy = "ann", State = PitchStates.Filed, CreatedAt = Now, UpdatedAt = Now,
        };
        board.Db.Pitches.Add(pitch);
        await board.Db.SaveChangesAsync();
        board.Area.PitchId = pitch.Id;
        await board.Db.SaveChangesAsync();

        Assert.Equal(pitch.Id, (await board.ReadAsync(board.Filed)).PitchId);
        Assert.Null((await board.ReadAsync(board.Ordinary)).PitchId);
    }

    [Fact]
    public async Task ARenamedArea_IsNamedAsItReadsNow()
    {
        var board = await NewAsync();
        board.Area.Name = "Paging";
        await board.Db.SaveChangesAsync();

        Assert.Equal("Paging", (await board.ReadAsync(board.Filed)).ClimbLevel?.AreaName);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public async Task ALoweredOrClearedGoal_ChangesNothing(int? goal)
    {
        var board = await NewAsync();
        var before = (await board.ReadAsync(board.Filed)).ClimbLevel;
        board.Area.GoalLevel = goal;
        board.Climb.EndedAt = Now;
        await board.Db.SaveChangesAsync();

        Assert.NotNull(before);
        Assert.Equal(before, (await board.ReadAsync(board.Filed)).ClimbLevel);
    }

    [Fact]
    public async Task TheLaddersNameForTheLevel_WinsOverTheHouses()
    {
        var board = await NewAsync();
        await board.LadderAsync(2, new LadderLevelDto(Name: "Proved"));

        Assert.Equal("Proved", (await board.ReadAsync(board.Filed)).ClimbLevel?.LevelName);
    }
}
