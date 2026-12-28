using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>POST /api/areas/{id}/goal/slot</c>: putting a goal's gap on the board as one ambition, which capabilities it takes,
/// which it leaves with the work already behind them, what it refuses, and who may press it.
/// </summary>
public class AreaSlotTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ThreeLooseCapabilities_AreFiledAsOneAmbition_InTheLeftmostColumn_DueOnTheGoalsDay_AndJoinedInGapOrder()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 4, by: new DateOnly(2027, 3, 31));
        var four = await h.CapabilityAsync(area, 4);
        var two = await h.CapabilityAsync(area, 2);
        var three = await h.CapabilityAsync(area, 3);

        var slot = Assert.IsType<CreatedResult>((await h.Slot.PostSlot(area, default)).Result);
        var dto = Assert.IsType<AreaSlotDto>(slot.Value);

        Assert.Equal("Alerts to TRL 4", dto.Title);
        // Gap order is level, then id.
        Assert.Equal([two, three, four], dto.CarriedIds);

        var ambition = await h.Db.Issues.Include(i => i.Events).SingleAsync();
        Assert.Equal("AER-1", dto.Key);
        Assert.Equal("ambition", ambition.Type);
        Assert.Equal(h.Todo, ambition.StatusId);
        Assert.Equal(new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), ambition.DueAt);
        Assert.Contains("Alerts", ambition.Specification);
        Assert.Contains("2027-03-31", ambition.Specification);

        var rows = await h.Db.Capabilities.OrderBy(c => c.Position).ToListAsync();
        Assert.Equal([two, three, four], rows.Select(c => c.Id));
        Assert.Equal([1, 2, 3], rows.Select(c => c.Position));
        Assert.All(rows, c => Assert.Equal(ambition.Id, c.IssueId));
        // The area keeps its chart.
        Assert.All(rows, c => Assert.Equal(area, c.AreaId));
        Assert.Equal([2, 3, 4], rows.Select(c => c.Level));
        Assert.Equal(3, ambition.Events.Count(e => e.Kind == EfHatchIssueEvent.CapabilityAdded));

        var recorded = await h.Db.ProjectEvents.SingleAsync(e => e.Kind == EfHatchProjectEvent.GoalSlotted);
        Assert.Equal("a person", recorded.Actor);
        Assert.Equal(area, recorded.AreaId);
        var payload = JsonDocument.Parse(recorded.Payload!).RootElement;
        Assert.Equal("AER-1", payload.GetProperty("ambition").GetString());
        Assert.Equal(3, payload.GetProperty("carried").GetArrayLength());
        Assert.Equal(0, payload.GetProperty("staying").GetArrayLength());

        var goal = (await h.ReadAsync()).Area(area).Goal!;
        Assert.Equal(("AER-1", "Alerts to TRL 4"), (goal.Board!.Key, goal.Board.Title));
        Assert.All(goal.Gap, g => Assert.True(g.Covered));
    }

    [Fact]
    public async Task AGoalWithNoDay_FilesAnAmbitionWithNoDueDate()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 3);
        await h.CapabilityAsync(area, 3);

        Assert.IsType<CreatedResult>((await h.Slot.PostSlot(area, default)).Result);

        Assert.Null((await h.Db.Issues.SingleAsync()).DueAt);
    }

    [Fact]
    public async Task ACapabilityAnotherAmbitionDrives_OrAnOpenEpicServes_Stays_AndAClosedEpicIsNotWorkBehindIt()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 5);
        var other = await h.IssueAsync("another", "ambition", h.Doing);
        var epic = await h.IssueAsync("an open epic", "epic", h.Doing);
        var closed = await h.IssueAsync("a closed epic", "epic", h.Done);

        var driven = await h.CapabilityAsync(area, 2, driver: other.Id);
        var served = await h.CapabilityAsync(area, 3);
        var wasServed = await h.CapabilityAsync(area, 4);
        var loose = await h.CapabilityAsync(area, 5);
        await h.LinkAsync(epic, served);
        await h.LinkAsync(closed, wasServed);

        var dto = Assert.IsType<AreaSlotDto>(Assert.IsType<CreatedResult>((await h.Slot.PostSlot(area, default)).Result).Value);

        // The one with a closed epic has nothing behind it, so it is taken on with the loose one.
        Assert.Equal([wasServed, loose], dto.CarriedIds);
        var moved = await h.Db.Capabilities.ToDictionaryAsync(c => c.Id);
        Assert.Equal(other.Id, moved[driven].IssueId);
        Assert.Null(moved[served].IssueId);

        var specification = (await h.Db.Issues.SingleAsync(i => i.Title == "Alerts to TRL 5")).Specification;
        Assert.Contains("AER-1", specification);
        Assert.Contains("AER-2", specification);
        Assert.Contains("takes on 2 of the 4", specification);

        var payload = JsonDocument.Parse((await h.Db.ProjectEvents.SingleAsync(e => e.Kind == EfHatchProjectEvent.GoalSlotted)).Payload!).RootElement;
        Assert.Equal([driven, served], payload.GetProperty("staying").EnumerateArray().Select(e => e.GetInt64()));
    }

    [Fact]
    public async Task AGapWithAllCovered_IsRefused_AndSoIsAFilingTwice()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 3);
        var driver = await h.IssueAsync("an ambition", "ambition", h.Doing);
        await h.CapabilityAsync(area, 3, driver: driver.Id);

        Assert.Equal(400, Status((await h.Slot.PostSlot(area, default)).Result!));
        Assert.Equal(1, await h.Db.Issues.CountAsync());

        var twice = await h.AreaAsync("Billing", goal: 2);
        await h.CapabilityAsync(twice, 2);
        Assert.IsType<CreatedResult>((await h.Slot.PostSlot(twice, default)).Result);
        var issues = await h.Db.Issues.CountAsync();
        Assert.Equal(400, Status((await h.Slot.PostSlot(twice, default)).Result!));
        Assert.Equal(issues, await h.Db.Issues.CountAsync());
    }

    [Fact]
    public async Task ARefusal_NamesWhatIsWrong_NoGoal_ThenAGoalMet_ThenNothingLeftToTake_AndAnUnknownAreaIsNotFound()
    {
        var h = await NewAsync();
        var none = await h.AreaAsync("None", goal: null);
        await h.CapabilityAsync(none, 3);
        var heading = await h.AreaAsync("Heading", goal: 4);
        await h.AreaAsync("Child", goal: null, parent: heading);

        var met = await h.AreaAsync("Met", goal: 3);
        await h.JudgeAsync(await h.CapabilityAsync(met, 2), EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(await h.CapabilityAsync(met, 3), EfHatchCapabilityVerdict.Holds);
        // A goal at or below the area's level reads as met however it was stored.
        var row = await h.Db.Areas.SingleAsync(a => a.Id == met);
        row.GoalLevel = 3;
        await h.Db.SaveChangesAsync();

        Assert.Contains("no goal", Assert.IsType<BadRequestObjectResult>((await h.Slot.PostSlot(none, default)).Result).Value!.ToString());
        Assert.Contains("no goal", Assert.IsType<BadRequestObjectResult>((await h.Slot.PostSlot(heading, default)).Result).Value!.ToString());
        Assert.Contains("meets its goal", Assert.IsType<BadRequestObjectResult>((await h.Slot.PostSlot(met, default)).Result).Value!.ToString());
        Assert.IsType<NotFoundResult>((await h.Slot.PostSlot(long.MaxValue, default)).Result);
        Assert.Empty(await h.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AKey_IsRefused_AndFilesNothingAndMovesNothing()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 3);
        var capability = await h.CapabilityAsync(area, 3);
        var events = await h.Db.ProjectEvents.CountAsync();
        h.ActAsKey();

        Assert.Equal(403, Status((await h.Slot.PostSlot(area, default)).Result!));

        h.ActAsPerson();
        Assert.Empty(await h.Db.Issues.ToListAsync());
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.Null((await h.Db.Capabilities.SingleAsync(c => c.Id == capability)).IssueId);
    }

    [Fact]
    public async Task ALadderedProject_FilesTheHouseName_BesideTrl()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 3);
        await h.CapabilityAsync(area, 3);
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.A);
        Assert.True(await LadderWrites.WriteAsync(
            h.Db, project,
            new LadderDto(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: "Shipped") }),
            0, "operator", Now, null, default));
        Assert.Equal("Shipped", Assert.Single(Assert.Single((await h.ReadAsync()).Projects).Areas).Goal!.LevelName);

        Assert.IsType<CreatedResult>((await h.Slot.PostSlot(area, default)).Result);

        var ambition = await h.Db.Issues.SingleAsync();
        Assert.Contains("to TRL 3 (Proof of concept)", ambition.Specification);
        Assert.DoesNotContain("Shipped", ambition.Specification);
    }

    [Fact]
    public async Task AnAreaThatIsClimbing_IsRefused_AndOneAtRestOrWithNoLadderIsNot()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 3);
        await h.CapabilityAsync(area, 3);
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = h.A, AreaId = area, RaisedByName = "a person", StartedAt = Now,
        };
        h.Db.AreaClimbs.Add(climb);
        var ladder = new EfHatchProjectLadder
        {
            ProjectId = h.A, Stages = "{}",
            Levels = JsonSerializer.Serialize(new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: "Shipped") }, LadderWrites.Json),
            Version = 1, UpdatedAt = Now, UpdatedBy = "a person",
        };
        h.Db.ProjectLadders.Add(ladder);
        await h.Db.SaveChangesAsync();

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Slot.PostSlot(area, default)).Result);
        Assert.Equal("Alerts is climbing to Level 3, so the climb files its work", refused.Value);
        Assert.Empty(await h.Db.Issues.ToListAsync());

        // At rest: its climb has ended.
        climb.EndedAt = Now;
        await h.Db.SaveChangesAsync();
        Assert.IsType<CreatedResult>((await h.Slot.PostSlot(area, default)).Result);

        // No ladder: an open row left behind holds nothing back.
        var other = await h.AreaAsync("Billing", goal: 3);
        await h.CapabilityAsync(other, 3);
        h.Db.AreaClimbs.Add(new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = h.A, AreaId = other, RaisedByName = "a person", StartedAt = Now,
        });
        h.Db.ProjectLadders.Remove(ladder);
        await h.Db.SaveChangesAsync();
        Assert.IsType<CreatedResult>((await h.Slot.PostSlot(other, default)).Result);
    }

    [Fact]
    public void TheSpecification_NamesTheAreaTheGoalAndItsDay_ListsTheGapByLevel_AndWhatStays()
    {
        var text = GoalSlot.Specification("Alerts", 5, "a level", new DateOnly(2027, 1, 2), [
            new(5, "Rate limits", null),
            new(3, "Email", "driven by AER-9"),
            new(4, "Paging", "served by AER-12, AER-14"),
        ]);

        Assert.StartsWith("Bring Alerts to TRL 5 (a level) by 2027-01-02.", text);
        Assert.True(text.IndexOf("TRL 3: Email", StringComparison.Ordinal) < text.IndexOf("TRL 5: Rate limits", StringComparison.Ordinal));
        Assert.Contains("takes on 1 of the 3", text);
        Assert.Contains("Email: driven by AER-9", text);
        Assert.Contains("Paging: served by AER-12, AER-14", text);
        Assert.Null(GoalSlot.Due(null));
    }

    private static int Status(IActionResult result) => Assert.IsAssignableFrom<ObjectResult>(result).StatusCode!.Value;

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AreaSlotController Slot { get; init; }
        public required int A { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Done { get; init; }

        private readonly EfPerson _person = new() { Name = "a person", CreatedAt = Now, UpdatedAt = Now };
        private int _issue = 100;

        public void ActAsKey()
        {
            Caller.Person = null;
            Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        }

        public void ActAsPerson()
        {
            Caller.Person = _person;
            Caller.ApiKey = null;
        }

        public async Task<ReadinessDto> ReadAsync() =>
            (await new ReadinessController(Db, new StubActorDirectory(), Caller, Time, RosterSeed.For(Db, RosterSeed.NewAppDb())).Get(null, null, default)).Value!;

        public async Task<long> AreaAsync(string name, int? goal, DateOnly? by = null, long? parent = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = A, ParentId = parent, Position = await Db.Areas.CountAsync() + 1, Name = name, GoalLevel = goal, GoalBy = by,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(area);
            await Db.SaveChangesAsync();
            return area.Id;
        }

        public async Task<long> CapabilityAsync(long area, int level, long? driver = null)
        {
            var capability = new EfHatchCapability
            {
                ProjectId = A, IssueId = driver, Position = driver is null ? null : 1, Statement = $"statement {level}", HowToTell = "run it",
                AreaId = area, Level = level, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(capability);
            await Db.SaveChangesAsync();
            return capability.Id;
        }

        public async Task JudgeAsync(long capability, string verdict)
        {
            Db.Add(new EfHatchCapabilityVerdict
            {
                CapabilityId = capability, Verdict = verdict, LookedAt = "the code", Sha = "abc1234", Author = "operator", CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue the harness numbers from 1, filed before the route's own.</summary>
        public async Task<EfHatchIssue> IssueAsync(string title, string type, int status)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = A, Number = ++_issue - 100, Type = type, Title = title, StatusId = status, Rank = _issue,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task LinkAsync(EfHatchIssue epic, long capability)
        {
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink { IssueId = epic.Id, CapabilityId = capability, Actor = "operator", At = Now });
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 90, IsTerminal = true };
        db.AddRange(a, todo, doing, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            Time = time,
            Slot = new AreaSlotController(db, time, caller, actors, new RankService(db), TestClaims.With()),
            A = a.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Done = done.Id,
        };
    }
}
