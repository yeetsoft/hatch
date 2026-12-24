using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>POST /api/projects/{id}/areas/shape</c> and <c>DELETE /api/areas/{id}/shape</c>: asking, what each area
/// answers, the day's limit, and withdrawing. Filing itself is <see cref="ShapingJobTests"/>'s.
/// </summary>
public class AreaShapeRoutesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AreasController Areas { get; init; }
        public required int ProjectId { get; init; }
        public required int Draft { get; init; }
        public required int Review { get; init; }

        public Task<ActionResult<AreaShapeOutcomeDto[]>> AskAsync(params long[] areaIds) =>
            Areas.PostShape(ProjectId, new AreaShapeRequest(areaIds), new RankService(Db), default);

        public async Task<long> AreaAsync(string name, long? parent = null, int? goal = null, int? level = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = ProjectId, ParentId = parent, Position = await Db.Areas.CountAsync(a => a.ParentId == parent) + 1,
                Name = name, GoalLevel = goal, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(area);
            await Db.SaveChangesAsync();

            if (level is { } held)
            {
                var capability = new EfHatchCapability
                {
                    ProjectId = ProjectId, Position = null, Statement = "it works", HowToTell = "run it", AreaId = area.Id, Level = held,
                    CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
                };
                Db.Add(capability);
                await Db.SaveChangesAsync();
                Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
                {
                    CapabilityId = capability.Id, Verdict = EfHatchCapabilityVerdict.Holds, LookedAt = "the code",
                    Sha = "abc1234", Author = "operator", CreatedAt = Now,
                });
                await Db.SaveChangesAsync();
            }

            return area.Id;
        }

        public Task<List<EfHatchProjectEvent>> Events(string kind) =>
            Db.ProjectEvents.AsNoTracking().Where(e => e.Kind == kind).OrderBy(e => e.Id).ToListAsync();

        public void ByKey() { Caller.Person = null; Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now }; }
    }

    private static async Task<Harness> NewAsync(int limit = 5, bool withRow = true)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var draft = new EfHatchStatus { Name = "draft", SortOrder = 10 };
        var review = new EfHatchStatus { Name = "in review", SortOrder = 20 };
        db.AddRange(draft, review);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now, ShapingDailyLimit = limit };
        db.Add(project);
        await db.SaveChangesAsync();
        if (withRow)
        {
            db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = draft.Id, ToStatusId = review.Id, Types = "shaping", Shape = EfHatchPlaybook.AnyShape,
                Model = "sonnet", Effort = "medium", CreatedAt = Now, UpdatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        var time = new FakeTimeProvider(Now);
        var personId = Guid.NewGuid();
        var caller = new StubCallerIdentity { Person = new EfPerson { Id = personId, Name = "Ada", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory { Me = new Actor(ActorKind.Person, personId, "Ada") };

        return new Harness
        {
            Db = db, Caller = caller, Time = time, Areas = new AreasController(db, actors, caller, time),
            ProjectId = project.Id, Draft = draft.Id, Review = review.Id,
        };
    }

    private static AreaShapeOutcomeDto[] Outcomes(ActionResult<AreaShapeOutcomeDto[]> result) => result.Value!;

    [Fact]
    public async Task EightAsked_WithALimitOfFive_FiveAreFiled_AndThreeWait()
    {
        var h = await NewAsync(limit: 5);
        var ids = new List<long>();
        for (var i = 1; i <= 8; i++) ids.Add(await h.AreaAsync($"Area {i}"));

        var answers = Outcomes(await h.AskAsync([.. ids]));

        Assert.Equal(ids, answers.Select(a => a.AreaId));
        Assert.Equal(["filed", "filed", "filed", "filed", "filed", "waiting", "waiting", "waiting"], answers.Select(a => a.Outcome));
        Assert.Equal(["AER-1", "AER-2", "AER-3", "AER-4", "AER-5"], answers.Take(5).Select(a => a.IssueKey));
        Assert.All(answers.Skip(5), a => Assert.Contains("limit", a.Sentence));
        Assert.Equal(8, await h.Db.AreaShapings.CountAsync());
        Assert.Equal(8, (await h.Events(EfHatchProjectEvent.ShapingAsked)).Count);
        Assert.Equal(5, (await h.Events(EfHatchProjectEvent.ShapingFiled)).Count);
    }

    [Fact]
    public async Task AnAsk_StampsOneTimeAndTheCallersName_AndWritesAShapingAskedEvent()
    {
        var h = await NewAsync();
        var one = await h.AreaAsync("One");
        var two = await h.AreaAsync("Two");

        await h.AskAsync(one, two);

        var rows = await h.Db.AreaShapings.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal((Now, "Ada"), (r.RequestedAt, r.RequestedBy)));
        var asked = await h.Events(EfHatchProjectEvent.ShapingAsked);
        Assert.Equal([one, two], asked.Select(e => e.AreaId));
        var payload = JsonDocument.Parse(asked[0].Payload!).RootElement;
        Assert.Equal(rows[0].Id, payload.GetProperty("shapingId").GetInt64());
        Assert.Equal("Ada", payload.GetProperty("by").GetString());
        Assert.All(asked, e => Assert.Equal("Ada", e.Actor));
    }

    [Fact]
    public async Task AHeading_AnAreaAtNine_AndAGoalOfNine_AreRefused_WhileTheRestAreFiled()
    {
        var h = await NewAsync();
        var parent = await h.AreaAsync("Parent");
        await h.AreaAsync("Child", parent, level: 2);
        var top = await h.AreaAsync("Top", level: 9);
        var aimed = await h.AreaAsync("Aimed", goal: 9, level: 3);
        var fine = await h.AreaAsync("Fine", level: 4);

        var answers = Outcomes(await h.AskAsync(parent, top, aimed, fine));

        Assert.Equal(["refused", "refused", "refused", "filed"], answers.Select(a => a.Outcome));
        Assert.All(answers.Take(3), a => Assert.False(string.IsNullOrWhiteSpace(a.Sentence)));
        Assert.Contains("heading", answers[0].Sentence);
        Assert.Equal("AER-1", answers[3].IssueKey);
        Assert.Single(await h.Db.AreaShapings.ToListAsync());
        Assert.Single(await h.Events(EfHatchProjectEvent.ShapingAsked));
    }


    [Fact]
    public async Task AnAreaWithAreasUnderIt_ButCapabilitiesOfItsOwn_IsNotAHeading_AndIsFiled()
    {
        var h = await NewAsync();
        var parent = await h.AreaAsync("Parent", level: 3);
        await h.AreaAsync("Child", parent, level: 2);

        var answer = Assert.Single(Outcomes(await h.AskAsync(parent)));

        Assert.Equal("filed", answer.Outcome);
    }
    [Fact]
    public async Task AnAreaOfAnotherProject_IsRefused()
    {
        var h = await NewAsync();
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        h.Db.Add(other);
        await h.Db.SaveChangesAsync();
        var foreign = new EfHatchArea { ProjectId = other.Id, Position = 1, Name = "Foreign", CreatedBy = "x", CreatedAt = Now, UpdatedAt = Now };
        h.Db.Add(foreign);
        await h.Db.SaveChangesAsync();

        var answers = Outcomes(await h.AskAsync(foreign.Id, 999_999));

        Assert.All(answers, a => Assert.Equal("refused", a.Outcome));
        Assert.Empty(h.Db.AreaShapings);
    }

    [Fact]
    public async Task AnAreaInFlight_AnswersAlready_AndWritesNothing()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Area");
        await h.AskAsync(area);
        var events = await h.Db.ProjectEvents.CountAsync();

        var answers = Outcomes(await h.AskAsync(area));

        Assert.Equal("already", Assert.Single(answers).Outcome);
        Assert.Equal(events, await h.Db.ProjectEvents.CountAsync());
        Assert.Single(await h.Db.AreaShapings.ToListAsync());
    }

    [Fact]
    public async Task AnAreaWhoseTicketIsInReview_CanBeAskedAgain()
    {
        var h = await NewAsync(limit: 5);
        var area = await h.AreaAsync("Area");
        var first = Assert.Single(Outcomes(await h.AskAsync(area)));
        var ticket = await h.Db.Issues.SingleAsync();
        Assert.Equal(first.IssueKey, $"AER-{ticket.Number}");

        ticket.StatusId = h.Review;
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromMinutes(1));

        var again = Assert.Single(Outcomes(await h.AskAsync(area)));

        Assert.Equal("filed", again.Outcome);
        Assert.Equal(2, await h.Db.AreaShapings.CountAsync());
    }

    [Fact]
    public async Task AskedTwiceInOneCall_IsAskedOnce()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Area");

        var answers = Outcomes(await h.AskAsync(area, area));

        Assert.Single(answers);
        Assert.Single(await h.Db.AreaShapings.ToListAsync());
    }

    [Fact]
    public async Task WithNoShapingPlaybookRow_TheAskIs400NamingThePlaybooksPage_AndWritesNothing()
    {
        var h = await NewAsync(withRow: false);
        var area = await h.AreaAsync("Area");

        var result = await h.AskAsync(area);

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Contains("Playbooks page", (string)refused.Value!);
        Assert.Empty(h.Db.AreaShapings);
    }

    [Fact]
    public async Task NoAreas_Is400()
    {
        var h = await NewAsync();

        Assert.IsType<BadRequestObjectResult>((await h.AskAsync()).Result);
        Assert.IsType<BadRequestObjectResult>((await h.Areas.PostShape(h.ProjectId, new AreaShapeRequest(null), new RankService(h.Db), default)).Result);
    }

    [Fact]
    public async Task AProjectThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Areas.PostShape(999_999, new AreaShapeRequest([1]), new RankService(h.Db), default)).Result);
    }

    [Fact]
    public async Task AKey_Is403OnAllThreeRoutes_AndWritesNothing()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Area");
        h.ByKey();

        var ask = await h.AskAsync(area);
        var withdraw = await h.Areas.DeleteShape(area, default);

        Assert.Equal(403, ((ObjectResult)ask.Result!).StatusCode);
        Assert.Equal(403, ((ObjectResult)withdraw).StatusCode);
        Assert.Empty(h.Db.AreaShapings);
        Assert.Empty(await h.Events(EfHatchProjectEvent.ShapingAsked));
    }

    [Fact]
    public async Task Withdrawing_AWaitingAsk_Is204_DropsTheRow_AndWritesAShapingWithdrawnEvent()
    {
        var h = await NewAsync(limit: 1);
        var first = await h.AreaAsync("First");
        var second = await h.AreaAsync("Second");
        await h.AskAsync(first, second);
        var waiting = await h.Db.AreaShapings.AsNoTracking().SingleAsync(s => s.AreaId == second);

        var result = await h.Areas.DeleteShape(second, default);

        Assert.IsType<NoContentResult>(result);
        Assert.False(await h.Db.AreaShapings.AnyAsync(s => s.AreaId == second));
        var withdrawn = Assert.Single(await h.Events(EfHatchProjectEvent.ShapingWithdrawn));
        Assert.Equal(second, withdrawn.AreaId);
        Assert.Equal("Ada", withdrawn.Actor);
        var payload = JsonDocument.Parse(withdrawn.Payload!).RootElement;
        Assert.Equal(waiting.Id, payload.GetProperty("shapingId").GetInt64());
        Assert.Equal("person", payload.GetProperty("why").GetString());
    }

    [Fact]
    public async Task Withdrawing_WhereNothingWaits_Is204_AndWritesNothing()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Area");

        Assert.IsType<NoContentResult>(await h.Areas.DeleteShape(area, default));

        Assert.Empty(await h.Events(EfHatchProjectEvent.ShapingWithdrawn));
    }

    [Fact]
    public async Task Withdrawing_AnAskWhoseTicketIsFiled_Is409NamingTheTicket()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Area");
        var key = Assert.Single(Outcomes(await h.AskAsync(area))).IssueKey;

        var result = await h.Areas.DeleteShape(area, default);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Contains(key!, (string)conflict.Value!);
        Assert.Single(await h.Db.AreaShapings.ToListAsync());
        Assert.Empty(await h.Events(EfHatchProjectEvent.ShapingWithdrawn));
    }

    [Fact]
    public async Task Withdrawing_FromAnAreaThatIsNotThere_Is404()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>(await h.Areas.DeleteShape(999_999, default));
    }
}
