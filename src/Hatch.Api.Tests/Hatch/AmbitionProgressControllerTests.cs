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
            [new AmbitionDeliveredDto(first, 1, "first"), new AmbitionDeliveredDto(second, 2, "second")],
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

    // ---- The harness ----

    internal sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AmbitionsController Ambitions { get; init; }
        public required IssueCapabilitiesController Capabilities { get; init; }
        public required int ProjectId { get; init; }
        public required int Other { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Done { get; init; }

        private int next = 1;

        /// <summary>An issue under another, filed at <see cref="Now"/>: an epic unless a type is named.</summary>
        public async Task<EfHatchIssue> FileEpicAsync(
            EfHatchIssue parent, string title, int statusId, DateTimeOffset? closedAt = null, int rank = 1,
            bool held = false, string type = "epic")
        {
            var epic = await FileAsync(type, title, statusId, rank: rank);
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
            DateTimeOffset? closedAt = null, decimal? budgetUsd = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project ?? ProjectId, Number = next++, Type = type, Title = title, Description = "",
                StatusId = statusId, Rank = rank, StartedAt = startedAt, ClosedAt = closedAt, BudgetUsd = budgetUsd,
                CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public Task<EfHatchIssue> FileAmbitionAsync(
            string title, int? statusId = null, int? project = null, int rank = 1, DateTimeOffset? startedAt = null,
            DateTimeOffset? closedAt = null, decimal? budgetUsd = null) =>
            FileAsync("ambition", title, statusId ?? Todo, project, rank, startedAt, closedAt, budgetUsd);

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

        public async Task<long> AddAsync(EfHatchIssue ambition, string statement)
        {
            var result = await Capabilities.PostCapability(Key(ambition), new CapabilityCreateRequest(statement, "look"), default);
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
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OPS", Name = "Operations", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, other, todo, doing, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new MeScopeTests.StubCaller(null, null, null);

        return new Harness
        {
            Db = db,
            Time = time,
            Ambitions = new AmbitionsController(db, new StubActorDirectory(), caller, time),
            Capabilities = new IssueCapabilitiesController(db, caller, time),
            ProjectId = project.Id,
            Other = other.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Done = done.Id,
        };
    }
}
