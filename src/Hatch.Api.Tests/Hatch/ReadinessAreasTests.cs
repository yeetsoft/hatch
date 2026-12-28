using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/readiness/areas</c>: a page of area rows, narrowed and ordered, and every waiting pitch as a row of the same
/// shape. The rule of each field is <see cref="ReadinessTests"/>' and <see cref="ReadinessClimbReadTests"/>'; this is what a
/// row says of the areas as they stand, and how it is narrowed, ordered and paged. The statements it sends are
/// <see cref="ReportReadCostTests"/>'.
/// </summary>
public class ReadinessAreasTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A project with a ladder and these areas: <c>Alerts</c> climbing level 2 for its issue; <c>Billing</c> whose climb
    /// waits for shaping; <c>Quiet</c> at rest, with a goal whose day has passed; <c>Platform</c>, a heading, over
    /// <c>Pager</c>, at rest and much used; and <c>Agents</c>, which a key's yes started.
    /// </summary>
    private sealed class Scene
    {
        public required ReadinessTests.Harness H { get; init; }
        public long Alerts { get; set; }
        public long Billing { get; set; }
        public long Quiet { get; set; }
        public long Platform { get; set; }
        public long Pager { get; set; }
        public long Agents { get; set; }
        public EfHatchIssue AlertsIssue { get; set; } = null!;
        public long Pitch { get; set; }

        public async Task<ReadinessAreaListDto> ReadAsync(
            string[]? filter = null, string? used = null, string? search = null, string? order = null, bool desc = false,
            int offset = 0, int limit = 50, int? project = null)
        {
            var got = await ControllerAsync().GetAreas(project, filter?.ToList(), used, search, order, desc, offset, limit, default);
            return got.Value ?? throw new InvalidOperationException($"expected a page, got {got.Result}");
        }

        public ReadinessController ControllerAsync() =>
            new(H.Db, new StubActorDirectory(), new StubCallerIdentity(), H.Time, RosterSeed.For(H.Db, RosterSeed.NewAppDb()));

        public async Task<string?> RefusedAsync(string[]? filter = null, string? used = null, string? order = null, int offset = 0, int limit = 50)
        {
            var got = await ControllerAsync().GetAreas(null, filter?.ToList(), used, null, order, false, offset, limit, default);
            return (got.Result as BadRequestObjectResult)?.Value as string;
        }
    }

    private static async Task<Scene> SceneAsync()
    {
        var h = await ReadinessTests.NewAsync();
        var ladder = new LadderDto(
            new Dictionary<string, string>(),
            new Dictionary<string, LadderLevelDto>
            {
                ["1"] = new(Name: "Heard"), ["2"] = new(Name: "Sketched", Files: LadderFiles.Epic), ["3"] = new(Name: "Built", Files: LadderFiles.Epic),
            });
        await h.LadderAsync(h.A, ladder);
        h.Db.Playbooks.Add(new EfHatchPlaybook
        {
            FromStatusId = h.Doing, ToStatusId = h.Done, Types = "epic", Shape = EfHatchPlaybook.AnyShape,
            Model = "sonnet", Effort = "medium", CreatedAt = Start, UpdatedAt = Start,
        });
        await h.Db.SaveChangesAsync();

        var s = new Scene { H = h };
        s.Alerts = await h.AreaAsync("Alerts");
        s.Billing = await h.AreaAsync("Billing");
        s.Quiet = await h.AreaAsync("Quiet");
        s.Platform = await h.AreaAsync("Platform");
        s.Pager = await h.AreaAsync("Pager", s.Platform);
        s.Agents = await h.AreaAsync("Agents");

        // Alerts: level 1, a goal of 3, a level 2 capability that does not hold, and an open issue for level 2.
        await h.CapabilityAsync(s.Alerts, 1, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(s.Alerts, 2);
        await h.GoalAsync(s.Alerts, 3, null);
        s.AlertsIssue = await h.EpicAsync("Level 2 of Alerts", h.Doing);
        var climb = await ClimbAsync(h, s.Alerts);
        h.Db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb, IssueId = s.AlertsIssue.Id, ProjectId = h.A, AreaId = s.Alerts, Level = 2, FiledAt = Start,
        });
        await h.Db.SaveChangesAsync();
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = s.AlertsIssue.Id, SessionId = Guid.NewGuid().ToString("N"), StartedAt = Start.AddHours(-1), EndedAt = Start,
            DurationMs = 3_600_000, CostUsd = 12.5m, CreatedAt = Start,
        });
        await h.Db.SaveChangesAsync();

        // Billing: level 1 with a goal of 3, nothing written at level 2, and a climb: it waits for the level to be shaped.
        await h.CapabilityAsync(s.Billing, 1, EfHatchCapabilityVerdict.Holds);
        await h.GoalAsync(s.Billing, 3, null);
        await ClimbAsync(h, s.Billing);

        // Quiet: level 1, a goal of 3 whose day has passed.
        await h.CapabilityAsync(s.Quiet, 1, EfHatchCapabilityVerdict.Holds);
        await h.GoalAsync(s.Quiet, 3, new DateOnly(2026, 12, 1));

        // Pager: level 2, much used: a number, and the same a week before.
        await h.CapabilityAsync(s.Pager, 1, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(s.Pager, 2, EfHatchCapabilityVerdict.Holds);
        h.Db.AreaLevels.AddRange(
            new EfHatchAreaLevel { ProjectId = h.A, AreaId = s.Pager, Level = 1, At = Start.AddDays(-10), Cause = "verdict" },
            new EfHatchAreaLevel { ProjectId = h.A, AreaId = s.Pager, Level = 2, At = Start.AddDays(-3), Cause = "verdict" });

        // Agents: level 1, filed from a pitch a key's yes started.
        await h.CapabilityAsync(s.Agents, 1, EfHatchCapabilityVerdict.Holds);
        var pitch = ReadinessTests.Harness.Pitch(h.A, "Let agents start", PitchSourceKinds.Key, "ci", 1, Start.AddDays(-2));
        pitch.State = PitchStates.Filed;
        h.Db.Pitches.Add(pitch);
        await h.Db.SaveChangesAsync();
        h.Db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = pitch.Id, Actor = "ci", ByKey = true, Call = PitchCalls.Yes, At = Start.AddDays(-1), Started = true, Reason = "Small and safe" });
        (await h.Db.Areas.SingleAsync(a => a.Id == s.Agents)).PitchId = pitch.Id;
        await h.Db.SaveChangesAsync();

        await NumberAsync(h, s.Pager, "visits", Start, 90);
        await NumberAsync(h, s.Pager, "visits", Start.AddDays(-7), 60);
        await NumberAsync(h, s.Pager, "visits", Start.AddDays(-28), 10);
        await NumberAsync(h, s.Quiet, "visits", Start, 5);
        await NumberAsync(h, s.Alerts, "visits", Start, 50);
        await NumberAsync(h, s.Billing, "visits", Start, 40);
        await NumberAsync(h, s.Agents, "visits", Start, 1);

        s.Pitch = await h.PitchAsync("Page the owner", PitchSourceKinds.Outside, "forum", asked: 2, filedAt: Start.AddDays(-1));
        return s;
    }

    private static async Task<Guid> ClimbAsync(ReadinessTests.Harness h, long area)
    {
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = h.A, AreaId = area, RaisedByName = "a person", StartedAt = Start, PlacedAt = Start,
        };
        h.Db.AreaClimbs.Add(climb);
        await h.Db.SaveChangesAsync();
        return climb.Id;
    }

    private static async Task NumberAsync(ReadinessTests.Harness h, long area, string name, DateTimeOffset at, decimal value)
    {
        h.Db.AreaNumbers.Add(new EfHatchAreaNumber
        {
            ProjectId = h.A, AreaId = area, Name = name, Day = DateOnly.FromDateTime(at.UtcDateTime), Value = value, PostedBy = "a person", PostedAt = at,
        });
        await h.Db.SaveChangesAsync();
    }

    private static string[] Names(ReadinessAreaListDto page) => page.Rows.Select(r => r.Name).ToArray();

    [Fact]
    public async Task EveryArea_IsARow_InTheCharts_Order_AndTotalCountsThem()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync();

        Assert.Equal(["Alerts", "Billing", "Quiet", "Platform", "Pager", "Agents"], Names(page));
        Assert.Equal(6, page.Total);
        Assert.All(page.Rows, r => Assert.Equal("area", r.Kind));
        Assert.All(page.Rows, r => Assert.Equal("AER", r.ProjectKey));
    }

    [Fact]
    public async Task ARow_SaysWhereTheAreaStands_InTheLaddersWords()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync();
        var alerts = page.Rows.Single(r => r.Id == s.Alerts);

        Assert.Equal(1, alerts.Level);
        Assert.Equal("Heard", alerts.LevelName);
        Assert.Equal(new ReadinessRowGoalDto(3, "Built", null, false, false), alerts.Goal);
        Assert.Equal("climbing", alerts.Climb!.State);
        Assert.Equal(2, alerts.Climb.Level);
        Assert.Equal("AER-1", alerts.Climb.IssueKey);
        Assert.Equal(new ReadinessCostDto(12.5m, 0), alerts.Cost);
        Assert.False(alerts.Heading);
        Assert.Empty(alerts.Path!);
        Assert.Null(alerts.ParentId);
        Assert.Null(alerts.WaitsOn);
        Assert.Null(alerts.Proposal);
    }

    [Fact]
    public async Task ARowUnderAnother_NamesTheOnesAbove_AndAHeadingHasNoLevel()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync();
        var pager = page.Rows.Single(r => r.Id == s.Pager);
        var heading = page.Rows.Single(r => r.Id == s.Platform);

        Assert.Equal(s.Platform, pager.ParentId);
        Assert.Equal(["Platform"], pager.Path);
        Assert.True(heading.Heading);
        Assert.Null(heading.Level);
        Assert.Null(heading.LevelName);
        Assert.Null(heading.WaitsOn);
        Assert.Null(heading.MovedAt);
    }

    [Fact]
    public async Task ANumber_CarriesItsValues_SevenAndTwentyEightDaysBefore()
    {
        var s = await SceneAsync();

        var pager = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Pager);

        var visits = Assert.Single(pager.Numbers!);
        Assert.Equal(new ReadinessNumberDto("visits", new DateOnly(2026, 12, 18), 90, 60, 10), visits);
    }

    [Fact]
    public async Task MovedAt_IsTheNewestLevelHistoryRow()
    {
        var s = await SceneAsync();

        var pager = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Pager);

        Assert.Equal(Start.AddDays(-3), pager.MovedAt);
    }

    [Fact]
    public async Task AnAreaWaitsOnAPerson_ForAShapingAskNobodyMade_AndForAGoalPastItsDay()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync();

        var billing = page.Rows.Single(r => r.Id == s.Billing);
        Assert.Equal("waiting", billing.Climb!.State);
        Assert.Equal(new ReadinessWaitsOnDto("person", billing.Climb.Reason!), billing.WaitsOn);
        Assert.Equal(new ReadinessWaitsOnDto("person", "Its goal's day has passed."), page.Rows.Single(r => r.Id == s.Quiet).WaitsOn);
    }

    [Fact]
    public async Task AClimbWaitingForShaping_DoesNotWaitOnAPerson_OnceTheAskIsMade()
    {
        var s = await SceneAsync();
        await s.H.ShapingAsync(s.Billing);

        var billing = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Billing);

        Assert.Equal("waiting", billing.Climb!.State);
        Assert.Equal("waiting", billing.Shaping!.State);
        Assert.Null(billing.WaitsOn);
    }

    [Fact]
    public async Task AnAreaWaitsOnAPerson_WhereACapabilityInItsGapDoes()
    {
        var s = await SceneAsync();
        var epic = await s.H.EpicAsync("Work on Alerts", s.H.Doing, held: true);
        var capability = await s.H.Db.Capabilities.SingleAsync(c => c.AreaId == s.Alerts && c.Level == 2);
        await s.H.LinkAsync(epic, capability.Id);

        var alerts = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Alerts);

        Assert.Equal(new ReadinessWaitsOnDto("person", "A question, a hold or a flag on its work waits for somebody."), alerts.WaitsOn);
    }

    [Fact]
    public async Task AStartByAKey_IsOnTheRowOfTheAreaItWasFiledAs()
    {
        var s = await SceneAsync();

        var agents = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Agents);

        Assert.Equal("Let agents start", agents.StartedByAgent!.Title);
        Assert.Equal("ci", agents.StartedByAgent.Key);
        Assert.Equal(PitchCalls.Yes, agents.StartedByAgent.Call);
        Assert.Equal(Start.AddDays(-1), agents.StartedByAgent.At);
    }

    [Fact]
    public async Task AStartByAKey_CarriesTheReasonItGave_AndLeavesItOutWhereItGaveNone()
    {
        var s = await SceneAsync();

        var agents = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Agents);
        Assert.Equal("Small and safe", agents.StartedByAgent!.Reason);

        var json = System.Text.Json.JsonSerializer.Serialize(agents.StartedByAgent, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Contains("\"reason\":\"Small and safe\"", json);

        var verdict = await s.H.Db.PitchVerdicts.SingleAsync(v => v.Started);
        verdict.Reason = null;
        await s.H.Db.SaveChangesAsync();

        var without = (await s.ReadAsync()).Rows.Single(r => r.Id == s.Agents).StartedByAgent!;
        Assert.Null(without.Reason);
        Assert.DoesNotContain("reason", System.Text.Json.JsonSerializer.Serialize(without, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
    }

    [Fact]
    public async Task EachNarrowing_KeepsTheAreasItNames()
    {
        var s = await SceneAsync();

        Assert.Equal(["Billing", "Quiet"], Names(await s.ReadAsync(["waiting-on-person"])));
        Assert.Equal(["Alerts"], Names(await s.ReadAsync(["climbing"])));
        Assert.Equal(["Billing"], Names(await s.ReadAsync(["waiting-to-climb"])));
        Assert.Equal(["Quiet", "Pager", "Agents"], Names(await s.ReadAsync(["at-rest"])));
        Assert.Equal(["Agents"], Names(await s.ReadAsync(["started-by-agent"])));
    }

    [Fact]
    public async Task MuchUsedAtRest_IsTheTopQuarterOfTheNumber_AndOnlyWhereTheAreaIsAtRest()
    {
        var s = await SceneAsync();

        // Six areas hold visits, so two are the top quarter: Pager (90) and Alerts (50). Alerts is climbing.
        Assert.Equal(["Pager"], Names(await s.ReadAsync(["much-used-at-rest"], used: "visits")));
        Assert.Empty((await s.ReadAsync(["much-used-at-rest"], used: "nobody posts this")).Rows);
    }

    [Fact]
    public async Task AreasHeldByTwoNarrowings_AreTheOnesInBoth()
    {
        var s = await SceneAsync();

        Assert.Equal(["Quiet"], Names(await s.ReadAsync(["waiting-on-person", "at-rest"])));
        Assert.Empty((await s.ReadAsync(["climbing", "at-rest"])).Rows);
    }

    [Fact]
    public async Task HasProposal_IsTheProposalsView_NoAreaRows_AndTheFootWhole()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync(["has-proposal"]);

        Assert.Empty(page.Rows);
        Assert.Equal(0, page.Total);
        Assert.Equal(s.Pitch, Assert.Single(page.Proposals).Id);
    }

    [Fact]
    public async Task ABadFilterOrderOrPage_Is400_WithASentence()
    {
        var s = await SceneAsync();

        Assert.Contains("waiting-on-person", await s.RefusedAsync(["nonsense"]));
        Assert.Contains("used", await s.RefusedAsync(["much-used-at-rest"]));
        Assert.Contains("order", await s.RefusedAsync(order: "size"));
        Assert.NotNull(await s.RefusedAsync(offset: -1));
        Assert.NotNull(await s.RefusedAsync(limit: 0));
        Assert.NotNull(await s.RefusedAsync(limit: 201));
        Assert.Null(await s.RefusedAsync(limit: 200));
    }

    [Fact]
    public async Task Search_KeepsTheAreasWhoseNameOrWhoseParentsNameHoldsTheText_InAnyCase()
    {
        var s = await SceneAsync();

        Assert.Equal(["Alerts"], Names(await s.ReadAsync(search: "LERT")));
        Assert.Equal(["Platform", "Pager"], Names(await s.ReadAsync(search: "platform")));
        Assert.Equal(["Pager"], Names(await s.ReadAsync(["at-rest"], search: "platform")));
    }

    [Fact]
    public async Task Rows_AreOrderedByLevelGoalCostAndMoved_WithNothingToCompareLast()
    {
        var s = await SceneAsync();

        // Levels: Alerts 1, Billing 1, Quiet 1, Pager 2, Agents 1; the heading has none.
        Assert.Equal(["Alerts", "Billing", "Quiet", "Agents", "Pager", "Platform"], Names(await s.ReadAsync(order: "level")));
        Assert.Equal(["Pager", "Alerts", "Billing", "Quiet", "Agents", "Platform"], Names(await s.ReadAsync(order: "level", desc: true)));
        Assert.Equal(["Alerts", "Billing", "Quiet", "Platform", "Pager", "Agents"], Names(await s.ReadAsync(order: "goal")));
        Assert.Equal(["Billing", "Quiet", "Platform", "Pager", "Agents", "Alerts"], Names(await s.ReadAsync(order: "cost")));
        Assert.Equal("Pager", (await s.ReadAsync(order: "moved")).Rows[0].Name);
        Assert.Equal("Pager", (await s.ReadAsync(order: "moved", desc: true)).Rows[0].Name);
        Assert.Equal(["Agents", "Pager", "Platform", "Quiet", "Billing", "Alerts"], Names(await s.ReadAsync(desc: true)));
    }

    [Fact]
    public async Task APage_IsTheRowsFromTheOffset_AndTotalStillCountsEveryMatch()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync(offset: 2, limit: 3);

        Assert.Equal(["Quiet", "Platform", "Pager"], Names(page));
        Assert.Equal(6, page.Total);
        Assert.Empty((await s.ReadAsync(offset: 6)).Rows);
        Assert.Equal(3, (await s.ReadAsync(["at-rest"], limit: 1)).Total);
    }

    [Fact]
    public async Task EveryWaitingPitch_IsAListedProposal_WithItsLevel_BeyondTwoHundred()
    {
        var s = await SceneAsync();
        for (var i = 0; i < 210; i++) await s.H.PitchAsync($"Idea {i}", PitchSourceKinds.Person, "Ada", filedAt: Start.AddMinutes(-i));

        var page = await s.ReadAsync(limit: 1);

        Assert.Equal(211, page.Proposals.Count);
        Assert.All(page.Proposals, p => Assert.Equal("proposal", p.Kind));
        Assert.All(page.Proposals, p => Assert.Equal("AER", p.ProjectKey));
        var outside = page.Proposals.Single(p => p.Id == s.Pitch);
        Assert.Equal("Page the owner", outside.Name);
        Assert.Equal(1, outside.Level);
        Assert.Equal("Heard", outside.LevelName);
        Assert.Equal(new ReadinessRowProposalDto(PitchSourceKinds.Outside, "forum", 2, Start.AddDays(-1), new PitchAgentsDto(0, 0, 0)), outside.Proposal);
        Assert.Equal(2, page.Proposals.First(p => p.Name == "Idea 0").Level);
        Assert.Null(outside.Climb);
        Assert.Null(outside.Heading);
    }

    [Fact]
    public async Task AWaitingPitchOfAProjectWithNoLadder_IsAProposalWithNoLevel_AndTheReadinessReadListsNone()
    {
        var s = await SceneAsync();
        var ladderless = await s.H.PitchAsync("An idea where there is no ladder", PitchSourceKinds.Person, "Ada", project: s.H.B);

        var page = await s.ReadAsync();

        var row = page.Proposals.Single(p => p.Id == ladderless);
        Assert.Equal("proposal", row.Kind);
        Assert.Equal("An idea where there is no ladder", row.Name);
        Assert.NotEqual("AER", row.ProjectKey);
        Assert.Null(row.Level);
        Assert.Null(row.LevelName);
        Assert.NotNull(row.Proposal);
        var json = System.Text.Json.JsonSerializer.Serialize(row, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("level", json, StringComparison.OrdinalIgnoreCase);

        // The laddered project's pitch is still in the list, with its level.
        Assert.Equal(1, page.Proposals.Single(p => p.Id == s.Pitch).Level);

        // Only the project named, then, reads its own.
        Assert.Equal([ladderless], (await s.ReadAsync(project: s.H.B)).Proposals.Select(p => p.Id));

        var read = (await s.ControllerAsync().Get(null, null, default)).Value!;
        Assert.Null(read.Project(s.H.B).Proposals);
        Assert.Null(read.Project(s.H.B).ProposalsMore);
        Assert.Single(read.Project(s.H.A).Proposals!);
    }

    [Fact]
    public async Task NarrowingTheAreas_LeavesTheProposalsAlone()
    {
        var s = await SceneAsync();

        var page = await s.ReadAsync(["climbing"], search: "nothing is called this");

        Assert.Empty(page.Rows);
        Assert.Single(page.Proposals);
    }

    [Fact]
    public async Task ACallerSeesTheAreasOfTheirProjectsOnly_AndAProjectOutOfScopeIs404()
    {
        var s = await SceneAsync();
        var theirs = await s.H.AreaAsync("Theirs", project: s.H.B);
        await s.H.CapabilityAsync(theirs, 2, EfHatchCapabilityVerdict.Holds);

        var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int> { s.H.A }),
        };
        await using var db = new HatchContext(s.H.Options, scope);
        var controller = new ReadinessController(db, new StubActorDirectory(), new StubCallerIdentity(), s.H.Time, RosterSeed.For(db, RosterSeed.NewAppDb()));

        var page = (await controller.GetAreas(null, null, null, null, null, false, 0, 50, default)).Value!;
        Assert.DoesNotContain("Theirs", page.Rows.Select(r => r.Name));
        Assert.Equal(6, page.Total);
        Assert.IsType<NotFoundResult>((await controller.GetAreas(s.H.B, null, null, null, null, false, 0, 50, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.GetAreas(999_999, null, null, null, null, false, 0, 50, default)).Result);

        // Everything in scope sees both, and projectId narrows to one.
        var all = await s.ReadAsync();
        Assert.Equal(7, all.Total);
        Assert.Equal(["Theirs"], Names(await s.ReadAsync(project: s.H.B)));
    }

    [Fact]
    public async Task AProject_CarriesItsLimit_HowManyAreasClimb_AndWhatALevelCost()
    {
        var s = await SceneAsync();
        (await s.H.Db.Projects.SingleAsync(p => p.Id == s.H.A)).AreasClimbingAtOnce = 5;
        // Alerts reached level 2, with its priced session, and fell back.
        s.H.Db.AreaLevels.AddRange(
            new EfHatchAreaLevel { ProjectId = s.H.A, AreaId = s.Alerts, Level = 2, At = Start.AddDays(-5), Cause = "verdict" },
            new EfHatchAreaLevel { ProjectId = s.H.A, AreaId = s.Alerts, Level = 1, At = Start.AddDays(-4), Cause = "verdict" });
        await s.H.Db.SaveChangesAsync();

        var project = Assert.Single((await s.ReadAsync()).Projects);

        Assert.Equal(s.H.A, project.Id);
        Assert.Equal("AER", project.Key);
        Assert.Equal(5, project.AreasClimbingAtOnce);
        Assert.Equal(1, project.AreasClimbing);
        Assert.Equal(90, project.LevelCostDays);
        Assert.Equal([new ReadinessUsualCostDto(2, 12.5m, 1)], project.LevelCosts);
        var chart = (await s.ControllerAsync().Get(s.H.A, null, default)).Value!;
        Assert.Equal(Assert.Single(chart.Projects).LevelCosts, project.LevelCosts);

        // The count is the project's, not the narrowed page's.
        Assert.Equal(1, Assert.Single((await s.ReadAsync(["at-rest"])).Projects).AreasClimbing);
    }

    [Fact]
    public async Task AProjectWithNoLadder_CarriesItsIdAndKeyAlone_AndOneWithNoClimbCountsNone()
    {
        var s = await SceneAsync();
        await s.H.AreaAsync("Theirs", project: s.H.B);

        var bare = Assert.Single((await s.ReadAsync(project: s.H.B)).Projects);

        Assert.Equal(s.H.B, bare.Id);
        Assert.Null(bare.AreasClimbingAtOnce);
        Assert.Null(bare.AreasClimbing);
        Assert.Null(bare.LevelCosts);
        Assert.Null(bare.LevelCostDays);
        Assert.Equal(
            $$"""{"Id":{{s.H.B}},"Key":"{{bare.Key}}"}""", System.Text.Json.JsonSerializer.Serialize(bare));

        await s.H.LadderAsync(s.H.B, new LadderDto(
            new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard") }));

        var laddered = Assert.Single((await s.ReadAsync(project: s.H.B)).Projects);

        Assert.Equal(0, laddered.AreasClimbing);
        Assert.NotNull(laddered.AreasClimbingAtOnce);
        Assert.Empty(laddered.LevelCosts!);
        Assert.Equal(90, laddered.LevelCostDays);
    }

    [Fact]
    public async Task Projects_AreThoseWithARowOnThePageOrAWaitingPitch()
    {
        var s = await SceneAsync();
        await s.H.AreaAsync("Theirs", project: s.H.B);
        var theirs = (await s.ReadAsync(project: s.H.B)).Projects.Single().Key;

        Assert.Equal(new[] { "AER", theirs }.Order(), (await s.ReadAsync()).Projects.Select(p => p.Key));
        // Off the page, or narrowed away, with no waiting pitch.
        Assert.Equal(["AER"], (await s.ReadAsync(limit: 1)).Projects.Select(p => p.Key));
        Assert.Equal(["AER"], (await s.ReadAsync(["climbing"])).Projects.Select(p => p.Key));
        // A waiting pitch is enough.
        Assert.Equal(["AER"], (await s.ReadAsync(["has-proposal"])).Projects.Select(p => p.Key));
        Assert.Equal([theirs], (await s.ReadAsync(project: s.H.B)).Projects.Select(p => p.Key));
    }

    [Fact]
    public async Task ARow_CountsItsDrafts_AtEachLevelLowestFirst_AndLeavesThemOutWhereThereAreNone()
    {
        var s = await SceneAsync();
        await s.H.CapabilityAsync(s.Billing, 6, draft: true);
        await s.H.CapabilityAsync(s.Billing, 5, draft: true);
        await s.H.CapabilityAsync(s.Billing, 5, draft: true);

        var rows = (await s.ReadAsync()).Rows;
        var drafts = rows.Single(r => r.Id == s.Billing).Drafts!;

        Assert.Equal([(5, 2), (6, 1)], drafts.Select(d => (d.Level, d.Count)));
        Assert.Null(rows.Single(r => r.Id == s.Alerts).Drafts);
        Assert.DoesNotContain("drafts", System.Text.Json.JsonSerializer.Serialize(rows.Single(r => r.Id == s.Alerts)));
    }

    [Fact]
    public async Task TheRead_LeavesTheReadinessReadAsItWas()
    {
        var s = await SceneAsync();

        var before = System.Text.Json.JsonSerializer.Serialize((await s.ControllerAsync().Get(null, null, default)).Value!.Projects);
        await s.ReadAsync();
        var after = System.Text.Json.JsonSerializer.Serialize((await s.ControllerAsync().Get(null, null, default)).Value!.Projects);

        Assert.Equal(before, after);
        Assert.False(s.H.Db.ChangeTracker.Entries().Any(e => e.State is EntityState.Modified or EntityState.Added));
    }
}
