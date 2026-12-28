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
/// <c>GET /api/readiness</c>: each area's level read from its capabilities' newest verdicts, what stops
/// the next level, and when a capability stopped holding. One test for each line of the ticket's acceptance;
/// the cost line is <see cref="ReportReadCostTests"/>'s.
/// </summary>
public class ReadinessTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    // ---- Where shaping stands (HA-4063) ----

    [Fact]
    public async Task AWaitingAsk_HasItsPlaceInFilingOrder_TheOldestFirst_ThenAsTheAreasStandOnTheChart()
    {
        var h = await NewAsync();
        var first = await h.AreaAsync("First");
        var second = await h.AreaAsync("Second");
        var under = await h.AreaAsync("Under the first", first);
        var other = await h.AreaAsync("Another project's", project: h.B);
        var heading = await h.AreaAsync("Heading");
        await h.CapabilityAsync(await h.AreaAsync("Child", heading), 1);

        // Written against the chart's order, so no id stands in for it.
        await h.ShapingAsync(under, askedAt: Start.AddMinutes(-5));
        await h.ShapingAsync(first, askedAt: Start.AddMinutes(-5));
        await h.ShapingAsync(second, askedAt: Start.AddMinutes(-10));
        await h.ShapingAsync(heading, by: "Grace", askedAt: Start.AddMinutes(-1));
        await h.ShapingAsync(other);

        var read = await h.ReadAsync();

        Assert.Equal([1, 2, 3, 4], new[] { second, first, under, heading }.Select(id => read.Area(id).Shaping!.Place!.Value));
        Assert.Equal(new ReadinessShapingDto("waiting", 4, null, "Grace", Start.AddMinutes(-1)), read.Area(heading).Shaping);
        Assert.Equal(1, read.Area(other).Shaping!.Place);
    }

    [Fact]
    public async Task AFiledAsk_IsUnderWayWithItsKey_UntilItsTicketReachesReview()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");

        // Filed long ago: an open ticket keeps it in the read however old it is.
        var ticket = await h.ShapingAsync(area, askedAt: Start.AddDays(-40), column: h.Doing, filedAt: Start.AddDays(-30));

        Assert.Equal(
            new ReadinessShapingDto("under_way", null, $"AER-{ticket!.Number}", "Ada", Start.AddDays(-40)),
            (await h.ReadAsync()).Area(area).Shaping);

        // A second ask waiting beside it shows instead, since withdrawing acts on it first.
        var again = await h.AreaAsync("Again");
        await h.ShapingAsync(again, column: h.Doing, filedAt: Start.AddHours(-2));
        await h.ShapingAsync(again);
        Assert.Equal("waiting", (await h.ReadAsync()).Area(again).Shaping!.State);

        foreach (var column in new[] { h.Review, h.Done })
        {
            ticket.StatusId = column;
            await h.Db.SaveChangesAsync();
            Assert.Null((await h.ReadAsync()).Area(area).Shaping);
        }
    }

    [Fact]
    public async Task AProject_SaysItsDailyLimit_HowManyWait_AndWhenTheNextMayBeFiled()
    {
        var h = await NewAsync();
        var (filed, waiting, spare) = (await h.AreaAsync("Filed"), await h.AreaAsync("Waiting"), await h.AreaAsync("Spare"));
        (await h.Db.Projects.SingleAsync(p => p.Id == h.A)).ShapingDailyLimit = 1;
        await h.Db.SaveChangesAsync();

        // A ticket already in review still counts against the day it was filed in.
        await h.ShapingAsync(filed, column: h.Review, filedAt: Start.AddHours(-1));
        Assert.Equal(new ReadinessProjectShapingDto(1, 0, null, 1), (await h.ReadAsync()).Project(h.A).Shaping);

        await h.ShapingAsync(waiting);
        await h.ShapingAsync(spare);

        var read = await h.ReadAsync();
        Assert.Equal(new ReadinessProjectShapingDto(1, 2, Start.AddHours(23), 1), read.Project(h.A).Shaping);
        Assert.Equal(new ReadinessProjectShapingDto(5, 0, null), read.Project(h.B).Shaping);
    }

    [Fact]
    public async Task AProject_CountsWhatWasFiledInTheDay_AndNothingOlder()
    {
        var h = await NewAsync();

        // Both tickets are still open, so both are read; only one was filed inside the day.
        await h.ShapingAsync(await h.AreaAsync("Today"), column: h.Doing, filedAt: Start.AddHours(-23));
        await h.ShapingAsync(await h.AreaAsync("Before"), column: h.Doing, filedAt: Start.AddHours(-25));

        Assert.Equal(1, (await h.ReadAsync()).Project(h.A).Shaping!.FiledInDay);
        Assert.Equal(0, (await h.ReadAsync()).Project(h.B).Shaping!.FiledInDay);
    }

    [Fact]
    public async Task WithNothingAsked_TheLimitIsTheDefault_NoneWait_AndNoAreaSaysAnything()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");

        var read = await h.ReadAsync();

        Assert.Equal(new ReadinessProjectShapingDto(5, 0, null), read.Project(h.A).Shaping);
        Assert.Null(read.Area(area).Shaping);
    }

    [Fact]
    public async Task AnEmailIsNeverNamed_InWhoAsked()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.ShapingAsync(area, by: "ada@example.com");

        Assert.Equal("a person", (await h.ReadAsync()).Area(area).Shaping!.AskedBy);
    }

    // ---- Acceptance 1: the story's table ----

    [Fact]
    public async Task EachRowOfTheTable_ReadsAsItSays()
    {
        var h = await NewAsync();
        var none = await h.AreaAsync("None");
        var seven = await h.AreaAsync("Seven");
        var five = await h.AreaAsync("Five");
        var two = await h.AreaAsync("Two");

        await h.CapabilityAsync(seven, 7, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(five, 4, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(five, 5, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(five, 6, EfHatchCapabilityVerdict.DoesNotHold);
        await h.CapabilityAsync(two, 3, EfHatchCapabilityVerdict.CannotTell);
        await h.CapabilityAsync(two, 5, EfHatchCapabilityVerdict.Holds);

        var read = await h.ReadAsync();
        Assert.Equal([0, 7, 5, 2], new[] { none, seven, five, two }.Select(id => read.Area(id).Level));

        // The level carries its name and stage from the scale.
        Assert.Equal("Shown in operation", read.Area(seven).LevelName);
        Assert.Equal("Live", read.Area(seven).LevelStage);
        Assert.Equal("Not yet at level 1", read.Area(none).LevelName);
        Assert.Equal(ReadinessScale.Levels.Count, read.Levels.Count);
        Assert.Equal(ReadinessScale.Stages.Count, read.Stages.Count);
    }

    // ---- Acceptance 2: areas under areas, headings, empty areas ----

    [Fact]
    public async Task AnAreaUnderAnother_IsReadOnItsOwn_AHeadingReadsNoLevel_AndAnEmptyAreaReadsZero()
    {
        var h = await NewAsync();
        var heading = await h.AreaAsync("Platform");
        var child = await h.AreaAsync("Alerts", heading);
        var empty = await h.AreaAsync("Spare");
        await h.CapabilityAsync(child, 6, EfHatchCapabilityVerdict.Holds);

        var read = await h.ReadAsync();

        Assert.Null(read.Area(heading).Level);
        Assert.Null(read.Area(heading).LevelName);
        Assert.Null(read.Area(heading).LevelStage);
        Assert.Null(read.Area(heading).Stops);
        Assert.Equal(6, read.Area(child).Level);
        Assert.Equal(0, read.Area(empty).Level);

        // A heading that holds a capability of its own is read like any other area, and nothing rolls up from beneath.
        await h.CapabilityAsync(heading, 2, EfHatchCapabilityVerdict.Holds);
        read = await h.ReadAsync();
        Assert.Equal(2, read.Area(heading).Level);
        Assert.Equal(6, read.Area(child).Level);
    }

    [Fact]
    public async Task TheAreasComeInOrder_EachTopLevelAreaFollowedByThoseUnderIt()
    {
        var h = await NewAsync();
        var first = await h.AreaAsync("First");
        var second = await h.AreaAsync("Second");
        var underFirstB = await h.AreaAsync("B", first);
        var underFirstA = await h.AreaAsync("A", first);

        var read = await h.ReadAsync();

        Assert.Equal([first, underFirstB, underFirstA, second], read.Projects.Single(p => p.Id == h.A).Areas.Select(a => a.Id));
    }

    // ---- Acceptance 3: a verdict moves the area, and says when a capability stopped holding ----

    [Fact]
    public async Task AVerdictThatTurnsACapabilityToHolds_RaisesItsArea_AndOneThatTurnsItAwayLowersIt_SayingWhen()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var steady = await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        var capability = await h.CapabilityAsync(area, 5);

        var read = await h.ReadAsync();
        Assert.Equal(4, read.Area(area).Level);
        Assert.Equal(EfHatchCapabilityVerdict.NotChecked, read.Capability(capability).State);
        Assert.Null(read.Capability(capability).StoppedHoldingAt);

        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);
        read = await h.ReadAsync();
        Assert.Equal(5, read.Area(area).Level);
        Assert.Null(read.Capability(capability).StoppedHoldingAt);

        h.Time.Advance(TimeSpan.FromHours(1));
        var turned = await h.JudgeAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);
        read = await h.ReadAsync();
        Assert.Equal(4, read.Area(area).Level);
        Assert.Equal(turned.CreatedAt, read.Capability(capability).StoppedHoldingAt);
        Assert.Null(read.Capability(steady).StoppedHoldingAt);
    }

    [Fact]
    public async Task StoppedHolding_IsTheFirstVerdictAfterTheNewestHoldingOne()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 4);

        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromHours(1));
        var fourth = await h.JudgeAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.CannotTell);

        // The newest holding verdict is the third; the first after it is the fourth, not the newest.
        Assert.Equal(fourth.CreatedAt, (await h.ReadAsync()).Capability(capability).StoppedHoldingAt);
    }

    [Fact]
    public async Task ACapabilityThatNeverHeld_SaysNoSuchInstant()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var failing = await h.CapabilityAsync(area, 2, EfHatchCapabilityVerdict.DoesNotHold);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.JudgeAsync(failing, EfHatchCapabilityVerdict.CannotTell);
        var unchecked_ = await h.CapabilityAsync(area, 3);

        var read = await h.ReadAsync();

        Assert.Null(read.Capability(failing).StoppedHoldingAt);
        Assert.Null(read.Capability(unchecked_).StoppedHoldingAt);
    }

    // ---- Acceptance 4: what stops the next level ----

    [Fact]
    public async Task WhatStopsTheNextLevel_NamesTheCapabilitiesNotHoldingAtTheLevelAbove_EachWithItsState()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Two");
        var cannotTell = await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.CannotTell, name: "Alert routing");
        var failing = await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.DoesNotHold, name: "Paging");
        var unchecked_ = await h.CapabilityAsync(area, 3, name: "Quiet hours");
        await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds, name: "Already fine");
        await h.CapabilityAsync(area, 5, EfHatchCapabilityVerdict.DoesNotHold, name: "Further up");
        await h.CapabilityAsync(area, 1, EfHatchCapabilityVerdict.Holds);

        var stops = (await h.ReadAsync()).Area(area).Stops;

        Assert.NotNull(stops);
        Assert.Equal(3, stops.Level);
        Assert.Equal("Proof of concept", stops.LevelName);
        Assert.Equal(
            [(cannotTell, "Alert routing", "cannot_tell"), (failing, "Paging", "does_not_hold"), (unchecked_, "Quiet hours", "not_checked")],
            stops.Blockers.Select(b => (b.CapabilityId, b.ShortName, b.State)));
    }

    [Fact]
    public async Task NothingStopsAnAreaWithNothingWrittenAbove_OrAtNine_OrAHeading_OrWithNothingWritten()
    {
        var h = await NewAsync();
        var top = await h.AreaAsync("Top");
        var skipped = await h.AreaAsync("Skipped");
        var empty = await h.AreaAsync("Empty");
        var heading = await h.AreaAsync("Heading");
        await h.AreaAsync("Under", heading);
        await h.CapabilityAsync(top, 9, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(skipped, 2, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(skipped, 6, EfHatchCapabilityVerdict.Holds);

        var read = await h.ReadAsync();

        Assert.Equal(9, read.Area(top).Level);
        Assert.Equal(6, read.Area(skipped).Level);
        Assert.All(new[] { top, skipped, empty, heading }, id => Assert.Null(read.Area(id).Stops));
    }

    [Fact]
    public async Task ADraftAfterAGap_DoesNotLiftTheArea_AndTheAreaIsStoppedAtItsLevel()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Billing");
        foreach (var level in new[] { 1, 2, 3, 4 }) await h.CapabilityAsync(area, level, EfHatchCapabilityVerdict.Holds);
        var draft = await h.CapabilityAsync(area, 9, draft: true);

        var read = (await h.ReadAsync()).Area(area);

        Assert.Equal(4, read.Level);
        Assert.Equal(9, read.Stops!.Level);
        Assert.Equal(draft, read.Stops.Blockers.Single().CapabilityId);

        // The same row placed by a person lifts it to 8, and a verdict that holds, to 9.
        (await h.Db.Capabilities.SingleAsync(c => c.Id == draft)).PlacedByKey = false;
        await h.Db.SaveChangesAsync();
        Assert.Equal(8, (await h.ReadAsync()).Area(area).Level);
        await h.JudgeAsync(draft, EfHatchCapabilityVerdict.Holds);
        Assert.Equal(9, (await h.ReadAsync()).Area(area).Level);
    }

    [Fact]
    public async Task ADraftThatHolds_CountsLikeAnyOther()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Billing");
        await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(area, 9, EfHatchCapabilityVerdict.Holds, draft: true);

        Assert.Equal(9, (await h.ReadAsync()).Area(area).Level);
    }

    [Fact]
    public async Task AGoalRaisedOverAGap_MovesNoLevel()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Billing");
        foreach (var level in new[] { 1, 2, 3, 4 }) await h.CapabilityAsync(area, level, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(area, 9, draft: true);

        var before = (await h.ReadAsync()).Area(area).Level;
        await h.GoalAsync(area, 3, null);
        var low = (await h.ReadAsync()).Area(area).Level;
        await h.GoalAsync(area, 9, null);

        Assert.Equal(4, before);
        Assert.Equal(before, low);
        Assert.Equal(before, (await h.ReadAsync()).Area(area).Level);
    }

    [Fact]
    public async Task ADraft_IsMarkedOnTheCapabilityAndTheBlocker_UntilAGoalReachesItsLevel()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Billing");
        await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.Holds);
        var draft = await h.CapabilityAsync(area, 8, draft: true);

        async Task<(bool Capability, bool Blocker)> MarkedAsync()
        {
            var read = await h.ReadAsync();
            return (read.Capability(draft).Draft, read.Area(area).Stops!.Blockers.Single(b => b.CapabilityId == draft).Draft);
        }

        // No goal, then one below it: a draft. At or past its level: agreed, with no other write.
        Assert.Equal((true, true), await MarkedAsync());
        await h.GoalAsync(area, 7, null);
        Assert.Equal((true, true), await MarkedAsync());
        await h.GoalAsync(area, 8, null);
        Assert.Equal((false, false), await MarkedAsync());
        await h.GoalAsync(area, 9, null);
        Assert.Equal((false, false), await MarkedAsync());
        await h.GoalAsync(area, 5, null);
        Assert.Equal((true, true), await MarkedAsync());
        var row = await h.Db.Areas.SingleAsync(a => a.Id == area);
        row.GoalLevel = null;
        await h.Db.SaveChangesAsync();
        Assert.Equal((true, true), await MarkedAsync());
    }

    [Theory]
    [InlineData(EfHatchCapabilityVerdict.DoesNotHold, true)]
    [InlineData(EfHatchCapabilityVerdict.CannotTell, true)]
    [InlineData(EfHatchCapabilityVerdict.Holds, false)]
    public async Task ADraftStaysOne_UntilItHolds(string verdict, bool draft)
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Billing");
        var capability = await h.CapabilityAsync(area, 8, verdict, draft: true);

        Assert.Equal(draft, (await h.ReadAsync()).Capability(capability).Draft);
    }

    [Fact]
    public async Task ACapabilityAPersonPlaced_IsNoDraft()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Billing");
        var capability = await h.CapabilityAsync(area, 8, draft: true);

        (await h.Db.Capabilities.SingleAsync(c => c.Id == capability)).PlacedByKey = false;
        await h.Db.SaveChangesAsync();

        var read = await h.ReadAsync();

        Assert.False(read.Capability(capability).Draft);
        Assert.False(read.Area(area).Stops!.Blockers.Single().Draft);
    }

    [Fact]
    public async Task ADraftAboveAGoal_CannotLiftTheAreaToIt_SoNothingIsStillWrittenThere()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(area, 8, draft: true);
        await h.GoalAsync(area, 7, null);

        var goal = (await h.ReadAsync()).Area(area).Goal!;

        Assert.True(goal.NothingWritten);
        Assert.Empty(goal.Gap);
    }

    [SkippableFact]
    public async Task ADraft_CostsTheReadNoStatement()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the count is of commands sent to a real Postgres. Run `make test-api-db`.");
        var connectionString = await HatchDatabase.PrepareAsync();
        var counter = new ReadCounter();
        var h = await NewAsync(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(counter).Options);
        var area = await h.AreaAsync("Billing");
        await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.Holds);
        var capability = await h.CapabilityAsync(area, 8, draft: true);
        await h.GoalAsync(area, 6, null);

        async Task<int> CountAsync(bool draft)
        {
            (await h.Db.Capabilities.SingleAsync(c => c.Id == capability)).PlacedByKey = draft;
            await h.Db.SaveChangesAsync();
            var before = counter.Statements.Count;
            Assert.Equal(draft, (await h.ReadAsync()).Capability(capability).Draft);
            return counter.Statements.Count - before;
        }

        var with = await CountAsync(true);

        Assert.True(with > 0, "the interceptor counted no commands");
        Assert.Equal(await CountAsync(false), with);
    }

    [Fact]
    public async Task AnAreaAtZero_IsStoppedAtLevelOne()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Fresh");
        var capability = await h.CapabilityAsync(area, 1, EfHatchCapabilityVerdict.DoesNotHold);

        var read = await h.ReadAsync();

        Assert.Equal(0, read.Area(area).Level);
        Assert.Equal(1, read.Area(area).Stops!.Level);
        Assert.Equal(capability, read.Area(area).Stops!.Blockers.Single().CapabilityId);
    }

    // ---- What a capability carries ----

    [Fact]
    public async Task ACapability_CarriesItsNameAsWritten_OrNullWhereItsShortNameStandsIn()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var named = await h.CapabilityAsync(area, 2, name: "Paging");
        var unnamed = await h.CapabilityAsync(area, 3);

        var read = await h.ReadAsync();

        Assert.Equal("Paging", read.Capability(named).Name);
        Assert.Equal("Paging", read.Capability(named).ShortName);
        Assert.Null(read.Capability(unnamed).Name);
        Assert.Equal("statement 3", read.Capability(unnamed).ShortName);
    }

    [Fact]
    public async Task ACapability_CarriesItsLevelOrder_VerdictAmbitionServingEpicsAndStage()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var later = await h.CapabilityAsync(area, 5, EfHatchCapabilityVerdict.Holds);
        var driven = await h.CapabilityAsync(area, 2, EfHatchCapabilityVerdict.DoesNotHold, ambition: true);
        var loose = await h.CapabilityAsync(area, 2);
        var epic = await h.EpicAsync("Build paging", h.Doing);
        await h.LinkAsync(epic, driven);
        var closed = await h.EpicAsync("Done paging", h.Done);
        await h.LinkAsync(closed, loose);
        var reviewed = await h.CapabilityAsync(area, 6);
        await h.LinkAsync(await h.EpicAsync("Review paging", h.Review), reviewed);

        var read = await h.ReadAsync();
        var capabilities = read.Area(area).Capabilities;

        Assert.Equal([driven, loose, later, reviewed], capabilities.Select(c => c.Id));

        var d = read.Capability(driven);
        Assert.Equal("AER-1", d.AmbitionKey);
        Assert.Equal("an ambition", d.AmbitionTitle);
        Assert.Equal("does_not_hold", d.NewestVerdict!.Verdict);
        Assert.Equal("Build paging", Assert.Single(d.ServedBy).Title);
        Assert.Equal(CapabilityStage.Building, d.Stage);
        Assert.Equal(CapabilityStage.Delivered, read.Capability(later).Stage);
        Assert.Equal(CapabilityStage.InReview, read.Capability(reviewed).Stage);

        var l = read.Capability(loose);
        Assert.Null(l.AmbitionKey);
        Assert.Null(l.AmbitionTitle);
        Assert.Null(l.NewestVerdict);
        Assert.Equal(EfHatchCapabilityVerdict.NotChecked, l.State);
        Assert.Equal(CapabilityStage.NotStarted, l.Stage);
    }

    [Fact]
    public async Task ACapabilityWithNoProjectOfItsOwn_IsReadInItsAreasProject()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.Holds, ambition: true);
        var row = await h.Db.Capabilities.SingleAsync(c => c.Id == capability);
        row.ProjectId = null;
        await h.Db.SaveChangesAsync();

        // As on a row an older build wrote: its own project is null, so its ambition's project and the area's carry it.
        var read = await h.ReadAsync();

        Assert.Equal(4, read.Area(area).Level);
    }

    // ---- Acceptance 6: scope ----

    [Fact]
    public async Task ACallerSeesOnlyTheAreasOfProjectsInScope_AndAProjectOutOfScopeIs404()
    {
        var h = await NewAsync();
        var mine = await h.AreaAsync("Mine");
        var theirs = await h.AreaAsync("Theirs", project: h.B);
        await h.CapabilityAsync(mine, 3, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(theirs, 4, EfHatchCapabilityVerdict.Holds);

        var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
        {
            Current = new VisibleProjects(false, new HashSet<int> { h.A }),
        };
        await using var db = new HatchContext(h.Options, scope);
        var controller = new ReadinessController(db, new StubActorDirectory(), new StubCallerIdentity(), h.Time, RosterSeed.For(db, RosterSeed.NewAppDb()));

        var all = (await controller.Get(null, null, default)).Value!;
        Assert.Equal([h.A], all.Projects.Select(p => p.Id));
        Assert.Equal([mine], all.Projects.Single().Areas.Select(a => a.Id));

        Assert.Equal(3, (await controller.Get(h.A, null, default)).Value!.Projects.Single().Areas.Single().Level);
        Assert.IsType<NotFoundResult>((await controller.Get(h.B, null, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.Get(999_999, null, default)).Result);

        // Everything in scope sees both, and ?projectId= narrows to one.
        var everything = new ReadinessController(h.Db, new StubActorDirectory(), new StubCallerIdentity(), h.Time, RosterSeed.For(h.Db, RosterSeed.NewAppDb()));
        Assert.Equal([h.A, h.B], (await everything.Get(null, null, default)).Value!.Projects.Select(p => p.Id));
        Assert.Equal([h.B], (await everything.Get(h.B, null, default)).Value!.Projects.Select(p => p.Id));
    }

    [Fact]
    public async Task TheReadIsTakenOnceBeforeAnyRowIsRead()
    {
        var h = await NewAsync();

        Assert.Equal(Start, (await h.ReadAsync()).ReadAt);
        h.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(Start.AddMinutes(5), (await h.ReadAsync()).ReadAt);
    }

    // ---- Waiting on a person ----

    [Fact]
    public async Task AHeldOpenEpic_MakesTheCapabilityWaitOnAPerson()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);
        await h.LinkAsync(await h.EpicAsync("Held work", h.Doing, held: true), capability);

        Assert.True(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task AHoldLevelQuestionOnTheEpic_MakesTheCapabilityWaitOnAPerson()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);
        var epic = await h.EpicAsync("Asked work", h.Doing);
        await h.AskAsync(epic, QuestionLevels.HoldName);
        await h.LinkAsync(epic, capability);

        Assert.True(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task ADangerousEpicWithABuildLevelQuestion_MakesTheCapabilityWaitOnAPerson()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);
        var epic = await h.EpicAsync("Risky work", h.Doing, dangerous: "crashes the machine");
        await h.AskAsync(epic, QuestionLevels.BuildName);
        await h.LinkAsync(epic, capability);

        Assert.True(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task ADangerousEpicWithNoQuestion_DoesNotMakeTheCapabilityWait()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);
        await h.LinkAsync(await h.EpicAsync("Risky work", h.Doing, dangerous: "crashes the machine"), capability);

        Assert.False(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task OneWaitingEpicAndOneThatIsNot_DoNotMakeTheCapabilityWait()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);
        await h.LinkAsync(await h.EpicAsync("Held work", h.Doing, held: true), capability);
        await h.LinkAsync(await h.EpicAsync("Free work", h.Doing), capability);

        Assert.False(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task ACapabilityWithNoOpenEpic_DoesNotWait()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);

        Assert.False(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task ACapabilityThatHolds_DoesNotWaitEvenWithAHeldEpic()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.Holds);
        await h.LinkAsync(await h.EpicAsync("Held work", h.Doing, held: true), capability);

        Assert.False(await h.WaitsAsync(capability));
    }

    [Fact]
    public async Task AHeldEpicInATerminalColumn_IsNotOpen_AndDoesNotMakeTheCapabilityWait()
    {
        var h = await NewAsync();
        var capability = await h.CapabilityAsync(await h.AreaAsync("Alerts"), 4, EfHatchCapabilityVerdict.DoesNotHold);
        await h.LinkAsync(await h.EpicAsync("Done work", h.Done, held: true), capability);

        var read = (await h.ReadAsync()).Capability(capability);

        Assert.False(read.WaitsOnPerson);
        Assert.Equal(CapabilityStage.NotStarted, read.Stage);
    }

    // ---- Goals ----

    [Fact]
    public async Task AGoal_ListsTheCapabilitiesNotHoldingBetweenTheLevelAndTheGoal_ByLevelThenId()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        var six = await h.CapabilityAsync(area, 6, EfHatchCapabilityVerdict.DoesNotHold, name: "Rate limits");
        var fiveB = await h.CapabilityAsync(area, 5);
        var fiveA = await h.CapabilityAsync(area, 5, EfHatchCapabilityVerdict.CannotTell);
        await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(area, 8, EfHatchCapabilityVerdict.DoesNotHold);
        await h.GoalAsync(area, 6, new DateOnly(2027, 6, 30));

        var read = await h.ReadAsync();
        var goal = read.Area(area).Goal!;

        Assert.Equal(4, read.Area(area).Level);
        Assert.Equal(6, goal.Level);
        Assert.Equal(ReadinessScale.Levels[6].Name, goal.LevelName);
        Assert.Equal(new DateOnly(2027, 6, 30), goal.By);
        Assert.False(goal.Met);
        Assert.False(goal.PastDate);
        Assert.False(goal.NothingWritten);
        Assert.Equal([(fiveB, 5, "not_checked"), (fiveA, 5, "cannot_tell"), (six, 6, "does_not_hold")], goal.Gap.Select(g => (g.CapabilityId, g.Level, g.State)));
        Assert.Equal("Rate limits", goal.Gap.Last().ShortName);
        Assert.Equal(read.Capability(six).Stage, goal.Gap.Last().Stage);
    }

    [Fact]
    public async Task AGoalIsOnTheBoardAsNothing_WhileNoAmbitionDrivesItsGap_AndNoRowIsCovered()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(area, 5);
        var served = await h.CapabilityAsync(area, 6);
        var closed = await h.CapabilityAsync(area, 6);
        await h.LinkAsync(await h.EpicAsync("open", h.Doing), served);
        await h.LinkAsync(await h.EpicAsync("closed", h.Done), closed);
        await h.GoalAsync(area, 6, null);

        var goal = (await h.ReadAsync()).Area(area).Goal!;

        Assert.Null(goal.Board);
        // Only an open epic is work behind a capability: a closed one is not.
        Assert.Equal([false, true, false], goal.Gap.Select(g => g.Covered));
    }

    [Fact]
    public async Task AGoalIsOnTheBoardAsTheAmbitionDrivingMostOfItsGap_TiesToTheLowestNumber()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var few = await h.EpicAsync("a few", h.Doing, "ambition");
        var most = await h.EpicAsync("the most", h.Doing, "ambition");
        var other = await h.EpicAsync("another", h.Doing, "ambition");
        await h.CapabilityAsync(area, 5, driver: few.Id);
        await h.CapabilityAsync(area, 5, driver: most.Id);
        await h.CapabilityAsync(area, 6, driver: most.Id);
        await h.CapabilityAsync(area, 6);
        // A capability that holds is not in the gap, so it counts for nobody.
        await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds, driver: other.Id);
        await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.Holds, driver: other.Id);
        await h.CapabilityAsync(area, 5, EfHatchCapabilityVerdict.Holds, driver: other.Id);
        await h.GoalAsync(area, 6, null);

        var goal = (await h.ReadAsync()).Area(area).Goal!;

        Assert.Equal(("AER-2", "the most"), (goal.Board!.Key, goal.Board.Title));
        Assert.Equal(AmbitionStage.Running, goal.Board.Stage);
        Assert.Equal([true, true, true, false], goal.Gap.Select(g => g.Covered));
    }

    [Fact]
    public async Task ATieBetweenAmbitionsDrivingTheGap_GoesToTheLowestNumber()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var low = await h.EpicAsync("the older", h.Doing, "ambition");
        var high = await h.EpicAsync("the newer", h.Doing, "ambition");
        await h.CapabilityAsync(area, 5, driver: high.Id);
        await h.CapabilityAsync(area, 6, driver: low.Id);
        await h.GoalAsync(area, 6, null);

        Assert.Equal("AER-1", (await h.ReadAsync()).Area(area).Goal!.Board!.Key);
    }

    [Fact]
    public async Task AGoalWithNothingWrittenAtOrAboveIt_SaysSo()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        await h.CapabilityAsync(area, 4, EfHatchCapabilityVerdict.DoesNotHold);
        await h.GoalAsync(area, 7, null);

        var goal = (await h.ReadAsync()).Area(area).Goal!;

        Assert.True(goal.NothingWritten);
        Assert.Null(goal.By);
        Assert.Equal([4], goal.Gap.Select(g => g.Level));
    }

    [Fact]
    public async Task AGoalIsMetAtTheLevel_AndUnmetAgainAfterANewVerdict()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var five = await h.CapabilityAsync(area, 5, EfHatchCapabilityVerdict.Holds);
        await h.GoalAsync(area, 5, new DateOnly(2020, 1, 1));

        var met = (await h.ReadAsync()).Area(area).Goal!;
        Assert.True(met.Met);
        Assert.False(met.PastDate);
        Assert.Empty(met.Gap);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.JudgeAsync(five, EfHatchCapabilityVerdict.DoesNotHold);

        var unmet = (await h.ReadAsync()).Area(area).Goal!;
        Assert.False(unmet.Met);
        Assert.True(unmet.PastDate);
        Assert.Equal([five], unmet.Gap.Select(g => g.CapabilityId));
    }

    [Fact]
    public async Task AGoalIsPastItsDateTheDayAfter_NotOnTheDay()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(area, 5);
        await h.GoalAsync(area, 5, DateOnly.FromDateTime(Start.UtcDateTime));
        var tomorrow = await h.AreaAsync("Billing");
        await h.CapabilityAsync(tomorrow, 5);
        await h.GoalAsync(tomorrow, 5, DateOnly.FromDateTime(Start.UtcDateTime).AddDays(1));

        var read = await h.ReadAsync();
        Assert.False(read.Area(area).Goal!.PastDate);
        Assert.False(read.Area(tomorrow).Goal!.PastDate);

        h.Time.Advance(TimeSpan.FromHours(13));

        read = await h.ReadAsync();
        Assert.True(read.Area(area).Goal!.PastDate);
        Assert.False(read.Area(tomorrow).Goal!.PastDate);
    }

    [Fact]
    public async Task AnAreaWithNoGoal_ReadsNull_AndSoDoesAHeading_EvenWithOneStoredBefore()
    {
        var h = await NewAsync();
        var plain = await h.AreaAsync("Alerts");
        var heading = await h.AreaAsync("Platform");
        await h.GoalAsync(heading, 5, null);
        await h.AreaAsync("Child", heading);

        var read = await h.ReadAsync();

        Assert.Null(read.Area(plain).Goal);
        Assert.Null(read.Area(heading).Goal);
    }

    // ---- A project's ladder ----

    [Fact]
    public async Task ALadder_NamesItsProjectsLevelsAndStages_AndTheHouseWordsStandWhereItIsBlank()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, new LadderDto(
            new Dictionary<string, string> { [LadderStages.Concept] = "Ideas" },
            new Dictionary<string, LadderLevelDto>
            {
                ["3"] = new(Name: "Shipped", Files: LadderFiles.Epic, PreApproved: true, Brief: "not on the read"),
                ["4"] = new(Meaning: "Featured on the front page.", Design: true),
            }));

        var at3 = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(at3, 3, EfHatchCapabilityVerdict.Holds);
        var stopped = await h.AreaAsync("Email");
        await h.CapabilityAsync(stopped, 3);
        await h.GoalAsync(stopped, 3, null);
        var at4 = await h.AreaAsync("Pages");
        await h.CapabilityAsync(at4, 4, EfHatchCapabilityVerdict.Holds);
        var heading = await h.AreaAsync("Platform");
        await h.AreaAsync("Child", heading);

        var read = await h.ReadAsync();

        Assert.Equal((3, "Shipped", "Concept", "Ideas"),
            (read.Area(at3).Level, read.Area(at3).LevelName, read.Area(at3).LevelStage, read.Area(at3).StageName));
        Assert.Equal((2, "Concept", "Ideas"), (read.Area(stopped).Level, read.Area(stopped).LevelName, read.Area(stopped).StageName));
        Assert.Equal("Shipped", read.Area(stopped).Stops!.LevelName);
        Assert.Equal("Shipped", read.Area(stopped).Goal!.LevelName);
        Assert.Equal(("Works in the lab", "Prototype", "Prototype"),
            (read.Area(at4).LevelName, read.Area(at4).LevelStage, read.Area(at4).StageName));
        Assert.Null(read.Area(heading).StageName);

        var ladder = read.Projects.Single(p => p.Id == h.A).Ladder!;
        Assert.Equal(1, ladder.Version);
        Assert.Equal(
            [new("Concept", "Ideas"), new("Prototype", "Prototype"), new("Beta", "Beta"), new ReadinessLadderStageDto("Live", "Live")],
            ladder.Stages);
        Assert.Equal(Enumerable.Range(1, 9), ladder.Levels.Select(l => l.Level));
        Assert.Equal(
            new ReadinessLadderLevelDto(3, "Shipped", ReadinessScale.Levels[3].Meaning, true, false, LadderFiles.Epic, false, true),
            ladder.Levels[2]);
        Assert.Equal(
            new ReadinessLadderLevelDto(4, "Works in the lab", "Featured on the front page.", false, true, LadderFiles.None, true, false),
            ladder.Levels[3]);

        // The scale beside the projects is the house one.
        Assert.Equal(ReadinessScale.Levels, read.Levels);
        Assert.Equal(ReadinessScale.Stages, read.Stages);
    }

    [Fact]
    public async Task AProjectWithNoLadder_OrAClearedOne_ReadsTheHouseWords_AndCarriesNoLadder()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        void AssertHouse(ReadinessDto read)
        {
            Assert.All(read.Projects, p => Assert.Null(p.Ladder));
            Assert.Equal(("Proof of concept", "Concept", "Concept"),
                (read.Area(area).LevelName, read.Area(area).LevelStage, read.Area(area).StageName));
        }

        AssertHouse(await h.ReadAsync());

        await h.LadderAsync(h.A, new LadderDto(
            new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: "Shipped") }));
        await h.LadderAsync(h.A, new LadderDto(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>()), basedOn: 1);

        AssertHouse(await h.ReadAsync());
    }

    [Fact]
    public async Task AReadAcrossTwoProjects_GivesEachItsOwnNames()
    {
        var h = await NewAsync();
        var first = await h.AreaAsync("Alerts");
        await h.CapabilityAsync(first, 3, EfHatchCapabilityVerdict.Holds);
        var second = await h.AreaAsync("Pages", project: h.B);
        await h.CapabilityAsync(second, 3, EfHatchCapabilityVerdict.Holds);
        foreach (var (project, name) in new[] { (h.A, "Shipped"), (h.B, "Launched") })
            await h.LadderAsync(project, new LadderDto(
                new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: name) }));

        var read = await h.ReadAsync();

        Assert.Equal("Shipped", read.Area(first).LevelName);
        Assert.Equal("Launched", read.Area(second).LevelName);
        Assert.Equal(["Shipped", "Launched"], read.Projects.Select(p => p.Ladder!.Levels[2].Name));
    }

    // ---- Proposals (HA-3941) ----

    private static LadderDto Named() => new(
        new Dictionary<string, string>(),
        new Dictionary<string, LadderLevelDto> { ["1"] = new(Name: "Heard"), ["2"] = new(Name: "Sketched") });

    [Fact]
    public async Task AWaitingPitch_IsAProposal_AtLevelOneFromOutside_AndLevelTwoFromTheProject()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());
        var brainstorm = await h.PitchAsync("From a brainstorm", PitchSourceKinds.Brainstorm, "AER-4", asked: 3, filedAt: Start.AddHours(-3));
        var person = await h.PitchAsync("From a person", PitchSourceKinds.Person, "Ada", filedAt: Start.AddHours(-2));
        var key = await h.PitchAsync("From a key", PitchSourceKinds.Key, "builder", filedAt: Start.AddHours(-1));
        var outside = await h.PitchAsync("From outside", PitchSourceKinds.Outside, "forum", filedAt: Start.AddHours(-4));

        var project = (await h.ReadAsync()).Project(h.A);

        Assert.Equal(
            [
                new(brainstorm, "From a brainstorm", "brainstorm", "AER-4", 3, Start.AddHours(-3), new(0, 0, 0), 2, "Sketched"),
                new(person, "From a person", "person", "Ada", 1, Start.AddHours(-2), new(0, 0, 0), 2, "Sketched"),
                new(key, "From a key", "key", "builder", 1, Start.AddHours(-1), new(0, 0, 0), 2, "Sketched"),
                new ReadinessProposalDto(outside, "From outside", "outside", "forum", 1, Start.AddHours(-4), new(0, 0, 0), 1, "Heard"),
            ],
            project.Proposals);
        Assert.Equal(0, project.ProposalsMore);
    }

    [Fact]
    public async Task Proposals_PutTheProjectsOwnFirst_ThenTheAgentsPick_ThenTheOlder_CountingEachKeysLatestCall()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());
        var outsideLiked = await h.PitchAsync("outside, liked", PitchSourceKinds.Outside, "forum", filedAt: Start.AddDays(-9));
        var older = await h.PitchAsync("older", filedAt: Start.AddDays(-5));
        var newer = await h.PitchAsync("newer", filedAt: Start.AddDays(-4));
        var liked = await h.PitchAsync("liked", filedAt: Start.AddDays(-1));
        var refused = await h.PitchAsync("refused", filedAt: Start.AddDays(-8));

        foreach (var id in new[] { outsideLiked, liked })
        {
            await h.CallAsync(id, "one", PitchCalls.Yes);
            await h.CallAsync(id, "two", PitchCalls.YesDesign);
        }

        // A key that changed its mind counts once, as its latest call, and a person's call never counts.
        await h.CallAsync(refused, "one", PitchCalls.Yes, Start.AddHours(-2));
        await h.CallAsync(refused, "one", PitchCalls.No, Start.AddHours(-1));
        await h.CallAsync(newer, "Ada", PitchCalls.Yes, byKey: false);

        var proposals = (await h.ReadAsync()).Project(h.A).Proposals!;

        Assert.Equal([liked, older, newer, refused, outsideLiked], proposals.Select(p => p.Id));
        Assert.Equal(new PitchAgentsDto(1, 1, 0), proposals[0].Agents);
        Assert.Equal(new PitchAgentsDto(0, 0, 0), proposals[2].Agents);
        Assert.Equal(new PitchAgentsDto(0, 0, 1), proposals[3].Agents);
    }

    [Fact]
    public async Task Proposals_ListTwoHundred_AndCountTheRest()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());
        for (var i = 0; i < 203; i++)
            h.Db.Pitches.Add(Harness.Pitch(h.A, $"pitch {i}", PitchSourceKinds.Person, "Ada", 1, Start.AddMinutes(i - 300)));
        await h.Db.SaveChangesAsync();

        var project = (await h.ReadAsync()).Project(h.A);

        Assert.Equal((200, 3), (project.Proposals!.Count, project.ProposalsMore));
        Assert.Equal("pitch 0", project.Proposals[0].Title);
        Assert.Equal("pitch 199", project.Proposals[^1].Title);
    }

    [Theory]
    [InlineData(PitchStates.TurnedDown)]
    [InlineData(PitchStates.Filed)]
    public async Task ADecidedPitch_IsGoneFromTheNextRead(string state)
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());
        var pitch = await h.PitchAsync("An idea");
        Assert.Single((await h.ReadAsync()).Project(h.A).Proposals!);

        (await h.Db.Pitches.SingleAsync(p => p.Id == pitch)).State = state;
        await h.Db.SaveChangesAsync();

        var project = (await h.ReadAsync()).Project(h.A);
        Assert.Empty(project.Proposals!);
        Assert.Equal(0, project.ProposalsMore);
    }

    [Fact]
    public async Task AProposal_NeverCarriesTheBody_NorAnEmailAsItsSource()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());
        await h.PitchAsync("From a person", PitchSourceKinds.Person, "ada@example.com", filedAt: Start.AddHours(-2));
        await h.PitchAsync("From a key", PitchSourceKinds.Key, "grace@example.com", filedAt: Start.AddHours(-1));

        var read = await h.ReadAsync();

        Assert.All(read.Project(h.A).Proposals!, p => Assert.Equal("a person", p.Source));
        var json = System.Text.Json.JsonSerializer.Serialize(read);
        Assert.DoesNotContain("the body nobody reads here", json);
        Assert.DoesNotContain("example.com", json);
    }

    [Fact]
    public async Task AProjectWithNoLadder_CarriesNoProposals_AsItAlwaysDid()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.B, Named());
        await h.PitchAsync("An idea in the project with none");

        var read = await h.ReadAsync();

        Assert.Null(read.Project(h.A).Proposals);
        Assert.Null(read.Project(h.A).ProposalsMore);
        Assert.Empty(read.Project(h.B).Proposals!);

        var json = System.Text.Json.JsonSerializer.Serialize(read.Project(h.A), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("proposals", json);
    }

    // ---- What agents started (HA-3945) ----

    private static StubActorDirectory With(params (string Name, Guid Id)[] people)
    {
        var actors = new StubActorDirectory();
        foreach (var (name, id) in people) actors.AddPerson(name, id);
        return actors;
    }

    private static async Task<ReadinessDto> ReadAsAsync(Harness h, IActorDirectory actors, bool wallOn = false) =>
        (await new ReadinessController(
                h.Db, actors, new StubCallerIdentity(), h.Time, RosterSeed.For(h.Db, RosterSeed.NewAppDb(), wallOn, localName: "Robin"))
            .Get(null, null, default)).Value!;

    /// <summary>A project with a ladder whose allowance <paramref name="setter"/> set, as an owner of it where <paramref name="owns"/>.</summary>
    private static async Task<Harness> AllowedAsync(int perDay, Guid setter, bool owns = true)
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.A);
        (project.AgentAllowancePerDay, project.AgentAllowanceSetBy) = (perDay, setter);
        if (owns) h.Db.Add(new EfHatchProjectMember { ProjectId = h.A, PersonId = setter, Role = ProjectMemberRole.Owner, CreatedAt = Start });
        await h.Db.SaveChangesAsync();
        return h;
    }

    private static async Task<long> StartedAsync(
        Harness h, string title, DateTimeOffset at, string key = "ci", string call = PitchCalls.Yes, string? reason = null,
        bool started = true)
    {
        var pitch = await h.PitchAsync(title);
        (await h.Db.Pitches.SingleAsync(p => p.Id == pitch)).State = started ? PitchStates.Filed : PitchStates.Waiting;
        h.Db.PitchVerdicts.Add(new EfHatchPitchVerdict
        {
            PitchId = pitch, Actor = key, ByKey = true, Call = call, Reason = reason, At = at, Started = started,
        });
        await h.Db.SaveChangesAsync();
        return pitch;
    }

    private static async Task<long> FiledAreaAsync(Harness h, string name, long pitch)
    {
        var id = await h.AreaAsync(name);
        (await h.Db.Areas.SingleAsync(a => a.Id == id)).PitchId = pitch;
        await h.Db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task TheStartsOfTheLastSevenDays_AreListedNewestFirst_AndTheDaysAreCounted()
    {
        var owner = Guid.NewGuid();
        var h = await AllowedAsync(5, owner);
        var old = await StartedAsync(h, "Too old", Start.AddDays(-7));
        var earlier = await StartedAsync(h, "Two days ago", Start.AddDays(-2), "builder", PitchCalls.YesDesign, "asked for twice");
        var dayOld = await StartedAsync(h, "A day ago", Start.AddHours(-24));
        var newest = await StartedAsync(h, "Quiet hours", Start.AddHours(-1), reason: "**bold**");
        await StartedAsync(h, "Only advised", Start.AddHours(-2), started: false);
        var area = await FiledAreaAsync(h, "Quiet hours area", newest);

        var project = (await ReadAsAsync(h, With(("Sam", owner)))).Project(h.A);

        Assert.Equal(new ReadinessAllowanceDto(5, 1, "Sam"), project.Allowance);
        Assert.Equal(
            [
                new(newest, "Quiet hours", "ci", PitchCalls.Yes, "**bold**", Start.AddHours(-1), area, "Quiet hours area"),
                new(dayOld, "A day ago", "ci", PitchCalls.Yes, null, Start.AddHours(-24)),
                new ReadinessStartedPitchDto(earlier, "Two days ago", "builder", PitchCalls.YesDesign, "asked for twice", Start.AddDays(-2)),
            ],
            project.StartedByAgents);
        Assert.DoesNotContain(project.StartedByAgents!, s => s.PitchId == old);
    }

    [Fact]
    public async Task APitchWhoseAreaWasRemoved_StaysListed_WithNoArea()
    {
        var owner = Guid.NewGuid();
        var h = await AllowedAsync(1, owner);
        var pitch = await StartedAsync(h, "Quiet hours", Start.AddHours(-1));
        var area = await FiledAreaAsync(h, "Quiet hours", pitch);
        h.Db.Areas.Remove(await h.Db.Areas.SingleAsync(a => a.Id == area));
        await h.Db.SaveChangesAsync();

        var row = Assert.Single((await ReadAsAsync(h, With(("Sam", owner)))).Project(h.A).StartedByAgents!);

        Assert.Equal((pitch, null, null), (row.PitchId, row.AreaId, row.AreaName));
    }

    [Fact]
    public async Task AnAllowanceNobodySet_IsZero_NamesNobody_AndListsNothing()
    {
        var h = await NewAsync();
        await h.LadderAsync(h.A, Named());

        var project = (await h.ReadAsync()).Project(h.A);

        Assert.Equal(new ReadinessAllowanceDto(0, 0), project.Allowance);
        Assert.Empty(project.StartedByAgents!);
    }

    [Theory]
    [InlineData("no longer an owner")]
    [InlineData("gone")]
    [InlineData("scoped out")]
    public async Task AnAllowanceWhoseSetterIsNoOwnerNow_HoldsNothing(string why)
    {
        var owner = Guid.NewGuid();
        var h = await AllowedAsync(2, owner, owns: why != "no longer an owner");
        if (why == "scoped out")
        {
            h.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = owner, Mode = PersonScopeMode.Some, UpdatedBy = "operator", UpdatedAt = Start });
            h.Db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = owner, ProjectId = h.B });
            await h.Db.SaveChangesAsync();
        }

        var actors = why == "gone" ? new StubActorDirectory() : With(("Sam", owner));
        var project = (await ReadAsAsync(h, actors)).Project(h.A);

        Assert.Equal(new ReadinessAllowanceDto(2, 0, HoldsNothing: true), project.Allowance);
    }

    [Theory]
    [InlineData(false, "Robin", false)]
    [InlineData(true, null, true)]
    public async Task TheLocalPersonsAllowance_IsReadByAKey_OnlyWithTheWallOff(bool wallOn, string? name, bool holdsNothing)
    {
        var h = await AllowedAsync(1, LocalCaller.PersonId);

        // A key's request never lists the local person.
        var project = (await ReadAsAsync(h, new StubActorDirectory(), wallOn)).Project(h.A);

        Assert.Equal(new ReadinessAllowanceDto(1, 0, name, holdsNothing), project.Allowance);
    }

    [Fact]
    public async Task AnOwnerNamedByAnEmail_ReadsAsAPerson()
    {
        var owner = Guid.NewGuid();
        var h = await AllowedAsync(1, owner);

        var read = await ReadAsAsync(h, With(("sam@example.com", owner)));

        Assert.Equal("a person", read.Project(h.A).Allowance!.SetBy);
        Assert.DoesNotContain("example.com", System.Text.Json.JsonSerializer.Serialize(read));
    }

    [Fact]
    public async Task AProjectWithNoLadder_AndTheFilesAndPostsRead_CarryNoAllowanceOrStarts()
    {
        var owner = Guid.NewGuid();
        var h = await AllowedAsync(1, owner);
        await StartedAsync(h, "Quiet hours", Start.AddHours(-1));
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        var page = await ReadAsAsync(h, With(("Sam", owner)));
        Assert.Null(page.Project(h.B).Allowance);
        Assert.Null(page.Project(h.B).StartedByAgents);
        var bare = System.Text.Json.JsonSerializer.Serialize(page.Project(h.B), web);
        Assert.DoesNotContain("allowance", bare);
        Assert.DoesNotContain("startedByAgents", bare);

        // What the file and the post ask for.
        var printed = await ReadinessReads.ReadAsync(
            h.Db, With(("Sam", owner)), h.Time, null, Start.AddDays(-7), "given", foot: null, default);
        Assert.All(printed.Projects, p => Assert.Null(p.Allowance));
        Assert.All(printed.Projects, p => Assert.Null(p.StartedByAgents));
    }

    // ---- The harness ----

    [Fact]
    public async Task ANote_IsReadOnItsArea_AndIsStaleOnlyOnceALevelRowFollowsIt_AHeadingCarriesItToo()
    {
        var h = await NewAsync();
        var area = await h.AreaAsync("Alerts");
        var heading = await h.AreaAsync("Platform");
        await h.AreaAsync("Child", heading);
        var plain = await h.AreaAsync("Plain");
        h.Db.AreaLevels.Add(new EfHatchAreaLevel { ProjectId = h.A, AreaId = area, Level = 0, At = Start, Cause = AreaLevelCause.Added });
        foreach (var id in new[] { area, heading })
        {
            var row = await h.Db.Areas.SingleAsync(a => a.Id == id);
            (row.Note, row.NoteBy, row.NoteAt) = ("Invite-only.", "ada", Start.AddDays(1));
        }

        await h.Db.SaveChangesAsync();

        // The note is newer than the area's only level row: fresh.
        var read = await h.ReadAsync();
        Assert.Equal(("Invite-only.", "ada", Start.AddDays(1), false), (read.Area(area).Note, read.Area(area).NoteBy, read.Area(area).NoteAt, read.Area(area).NoteStale));
        Assert.Equal(("Invite-only.", false), (read.Area(heading).Note, read.Area(heading).NoteStale));
        Assert.Equal((null, null, null, false), (read.Area(plain).Note, read.Area(plain).NoteBy, read.Area(plain).NoteAt, read.Area(plain).NoteStale));

        // The level moves after it: stale.
        h.Db.AreaLevels.Add(new EfHatchAreaLevel { ProjectId = h.A, AreaId = area, Level = 3, At = Start.AddDays(2), Cause = AreaLevelCause.Verdict });
        await h.Db.SaveChangesAsync();
        Assert.True((await h.ReadAsync()).Area(area).NoteStale);

        // Saved again after the move, it is fresh again.
        (await h.Db.Areas.SingleAsync(a => a.Id == area)).NoteAt = Start.AddDays(3);
        await h.Db.SaveChangesAsync();
        Assert.False((await h.ReadAsync()).Area(area).NoteStale);
    }

    internal sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int A { get; init; }
        public required int B { get; init; }
        public required int Doing { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }

        private int _issue;

        public async Task<ReadinessDto> ReadAsync() =>
            (await new ReadinessController(Db, new StubActorDirectory(), new StubCallerIdentity(), Time, RosterSeed.For(Db, RosterSeed.NewAppDb())).Get(null, null, default)).Value!;

        public static EfHatchPitch Pitch(int project, string title, string sourceKind, string source, int asked, DateTimeOffset filedAt) => new()
        {
            ProjectId = project, Title = title, Body = "the body nobody reads here", SourceKind = sourceKind, Source = source, Asked = asked,
            FiledBy = source, State = PitchStates.Waiting, CreatedAt = filedAt, UpdatedAt = filedAt,
        };

        /// <summary>A waiting pitch in the first project, or in <paramref name="project"/>.</summary>
        public async Task<long> PitchAsync(
            string title, string sourceKind = PitchSourceKinds.Person, string source = "Ada", int asked = 1, DateTimeOffset? filedAt = null,
            int? project = null)
        {
            var pitch = Pitch(project ?? A, title, sourceKind, source, asked, filedAt ?? Start);
            Db.Pitches.Add(pitch);
            await Db.SaveChangesAsync();
            return pitch.Id;
        }

        public async Task CallAsync(long pitch, string actor, string call, DateTimeOffset? at = null, bool byKey = true)
        {
            Db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = pitch, Actor = actor, ByKey = byKey, Call = call, At = at ?? Start });
            await Db.SaveChangesAsync();
        }

        /// <summary>Writes a project's ladder the way an owner's write does.</summary>
        public async Task LadderAsync(int project, LadderDto ladder, int basedOn = 0)
        {
            var row = await Db.Projects.SingleAsync(p => p.Id == project);
            Assert.True(await LadderWrites.WriteAsync(Db, row, ladder, basedOn, "operator", Start, null, default));
        }

        public async Task<long> AreaAsync(string name, long? parent = null, int? project = null)
        {
            var projectId = project ?? A;
            var siblings = await Db.Areas.CountAsync(a => a.ProjectId == projectId && a.ParentId == parent);
            var area = new EfHatchArea
            {
                ProjectId = projectId, ParentId = parent, Position = siblings + 1, Name = name, CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Add(area);
            await Db.SaveChangesAsync();
            return area.Id;
        }

        public async Task NoteAsync(long area, string text, string by, DateTimeOffset at)
        {
            var row = await Db.Areas.SingleAsync(a => a.Id == area);
            row.Note = text;
            row.NoteBy = by;
            row.NoteAt = at;
            await Db.SaveChangesAsync();
        }

        /// <summary>An ask for an area's next levels: waiting, or filed at an instant into a column, whose ticket is returned.</summary>
        public async Task<EfHatchIssue?> ShapingAsync(
            long area, string by = "Ada", DateTimeOffset? askedAt = null, int? column = null, DateTimeOffset? filedAt = null)
        {
            var project = await Db.Areas.Where(a => a.Id == area).Select(a => a.ProjectId).SingleAsync();
            var ticket = column is { } status ? await EpicAsync("next levels", status, "shaping") : null;

            Db.Add(new EfHatchAreaShaping
            {
                ProjectId = project, AreaId = area, RequestedBy = by, RequestedAt = askedAt ?? Start, Issue = ticket, FiledAt = filedAt,
            });
            await Db.SaveChangesAsync();
            return ticket;
        }

        public async Task GoalAsync(long area, int level, DateOnly? by)
        {
            var row = await Db.Areas.SingleAsync(a => a.Id == area);
            row.GoalLevel = level;
            row.GoalBy = by;
            await Db.SaveChangesAsync();
        }

        /// <summary>A capability in an area at a level, with one verdict where one is named.</summary>
        public async Task<long> CapabilityAsync(long area, int level, string? verdict = null, string? name = null, bool ambition = false, long? driver = null, bool draft = false)
        {
            var project = await Db.Areas.Where(a => a.Id == area).Select(a => a.ProjectId).SingleAsync();
            long? issueId = null;
            if (ambition) issueId = (await EpicAsync("an ambition", Doing, "ambition")).Id;
            if (driver is not null) issueId = driver;

            var capability = new EfHatchCapability
            {
                ProjectId = project, IssueId = issueId, Position = ambition ? 1 : null, Name = name, Statement = $"statement {level}", HowToTell = "run it",
                AreaId = area, Level = level, PlacedByKey = draft, CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Add(capability);
            await Db.SaveChangesAsync();

            if (verdict is not null) await JudgeAsync(capability.Id, verdict);
            return capability.Id;
        }

        public async Task<EfHatchCapabilityVerdict> JudgeAsync(long capability, string verdict)
        {
            var row = new EfHatchCapabilityVerdict
            {
                CapabilityId = capability, Verdict = verdict, LookedAt = "the code", Sha = "abc1234", Author = "operator", CreatedAt = Time.GetUtcNow(),
            };
            Db.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public async Task<EfHatchIssue> EpicAsync(
            string title, int status, string type = "epic", bool held = false, long? parentId = null, string? dangerous = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = A, Number = ++_issue, Type = type, Title = title, StatusId = status, Rank = _issue,
                Held = held, ParentId = parentId, Dangerous = dangerous,
                CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public async Task AskAsync(EfHatchIssue issue, string level)
        {
            Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "hatch-agent", Body = "which way?", Kind = EfHatchComment.Question, Level = level, CreatedAt = Start,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>Whether the readiness read says the capability waits on a person.</summary>
        public async Task<bool> WaitsAsync(long capability) => (await ReadAsync()).Capability(capability).WaitsOnPerson;

        public async Task LinkAsync(EfHatchIssue epic, long capability)
        {
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink { IssueId = epic.Id, CapabilityId = capability, Actor = "operator", At = Start });
            await Db.SaveChangesAsync();
        }
    }

    internal static async Task<Harness> NewAsync(DbContextOptions<HatchContext>? database = null)
    {
        var options = database ?? new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Start };
        var b = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Start };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 60 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 90, IsTerminal = true };
        db.AddRange(a, b, todo, doing, review, done);
        await db.SaveChangesAsync();

        return new Harness { Db = db, Options = options, Time = new FakeTimeProvider(Start), A = a.Id, B = b.Id, Doing = doing.Id, Review = review.Id, Done = done.Id };
    }
}

internal static class ReadinessReadExtensions
{
    public static ReadinessAreaDto Area(this ReadinessDto read, long id) =>
        read.Projects.SelectMany(p => p.Areas).Single(a => a.Id == id);

    public static ReadinessProjectDto Project(this ReadinessDto read, int id) => read.Projects.Single(p => p.Id == id);

    public static ReadinessCapabilityDto Capability(this ReadinessDto read, long id) =>
        read.Projects.SelectMany(p => p.Areas).SelectMany(a => a.Capabilities).Single(c => c.Id == id);
}
