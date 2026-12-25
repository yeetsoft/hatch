using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/readiness/areas/{id}</c>: one area's page. What each field of the area says is <see cref="ReadinessTests"/>' and
/// <see cref="ReadinessCostTests"/>'; this is that the page answers the same area, with what stands around it. Who may see it
/// is <see cref="ScopeRouteMatrixTests"/>', and the statements it sends are <see cref="ReportReadCostTests"/>'.
/// </summary>
public class ReadinessAreaPageTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static ReadinessController Controller(ReadinessTests.Harness h) =>
        new(h.Db, new StubActorDirectory(), new StubCallerIdentity(), h.Time, RosterSeed.For(h.Db, RosterSeed.NewAppDb()));

    private static Task<ActionResult<ReadinessAreaPageDto>> AskAsync(ReadinessTests.Harness h, long area) =>
        Controller(h).GetAreaPage(area, new ProjectAccess(h.Db, new StubActorDirectory()), default);

    private static async Task<ReadinessAreaPageDto> ReadAsync(ReadinessTests.Harness h, long area)
    {
        var got = await AskAsync(h, area);
        return got.Value ?? throw new InvalidOperationException($"expected a page, got {got.Result}");
    }

    [Fact]
    public async Task TheArea_IsTheOne_TheReadinessReadAnswers()
    {
        var h = await ReadinessTests.NewAsync();
        await h.LadderAsync(h.A, new LadderDto(
            new Dictionary<string, string>(),
            new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard"), ["2"] = new(Name: "Sketched", Files: LadderFiles.Epic) }));
        var area = await h.AreaAsync("Alerts");

        await h.CapabilityAsync(area, 1, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(area, 2);
        await h.CapabilityAsync(area, 3, draft: true);
        await h.GoalAsync(area, 2, new DateOnly(2026, 12, 31));
        await h.NoteAsync(area, "Waiting on the forum.", "Ada", Start);

        var issue = await h.EpicAsync("Level 2 of Alerts", h.Doing);
        var climb = new EfHatchAreaClimb
        {
            Id = Guid.CreateVersion7(), ProjectId = h.A, AreaId = area, RaisedByName = "a person", StartedAt = Start, PlacedAt = Start,
        };
        h.Db.AreaClimbs.Add(climb);
        h.Db.AreaClimbIssues.Add(new EfHatchAreaClimbIssue
        {
            ClimbId = climb.Id, IssueId = issue.Id, ProjectId = h.A, AreaId = area, Level = 2, FiledAt = Start,
        });
        h.Db.AreaNumbers.Add(new EfHatchAreaNumber
        {
            ProjectId = h.A, AreaId = area, Name = "visits", Day = DateOnly.FromDateTime(Start.UtcDateTime), Value = 90,
            PostedBy = "a person", PostedAt = Start,
        });
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = issue.Id, SessionId = Guid.NewGuid().ToString("N"), StartedAt = Start.AddHours(-1), EndedAt = Start,
            DurationMs = 3_600_000, CostUsd = 12.5m, CreatedAt = Start,
        });
        await h.Db.SaveChangesAsync();

        var page = await ReadAsync(h, area);
        var whole = (await Controller(h).Get(h.A, h.Time.GetUtcNow().ToString("o"), default)).Value!;
        var listed = whole.Projects.Single().Areas.Single(a => a.Id == area);

        // Each part the page draws is there, so the comparison below is not of two empty areas.
        Assert.Equal(3, page.Area.Capabilities.Count);
        Assert.Single(page.Area.Capabilities, c => c.Draft);
        Assert.NotNull(page.Area.Goal);
        Assert.Equal(("Ada", Start), (page.Area.NoteBy, page.Area.NoteAt!.Value));
        Assert.Equal("climbing", page.Area.Climb!.State);
        Assert.Single(page.Area.Numbers!);
        Assert.NotEmpty(page.Area.Cost!.ByLevel);
        Assert.Equal(JsonSerializer.Serialize(listed), JsonSerializer.Serialize(page.Area));
        Assert.Equal(whole.Levels, page.Levels);
        Assert.Equal(whole.Stages, page.Stages);
        Assert.Equal(h.Time.GetUtcNow(), page.ReadAt);
    }

    [Fact]
    public async Task TheProject_CarriesItsLadder_AndEveryOneOfItsAreas()
    {
        var h = await ReadinessTests.NewAsync();
        await h.LadderAsync(h.A, new LadderDto(
            new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard") }));
        var alerts = await h.AreaAsync("Alerts");
        await h.AreaAsync("Billing");
        await h.AreaAsync("Pager", alerts);
        await h.AreaAsync("Elsewhere", project: h.B);
        await h.PitchAsync("Page the owner");

        var page = await ReadAsync(h, alerts);

        Assert.Equal(h.A, page.Project.Id);
        Assert.Equal("Heard", page.Project.Ladder!.Levels.Single(l => l.Level == 1).Name);
        Assert.Equal(["Alerts", "Pager", "Billing"], page.Project.Areas.Select(a => a.Name));
        // No foot: the page draws no proposals.
        Assert.Null(page.Project.Proposals);
        Assert.Null(page.Project.Allowance);
        Assert.Null(page.Project.StartedByAgents);
    }

    [Fact]
    public async Task AnAreaFromAPitch_AnswersThePitch_AndWhatItDrewOn()
    {
        var h = await ReadinessTests.NewAsync();
        var area = await h.AreaAsync("Agents");
        var seed = await h.PitchAsync("A seed", PitchSourceKinds.Outside, "forum");
        var pitch = await h.PitchAsync("Let agents start");
        h.Db.Set<EfHatchPitchSeed>().Add(new EfHatchPitchSeed { PitchId = pitch, SeedId = seed });
        (await h.Db.Areas.SingleAsync(a => a.Id == area)).PitchId = pitch;
        await h.Db.SaveChangesAsync();

        var page = await ReadAsync(h, area);

        Assert.Equal(pitch, page.Pitch!.Id);
        Assert.Equal("Let agents start", page.Pitch.Title);
        Assert.Equal([seed], page.Pitch.DrewOn!.Select(l => l.Id));
        Assert.Equal(new PitchAreaDto(area, "Agents"), page.Pitch.Area);
    }

    [Fact]
    public async Task AnAreaFromNoPitch_LeavesThePitchOut()
    {
        var h = await ReadinessTests.NewAsync();
        var area = await h.AreaAsync("Alerts");

        var page = await ReadAsync(h, area);

        Assert.Null(page.Pitch);
        var json = JsonSerializer.Serialize(page, JsonSerializerOptions.Web);
        Assert.DoesNotContain("\"pitch\"", json);
        Assert.Contains("\"path\":[]", json);
    }

    [Fact]
    public async Task ANestedArea_NamesTheOnesAbove_AndAHeadingHasNoLevel()
    {
        var h = await ReadinessTests.NewAsync();
        var platform = await h.AreaAsync("Platform");
        var pager = await h.AreaAsync("Pager", platform);

        var nested = await ReadAsync(h, pager);
        var heading = await ReadAsync(h, platform);

        Assert.Equal(["Platform"], nested.Path);
        Assert.Equal(0, nested.Area.Level);
        Assert.Empty(heading.Path);
        Assert.Null(heading.Area.Level);
    }

    [Fact]
    public async Task AnAreaThatIsNotThere_AndOneInAListProject_AreAbsentAlike()
    {
        var h = await ReadinessTests.NewAsync();
        var area = await h.AreaAsync("Alerts");

        Assert.IsType<NotFoundResult>((await AskAsync(h, area + 1)).Result);

        (await h.Db.Projects.SingleAsync(p => p.Id == h.A)).Kind = ProjectKinds.List;
        await h.Db.SaveChangesAsync();

        Assert.IsType<NotFoundResult>((await AskAsync(h, area)).Result);
    }
}
