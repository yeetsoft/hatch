using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/ambitions/report</c> (HA-2906) through the controller: which ambitions it counts, what
/// it refuses, that each row says what the two older reads say, and that its totals are the rows' sums.
/// The arithmetic behind a row is <see cref="AmbitionProgressTests"/>'s and the Ambitions page's.
/// </summary>
public class AmbitionReportControllerTests
{
    private static readonly DateTimeOffset Now = AmbitionProgressControllerTests.Now;

    private static Task<AmbitionProgressControllerTests.Harness> NewAsync() => AmbitionProgressControllerTests.NewAsync();

    private static string Iso(DateTimeOffset at) => at.ToString("O");

    // ---- Refusals ----

    [Theory]
    [InlineData("yesterday", null, "a range bound is an instant (2026-09-12T17:00:00Z) - not \"yesterday\"")]
    [InlineData(null, "tomorrow-ish", "a range bound is an instant (2026-09-12T17:00:00Z) - not \"tomorrow-ish\"")]
    [InlineData("2026-11-20T00:00:00Z", "2026-11-10T00:00:00Z", "a range ends before it begins")]
    [InlineData("start", "tomorrow-ish", "a range bound is an instant (2026-09-12T17:00:00Z) - not \"tomorrow-ish\"")]
    public async Task ABadRange_IsRefused_InTheHousesWords(string? from, string? to, string sentence)
    {
        var h = await NewAsync();

        var result = await h.Ambitions.GetReport(null, from, to, 0, default);

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    [Theory]
    [InlineData(1441)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_IsRefused_InTheSameWordsAsProgress(int offsetMinutes)
    {
        var h = await NewAsync();

        var report = await h.Ambitions.GetReport(null, null, null, offsetMinutes, default);
        var progress = await h.Ambitions.GetProgress(null, null, null, null, offsetMinutes, default);

        Assert.Equal(
            $"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}",
            Assert.IsType<BadRequestObjectResult>(report.Result).Value);
        Assert.Equal(Assert.IsType<BadRequestObjectResult>(progress.Result).Value, Assert.IsType<BadRequestObjectResult>(report.Result).Value);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("START")]
    [InlineData("Start")]
    public async Task FromStart_IsMatchedIgnoringCase(string from)
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("old", statusId: h.Done, closedAt: Now.AddDays(-200));

        Assert.Single((await h.ReportAsync(from: from)).Ambitions);
    }

    // ---- No ambition ----

    [Fact]
    public async Task WithNoAmbitionCounted_TheReportIsEmpty_AndTheTotalsAreZero()
    {
        var h = await NewAsync();
        // Ready and not counted; not an ambition at all.
        await h.FileAmbitionAsync("ready", statusId: h.Todo);
        await h.FileAsync("epic", "an epic", h.Doing);

        var report = await h.ReportAsync();

        Assert.Equal(Now, report.To);
        Assert.Empty(report.Ambitions);
        Assert.Equal(
            new AmbitionReportTotalsDto(new AmbitionCapabilityCountsDto(0, 0, 0, 0, 0), 0, 0, 0, 0, null, 0m, 0m, 0, 0),
            report.Totals);
    }

    [Fact]
    public async Task To_IsEchoed_AndDefaultsToNow()
    {
        var h = await NewAsync();

        Assert.Equal(Now, (await h.ReportAsync()).To);
        Assert.Equal(Now.AddDays(-2), (await h.ReportAsync(to: Iso(Now.AddDays(-2)))).To);
    }

    // ---- Which ambitions are counted ----

    [Fact]
    public async Task ARunningAmbition_IsCounted_WithItsProgressRow_AndNoFinishDay()
    {
        var h = await NewAsync();
        var running = await h.FileAmbitionAsync("running", statusId: h.Doing, startedAt: Now.AddDays(-5));
        await h.AddAsync(running, "it works");

        var row = Assert.Single((await h.ReportAsync()).Ambitions);

        Assert.Equal(h.Key(running), row.Progress.Key);
        Assert.Null(row.FinishedOn);
        Assert.Equal((Now.AddDays(-14), Now), (row.Progress.From, row.Progress.To));
        Assert.Equal(new AmbitionCapabilityCountsDto(1, 0, 0, 0, 1), row.Capabilities);
    }

    [Fact]
    public async Task AFinishedAmbition_IsCounted_ForTheDefaultRange_OnlyIfItClosedInIt()
    {
        var h = await NewAsync();
        var inside = await h.FileAmbitionAsync("inside", statusId: h.Done, closedAt: Now.AddDays(-3), rank: 1);
        var atStart = await h.FileAmbitionAsync("at the start", statusId: h.Done, closedAt: Now.AddDays(-14), rank: 2);
        await h.FileAmbitionAsync("before", statusId: h.Done, closedAt: Now.AddDays(-20), rank: 3);
        await h.FileAmbitionAsync("at the end", statusId: h.Done, closedAt: Now, rank: 4);
        await h.FileAmbitionAsync("after", statusId: h.Done, closedAt: Now.AddDays(2), rank: 5);

        var rows = (await h.ReportAsync()).Ambitions;

        // The range is from inclusive to exclusive.
        Assert.Equal([h.Key(inside), h.Key(atStart)], rows.Select(r => r.Progress.Key));
        Assert.Equal([new DateOnly(2026, 11, 27), new DateOnly(2026, 11, 16)], rows.Select(r => r.FinishedOn));
        Assert.All(rows, r => Assert.Equal("done", r.Stage));
    }

    [Fact]
    public async Task AReadyAmbition_IsNotCounted_AndNoOtherColumnIs()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("ready", statusId: h.Todo, startedAt: Now.AddDays(-5));
        var running = await h.FileAmbitionAsync("running", statusId: h.Doing);

        Assert.Equal([h.Key(running)], (await h.ReportAsync()).Ambitions.Select(r => r.Progress.Key));
    }

    [Fact]
    public async Task Rows_AreInBoardOrder_ByColumnThenRankThenId()
    {
        var h = await NewAsync();
        var done = await h.FileAmbitionAsync("done", statusId: h.Done, closedAt: Now.AddDays(-1), rank: 1);
        var second = await h.FileAmbitionAsync("second", statusId: h.Doing, rank: 2);
        var first = await h.FileAmbitionAsync("first", statusId: h.Doing, rank: 1);
        var third = await h.FileAmbitionAsync("third", statusId: h.Doing, rank: 2);

        var rows = (await h.ReportAsync()).Ambitions;

        Assert.Equal([h.Key(first), h.Key(second), h.Key(third), h.Key(done)], rows.Select(r => r.Progress.Key));
    }

    [Fact]
    public async Task AProjectId_NarrowsTheRows_AndTwoProjectsAreOneReport()
    {
        var h = await NewAsync();
        var here = await h.FileAmbitionAsync("here", statusId: h.Doing, rank: 1);
        var there = await h.FileAmbitionAsync("there", statusId: h.Doing, project: h.Other, rank: 2);
        var closedThere = await h.FileAmbitionAsync("closed there", statusId: h.Done, project: h.Other, closedAt: Now.AddDays(-1));

        Assert.Equal([h.Key(here), h.Key(there), h.Key(closedThere)], (await h.ReportAsync()).Ambitions.Select(r => r.Progress.Key));
        Assert.Equal([h.Key(there), h.Key(closedThere)], (await h.ReportAsync(projectIds: [h.Other])).Ambitions.Select(r => r.Progress.Key));
        Assert.Equal([h.Key(here)], (await h.ReportAsync(projectIds: [h.ProjectId])).Ambitions.Select(r => r.Progress.Key));
        Assert.Equal(
            [h.Key(here), h.Key(there), h.Key(closedThere)],
            (await h.ReportAsync(projectIds: [h.ProjectId, h.Other])).Ambitions.Select(r => r.Progress.Key));
    }

    // ---- from=start ----

    [Fact]
    public async Task FromStart_CountsEveryFinishedAmbition_NoMatterHowOld()
    {
        var h = await NewAsync();
        var old = await h.FileAmbitionAsync("old", statusId: h.Done, closedAt: Now.AddDays(-400));
        await h.FileAmbitionAsync("future", statusId: h.Done, closedAt: Now.AddDays(1));

        Assert.Empty((await h.ReportAsync()).Ambitions);
        var rows = (await h.ReportAsync(from: "start")).Ambitions;

        // A close at or after the end is never counted.
        Assert.Equal([h.Key(old)], rows.Select(r => r.Progress.Key));
        Assert.Equal(new DateOnly(2025, 10, 26), rows.Single().FinishedOn);
    }

    [Fact]
    public async Task FromStart_GivesEachAmbitionItsOwnFrom_TheStartOfTheDayItStarted()
    {
        var h = await NewAsync();
        var started = new DateTimeOffset(2026, 10, 31, 7, 0, 0, TimeSpan.Zero);
        var a = await h.FileAmbitionAsync("started", statusId: h.Doing, startedAt: started, rank: 1);
        // Never started: its own start is the day it was filed, which the harness files at Now.
        var b = await h.FileAmbitionAsync("filed", statusId: h.Doing, rank: 2);

        var rows = (await h.ReportAsync(from: "start")).Ambitions;

        Assert.Equal([h.Key(a), h.Key(b)], rows.Select(r => r.Progress.Key));
        Assert.Equal(new DateTimeOffset(2026, 10, 31, 0, 0, 0, TimeSpan.Zero), rows[0].Progress.From);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), rows[1].Progress.From);
        Assert.All(rows, r => Assert.Equal(Now, r.Progress.To));
    }

    [Fact]
    public async Task FromStart_ReadsTheStartOfTheDay_InTheReadersOffset()
    {
        var h = await NewAsync();
        var started = new DateTimeOffset(2026, 10, 31, 7, 0, 0, TimeSpan.Zero);
        await h.FileAmbitionAsync("started", statusId: h.Doing, startedAt: started);

        // 07:00 UTC is 20:00 on the 31st thirteen hours east, whose midnight is 11:00 UTC the day before.
        var row = Assert.Single((await h.ReportAsync(from: "start", offsetMinutes: 780)).Ambitions);

        Assert.Equal(new DateTimeOffset(2026, 10, 30, 11, 0, 0, TimeSpan.Zero), row.Progress.From);
    }

    [Fact]
    public async Task FromStart_HoldsAnAmbitionsFrom_AtTo_WhereItStartedLater()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("started later", statusId: h.Doing, startedAt: Now.AddDays(-10));
        var to = Now.AddDays(-40);

        var row = Assert.Single((await h.ReportAsync(from: "start", to: Iso(to))).Ambitions);

        // It started after the instant the report is read at: the range is empty, not inverted.
        Assert.Equal((to, to), (row.Progress.From, row.Progress.To));
    }

    [Fact]
    public async Task FromStart_NarrowsEachAmbitionsEpicsAndStories_ToItsOwnStart()
    {
        var h = await NewAsync();
        var early = await h.FileAmbitionAsync("early", statusId: h.Doing, startedAt: Now.AddDays(-30), rank: 1);
        var late = await h.FileAmbitionAsync("late", statusId: h.Doing, startedAt: Now.AddDays(-3), rank: 2);

        // Each has an open epic with a story that closed ten days ago, and an epic that shipped then.
        var shipped = new List<EfHatchIssue>();
        foreach (var ambition in new[] { early, late })
        {
            var open = await h.FileEpicAsync(ambition, "open", h.Todo);
            await h.FileEpicAsync(open, "story", h.Done, closedAt: Now.AddDays(-10), type: "story");
            shipped.Add(await h.FileEpicAsync(ambition, "shipped", h.Done, closedAt: Now.AddDays(-10)));
        }

        var own = (await h.ReportAsync(from: "start")).Ambitions;
        var byDefault = (await h.ReportAsync()).Ambitions;

        // The late ambition had not started ten days ago, so it reports neither.
        Assert.Equal([(1, 1), (0, 0)], own.Select(r => (r.Progress.Period.Epics.Count, r.Progress.Period.Stories.Count)));
        Assert.Equal([h.Key(shipped[0])], own[0].Progress.Period.Epics.Select(e => e.Key));
        // The default range reaches back fourteen days for both.
        Assert.Equal([(1, 1), (1, 1)], byDefault.Select(r => (r.Progress.Period.Epics.Count, r.Progress.Period.Stories.Count)));
    }

    [Fact]
    public async Task FromStart_ACloseBeforeAnAmbitionsStart_IsNotCountedForIt_ButOneInTheRangeIs()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("late", statusId: h.Doing, startedAt: Now.AddDays(-3));
        await h.FileEpicAsync(ambition, "before", h.Done, closedAt: Now.AddDays(-4));
        var shippedAfter = await h.FileEpicAsync(ambition, "after", h.Done, closedAt: Now.AddDays(-2));

        var row = Assert.Single((await h.ReportAsync(from: "start")).Ambitions);

        Assert.Equal([h.Key(shippedAfter)], row.Progress.Period.Epics.Select(e => e.Key));
    }

    [Fact]
    public async Task FromStart_ReadsNoRangeAtStart_SoNoMoveIsNamed_ThoughTheProgressReadStillHasOne()
    {
        var h = await NewAsync();
        var ambition = await h.FileAmbitionAsync("Stock counts", statusId: h.Doing, startedAt: Now.AddDays(5));
        var capabilities = new List<long>();
        for (var n = 1; n <= 9; n++) capabilities.Add(await h.AddAsync(ambition, $"it works {n}"));
        // Three hold before the day it started, so the start has a range of its own.
        foreach (var capability in capabilities.Take(3)) await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(30));
        await h.JudgeAsync(ambition, capabilities[3], EfHatchCapabilityVerdict.Holds);

        var report = await h.ReportAsync(from: "start", to: Iso(h.Time.GetUtcNow()));
        var row = Assert.Single(report.Ambitions);

        Assert.NotNull(row.Progress.Now.Likely);
        Assert.Null(row.Progress.AtStart.Likely);
        Assert.Equal("first", row.Progress.Moved!.Kind);
        Assert.DoesNotContain("is now likely to finish", report.Summary!.Client);
        Assert.DoesNotContain("is now likely to finish", report.Summary.Team);

        var progress = Assert.Single(await h.ProgressAsync(
            key: row.Progress.Key, from: Iso(row.Progress.From), to: Iso(row.Progress.To)));
        Assert.NotNull(progress.AtStart.Likely);
        Assert.NotEqual("first", progress.Moved!.Kind);
    }

    // ---- Agreement with the two older reads ----

    [Theory]
    [InlineData(null, null, 0)]
    [InlineData("2026-11-20T00:00:00Z", "2026-12-05T00:00:00Z", 0)]
    [InlineData(null, null, 780)]
    [InlineData("start", null, 0)]
    [InlineData("start", null, -300)]
    public async Task EachProgress_IsTheProgressRowForThatKey_WithThatFromAndTo(string? from, string? to, int offsetMinutes)
    {
        var h = await NewAsync();
        var one = await h.FileAmbitionAsync("one", statusId: h.Doing, startedAt: Now.AddDays(-12), rank: 1);
        var two = await h.FileAmbitionAsync("two", statusId: h.Doing, startedAt: Now.AddDays(-2), rank: 2);
        var finished = await h.FileAmbitionAsync("finished", statusId: h.Done, startedAt: Now.AddDays(-40), closedAt: Now.AddDays(-6), rank: 3);
        await h.FileAmbitionAsync("bare", statusId: h.Doing, rank: 4);

        foreach (var ambition in new[] { one, two, finished })
        {
            var a = await h.AddAsync(ambition, "a");
            var b = await h.AddAsync(ambition, "b");
            await h.AddAsync(ambition, "c");
            h.Time.Advance(TimeSpan.FromHours(1));
            await h.JudgeAsync(ambition, a, EfHatchCapabilityVerdict.Holds);
            await h.JudgeAsync(ambition, b, EfHatchCapabilityVerdict.Holds);
            var epic = await h.FileEpicAsync(ambition, "shipped", h.Done, closedAt: Now.AddDays(-7), rank: 1);
            await h.FileEpicAsync(epic, "its story", h.Done, closedAt: Now.AddDays(-8), type: "story");
            var open = await h.FileEpicAsync(ambition, "open", h.Todo, rank: 2);
            await h.FileEpicAsync(open, "an open one's story", h.Done, closedAt: Now.AddDays(-3), type: "story");
            await h.LinkAsync(epic, a);
            await h.LinkAsync(open, b);
            h.Time.Advance(TimeSpan.FromHours(1));
        }

        var report = await h.ReportAsync(from: from, to: to, offsetMinutes: offsetMinutes);

        Assert.Equal(4, report.Ambitions.Count);
        foreach (var row in report.Ambitions)
        {
            var expected = Assert.Single(await h.ProgressAsync(
                key: row.Progress.Key, from: Iso(row.Progress.From), to: Iso(row.Progress.To), offsetMinutes: offsetMinutes));

            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(row.Progress));
        }
    }

    [Fact]
    public async Task CountsBudgetAndStage_AreTheAmbitionsRows()
    {
        var h = await NewAsync();

        // Four capabilities: one holds, one is served by an epic that waits on a person, one by an
        // epic in flight, one by none.
        var running = await h.FileAmbitionAsync(
            "running", statusId: h.Doing, startedAt: Now.AddDays(-5), rank: 1, budgetUsd: 100m,
            description: "Counts that agree with the shelf. More after that.");
        var holds = await h.AddAsync(running, "holds");
        var waits = await h.AddAsync(running, "waits");
        var flies = await h.AddAsync(running, "flies");
        await h.AddAsync(running, "not started");
        await h.JudgeAsync(running, holds, EfHatchCapabilityVerdict.Holds);
        var held = await h.FileEpicAsync(running, "held", h.Doing, rank: 1, held: true);
        var flying = await h.FileEpicAsync(running, "flying", h.Doing, rank: 2);
        await h.LinkAsync(held, waits);
        await h.LinkAsync(flying, flies);
        await h.LogAsync(running, 12.5m);

        // One whose budget is spent, one finished and one that has no capabilities.
        var spent = await h.FileAmbitionAsync("spent", statusId: h.Doing, rank: 2, budgetUsd: 5m);
        await h.AddAsync(spent, "it works");
        await h.LogAsync(spent, 5m);
        await h.FileAmbitionAsync("finished", statusId: h.Done, closedAt: Now.AddDays(-1), rank: 3, budgetUsd: 9m);
        await h.FileAmbitionAsync("bare", statusId: h.Doing, rank: 4);

        var report = await h.ReportAsync();
        var ambitions = (await h.AmbitionsAsync()).ToDictionary(a => a.Key);

        Assert.Equal(4, report.Ambitions.Count);
        Assert.Equal(new AmbitionCapabilityCountsDto(4, 1, 1, 1, 1), report.Ambitions[0].Capabilities);
        Assert.Equal([AmbitionStage.BudgetSpent], report.Ambitions.Where(r => r.Budget.Spent).Select(r => r.Stage));

        foreach (var row in report.Ambitions)
        {
            var theirs = ambitions[row.Progress.Key];

            Assert.Equal(
                (theirs.Capabilities, theirs.Holds, theirs.InFlight, theirs.WaitsOnPerson, theirs.NotStarted),
                (row.Capabilities.Total, row.Capabilities.Holds, row.Capabilities.InFlight, row.Capabilities.WaitsOnPerson, row.Capabilities.NotStarted));
            Assert.Equal(theirs.Budget, row.Budget);
            Assert.Equal(theirs.Stage, row.Stage);

            // The cards under the chart read these two from the row's own progress (HA-2869).
            Assert.Equal(theirs.Summary, row.Progress.Summary);
            Assert.Equal(
                (theirs.Holds, theirs.WaitsOnPerson, theirs.InFlight, theirs.NotStarted),
                (row.Progress.Capabilities.Count(c => c.State == CapabilityState.Delivered),
                 row.Progress.Capabilities.Count(c => c.State == CapabilityState.Waiting),
                 row.Progress.Capabilities.Count(c => c.State == CapabilityState.InProgress),
                 row.Progress.Capabilities.Count(c => c.State == CapabilityState.NotStarted)));
        }

        Assert.Equal("Counts that agree with the shelf.", report.Ambitions[0].Progress.Summary);
    }

    [Fact]
    public async Task ReadAt_IsTheClock_OnTheAnswerAndEveryRow_WhateverToIs()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("one", statusId: h.Doing, rank: 1);
        await h.FileAmbitionAsync("two", statusId: h.Doing, rank: 2);
        var earlier = Now.AddDays(-2);

        var report = await h.ReportAsync();
        var back = await h.ReportAsync(to: earlier.ToString("O"));

        Assert.Equal((Now, Now), (report.ReadAt, report.To));
        Assert.All(report.Ambitions, r => Assert.Equal(Now, r.Progress.ReadAt));
        Assert.Equal((Now, earlier), (back.ReadAt, back.To));
        Assert.All(back.Ambitions, r => Assert.Equal((Now, earlier), (r.Progress.ReadAt, r.Progress.To)));
    }

    [Fact]
    public async Task AnAnswerWithNoRows_StillSaysWhenItWasRead()
    {
        var h = await NewAsync();

        var report = await h.ReportAsync();

        Assert.Empty(report.Ambitions);
        Assert.Equal(Now, report.ReadAt);
    }

    [Fact]
    public async Task TheStage_IsTheStageAmbitionsTells_ForEachShape()
    {
        var h = await NewAsync();
        var running = await h.FileAmbitionAsync("running", statusId: h.Doing, rank: 1);
        var complete = await h.FileAmbitionAsync("complete", statusId: h.Doing, rank: 2);
        var only = await h.AddAsync(complete, "only");
        await h.JudgeAsync(complete, only, EfHatchCapabilityVerdict.Holds);
        var done = await h.FileAmbitionAsync("done", statusId: h.Done, closedAt: Now.AddDays(-1), rank: 3);

        var report = await h.ReportAsync();
        var ambitions = (await h.AmbitionsAsync()).ToDictionary(a => a.Key);

        Assert.Equal([h.Key(running), h.Key(complete), h.Key(done)], report.Ambitions.Select(r => r.Progress.Key));
        Assert.Equal([AmbitionStage.Running, AmbitionStage.Complete, AmbitionStage.Done], report.Ambitions.Select(r => r.Stage));
        Assert.All(report.Ambitions, r => Assert.Equal(ambitions[r.Progress.Key].Stage, r.Stage));
    }

    [Fact]
    public async Task FinishedOn_IsTheReadersDayOfTheClose()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("finished", statusId: h.Done, closedAt: new DateTimeOffset(2026, 11, 27, 23, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 11, 27), Assert.Single((await h.ReportAsync()).Ambitions).FinishedOn);
        Assert.Equal(new DateOnly(2026, 11, 28), Assert.Single((await h.ReportAsync(offsetMinutes: 60)).Ambitions).FinishedOn);
        Assert.Equal(new DateOnly(2026, 11, 27), Assert.Single((await h.ReportAsync(offsetMinutes: -60)).Ambitions).FinishedOn);
    }

    // ---- Totals ----

    [Fact]
    public async Task EachTotal_IsTheSumOfTheRows()
    {
        var h = await NewAsync();
        var one = await h.FileAmbitionAsync("one", statusId: h.Doing, startedAt: Now.AddDays(-5), rank: 1, budgetUsd: 20m);
        var two = await h.FileAmbitionAsync("two", statusId: h.Doing, rank: 2);
        var finished = await h.FileAmbitionAsync("finished", statusId: h.Done, closedAt: Now.AddDays(-2), rank: 3, budgetUsd: 7m);

        foreach (var ambition in new[] { one, two, finished })
        {
            var a = await h.AddAsync(ambition, "a");
            await h.AddAsync(ambition, "b");
            await h.JudgeAsync(ambition, a, EfHatchCapabilityVerdict.Holds);
            var shipped = await h.FileEpicAsync(ambition, "shipped", h.Done, closedAt: Now.AddDays(-1));
            await h.FileEpicAsync(shipped, "a story", h.Done, closedAt: Now.AddDays(-1), type: "story");
            await h.FileEpicAsync(ambition, "open", h.Todo);
        }

        // The judgments were made at the instant the report would be read; a delivery lands in the period before it.
        h.Time.Advance(TimeSpan.FromHours(1));

        await h.LogAsync(one, 3m);
        await h.LogAsync(one, null);
        await h.LogAsync(two, 4.25m);
        await h.LogAsync(finished, 1m);

        var report = await h.ReportAsync();
        var rows = report.Ambitions;
        var totals = report.Totals;

        Assert.Equal(3, rows.Count);
        Assert.Equal(
            new AmbitionCapabilityCountsDto(
                rows.Sum(r => r.Capabilities.Total), rows.Sum(r => r.Capabilities.Holds), rows.Sum(r => r.Capabilities.InFlight),
                rows.Sum(r => r.Capabilities.WaitsOnPerson), rows.Sum(r => r.Capabilities.NotStarted)),
            totals.Capabilities);
        Assert.Equal(new AmbitionCapabilityCountsDto(6, 3, 0, 0, 3), totals.Capabilities);
        Assert.Equal(rows.Sum(r => r.Progress.Period.Delivered.Count), totals.DeliveredInPeriod);
        Assert.Equal(3, totals.DeliveredInPeriod);
        Assert.Equal(rows.Sum(r => r.Progress.OpenEpics.Count), totals.OpenEpics);
        Assert.Equal(3, totals.OpenEpics);
        Assert.Equal(rows.Sum(r => r.Progress.Period.Epics.Count), totals.ShippedEpics);
        Assert.Equal(3, totals.ShippedEpics);
        Assert.Equal(rows.Sum(r => r.Progress.Period.Stories.Count), totals.ShippedStories);
        Assert.Equal(3, totals.ShippedStories);
        Assert.Equal(rows.Sum(r => r.Budget.SpentUsd), totals.SpentUsd);
        Assert.Equal(8.25m, totals.SpentUsd);
        Assert.Equal(27m, totals.BudgetUsd);
        Assert.Equal(1, totals.WithoutBudget);
        Assert.Equal(1, totals.UnpricedSessions);
    }

    [Fact]
    public async Task SpendUnpricedAndNoBudget_AreRead_FromTheWorkLog_BeneathTheAmbition()
    {
        var h = await NewAsync();
        var budgeted = await h.FileAmbitionAsync("budgeted", statusId: h.Doing, rank: 1, budgetUsd: 10m);
        var epic = await h.FileEpicAsync(budgeted, "an epic", h.Doing);
        var unbudgeted = await h.FileAmbitionAsync("unbudgeted", statusId: h.Doing, rank: 2);

        await h.LogAsync(budgeted, 2.5m);
        await h.LogAsync(epic, 1.5m);
        await h.LogAsync(epic, null);
        await h.LogAsync(unbudgeted, 4m);

        var report = await h.ReportAsync();

        Assert.Equal(new IssueBudgetDto(10m, 4m, 1, false), report.Ambitions[0].Budget);
        Assert.Equal(new IssueBudgetDto(null, 4m, 0, false), report.Ambitions[1].Budget);
        Assert.Equal((8m, 10m, 1, 1), (report.Totals.SpentUsd, report.Totals.BudgetUsd, report.Totals.WithoutBudget, report.Totals.UnpricedSessions));
    }

    [Fact]
    public async Task WithNoBudgetAnywhere_BudgetIsZero_AndEveryRowIsWithout()
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("one", statusId: h.Doing, rank: 1);
        await h.FileAmbitionAsync("two", statusId: h.Doing, rank: 2);

        var totals = (await h.ReportAsync()).Totals;

        Assert.Equal((0m, 2), (totals.BudgetUsd, totals.WithoutBudget));
    }

    // ---- Next ----

    /// <summary>Scope of <paramref name="scope"/>, three of them delivered at once, at the instant the report is read.</summary>
    private static async Task<EfHatchIssue> FilePacedAsync(
        AmbitionProgressControllerTests.Harness h, string title, int status, int scope, int rank, DateTimeOffset? closedAt = null)
    {
        var ambition = await h.FileAmbitionAsync(title, statusId: status, startedAt: Now.AddDays(-5), rank: rank, closedAt: closedAt);

        for (var n = 1; n <= scope; n++)
        {
            var capability = await h.AddAsync(ambition, $"it works {n}");
            if (n <= 3) await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        }

        return ambition;
    }

    [Fact]
    public async Task Next_IsTheUnfinishedAmbitionWithTheEarliestLikelyFinish()
    {
        var h = await NewAsync();
        var far = await FilePacedAsync(h, "far", h.Doing, scope: 9, rank: 1);
        var near = await FilePacedAsync(h, "near", h.Doing, scope: 5, rank: 2);
        // No range: too few delivered.
        await h.FileAmbitionAsync("no range", statusId: h.Doing, rank: 3);

        var report = await h.ReportAsync();

        var likely = report.Ambitions.Single(r => r.Progress.Key == h.Key(near)).Progress.Now.Likely!;
        Assert.True(likely.To < report.Ambitions.Single(r => r.Progress.Key == h.Key(far)).Progress.Now.Likely!.To);
        Assert.Equal(new AmbitionReportNextDto(h.Key(near), "near", likely.To), report.Totals.Next);
    }

    [Fact]
    public async Task Next_SkipsAFinishedAmbition_WhateverItsLikelyFinish()
    {
        var h = await NewAsync();
        // The finished one has the earlier range, one capability short, and a close day.
        var finished = await FilePacedAsync(h, "finished", h.Done, scope: 4, rank: 1, closedAt: Now.AddDays(-1));
        var running = await FilePacedAsync(h, "running", h.Doing, scope: 9, rank: 2);

        var report = await h.ReportAsync();

        var row = report.Ambitions.Single(r => r.Progress.Key == h.Key(finished));
        Assert.NotNull(row.Progress.Now.Likely);
        Assert.NotNull(row.FinishedOn);
        Assert.Equal(h.Key(running), report.Totals.Next!.Key);
    }

    [Fact]
    public async Task Next_IsNull_WhereNoUnfinishedAmbitionHasARange()
    {
        var h = await NewAsync();
        await FilePacedAsync(h, "finished", h.Done, scope: 4, rank: 1, closedAt: Now.AddDays(-1));
        await h.FileAmbitionAsync("no range", statusId: h.Doing, rank: 2);

        Assert.Null((await h.ReportAsync()).Totals.Next);
    }

    [Fact]
    public async Task Next_OnATie_IsTheFirstInBoardOrder()
    {
        var h = await NewAsync();
        var second = await FilePacedAsync(h, "second", h.Doing, scope: 5, rank: 2);
        var first = await FilePacedAsync(h, "first", h.Doing, scope: 5, rank: 1);

        var report = await h.ReportAsync();

        Assert.Equal(report.Ambitions[0].Progress.Now.Likely!.To, report.Ambitions[1].Progress.Now.Likely!.To);
        Assert.Equal(h.Key(first), report.Totals.Next!.Key);
        Assert.NotEqual(h.Key(second), report.Totals.Next.Key);
    }

    // ---- Summary and reason (HA-2888) ----

    [Fact]
    public async Task WithNoAmbitionCounted_TheSummaryIsNull()
    {
        var h = await NewAsync();

        Assert.Null((await h.ReportAsync()).Summary);
    }

    [Fact]
    public async Task TheSummary_IsBuiltFromTheRowsAndTotals_InBothWordings()
    {
        var h = await NewAsync();
        var running = await FilePacedAsync(h, "Stock counts", h.Doing, scope: 9, rank: 1);
        await FilePacedAsync(h, "Returns", h.Done, scope: 4, rank: 2, closedAt: Now.AddDays(-1));
        h.Time.Advance(TimeSpan.FromHours(1));

        var report = await h.ReportAsync();
        var summary = report.Summary!;

        Assert.Equal(AmbitionReport.Summary(report.Ambitions, report.Totals, "in these two weeks", new DateOnly(2026, 11, 30), 0), summary);
        Assert.StartsWith("1 ambition is running and 1 finished in these two weeks. 6 of 13 capabilities are delivered, 6 of them in these two weeks. Stock counts is likely to finish next, by ", summary.Client);
        Assert.StartsWith("1 ambition is running and 1 finished in these two weeks. 6 of 13 capabilities hold, 6 of them in these two weeks. Stock counts (" + h.Key(running) + ") is likely to finish next, by ", summary.Team);
        Assert.DoesNotContain(h.Key(running), summary.Client);
    }

    [Fact]
    public async Task TheCountsInTheFirstSentence_AddUpToTheRows()
    {
        var h = await NewAsync();
        await FilePacedAsync(h, "running", h.Doing, scope: 9, rank: 1);
        // Every capability holds, still in the implementation column: complete.
        var complete = await h.FileAmbitionAsync("complete", statusId: h.Doing, rank: 2);
        await h.JudgeAsync(complete, await h.AddAsync(complete, "it works"), EfHatchCapabilityVerdict.Holds);
        // No capabilities: running, as its stage says.
        await h.FileAmbitionAsync("empty", statusId: h.Doing, rank: 3);
        await FilePacedAsync(h, "finished", h.Done, scope: 4, rank: 4, closedAt: Now.AddDays(-1));
        h.Time.Advance(TimeSpan.FromHours(1));

        var report = await h.ReportAsync();

        Assert.Equal(4, report.Ambitions.Count);
        Assert.StartsWith("2 ambitions are running, 1 is complete and 1 finished in these two weeks.", report.Summary!.Client);
    }

    [Theory]
    [InlineData(null, null, "in these two weeks")]
    [InlineData("2026-11-02T12:00:00Z", null, "in these four weeks")]
    [InlineData("2026-11-23T12:00:00Z", null, "in this week")]
    [InlineData("2026-11-02T09:00:00Z", "2026-11-30T09:00:00Z", "in these four weeks")]
    [InlineData("2026-11-23T09:00:00Z", "2026-12-05T09:00:00Z", "from 24 November to 5 December")]
    [InlineData("start", null, "since each ambition started")]
    public async Task ThePeriodWords_FollowTheRange_WithNoParameterOfTheirOwn(string? from, string? to, string words)
    {
        var h = await NewAsync();
        await FilePacedAsync(h, "finished", h.Done, scope: 4, rank: 1, closedAt: Now.AddDays(-1));
        h.Time.Advance(TimeSpan.FromHours(1));

        var report = await h.ReportAsync(from: from, to: to);

        Assert.StartsWith($"1 ambition finished {words}.", report.Summary!.Client);
    }

    [Fact]
    public async Task ARow_CarriesTheReason_ForTheScopeThatChangedInTheRange_AndNullWhereNoneDid()
    {
        var h = await NewAsync();
        await FilePacedAsync(h, "changed", h.Doing, scope: 9, rank: 1);
        await h.FileAmbitionAsync("steady", statusId: h.Doing, rank: 2);
        h.Time.Advance(TimeSpan.FromHours(1));

        var rows = (await h.ReportAsync()).Ambitions;

        Assert.Equal("9 capabilities were added on 30 November", rows[0].Reason);
        Assert.Null(rows[1].Reason);
    }

    [Fact]
    public async Task TheReasonsDay_IsTheReadersOwn()
    {
        var h = await NewAsync();
        await FilePacedAsync(h, "changed", h.Doing, scope: 3, rank: 1);
        h.Time.Advance(TimeSpan.FromHours(1));

        Assert.Equal("3 capabilities were added on 30 November", Assert.Single((await h.ReportAsync()).Ambitions).Reason);
        Assert.Equal("3 capabilities were added on 1 December", Assert.Single((await h.ReportAsync(offsetMinutes: 720)).Ambitions).Reason);
    }

    // ---- Coming up (HA-2873) ----

    /// <summary>The columns a coming-up read needs beside the harness's: one that shapes, one that is set aside, one right of the implementation column.</summary>
    private sealed record Extra(int Idea, int Parked, int Qa);

    private static async Task<Extra> AddColumnsAsync(AmbitionProgressControllerTests.Harness h, bool withShapingPlaybook = true)
    {
        var idea = new EfHatchStatus { Name = "idea", SortOrder = 10 };
        var parked = new EfHatchStatus { Name = "parked", SortOrder = 60, IsDeferred = true };
        var qa = new EfHatchStatus { Name = "qa", SortOrder = 37 };
        h.Db.AddRange(idea, parked, qa);
        await h.Db.SaveChangesAsync();

        if (withShapingPlaybook)
        {
            h.Db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = idea.Id, ToStatusId = h.Todo, Types = "ambition", Shape = "any", ShapesAmbition = true,
                Prompt = "shape it", Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
            });
            await h.Db.SaveChangesAsync();
        }

        return new Extra(idea.Id, parked.Id, qa.Id);
    }

    [Fact]
    public async Task AReadyAmbition_IsComingUp_WithItsCount_ItsSummary_AndTheStageTheAmbitionsReadGives()
    {
        var h = await NewAsync();
        var ready = await h.FileAmbitionAsync("ready", statusId: h.Todo, description: "Members pay at the till. More words follow.");
        await h.AddAsync(ready, "one");
        await h.AddAsync(ready, "two");

        var coming = Assert.Single((await h.ReportAsync()).ComingUp);

        Assert.Equal(new AmbitionReportComingDto(h.Key(ready), "AER", "ready", "ready", 2, "Members pay at the till."), coming);
        Assert.Equal(h.Key(ready), Assert.Single(await h.AmbitionsAsync()).Key);
        Assert.Equal(Assert.Single(await h.AmbitionsAsync()).Stage, coming.Stage);
    }

    [Fact]
    public async Task AShapingAmbition_IsComingUp_WithAndWithoutCapabilities()
    {
        var h = await NewAsync();
        var extra = await AddColumnsAsync(h);
        var bare = await h.FileAmbitionAsync("bare", statusId: extra.Idea, rank: 1);
        var some = await h.FileAmbitionAsync("some", statusId: extra.Idea, rank: 2);
        await h.AddAsync(some, "one");

        var coming = (await h.ReportAsync()).ComingUp;

        Assert.Equal([(h.Key(bare), "shaping", 0), (h.Key(some), "shaping", 1)], coming.Select(c => (c.Key, c.Stage, c.Capabilities)));
        Assert.All(await h.AmbitionsAsync(), r => Assert.Equal("shaping", r.Stage));
    }

    [Fact]
    public async Task OnlyReadyAndShaping_AreListed_AndNothingElseOnTheBoard()
    {
        var h = await NewAsync();
        var extra = await AddColumnsAsync(h);
        var ready = await h.FileAmbitionAsync("ready", statusId: h.Todo, rank: 1);
        await h.AddAsync(ready, "one");
        var shaping = await h.FileAmbitionAsync("shaping", statusId: extra.Idea, rank: 2);
        // A draft: in the column before implementation, no capability, and not where shaping happens.
        await h.FileAmbitionAsync("draft", statusId: h.Todo, rank: 3);
        // Running and finished are counted by the rows instead.
        var running = await h.FileAmbitionAsync("running", statusId: h.Doing, rank: 4);
        var finished = await h.FileAmbitionAsync("finished", statusId: h.Done, closedAt: Now.AddDays(-1), rank: 5);
        await h.FileAmbitionAsync("shelved", statusId: extra.Parked, rank: 6);
        await h.FileAmbitionAsync("stopped", statusId: extra.Qa, rank: 7);
        // Not an ambition at all.
        await h.FileAsync("epic", "an epic", h.Todo);

        var report = await h.ReportAsync();

        Assert.Equal([h.Key(ready), h.Key(shaping)], report.ComingUp.Select(c => c.Key).Order());
        Assert.Equal([h.Key(running), h.Key(finished)], report.Ambitions.Select(r => r.Progress.Key).Order());
    }

    [Fact]
    public async Task ComingUp_IsInBoardOrder_ByColumnThenRankThenId()
    {
        var h = await NewAsync();
        var extra = await AddColumnsAsync(h);
        var late = await h.FileAmbitionAsync("late", statusId: h.Todo, rank: 1);
        await h.AddAsync(late, "one");
        var second = await h.FileAmbitionAsync("second", statusId: extra.Idea, rank: 2);
        var first = await h.FileAmbitionAsync("first", statusId: extra.Idea, rank: 1);

        Assert.Equal([h.Key(first), h.Key(second), h.Key(late)], (await h.ReportAsync()).ComingUp.Select(c => c.Key));
    }

    [Fact]
    public async Task ProjectId_NarrowsComingUp_ToThoseProjects()
    {
        var h = await NewAsync();
        var mine = await h.FileAmbitionAsync("mine", statusId: h.Todo);
        await h.AddAsync(mine, "one");
        var theirs = await h.FileAmbitionAsync("theirs", statusId: h.Todo, project: h.Other);
        await h.AddAsync(theirs, "one");

        Assert.Equal([h.Key(mine)], (await h.ReportAsync([h.ProjectId])).ComingUp.Select(c => c.Key));
        Assert.Equal([h.Key(theirs)], (await h.ReportAsync([h.Other])).ComingUp.Select(c => c.Key));
        Assert.Equal(2, (await h.ReportAsync()).ComingUp.Count);
    }

    [Fact]
    public async Task ComingUp_IsFilled_WhereNoAmbitionIsCounted_AndTheTotalsAreUnchanged()
    {
        var h = await NewAsync();
        var ready = await h.FileAmbitionAsync("ready", statusId: h.Todo);
        await h.AddAsync(ready, "one");

        var report = await h.ReportAsync();

        Assert.Empty(report.Ambitions);
        Assert.Equal([h.Key(ready)], report.ComingUp.Select(c => c.Key));
        Assert.Equal(
            new AmbitionReportTotalsDto(new AmbitionCapabilityCountsDto(0, 0, 0, 0, 0), 0, 0, 0, 0, null, 0m, 0m, 0, 0),
            report.Totals);
        Assert.Null(report.Summary);
    }

    [Fact]
    public async Task ComingUp_DoesNotChangeTheRowsOrTheirTotals()
    {
        var h = await NewAsync();
        var running = await h.FileAmbitionAsync("running", statusId: h.Doing);
        await h.AddAsync(running, "it works");
        var before = await h.ReportAsync();

        var ready = await h.FileAmbitionAsync("ready", statusId: h.Todo, rank: 2);
        await h.AddAsync(ready, "one");
        var after = await h.ReportAsync();

        Assert.Empty(before.ComingUp);
        Assert.Single(after.ComingUp);
        Assert.Equal(before.Totals, after.Totals);
        Assert.Equal(before.Ambitions.Select(r => r.Progress.Key), after.Ambitions.Select(r => r.Progress.Key));
        Assert.Equal(before.Summary, after.Summary);
    }

    [Fact]
    public async Task ComingUp_IsReadNow_WhateverTheRangeIs()
    {
        var h = await NewAsync();
        var ready = await h.FileAmbitionAsync("ready", statusId: h.Todo);
        await h.AddAsync(ready, "one");

        var old = await h.ReportAsync(from: "2026-01-01T00:00:00Z", to: "2026-02-01T00:00:00Z");

        Assert.Equal([h.Key(ready)], old.ComingUp.Select(c => c.Key));
        Assert.Equal([h.Key(ready)], (await h.ReportAsync(from: "start")).ComingUp.Select(c => c.Key));
    }
}
