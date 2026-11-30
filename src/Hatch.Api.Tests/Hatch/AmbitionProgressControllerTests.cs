using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/ambitions/progress</c> (HA-2864) through the controller: what it refuses, the
/// order and the narrowing of its rows, and that its figure for now is the bar's.
/// The arithmetic is <see cref="AmbitionProgressTests"/>'s.
/// </summary>
public class AmbitionProgressControllerTests
{
    internal static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 11, 30);

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday", null, "a range bound is an instant (2026-09-12T17:00:00Z) - not \"yesterday\"")]
    [InlineData(null, "tomorrow-ish", "a range bound is an instant (2026-09-12T17:00:00Z) - not \"tomorrow-ish\"")]
    [InlineData("2026-11-20T00:00:00Z", "2026-11-10T00:00:00Z", "a range ends before it begins")]
    public async Task ABadRange_IsRefused_InTheHousesWords(string? from, string? to, string sentence)
    {
        var h = await NewAsync();

        var result = await h.Ambitions.GetProgress(null, null, from, to, 0, default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Theory]
    [InlineData(1441)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_IsRefused(int offsetMinutes)
    {
        var h = await NewAsync();

        var result = await h.Ambitions.GetProgress(null, null, null, null, offsetMinutes, default);

        Assert.Equal(
            $"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}",
            Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(-1440)]
    [InlineData(0)]
    public async Task AnOffsetWithinADay_IsAccepted_AndChangesNoFigure(int offsetMinutes)
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("an ambition", startedAt: Now.AddDays(-5));
        foreach (var statement in new[] { "a", "b", "c", "d" })
        {
            var capability = await h.AddAsync(ambition, statement);
            if (statement != "d") await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        }

        var plain = Assert.Single(await h.ProgressAsync());
        var offset = Assert.Single(await h.ProgressAsync(offsetMinutes: offsetMinutes));

        Assert.NotNull(plain.Now.Likely);
        Assert.Equal(plain.Now, offset.Now);
        Assert.Equal(plain.ScopeSteps, offset.ScopeSteps);
        Assert.Equal(plain.AtStart, offset.AtStart);
        // A record compares its lists by reference, so they are compared apart. The offset moves
        // the day a Because entry is dated and nothing else.
        Assert.Equal(4, Assert.Single(plain.Because).Added);
        Assert.Equal(4, Assert.Single(offset.Because).Added);
        Assert.Equal(JsonSerializer.Serialize(plain.Period), JsonSerializer.Serialize(offset.Period));
    }

    [Fact]
    public async Task AnOffset_DecidesTheDayABecauseEntryIsDated_AndNoFigure()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("an ambition");

        // Added at 23:00 UTC on 30 November: that day at offset 0, and the next day from +60 minutes east.
        h.Time.Advance(TimeSpan.FromHours(11));
        await h.AddAsync(ambition, "it works");
        var added = h.Time.GetUtcNow();
        h.Time.Advance(TimeSpan.FromHours(1));

        var plain = Assert.Single(await h.ProgressAsync());
        var east = Assert.Single(Assert.IsType<AmbitionProgressDto[]>((await h.Ambitions.GetProgress(null, null, null, null, 780, default)).Value));

        Assert.Equal(Now.AddHours(11), added);
        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 11, 30), 1, 0)], plain.Because);
        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 1), 1, 0)], east.Because);
        Assert.Equal(plain.Now, east.Now);
        Assert.Equal(plain.AtStart, east.AtStart);
        Assert.Equal(JsonSerializer.Serialize(plain.Period), JsonSerializer.Serialize(east.Period));
    }

    [Fact]
    public async Task ARow_CarriesAtStart_Moved_AndBecause_OverTheRange()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("an ambition");
        var a = await h.AddAsync(ambition, "a");

        // Added before the range and judged inside it; a second capability is added inside it.
        h.Time.Advance(TimeSpan.FromDays(2));
        await h.JudgeAsync(ambition, a, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(2));
        await h.AddAsync(ambition, "b");

        var row = Assert.Single(await h.ProgressAsync(from: Now.AddDays(1).ToString("O"), to: Now.AddDays(5).ToString("O")));

        // At the start: a is added and not yet judged. Now: a holds and b is added.
        Assert.Equal((1, 0, 1), (row.AtStart.Scope, row.AtStart.Delivered, row.AtStart.Remaining));
        Assert.Equal((2, 1, 1), (row.Now.Scope, row.Now.Delivered, row.Now.Remaining));
        // Neither read has three delivered, so there is no range and nothing moved.
        Assert.Null(row.Moved);
        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 4), 1, 0)], row.Because);
    }

    [Fact]
    public async Task AKeyThatIsNotAKey_IsRefused()
    {
        var h = await NewAsync();

        var result = await h.Ambitions.GetProgress(null, "not a key", null, null, 0, default);

        Assert.Equal("key is not an issue key: not a key", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task AKeyThatNamesNoAmbition_AnswersNothing()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("an ambition");

        Assert.Empty((await h.Ambitions.GetProgress(null, "AER-999", null, null, 0, default)).Value!);
    }

    // ---- Rows ----

    [Fact]
    public async Task TheRange_DefaultsToTheFourteenDaysBeforeNow_AndNowIsRead_AtItsEnd()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("an ambition");

        var row = Assert.Single(await h.ProgressAsync());

        Assert.Equal((Now.AddDays(-14), Now), (row.From, row.To));
    }

    [Fact]
    public async Task AGivenRange_IsEchoedOnEveryRow_AndTheFiguresAreReadAtTo()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("an ambition");
        var capability = await h.AddAsync(ambition, "it works");
        h.Time.Advance(TimeSpan.FromDays(2));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        // The capability was added at Now and judged two days later.
        var before = Assert.Single(await h.ProgressAsync(to: Now.AddDays(1).ToString("O")));
        var after = Assert.Single(await h.ProgressAsync(from: Now.AddDays(-3).ToString("O"), to: Now.AddDays(3).ToString("O")));

        Assert.Equal((1, 0), (before.Now.Scope, before.Now.Delivered));
        Assert.Equal((1, 1), (after.Now.Scope, after.Now.Delivered));
        Assert.Equal((Now.AddDays(-3), Now.AddDays(3)), (after.From, after.To));
    }

    [Fact]
    public async Task Rows_AreInBoardOrder_AndOnlyAmbitions()
    {
        var h = await NewAsync();
        var later = await h.FileAmbitionAsync("later", statusId: h.Doing, rank: 1);
        var second = await h.FileAmbitionAsync("second", statusId: h.Todo, rank: 2);
        var first = await h.FileAmbitionAsync("first", statusId: h.Todo, rank: 1);
        await h.FileAsync("epic", "not an ambition", h.Todo);

        var rows = await h.ProgressAsync();

        Assert.Equal([h.Key(first), h.Key(second), h.Key(later)], rows.Select(r => r.Key));
        Assert.Equal(["first", "second", "later"], rows.Select(r => r.Title));
        Assert.All(rows, r => Assert.Equal("AER", r.ProjectKey));
    }

    [Fact]
    public async Task AProjectIdAndAKey_NarrowTheRows()
    {
        var h = await NewAsync();
        var here = await h.FileAmbitionAsync("here");
        var there = await h.FileAmbitionAsync("there", project: h.Other);

        Assert.Equal([h.Key(here), h.Key(there)], (await h.ProgressAsync()).Select(r => r.Key));
        Assert.Equal([h.Key(there)], (await h.ProgressAsync(projectIds: [h.Other])).Select(r => r.Key));
        Assert.Equal([h.Key(here)], (await h.ProgressAsync(key: h.Key(here))).Select(r => r.Key));
        Assert.Empty(await h.ProgressAsync(projectIds: [h.Other], key: h.Key(here)));
    }

    [Fact]
    public async Task AnAmbitionStartedNowhere_CarriesNoStartedAt()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("fresh");
        var started = await h.FileAmbitionAsync("started", startedAt: Now.AddDays(-5));

        var rows = await h.ProgressAsync();

        Assert.Equal([null, Now.AddDays(-5)], rows.Select(r => r.StartedAt));
        Assert.Equal(h.Key(started), rows[1].Key);
    }

    // ---- Agreement with the bar ----

    [Fact]
    public async Task Delivered_WithToLeftOut_IsTheHoldsOfTheAmbitionsRow()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");

        var a = await h.AddAsync(ambition, "a");
        var b = await h.AddAsync(ambition, "b");
        var c = await h.AddAsync(ambition, "c");
        var d = await h.AddAsync(ambition, "d");
        var e = await h.AddAsync(ambition, "e");

        // a holds. b held and stopped. c held, stopped and holds again. d held and was removed.
        // e is judged cannot tell. Holding now: a and c. Delivered, the same two.
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, a, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(ambition, b, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(ambition, c, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(ambition, d, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, b, EfHatchCapabilityVerdict.DoesNotHold);
        await h.JudgeAsync(ambition, c, EfHatchCapabilityVerdict.DoesNotHold);
        await h.JudgeAsync(ambition, e, EfHatchCapabilityVerdict.CannotTell);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, c, EfHatchCapabilityVerdict.Holds);
        await h.RemoveAsync(ambition, d);
        h.Time.Advance(TimeSpan.FromHours(1));

        var row = Assert.Single(await h.AmbitionsAsync());
        var progress = Assert.Single(await h.ProgressAsync());

        Assert.Equal((4, 2), (row.Capabilities, row.Holds));
        Assert.Equal((row.Capabilities, row.Holds), (progress.Now.Scope, progress.Now.Delivered));
        Assert.Equal(row.Key, progress.Key);
    }

    // ---- Deliveries ----

    [Fact]
    public async Task TwoCapabilitiesDeliveredOneDay_AreOneEntry_WithACountOfTwo()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var first = await h.AddAsync(ambition, "first");
        var second = await h.AddAsync(ambition, "second");
        var third = await h.AddAsync(ambition, "third");

        // second is judged before first, so the order is the position's, not the verdict's.
        await h.JudgeAsync(ambition, third, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(2));
        await h.JudgeAsync(ambition, second, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.JudgeAsync(ambition, first, EfHatchCapabilityVerdict.Holds);

        var row = Assert.Single(await h.ProgressAsync(to: Now.AddDays(3).ToString("O")));

        Assert.Equal([Today, Today.AddDays(2)], row.Deliveries.Select(d => d.Day));
        Assert.Equal([1, 2], row.Deliveries.Select(d => d.Count));
        Assert.Equal(
            [new AmbitionDeliveredDto(first, 1, "first", null), new AmbitionDeliveredDto(second, 2, "second", null)],
            row.Deliveries[1].Capabilities);
        Assert.All(row.Deliveries, d => Assert.Empty(d.Landed));
    }

    [Fact]
    public async Task ARunThatBrokeAndRestarted_IsListedOnTheDayItRestarted()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var capability = await h.AddAsync(ambition, "it works");

        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.DoesNotHold);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        var row = Assert.Single(await h.ProgressAsync(to: Now.AddDays(4).ToString("O")));

        Assert.Equal(Today.AddDays(2), Assert.Single(row.Deliveries).Day);
    }

    [Fact]
    public async Task History_IsNotNarrowedByFrom_AndStopsAtTo()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var early = await h.AddAsync(ambition, "early");
        var late = await h.AddAsync(ambition, "late");
        await h.JudgeAsync(ambition, early, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(10));
        await h.JudgeAsync(ambition, late, EfHatchCapabilityVerdict.Holds);
        await h.AddAsync(ambition, "later");

        var row = Assert.Single(await h.ProgressAsync(from: Now.AddDays(4).ToString("O"), to: Now.AddDays(5).ToString("O")));

        Assert.Equal(Today, Assert.Single(row.Deliveries).Day);
        Assert.Equal([new AmbitionScopeStepDto(Now, 2)], row.ScopeSteps);
    }

    [Fact]
    public async Task ACapabilityRemoved_IsNotListed_AndTheScopeStepsDown()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var kept = await h.AddAsync(ambition, "kept");
        var removed = await h.AddAsync(ambition, "removed");
        await h.JudgeAsync(ambition, removed, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(ambition, kept, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.RemoveAsync(ambition, removed);

        var row = Assert.Single(await h.ProgressAsync(to: Now.AddDays(3).ToString("O")));

        // The removed one's day goes with it: nothing else was delivered then.
        var delivery = Assert.Single(row.Deliveries);
        Assert.Equal(Today.AddDays(1), delivery.Day);
        Assert.Equal([kept], delivery.Capabilities.Select(c => c.Id));
        Assert.Equal([new AmbitionScopeStepDto(Now, 2), new AmbitionScopeStepDto(Now.AddDays(2), 1)], row.ScopeSteps);
    }

    [Fact]
    public async Task EachRow_CarriesItsOwnHistory()
    {
        var h = await NewAsync();
        var here = await h.FileAmbitionAsync("here", rank: 1);
        var there = await h.FileAmbitionAsync("there", rank: 2);
        await h.FileAmbitionAsync("bare", rank: 3);
        var a = await h.AddAsync(here, "here's");
        var b = await h.AddAsync(there, "there's");
        await h.JudgeAsync(here, a, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(there, b, EfHatchCapabilityVerdict.Holds);
        var landed = await h.FileEpicAsync(there, "landed there", h.Done, closedAt: Now);
        var open = await h.FileEpicAsync(here, "open here", h.Todo);

        var rows = await h.ProgressAsync();

        Assert.Equal(["here's"], rows[0].Deliveries.Single().Capabilities.Select(c => c.Statement));
        Assert.Empty(rows[0].Deliveries.Single().Landed);
        Assert.Equal([h.Key(open)], rows[0].OpenEpics.Select(e => e.Key));
        Assert.Equal(["there's"], rows[1].Deliveries.Single().Capabilities.Select(c => c.Statement));
        Assert.Equal([h.Key(landed)], rows[1].Deliveries.Single().Landed.Select(e => e.Key));
        Assert.Empty(rows[1].OpenEpics);
        Assert.Empty(rows[2].Deliveries);
        Assert.Empty(rows[2].ScopeSteps);
        Assert.Empty(rows[2].OpenEpics);
    }

    // ---- Landed ----

    [Fact]
    public async Task EpicsClosedOnADeliveryDay_AreInLanded_FirstClosedFirst_WithKeyAndTitle()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var capability = await h.AddAsync(ambition, "it works");
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        // Midnight and the day's last second are the delivery's day; a second either side is not.
        var midnight = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        var last = await h.FileEpicAsync(ambition, "last", h.Done, closedAt: midnight.AddDays(1).AddSeconds(-1), rank: 1);
        var first = await h.FileEpicAsync(ambition, "first", h.Done, closedAt: midnight, rank: 2);
        await h.FileEpicAsync(ambition, "the day before", h.Done, closedAt: midnight.AddSeconds(-1));
        await h.FileEpicAsync(ambition, "the day after", h.Done, closedAt: midnight.AddDays(1));
        await h.FileEpicAsync(ambition, "still open", h.Todo);
        // A story closed that day, and an epic under another epic, are not epics under the ambition.
        await h.FileEpicAsync(ambition, "a story", h.Done, closedAt: Now, type: "story");
        await h.FileEpicAsync(first, "a grandchild", h.Done, closedAt: Now);

        var row = Assert.Single(await h.ProgressAsync());

        Assert.Equal(
            [new AmbitionDeliveryEpicDto(h.Key(first), "first"), new AmbitionDeliveryEpicDto(h.Key(last), "last")],
            Assert.Single(row.Deliveries).Landed);
    }

    [Fact]
    public async Task ADayWithNoDelivery_HasNoEntry_WhateverLandedOnIt()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        await h.AddAsync(ambition, "not yet");
        await h.FileEpicAsync(ambition, "landed", h.Done, closedAt: Now);

        Assert.Empty(Assert.Single(await h.ProgressAsync()).Deliveries);
    }

    // ---- The reader's day ----

    [Theory]
    [InlineData(0, 30, true)]
    [InlineData(719, 30, true)]
    [InlineData(720, 31, false)]
    [InlineData(-720, 30, true)]
    [InlineData(-721, 29, false)]
    public async Task TheDayBoundary_MovesWithTheOffset(int offsetMinutes, int day, bool landsTogether)
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var capability = await h.AddAsync(ambition, "it works");
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        // Delivered at noon UTC. The epic closes six hours away, towards the midnight the offset can move in between.
        var closed = await h.FileEpicAsync(ambition, "landed", h.Done, closedAt: Now.AddHours(offsetMinutes >= 0 ? -6 : 6));

        var row = Assert.Single(await h.ProgressAsync(offsetMinutes: offsetMinutes));

        var expected = new DateOnly(2026, 11, 1).AddDays(day - 1);
        var delivery = Assert.Single(row.Deliveries);
        Assert.Equal(expected, delivery.Day);
        string[] together = landsTogether ? [h.Key(closed)] : [];
        Assert.Equal(together, delivery.Landed.Select(e => e.Key));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(720, 31)]
    [InlineData(-721, 29)]
    public async Task FiledOn_IsTheReadersDayOfCreatedAt(int offsetMinutes, int day)
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        await h.FileEpicAsync(ambition, "an epic", h.Todo);

        var row = Assert.Single(await h.ProgressAsync(offsetMinutes: offsetMinutes));

        Assert.Equal(new DateOnly(2026, 11, 1).AddDays(day - 1), Assert.Single(row.OpenEpics).FiledOn);
    }

    // ---- Open epics ----

    [Fact]
    public async Task OpenEpics_AreTheAmbitionsRowsOpen_FieldForField()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var other = await h.FileAmbitionAsync("another", rank: 2);
        var a = await h.AddAsync(ambition, "a");
        var b = await h.AddAsync(ambition, "b");
        var theirs = await h.AddAsync(other, "theirs");

        var second = await h.FileEpicAsync(ambition, "second", h.Doing, rank: 2, held: true);
        var first = await h.FileEpicAsync(ambition, "first", h.Todo, rank: 1);
        await h.FileEpicAsync(ambition, "closed", h.Done, closedAt: Now);
        await h.LinkAsync(second, b);
        await h.LinkAsync(second, a);
        // A link written across ambitions is not a position.
        await h.LinkAsync(first, theirs);

        var open = (await h.AmbitionsAsync()).Single(r => r.Key == h.Key(ambition)).Open;
        var epics = (await h.ProgressAsync(key: h.Key(ambition))).Single().OpenEpics;

        Assert.Equal([h.Key(first), h.Key(second)], epics.Select(e => e.Key));
        Assert.Equal(
            open.Select(e => (e.Key, e.Title, e.StatusId, e.StatusName, e.WaitsOnPerson, e.Why, string.Join(",", e.Serves))),
            epics.Select(e => (e.Key, e.Title, e.StatusId, e.StatusName, e.WaitsOnPerson, e.Why, string.Join(",", e.Serves))));
        Assert.Equal([false, true], epics.Select(e => e.WaitsOnPerson));
        Assert.Equal([0, 2], epics.Select(e => e.Serves.Count));
    }

    // ---- The stage of each capability ----

    /// <summary>
    /// An ambition with a capability in each stage: one that holds while an epic in review also serves it, one served by
    /// an epic in review, one by an epic in implementation, one by an epic in todo, one by a held epic alone, and one
    /// by a closed epic alone. Returns the ambition and the capabilities in that order.
    /// </summary>
    private static async Task<(EfHatchIssue Ambition, long[] Capabilities)> FileEveryStageAsync(Harness h)
    {
        var ambition = await h.FileAmbitionAsync("the ambition");
        long[] c = [
            await h.AddAsync(ambition, "delivered"), await h.AddAsync(ambition, "in review"), await h.AddAsync(ambition, "building"),
            await h.AddAsync(ambition, "planned"), await h.AddAsync(ambition, "waiting"), await h.AddAsync(ambition, "not started")];
        await h.JudgeAsync(ambition, c[0], EfHatchCapabilityVerdict.Holds);

        var reviewing = await h.FileEpicAsync(ambition, "reviewing", h.Review, rank: 1);
        var building = await h.FileEpicAsync(ambition, "building", h.Doing, rank: 2);
        var planned = await h.FileEpicAsync(ambition, "planned", h.Todo, rank: 3);
        var waiting = await h.FileEpicAsync(ambition, "waiting", h.Todo, rank: 4, held: true);
        var closed = await h.FileEpicAsync(ambition, "closed", h.Done, closedAt: Now, rank: 5);
        await h.LinkAsync(reviewing, c[0]);
        await h.LinkAsync(reviewing, c[1]);
        await h.LinkAsync(building, c[2]);
        await h.LinkAsync(planned, c[3]);
        await h.LinkAsync(waiting, c[4]);
        await h.LinkAsync(closed, c[5]);

        return (ambition, c);
    }

    [Fact]
    public async Task EachCapability_CarriesItsStage_InPositionOrder()
    {
        var h = await NewAsync();
        var (_, c) = await FileEveryStageAsync(h);

        var entries = Assert.Single(await h.ProgressAsync()).Capabilities;

        Assert.Equal(c, entries.Select(e => e.Id));
        Assert.Equal([1, 2, 3, 4, 5, 6], entries.Select(e => e.Position));
        Assert.Equal(
            ["delivered", "in_review", "building", "planned", "planned", "not_started"],
            entries.Select(e => e.Stage));
        Assert.Equal([false, false, false, false, true, false], entries.Select(e => e.WaitsOnPerson));
        Assert.Equal(
            ["delivered", "in review", "building", "planned", "waiting", "not started"],
            entries.Select(e => e.ShortName));
    }

    [Fact]
    public async Task TheStages_AgreeWithTheAmbitionsRowsFourCounts_AndNameOnlyItsOpenEpics()
    {
        var h = await NewAsync();
        var (ambition, c) = await FileEveryStageAsync(h);
        // A second epic serving the planned capability and the building one: the furthest along decides.
        var both = await h.FileEpicAsync(ambition, "both", h.Todo, rank: 6);
        await h.LinkAsync(both, c[2]);
        await h.LinkAsync(both, c[3]);

        var row = Assert.Single(await h.AmbitionsAsync());
        var progress = Assert.Single(await h.ProgressAsync());
        var entries = progress.Capabilities;

        Assert.Equal((1, 1, 4, 1), (row.Holds, row.NotStarted, row.InFlight + row.WaitsOnPerson, row.WaitsOnPerson));
        Assert.Equal(row.Holds, entries.Count(e => e.Stage == "delivered"));
        Assert.Equal(row.NotStarted, entries.Count(e => e.Stage == "not_started"));
        Assert.Equal(
            row.InFlight + row.WaitsOnPerson,
            entries.Count(e => e.Stage is "planned" or "building" or "in_review"));
        Assert.Equal(row.WaitsOnPerson, entries.Count(e => e.WaitsOnPerson));

        // Each key is one of the row's own open epics, in that order.
        var open = progress.OpenEpics.Select(e => e.Key).ToList();
        Assert.All(entries, e => Assert.Equal(open.Where(e.EpicKeys.Contains), e.EpicKeys));
        Assert.Empty(entries[5].EpicKeys);
        Assert.Equal(2, entries[3].EpicKeys.Count);
        Assert.Equal("building", entries[2].Stage);
        Assert.Equal("planned", entries[3].Stage);
    }

    [Fact]
    public async Task RenamingEveryColumn_ReadsTheSameStages()
    {
        var h = await NewAsync();
        await FileEveryStageAsync(h);
        var before = Assert.Single(await h.ProgressAsync()).Capabilities.Select(e => e.Stage).ToList();

        foreach (var status in await h.Db.Statuses.ToListAsync()) status.Name = $"column {status.Id * 7}";
        await h.Db.SaveChangesAsync();

        var after = Assert.Single(await h.ProgressAsync()).Capabilities.Select(e => e.Stage).ToList();

        Assert.Equal(["delivered", "in_review", "building", "planned", "planned", "not_started"], before);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task FromAndTo_MoveNoEntry()
    {
        var h = await NewAsync();
        await FileEveryStageAsync(h);

        var now = Assert.Single(await h.ProgressAsync()).Capabilities;
        var then = Assert.Single(await h.ProgressAsync(from: Now.AddDays(-60).ToString("O"), to: Now.AddDays(-30).ToString("O"))).Capabilities;

        Assert.Equal(JsonSerializer.Serialize(now), JsonSerializer.Serialize(then));
    }

    // ---- The state, statement, summary and read-at of the report's sections (HA-2869) ----

    [Fact]
    public async Task EachCapability_CarriesItsState_AndEveryStageThatIsOpenIsInProgress()
    {
        var h = await NewAsync();
        await FileEveryStageAsync(h);

        var entries = Assert.Single(await h.ProgressAsync()).Capabilities;

        // Delivered holds whatever its epics say; an epic in each of review, implementation and todo is
        // in progress; a held epic alone waits on a person; a closed epic alone is not started.
        Assert.Equal(
            [CapabilityState.Delivered, CapabilityState.InProgress, CapabilityState.InProgress, CapabilityState.InProgress, CapabilityState.Waiting, CapabilityState.NotStarted],
            entries.Select(e => e.State));
        Assert.Equal(["delivered", "in-progress", "in-progress", "in-progress", "waiting", "not-started"], entries.Select(e => e.State));
    }

    [Fact]
    public async Task AnEpicThatWaits_AndOneThatDoesNot_LeaveTheCapabilityInProgress()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var capability = await h.AddAsync(ambition, "served twice");
        var held = await h.FileEpicAsync(ambition, "held", h.Doing, rank: 1, held: true);
        var free = await h.FileEpicAsync(ambition, "free", h.Doing, rank: 2);
        await h.LinkAsync(held, capability);
        await h.LinkAsync(free, capability);

        Assert.Equal("in-progress", Assert.Single(Assert.Single(await h.ProgressAsync()).Capabilities).State);
    }

    [Fact]
    public async Task CountingTheStates_GivesTheAmbitionsRowsFourCounts()
    {
        var h = await NewAsync();
        await FileEveryStageAsync(h);

        var row = Assert.Single(await h.AmbitionsAsync());
        var entries = Assert.Single(await h.ProgressAsync()).Capabilities;

        Assert.Equal(
            (row.Holds, row.WaitsOnPerson, row.InFlight, row.NotStarted),
            (entries.Count(e => e.State == CapabilityState.Delivered),
             entries.Count(e => e.State == CapabilityState.Waiting),
             entries.Count(e => e.State == CapabilityState.InProgress),
             entries.Count(e => e.State == CapabilityState.NotStarted)));
        Assert.Equal((1, 1, 3, 1), (row.Holds, row.WaitsOnPerson, row.InFlight, row.NotStarted));
    }

    [Fact]
    public async Task AStatement_IsAsItStandsNow_AfterAnEdit()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var capability = await h.AddAsync(ambition, "the first wording");

        Assert.Equal("the first wording", Assert.Single(Assert.Single(await h.ProgressAsync()).Capabilities).Statement);

        Assert.NotNull(
            (await h.Capabilities.PatchCapability(h.Key(ambition), capability, new CapabilityPatchRequest(Statement: "the second wording"), default)).Value);

        Assert.Equal("the second wording", Assert.Single(Assert.Single(await h.ProgressAsync()).Capabilities).Statement);
    }

    [Fact]
    public async Task ASummary_IsTheFirstSentenceOfTheDescription_AndEmptyWithNone()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("described", rank: 1, description: "Stock counts that agree with the shelf. And a second sentence.");
        await h.FileAmbitionAsync("bare", rank: 2);

        var rows = await h.ProgressAsync();
        var theirs = (await h.AmbitionsAsync()).ToDictionary(a => a.Key);

        Assert.Equal("Stock counts that agree with the shelf.", rows[0].Summary);
        Assert.Equal("", rows[1].Summary);
        Assert.All(rows, r => Assert.Equal(theirs[r.Key].Summary, r.Summary));
    }

    [Fact]
    public async Task ReadAt_IsTheClock_OnEveryRow_AndIsNotTo()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("one", rank: 1);
        await h.FileAmbitionAsync("two", rank: 2);
        var earlier = Now.AddDays(-3);

        var rows = await h.ProgressAsync();
        var back = await h.ProgressAsync(from: Now.AddDays(-10).ToString("O"), to: earlier.ToString("O"));

        Assert.All(rows, r => Assert.Equal((Now, Now), (r.ReadAt, r.To)));
        Assert.All(back, r => Assert.Equal((Now, earlier), (r.ReadAt, r.To)));
    }

    [Fact]
    public async Task AShortName_IsTheWrittenOne_OrTheStartOfTheStatement()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var statement = string.Join(" ", Enumerable.Repeat("a long statement", 8));
        await h.AddAsync(ambition, "its statement", name: "Its name");
        await h.AddAsync(ambition, "short and whole");
        await h.AddAsync(ambition, statement);

        var names = Assert.Single(await h.ProgressAsync()).Capabilities.Select(e => e.ShortName).ToList();

        Assert.Equal("Its name", names[0]);
        Assert.Equal("short and whole", names[1]);
        Assert.True(names[2].Length <= 60);
        Assert.EndsWith("…", names[2]);
        Assert.StartsWith("a long statement", names[2]);
    }

    [Fact]
    public async Task ADeliveredCapability_CarriesItsWrittenName_OrNullWhereThereIsNone()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition", statusId: h.Doing, startedAt: Now.AddDays(-5));
        var named = await h.AddAsync(ambition, "its statement", name: "  Its name ");
        var unnamed = await h.AddAsync(ambition, "no name written");
        var blank = await h.AddAsync(ambition, "a blank name", name: "   ");
        foreach (var id in new[] { named, unnamed, blank }) await h.JudgeAsync(ambition, id, EfHatchCapabilityVerdict.Holds);

        var delivered = Assert.Single(Assert.Single(await h.ProgressAsync()).Deliveries).Capabilities;
        var report = Assert.Single(Assert.Single((await h.ReportAsync()).Ambitions).Progress.Deliveries).Capabilities;

        Assert.Equal(["Its name", null, null], delivered.Select(c => c.Name));
        Assert.Equal(["its statement", "no name written", "a blank name"], delivered.Select(c => c.Statement));
        Assert.Equal(delivered.Select(c => c.Name), report.Select(c => c.Name));
    }

    [Fact]
    public async Task AnEpicTheReadersScopeHides_IsNotNamed_AndLeavesItsCapabilityNotStarted()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("the ambition");
        var capability = await h.AddAsync(ambition, "served from elsewhere");
        var hidden = await h.FileEpicAsync(ambition, "hidden", h.Doing, project: h.Other);
        await h.LinkAsync(hidden, capability);

        var seen = Assert.Single(Assert.Single(await h.ProgressAsync()).Capabilities);
        Assert.Equal("building", seen.Stage);
        Assert.Equal([h.Key(hidden)], seen.EpicKeys);

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var controller = new AmbitionsController(scoped, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), h.Time);
        var row = Assert.Single(Assert.IsType<AmbitionProgressDto[]>((await controller.GetProgress(null, null, null, null, 0, default)).Value));

        Assert.Empty(row.OpenEpics);
        var entry = Assert.Single(row.Capabilities);
        Assert.Equal("not_started", entry.Stage);
        Assert.Empty(entry.EpicKeys);
        Assert.False(entry.WaitsOnPerson);
    }

    // ---- The project's note ----

    private static void AssertNote(string expected, DateTimeOffset writtenAt, AmbitionProgressDto row) =>
        Assert.Equal(new ProjectNoteDto(expected, "a person", writtenAt), row.ProjectNote);

    [Fact]
    public async Task AProjectsNote_IsOnEveryRowOfItsAmbitions_AndOnNoOthers()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("first", rank: 1);
        await h.FileAmbitionAsync("second", rank: 2);
        await h.FileAmbitionAsync("elsewhere", project: h.Other, rank: 3);
        await h.NoteAsync(h.ProjectId, "look at the import", Now.AddDays(-1));

        var rows = await h.ProgressAsync();

        Assert.Equal(["first", "second", "elsewhere"], rows.Select(r => r.Title));
        AssertNote("look at the import", Now.AddDays(-1), rows[0]);
        AssertNote("look at the import", Now.AddDays(-1), rows[1]);
        Assert.Null(rows[2].ProjectNote);
    }

    [Fact]
    public async Task ARowWhoseProjectHasNoNote_CarriesNone()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("an ambition");

        Assert.Null(Assert.Single(await h.ProgressAsync()).ProjectNote);
    }

    [Theory]
    [InlineData(-10, -1, false)]
    [InlineData(-10, 0, true)]
    [InlineData(-7, 0, true)]
    [InlineData(-4, 0, true)]
    [InlineData(-4, 1, false)]
    public async Task ANote_ShowsOnlyWhereItWasWrittenInsideTheRange_BothEndsIncluded(int day, int seconds, bool shows)
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("an ambition");
        // The range runs from ten days ago to four. A second either side of an end is outside it.
        var written = Now.AddDays(day).AddSeconds(seconds);
        await h.NoteAsync(h.ProjectId, "a note", written);

        var row = Assert.Single(await h.ProgressAsync(from: Now.AddDays(-10).ToString("O"), to: Now.AddDays(-4).ToString("O")));

        if (shows) AssertNote("a note", written, row);
        else Assert.Null(row.ProjectNote);
    }

    [Fact]
    public async Task ANote_OnAProjectTheReadersScopeHides_IsOnNoRow()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("seen", rank: 1);
        await h.FileAmbitionAsync("hidden", project: h.Other, rank: 2);
        await h.NoteAsync(h.Other, "not for this reader", Now.AddDays(-1));

        await using var scoped = ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId));
        var controller = new AmbitionsController(scoped, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), h.Time);
        var row = Assert.Single(Assert.IsType<AmbitionProgressDto[]>((await controller.GetProgress(null, null, null, null, 0, default)).Value));

        Assert.Equal("seen", row.Title);
        Assert.Null(row.ProjectNote);
    }

    [Fact]
    public async Task TheReport_AppliesTheRule_ToEachRowsOwnPeriod()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("long running", h.Doing, rank: 1, startedAt: Now.AddDays(-10));
        await h.FileAmbitionAsync("just started", h.Doing, rank: 2, startedAt: Now.AddDays(-1));
        await h.NoteAsync(h.ProjectId, "a note", Now.AddDays(-5));

        var fortnight = (await h.ReportAsync()).Ambitions;
        var sinceStart = (await h.ReportAsync(from: "start")).Ambitions;

        Assert.Equal(2, fortnight.Count);
        Assert.All(fortnight, r => AssertNote("a note", Now.AddDays(-5), r.Progress));
        Assert.Equal(["long running", "just started"], sinceStart.Select(r => r.Progress.Title));
        AssertNote("a note", Now.AddDays(-5), sinceStart[0].Progress);
        Assert.Null(sinceStart[1].Progress.ProjectNote);
    }

    // ---- The harness ----

    internal sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AmbitionsController Ambitions { get; init; }
        public required IssueCapabilitiesController Capabilities { get; init; }
        public required int ProjectId { get; init; }
        public required int Other { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }

        private int next = 1;

        public async Task NoteAsync(int project, string note, DateTimeOffset writtenAt)
        {
            Db.ProjectReportNotes.Add(new EfHatchProjectReportNote
            {
                ProjectId = project, Note = note, WrittenBy = "a person", WrittenAt = writtenAt,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue under another, filed at <see cref="Now"/>: an epic unless a type is named.</summary>
        public async Task<EfHatchIssue> FileEpicAsync(
            EfHatchIssue parent, string title, int statusId, DateTimeOffset? closedAt = null, int rank = 1,
            bool held = false, string type = "epic", int? project = null)
        {
            var epic = await FileAsync(type, title, statusId, project, rank);
            epic.ParentId = parent.Id;
            epic.ClosedAt = closedAt;
            epic.Held = held;
            await Db.SaveChangesAsync();
            return epic;
        }

        public async Task LinkAsync(EfHatchIssue epic, long capability)
        {
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink { IssueId = epic.Id, CapabilityId = capability, Actor = "operator", At = Now });
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchIssue> FileAsync(
            string type, string title, int statusId, int? project = null, int rank = 1, DateTimeOffset? startedAt = null,
            DateTimeOffset? closedAt = null, decimal? budgetUsd = null, string description = "")
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project ?? ProjectId, Number = next++, Type = type, Title = title, Description = description,
                StatusId = statusId, Rank = rank, StartedAt = startedAt, ClosedAt = closedAt, BudgetUsd = budgetUsd,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public Task<EfHatchIssue> FileAmbitionAsync(
            string title, int? statusId = null, int? project = null, int rank = 1, DateTimeOffset? startedAt = null,
            DateTimeOffset? closedAt = null, decimal? budgetUsd = null, string description = "") =>
            FileAsync("ambition", title, statusId ?? Todo, project, rank, startedAt, closedAt, budgetUsd, description);

        /// <summary>A work log row on the issue, priced or not.</summary>
        public async Task LogAsync(EfHatchIssue issue, decimal? cost)
        {
            Db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = issue.Id, SessionId = $"s-{Guid.NewGuid():N}",
                StartedAt = Now, EndedAt = Now, DurationMs = 0, CreatedAt = Now, CostUsd = cost,
            });

            await Db.SaveChangesAsync();
        }

        public async Task<AmbitionReportDto> ReportAsync(
            List<int>? projectIds = null, string? from = null, string? to = null, int offsetMinutes = 0) =>
            (await Ambitions.GetReport(projectIds, from, to, offsetMinutes, default)).Value
                ?? throw new InvalidOperationException("the read was refused");

        public string Key(EfHatchIssue issue) => IssueKey.Format(issue.ProjectId == ProjectId ? "AER" : "OPS", issue.Number);

        public async Task<long> AddAsync(EfHatchIssue ambition, string statement, string? name = null)
        {
            var result = await Capabilities.PostCapability(Key(ambition), new CapabilityCreateRequest(statement, "look", Name: name), default);
            return ((CapabilityDto)Assert.IsType<CreatedAtActionResult>(result.Result).Value!).Id;
        }

        public async Task JudgeAsync(EfHatchIssue ambition, long capability, string verdict) =>
            Assert.IsType<CreatedAtActionResult>(
                (await Capabilities.PostVerdict(Key(ambition), capability, new CapabilityVerdictRequest(verdict, "the code", "abc1234"), default)).Result);

        public async Task RemoveAsync(EfHatchIssue ambition, long capability) =>
            Assert.IsType<NoContentResult>(await Capabilities.DeleteCapability(Key(ambition), capability, default));

        public async Task<AmbitionProgressDto[]> ProgressAsync(
            List<int>? projectIds = null, string? key = null, string? from = null, string? to = null, int offsetMinutes = 0) =>
            (await Ambitions.GetProgress(projectIds, key, from, to, offsetMinutes, default)).Value
                ?? throw new InvalidOperationException("the read was refused");

        public async Task<AmbitionRowDto[]> AmbitionsAsync() =>
            (await Ambitions.GetAmbitions(null, null, default)).Value ?? throw new InvalidOperationException("the read was refused");
    }

    internal static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, other, todo, doing, review, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new MeScopeTests.StubCaller(null, null, null);

        return new Harness
        {
            Db = db,
            Options = options,
            Time = time,
            Ambitions = new AmbitionsController(db, new StubActorDirectory(), caller, time),
            Capabilities = new IssueCapabilitiesController(db, caller, time),
            ProjectId = project.Id,
            Other = other.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Review = review.Id,
            Done = done.Id,
        };
    }
}
