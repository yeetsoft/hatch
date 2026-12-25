using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The one read a session handed a shaping makes: the area its row names, the level the
/// drafts start above, what the area holds, what each level above asks for, how it is doing
/// and what has happened to it lately.
/// </summary>
public class IssueShapingControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ItNamesTheArea_TheOneAboveIt_ItsWords_ItsLevelAndItsGoal()
    {
        var h = await NewAsync();
        var parent = await h.AreaAsync("Billing");
        var area = await h.AreaAsync("Invoices", parent: parent, summary: "what it is", note: "where it stands", goal: 3, goalBy: new DateOnly(2027, 3, 1));
        await h.CapabilityAsync(area, 1, holds: true);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.Equal(
            new ShapingAreaDto(area.Id, h.Project.Id, "Invoices", "Billing", "what it is", "where it stands", 1, 3, new DateOnly(2027, 3, 1)),
            read.Area);
    }

    [Theory]
    [InlineData(4, 2, 4)] // the goal is higher
    [InlineData(3, 5, 5)] // the area's own level is
    [InlineData(null, 2, 2)]
    [InlineData(3, 0, 3)]
    [InlineData(null, 0, 0)]
    public async Task From_IsTheHigherOfTheGoalAndTheAreasOwnLevel(int? goal, int level, int from)
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: goal);
        for (var at = 1; at <= level; at++) await h.CapabilityAsync(area, at, holds: true);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.Equal(level, read.Area.Level);
        Assert.Equal(from, read.From);
        Assert.Equal(Enumerable.Range(from + 1, ReadinessScale.MaxLevel - from), read.Levels.Select(l => l.Level));
    }

    [Fact]
    public async Task AnAreaAtNine_HasNoLevelAbove_AndAHeadingHasNoLevel()
    {
        var h = await NewAsync();
        var top = await h.AreaAsync("Top", goal: 9);
        var heading = await h.AreaAsync("Heading");
        await h.AreaAsync("Under it", parent: heading);

        Assert.Empty((await h.ReadAsync(await h.ShapingAsync(top))).Levels);

        var read = await h.ReadAsync(await h.ShapingAsync(heading));
        Assert.Null(read.Area.Level);
        Assert.Equal(0, read.From);
        Assert.Equal(ReadinessScale.MaxLevel, read.Levels.Count);
    }

    [Fact]
    public async Task EveryCapabilityOfTheArea_ComesByLevel_WithItsNewestVerdict_AndWhetherItIsADraft()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var other = await h.AreaAsync("Other");
        var draft = await h.CapabilityAsync(area, 4, draft: true, statement: "A page is sent.");
        var first = await h.CapabilityAsync(area, 1, holds: false, name: "Short");
        await h.VerdictAsync(first, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(other, 2);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.Equal([first.Id, draft.Id], read.Capabilities.Select(c => c.Id));
        var proven = read.Capabilities[0];
        Assert.Equal((1, "Short", false), (proven.Level, proven.ShortName, proven.Draft));
        Assert.Equal(EfHatchCapabilityVerdict.Holds, proven.State);
        Assert.Equal(EfHatchCapabilityVerdict.Holds, proven.NewestVerdict!.Verdict);
        var drafted = read.Capabilities[1];
        Assert.Equal((4, "A page is sent.", true), (drafted.Level, drafted.ShortName, drafted.Draft));
        Assert.Equal("how to tell", drafted.HowToTell);
        Assert.Equal(EfHatchCapabilityVerdict.NotChecked, drafted.State);
        Assert.Null(drafted.NewestVerdict);
    }

    [Fact]
    public async Task WithNoLadder_EachLevelAboveSaysTheHousesWords_AndNothingOfTheProjects()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 7);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        var house = ReadinessScale.Levels.Where(l => l.Level > 7).ToList();
        Assert.Equal(house.Select(l => (l.Level, l.Name, l.Meaning, l.Proof)), read.Levels.Select(l => (l.Level, l.Name, l.Meaning, l.Proof)));
        Assert.All(read.Levels, l => Assert.Null(l.Ladder));
    }

    [Fact]
    public async Task WithALadder_ALevelItSaysSomethingOfCarriesIt_AndOneItDoesNotCarriesNone()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 6);
        var standard = new LadderCapabilityDto("Paged", "Somebody is paged.", "Break it and see.");
        await h.LadderAsync(new Dictionary<string, LadderLevelDto>
        {
            ["7"] = new("Live", "in use", Brief: "wire it in", Capabilities: [standard]),
            // What a level files is not something a shaping reads.
            ["8"] = new(Files: LadderFiles.Epic),
            ["9"] = new(Meaning: "proven"),
        });

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        var seven = read.Levels.Single(l => l.Level == 7).Ladder!;
        Assert.Equal(("Live", "in use", "wire it in"), (seven.Name, seven.Meaning, seven.Brief));
        Assert.Equal(standard, Assert.Single(seven.Capabilities!));
        Assert.Null(read.Levels.Single(l => l.Level == 8).Ladder);
        var nine = read.Levels.Single(l => l.Level == 9).Ladder!;
        Assert.Equal("proven", nine.Meaning);
        Assert.Null(nine.Capabilities);
    }

    [Fact]
    public async Task TheEvents_AreTheAreasNewestFifty_LevelChangesAmongThem_NewestFirst()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var other = await h.AreaAsync("Other");
        for (var i = 0; i < 60; i++) await h.EventAsync(area, minutes: i);
        await h.EventAsync(other, minutes: 100);
        await h.LevelAsync(area, 0, minutes: -5);
        await h.LevelAsync(area, 2, minutes: 90);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.Equal(IssueShapingController.Events, read.Events.Count);
        Assert.Equal(read.Events.OrderByDescending(e => e.At).Select(e => e.Id), read.Events.Select(e => e.Id));
        Assert.All(read.Events, e => Assert.Equal(area.Id, e.AreaId));
        var changed = read.Events[0];
        Assert.Equal(EfHatchProjectEvent.LevelChanged, changed.Kind);
        // What it was before is read from the older row, though that one is past the fifty.
        Assert.Equal(0, changed.Payload!.Value.GetProperty("from").GetInt32());
        Assert.Equal(2, changed.Payload!.Value.GetProperty("to").GetInt32());
        Assert.Equal(Now.AddMinutes(11), read.Events[^1].At);
    }

    [Fact]
    public async Task TheReadWritesNothing()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts", goal: 3);
        await h.CapabilityAsync(area, 1);
        var issue = await h.ShapingAsync(area);

        await h.ReadAsync(issue);

        Assert.False(h.Db.ChangeTracker.HasChanges());
        Assert.Equal(0, await h.Db.ProjectEvents.CountAsync());
        Assert.Equal(0, await h.Db.IssueEvents.CountAsync());
        Assert.Equal(0, await h.Db.AreaLevels.CountAsync());
        Assert.Equal(1, await h.Db.AreaShapings.CountAsync());
    }

    [Fact]
    public async Task AnIssueThatIsNotAShaping_Is400WithASentence()
    {
        var h = await NewAsync();
        var story = await h.IssueAsync("story");

        var result = await h.Controller.GetShaping(story.Key(), default);

        Assert.Equal($"{story.Key()} is not a shaping", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task AShapingWithNoRow_Is400_AndTheSentenceSaysItNamesNoArea()
    {
        var h = await NewAsync();
        // One asked for and not yet filed names no ticket, so it is nobody's.
        await h.RowAsync(await h.AreaAsync("Alerts"), null);
        var byHand = await h.IssueAsync("shaping");

        var result = await h.Controller.GetShaping(byHand.Key(), default);

        Assert.Equal(
            $"{byHand.Key()} names no area - it was filed by hand, or its area has been removed",
            Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task TheNumbers_CarryTheLatestValueAndDay_WithTheEarlierOnesWhereThereAre()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var latest = new DateOnly(2026, 12, 20);
        // Visits has a value exactly 7 days before its latest and none 28 days before; signups has an earlier value, but not on either day.
        await h.NumberAsync(area, "visits", latest.AddDays(-28 - 1), 1m);
        await h.NumberAsync(area, "visits", latest.AddDays(-7), 23m);
        await h.NumberAsync(area, "visits", latest.AddDays(-6), 24m);
        await h.NumberAsync(area, "visits", latest, 30.5m);
        await h.NumberAsync(area, "signups", latest.AddDays(-2), 3m);
        await h.NumberAsync(area, "signups", latest.AddDays(-10), 5m);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.Equal(
            [
                new("signups", latest.AddDays(-2), 3m, null, null),
                new ReadinessNumberDto("visits", latest, 30.5m, 23m, null),
            ],
            read.Numbers);
    }

    [Fact]
    public async Task TheTwentyEightDayValue_IsReadOnItsExactDay()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var latest = new DateOnly(2026, 12, 20);
        await h.NumberAsync(area, "visits", latest.AddDays(-28), 2.5m);
        await h.NumberAsync(area, "visits", latest, 9m);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.Equal(new ReadinessNumberDto("visits", latest, 9m, null, 2.5m), Assert.Single(read.Numbers));
    }

    [Fact]
    public async Task AnAreaWithNoNumbers_GetsAnEmptyList_AndAnotherAreasNumbersAreNotItsOwn()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var other = await h.AreaAsync("Other");
        await h.NumberAsync(other, "visits", new DateOnly(2026, 12, 20), 7m);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        Assert.NotNull(read.Numbers);
        Assert.Empty(read.Numbers);
        Assert.Equal("visits", Assert.Single((await h.ReadAsync(await h.ShapingAsync(other))).Numbers).Name);
    }

    [Fact]
    public async Task TheNumbers_AreTheFiguresTheReadinessReadGivesTheSameArea()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var latest = new DateOnly(2026, 12, 20);
        await h.NumberAsync(area, "visits", latest, 30m);
        await h.NumberAsync(area, "visits", latest.AddDays(-7), 23m);
        await h.NumberAsync(area, "visits", latest.AddDays(-28), 2m);
        await h.NumberAsync(area, "uptime", latest.AddDays(-1), 99.9m);

        var read = await h.ReadAsync(await h.ShapingAsync(area));

        var readiness = (await new ReadinessController(h.Db, new StubActorDirectory(), new StubCallerIdentity(), new FakeTimeProvider(Now), RosterSeed.For(h.Db, RosterSeed.NewAppDb()))
            .Get(null, null, default)).Value!;
        Assert.Equal(
            readiness.Projects.SelectMany(p => p.Areas).Single(a => a.Id == area.Id).Numbers!,
            read.Numbers);
        Assert.Equal(2, read.Numbers.Count);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Controller.GetShaping("AER-404", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.GetShaping("nonsense", default)).Result);
    }

    [Fact]
    public void ItIsOpenToAKeyAndToAPerson_AndItIsOnlyARead()
    {
        var guard = typeof(IssueShapingController)
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .Single();

        Assert.True(guard.AcceptKey);
        Assert.Equal(PersonRole.User, guard.Minimum);
        Assert.Equal(
            ["HttpGetAttribute"],
            typeof(IssueShapingController).GetMethods()
                .Where(m => m.DeclaringType == typeof(IssueShapingController))
                .SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), inherit: false))
                .Select(a => a.GetType().Name));
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 10 };
        db.Add(breakdown);
        await db.SaveChangesAsync();

        return new Harness { Db = db, Project = project, Breakdown = breakdown, Controller = new IssueShapingController(db) };
    }

    private sealed class Harness
    {
        private int _number;
        private int _position;

        public required HatchContext Db { get; init; }

        public required EfHatchProject Project { get; init; }

        public required EfHatchStatus Breakdown { get; init; }

        public required IssueShapingController Controller { get; init; }

        public async Task<EfHatchIssue> IssueAsync(string type)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = Project.Id,
                Number = ++_number,
                Type = type,
                Title = "A ticket",
                CreatedBy = "Nathan",
                StatusId = Breakdown.Id,
                Rank = _number,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task<EfHatchArea> AreaAsync(
            string name, EfHatchArea? parent = null, string? summary = null, string? note = null, int? goal = null, DateOnly? goalBy = null)
        {
            var area = new EfHatchArea
            {
                ProjectId = Project.Id, ParentId = parent?.Id, Position = ++_position, Name = name, Summary = summary, Note = note,
                GoalLevel = goal, GoalBy = goalBy, CreatedBy = "Nathan", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(area);
            await Db.SaveChangesAsync();
            return area;
        }

        public async Task RowAsync(EfHatchArea area, EfHatchIssue? issue)
        {
            Db.AreaShapings.Add(new EfHatchAreaShaping
            {
                ProjectId = Project.Id, AreaId = area.Id, RequestedBy = "Nathan", RequestedAt = Now,
                IssueId = issue?.Id, FiledAt = issue is null ? null : Now,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>A shaping filed for <paramref name="area"/>.</summary>
        public async Task<EfHatchIssue> ShapingAsync(EfHatchArea area)
        {
            var issue = await IssueAsync("shaping");
            await RowAsync(area, issue);
            return issue;
        }

        public async Task<EfHatchCapability> CapabilityAsync(
            EfHatchArea area, int level, bool holds = false, bool draft = false, string statement = "a capability", string? name = null)
        {
            var capability = new EfHatchCapability
            {
                ProjectId = Project.Id, AreaId = area.Id, Level = level, Position = null, Statement = statement, Name = name,
                HowToTell = "how to tell", PlacedByKey = draft, CreatedBy = "a runner", CreatedAt = Now, UpdatedAt = Now,
            };
            Db.Add(capability);
            await Db.SaveChangesAsync();
            if (holds) await VerdictAsync(capability, EfHatchCapabilityVerdict.Holds);
            return capability;
        }

        public async Task VerdictAsync(EfHatchCapability capability, string verdict)
        {
            Db.Add(new EfHatchCapabilityVerdict
            {
                CapabilityId = capability.Id, Verdict = verdict, LookedAt = "the code", Sha = "abc", Author = "a runner", CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task LadderAsync(Dictionary<string, LadderLevelDto> levels)
        {
            var (project, ladder) = (Project, new LadderDto(new Dictionary<string, string>(), levels));
            Assert.True(await LadderWrites.WriteAsync(Db, project, ladder, 0, "Nathan", Now, null, default));
        }

        public async Task NumberAsync(EfHatchArea area, string name, DateOnly day, decimal value)
        {
            Db.AreaNumbers.Add(new EfHatchAreaNumber
            {
                ProjectId = Project.Id, AreaId = area.Id, Name = name, Day = day, Value = value, PostedBy = "a runner", PostedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task EventAsync(EfHatchArea area, int minutes)
        {
            Db.Add(new EfHatchProjectEvent
            {
                ProjectId = Project.Id, AreaId = area.Id, Actor = "Nathan", Kind = EfHatchProjectEvent.NoteSet, Payload = "{}",
                At = Now.AddMinutes(minutes),
            });
            await Db.SaveChangesAsync();
        }

        public async Task LevelAsync(EfHatchArea area, int level, int minutes)
        {
            Db.Add(new EfHatchAreaLevel
            {
                ProjectId = Project.Id, AreaId = area.Id, Level = level, Cause = AreaLevelCause.Verdict, At = Now.AddMinutes(minutes),
            });
            await Db.SaveChangesAsync();
        }

        public async Task<ShapingDto> ReadAsync(EfHatchIssue issue)
        {
            // Nothing tracked from the seeding, so what the read leaves tracked is its own.
            Db.ChangeTracker.Clear();
            var result = await Controller.GetShaping(issue.Key(), default);
            return result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result}");
        }
    }
}
