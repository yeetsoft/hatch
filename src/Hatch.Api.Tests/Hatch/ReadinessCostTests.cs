using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <c>GET /api/readiness</c> says each area's work has cost: every issue a climb filed for the area and every epic
/// serving one of its capabilities, each with everything beneath it, counted once, nothing rolled up, and read through
/// no query filter.
/// </summary>
public class ReadinessCostTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Board
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required int Todo { get; init; }
        private int number = 100;

        public async Task<EfHatchProject> ProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Start };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project;
        }

        public async Task<EfHatchArea> AreaAsync(EfHatchProject project, string name, long? parent = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = project.Id, ParentId = parent, Position = await Db.Areas.CountAsync() + 1, Name = name,
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Areas.Add(area);
            await Db.SaveChangesAsync();
            return area;
        }

        public async Task<EfHatchIssue> IssueAsync(int projectId, string type = "epic", long? parent = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = projectId, Number = ++number, Type = type, Title = "work", StatusId = Todo, Rank = number, ParentId = parent,
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>A climb of the area, open unless ended.</summary>
        public async Task<EfHatchAreaClimb> ClimbAsync(EfHatchArea area, bool ended = false)
        {
            var climb = new EfHatchAreaClimb
            {
                Id = Guid.CreateVersion7(), ProjectId = area.ProjectId, AreaId = area.Id, RaisedByName = "a person",
                StartedAt = Start, PlacedAt = Start, EndedAt = ended ? Start : null, EndedWhy = ended ? "lowered" : null,
            };
            Db.AreaClimbs.Add(climb);
            await Db.SaveChangesAsync();
            return climb;
        }

        /// <summary>An epic a climb filed for the area.</summary>
        public async Task<EfHatchIssue> FiledAsync(EfHatchArea area, bool ended = false)
        {
            var climb = await ClimbAsync(area, ended);
            var issue = await IssueAsync(area.ProjectId);
            await FileAsync(climb, issue, 2);
            return issue;
        }

        public async Task FileAsync(EfHatchAreaClimb climb, EfHatchIssue issue, int level)
        {
            Db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
            {
                ClimbId = climb.Id, IssueId = issue.Id, ProjectId = climb.ProjectId, AreaId = climb.AreaId, Level = level, FiledAt = Start,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A capability in the area that the epic serves.</summary>
        public async Task ServesAsync(EfHatchArea area, EfHatchIssue epic)
        {
            var capability = new EfHatchCapability
            {
                ProjectId = area.ProjectId, AreaId = area.Id, Level = 2, Position = null, Statement = "Served.", HowToTell = "look",
                CreatedBy = "a person", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Capabilities.Add(capability);
            await Db.SaveChangesAsync();
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capability.Id, IssueId = epic.Id, Actor = "a person", At = Start });
            await Db.SaveChangesAsync();
        }

        /// <summary>One session on the issue; null is a session with no price.</summary>
        public async Task SpendAsync(EfHatchIssue issue, decimal? usd)
        {
            Db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = Guid.NewGuid().ToString("N"), StartedAt = Start.AddHours(-1), EndedAt = Start,
                DurationMs = 3_600_000, CostUsd = usd, CreatedAt = Start,
            });
            await Db.SaveChangesAsync();
        }

        public Task<ReadinessDto> ReadAsync(bool withCost = true) => ReadAsync(Db, withCost);

        public async Task<ReadinessDto> ReadAsync(HatchContext db, bool withCost = true)
        {
            db.ChangeTracker.Clear();
            var controller = new ReadinessController(db, new StubActorDirectory(), new StubCallerIdentity(), new FakeTimeProvider(Start));
            if (withCost) return (await controller.Get(null, null, default)).Value!;

            return await ReadinessReads.ReadAsync(
                db, new StubActorDirectory(), new FakeTimeProvider(Start), null, Start.AddDays(-7), "week", withProposals: false, default);
        }

        /// <summary>A reader who sees only this project, over the same rows.</summary>
        public HatchContext ScopedTo(int project) =>
            new(Options, new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { project }) });
    }

    private static async Task<Board> NewBoardAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var todo = new EfHatchStatus { Name = "cost todo", SortOrder = 10 };
        db.Add(todo);
        await db.SaveChangesAsync();
        return new Board { Db = db, Options = options, Todo = todo.Id };
    }

    private static ReadinessCostDto Zero => new(0m, 0);

    /// <summary>The area's two totals, once its levels are seen to add up to them.</summary>
    private static ReadinessCostDto AreaCost(ReadinessDto read, long areaId)
    {
        var cost = read.Area(areaId).Cost!;
        Assert.Equal(cost.SpentUsd, cost.ByLevel.Sum(l => l.SpentUsd));
        Assert.Equal(cost.UnpricedSessions, cost.ByLevel.Sum(l => l.UnpricedSessions));
        return new ReadinessCostDto(cost.SpentUsd, cost.UnpricedSessions);
    }

    private static IReadOnlyList<ReadinessLevelCostDto> ByLevel(ReadinessDto read, long areaId) => read.Area(areaId).Cost!.ByLevel;

    [Fact]
    public async Task AnAreaCounts_WhatAClimbFiledAndWhatServesIt_WithEverythingBeneath_EachOnce()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var area = await board.AreaAsync(project, "Alerts");

        // The climb filed an epic with a story under it, and a second epic that also serves a capability here.
        var filed = await board.FiledAsync(area);
        var story = await board.IssueAsync(project.Id, "story", filed.Id);
        var task = await board.IssueAsync(project.Id, "task", story.Id);
        var both = await board.FiledAsync(area);
        await board.ServesAsync(area, both);
        var serving = await board.IssueAsync(project.Id);
        await board.ServesAsync(area, serving);
        // An epic of the project that nothing counts toward.
        var other = await board.IssueAsync(project.Id);

        await board.SpendAsync(filed, 1.25m);
        await board.SpendAsync(story, 2.50m);
        await board.SpendAsync(task, 0.25m);
        await board.SpendAsync(both, 4m);
        await board.SpendAsync(serving, 8m);
        await board.SpendAsync(other, 1000m);

        var read = await board.ReadAsync();

        // 1.25 + 2.50 + 0.25 + 4 + 8: the epic both ways is one issue, and so is its session.
        Assert.Equal(new ReadinessCostDto(16m, 0), AreaCost(read, area.Id));
        Assert.Equal(new ReadinessCostDto(16m, 0), read.Project(project.Id).Cost);
    }

    [Fact]
    public async Task AStoryUnderTwoCountedIssues_AndAnEpicInTwoAreas_IsCountedOncePerFigure()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var first = await board.AreaAsync(project, "Alerts");
        var second = await board.AreaAsync(project, "Billing");

        var shared = await board.IssueAsync(project.Id);
        await board.ServesAsync(first, shared);
        await board.ServesAsync(second, shared);
        var own = await board.FiledAsync(second);
        await board.SpendAsync(shared, 3m);
        await board.SpendAsync(own, 5m);

        var read = await board.ReadAsync();

        Assert.Equal(new ReadinessCostDto(3m, 0), AreaCost(read, first.Id));
        Assert.Equal(new ReadinessCostDto(8m, 0), AreaCost(read, second.Id));
        // Counted in both areas, once in the project.
        Assert.Equal(new ReadinessCostDto(8m, 0), read.Project(project.Id).Cost);
    }

    [Fact]
    public async Task ASessionWithNoPrice_AddsNothing_AndIsCounted()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var area = await board.AreaAsync(project, "Alerts");
        var epic = await board.FiledAsync(area, ended: true);
        await board.SpendAsync(epic, 2m);
        await board.SpendAsync(epic, null);
        await board.SpendAsync(epic, null);

        var read = await board.ReadAsync();

        Assert.Equal(new ReadinessCostDto(2m, 2), AreaCost(read, area.Id));
        Assert.Equal([new ReadinessLevelCostDto(2, 2m, 2)], ByLevel(read, area.Id));
        Assert.Equal(new ReadinessCostDto(2m, 2), read.Project(project.Id).Cost);
    }

    [Fact]
    public async Task ASessionInAProjectTheReaderCannotSee_StillCountsTowardTheArea()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var hidden = await board.ProjectAsync("SEC");
        var area = await board.AreaAsync(project, "Alerts");
        var epic = await board.FiledAsync(area);
        var story = await board.IssueAsync(hidden.Id, "story", epic.Id);
        await board.SpendAsync(epic, 1m);
        await board.SpendAsync(story, 6m);
        await board.SpendAsync(story, null);

        await using var scoped = board.ScopedTo(project.Id);
        var read = await board.ReadAsync(scoped);

        Assert.Equal([project.Id], read.Projects.Select(p => p.Id));
        Assert.Equal(new ReadinessCostDto(7m, 1), AreaCost(read, area.Id));
        Assert.Equal(new ReadinessCostDto(7m, 1), read.Project(project.Id).Cost);
    }

    [Fact]
    public async Task AnAreaWithAreasUnderIt_CountsItsOwnWorkOnly_AndAnAreaNothingCountsTowardReadsZero()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var parent = await board.AreaAsync(project, "Platform");
        var child = await board.AreaAsync(project, "Alerts", parent.Id);
        var idle = await board.AreaAsync(project, "Billing");
        var epic = await board.FiledAsync(child);
        await board.SpendAsync(epic, 5m);

        var read = await board.ReadAsync();

        Assert.Equal(new ReadinessCostDto(5m, 0), AreaCost(read, child.Id));
        Assert.Equal(Zero, AreaCost(read, parent.Id));
        Assert.Equal(Zero, AreaCost(read, idle.Id));
        Assert.Equal(new ReadinessCostDto(5m, 0), read.Project(project.Id).Cost);
    }

    [Fact]
    public async Task AnIssueCounts_AtTheLevelOfTheNearestIssueAboveItThatAClimbFiled()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var area = await board.AreaAsync(project, "Alerts");
        var climb = await board.ClimbAsync(area);

        // A level 3 epic with a story, and under it a level 4 epic with a story of its own. The level 4 one is filed
        // first, so the order the rows were written in cannot be what decides.
        var three = await board.IssueAsync(project.Id);
        var story = await board.IssueAsync(project.Id, "story", three.Id);
        var four = await board.IssueAsync(project.Id, "epic", three.Id);
        var under = await board.IssueAsync(project.Id, "story", four.Id);
        var task = await board.IssueAsync(project.Id, "task", under.Id);
        await board.FileAsync(climb, four, 4);
        await board.FileAsync(climb, three, 3);

        // An epic no climb filed, counted because it serves a capability here.
        var serving = await board.IssueAsync(project.Id);
        await board.ServesAsync(area, serving);

        await board.SpendAsync(serving, 16m);
        await board.SpendAsync(task, 8m);
        await board.SpendAsync(under, null);
        await board.SpendAsync(four, 4m);
        await board.SpendAsync(story, 2m);
        await board.SpendAsync(three, 1m);

        var read = await board.ReadAsync();

        Assert.Equal(new ReadinessCostDto(31m, 1), AreaCost(read, area.Id));
        Assert.Equal(
            [new ReadinessLevelCostDto(3, 3m, 0), new ReadinessLevelCostDto(4, 12m, 1), new ReadinessLevelCostDto(null, 16m, 0)],
            ByLevel(read, area.Id));
    }

    [Fact]
    public async Task ALevelIsTheFilingAreasOwn_AndAnotherAreaTheIssueServesReadsNone()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var first = await board.AreaAsync(project, "Alerts");
        var second = await board.AreaAsync(project, "Billing");
        var epic = await board.IssueAsync(project.Id);
        await board.FileAsync(await board.ClimbAsync(first), epic, 3);
        await board.ServesAsync(second, epic);
        await board.SpendAsync(epic, 5m);

        var read = await board.ReadAsync();

        Assert.Equal([new ReadinessLevelCostDto(3, 5m, 0)], ByLevel(read, first.Id));
        Assert.Equal([new ReadinessLevelCostDto(null, 5m, 0)], ByLevel(read, second.Id));
        Assert.Equal(new ReadinessCostDto(5m, 0), AreaCost(read, first.Id));
        Assert.Equal(new ReadinessCostDto(5m, 0), AreaCost(read, second.Id));
    }

    [Fact]
    public async Task ALevelWithNoSession_HasNoEntry_AndAnAreaWithNoneHasAnEmptyList()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var area = await board.AreaAsync(project, "Alerts");
        var quiet = await board.AreaAsync(project, "Billing");
        var climb = await board.ClimbAsync(area);
        var two = await board.IssueAsync(project.Id);
        var three = await board.IssueAsync(project.Id);
        await board.FileAsync(climb, two, 2);
        await board.FileAsync(climb, three, 3);
        await board.FiledAsync(quiet);
        await board.SpendAsync(three, 1m);

        var read = await board.ReadAsync();

        Assert.Equal([new ReadinessLevelCostDto(3, 1m, 0)], ByLevel(read, area.Id));
        Assert.Empty(ByLevel(read, quiet.Id));
        Assert.Equal(Zero, AreaCost(read, quiet.Id));
    }

    [Fact]
    public async Task AReadWithoutTheSwitch_CarriesNoCost()
    {
        var board = await NewBoardAsync();
        var project = await board.ProjectAsync("AER");
        var area = await board.AreaAsync(project, "Alerts");
        await board.SpendAsync(await board.FiledAsync(area), 1m);

        var read = await board.ReadAsync(withCost: false);

        Assert.Null(read.Area(area.Id).Cost);
        Assert.Null(read.Project(project.Id).Cost);
    }
}
