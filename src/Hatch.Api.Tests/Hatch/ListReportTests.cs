using System.Globalization;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3086: <c>GET /lists/{key}/report</c>, on the same ground <see cref="ListHeardTests"/> runs on. The
/// period under test is the week of 23 November; the server's clock is <see cref="TodoTestClock.Now"/>, 5 December.
/// A time is set by moving the event the route wrote, since the report reads nothing but the trail.
/// </summary>
public class ListReportTests
{
    private const string From = "2026-11-23T00:00:00Z";
    private const string To = "2026-11-30T00:00:00Z";

    // ---- Who may read it, and what is refused ----

    [Fact]
    public async Task ANonMember_AnAdmin_AndAKey_Read404_BeforeAnyArgumentIsRead()
    {
        var w = await TodoWorld.NewAsync();
        var joe = await w.OpenAsync(w.Joe);
        var admin = await w.OpenAsync(w.Admin);
        var key = await w.OpenKeyAsync();

        foreach (var session in new[] { joe, admin, key })
        {
            Assert.IsType<NotFoundResult>((await session.Lists.GetReport("TODO", From, To)).Result);
            Assert.IsType<NotFoundResult>((await session.Lists.GetReport("TODO", null, null)).Result);
        }

        Assert.IsType<NotFoundResult>((await joe.Lists.GetReport("ZZZZZ", From, To)).Result);

        // A written the report does not know is a 400 only for somebody who may read the list.
        foreach (var session in new[] { joe, admin, key })
            Assert.IsType<NotFoundResult>((await session.Lists.GetReport("TODO", From, To, 0, "team")).Result);
    }

    [Fact]
    public async Task AMember_WhoIsNotTheOwner_ReadsIt()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);

        var report = await ReadAsync(await w.OpenAsync(w.Joe));

        Assert.Equal(TodoTestClock.Now, report.ReadAt);
    }

    [Theory]
    [InlineData(null, To, 0, "a report needs both from and to")]
    [InlineData(From, null, 0, "a report needs both from and to")]
    [InlineData("  ", To, 0, "a report needs both from and to")]
    [InlineData("last week", To, 0, "not \"last week\"")]
    [InlineData(From, "11/30/2026", 0, "not \"11/30/2026\"")]
    [InlineData(To, From, 0, RangeBounds.EndsBeforeItBegins)]
    [InlineData(From, To, 1441, "not 1441")]
    [InlineData(From, To, -1441, "not -1441")]
    [InlineData("2025-01-01", "2026-01-03", 0, "a report covers at most 366 days")]
    [InlineData("2025-01-01T00:00:00Z", "2026-01-02T00:00:01Z", 0, "a report covers at most 366 days")]
    public async Task ABadArgument_IsA400_WithASentence(string? from, string? to, int offsetMinutes, string sentence)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var refused = Assert.IsType<BadRequestObjectResult>((await mary.Lists.GetReport("TODO", from, to, offsetMinutes)).Result);

        Assert.Contains(sentence, Assert.IsType<string>(refused.Value));
    }

    [Fact]
    public async Task APeriodOfExactly366Days_IsRead()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var report = await ReadAsync(mary, "2025-01-01", "2026-01-02");

        Assert.Equal(366, report.Days.Count);
    }

    // ---- The days ----

    [Fact]
    public async Task AnEmptyList_HasARowOfZerosForEveryDay_AndNothingElse()
    {
        var w = await TodoWorld.NewAsync();
        var report = await ReadAsync(await w.OpenAsync(w.Mary));

        Assert.Equal(
            Enumerable.Range(23, 7).Select(day => new ListReportDayDto(new DateOnly(2026, 11, day), 0, 0, 0)),
            report.Days);
        Assert.Equal(new ListReportTotalsDto(0, 0, 0, 0, 0, null), report.Totals);
        Assert.Equal(new ListReportSourcesDto(0, 0, 0, 0, 0), report.Sources);
        Assert.Empty(report.AskedBy);
        Assert.Empty(report.WentOut);
        Assert.Empty(report.OldestOpen);
        Assert.Equal((0, 0), (report.AskedAgain, report.RepeatAsks));
    }

    [Fact]
    public async Task FutureDays_AreThereWithZeros_AndAPeriodOfNoLength_HasNoDays()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var ahead = await ReadAsync(mary, "2026-12-04", "2026-12-08");
        Assert.Equal(4, ahead.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 7), ahead.Days[^1].Day);

        Assert.Empty((await ReadAsync(mary, "2026-11-23T12:00:00Z", "2026-11-23T12:00:00Z")).Days);
    }

    [Fact]
    public async Task ATodoMadeAt2330_AtPlus600_IsOnTheReadersNextDay()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(w, mary, "Late", new DateTimeOffset(2026, 11, 24, 23, 30, 0, TimeSpan.Zero));

        // The reader's 25th starts at 14:00 UTC on the 24th.
        var east = await ReadAsync(mary, "2026-11-23T14:00:00Z", "2026-11-26T14:00:00Z", 600);
        Assert.Equal(new DateOnly(2026, 11, 24), east.Days[0].Day);
        Assert.Equal(new DateOnly(2026, 11, 25), Assert.Single(east.Days, d => d.CameIn == 1).Day);
        Assert.Equal(3, east.Days.Count);
        Assert.Equal(600, east.OffsetMinutes);

        var utc = await ReadAsync(mary);
        Assert.Equal(new DateOnly(2026, 11, 24), Assert.Single(utc.Days, d => d.CameIn == 1).Day);
    }

    // ---- What went out ----

    [Fact]
    public async Task ATodoClosedAndReopenedInThePeriod_AndOpenAtItsEnd_IsNeitherDoneNorDropped()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Back again", Nov(23));
        await StateAsync(w, mary, key, TodoStates.Done, Nov(24));
        await StateAsync(w, mary, key, TodoStates.Open, Nov(25));

        var report = await ReadAsync(mary);

        Assert.Equal(new ListReportTotalsDto(1, 0, 0, 0, 1, null), report.Totals);
        Assert.Empty(report.WentOut);
        Assert.Equal(key, Assert.Single(report.OldestOpen).Key);
    }

    [Fact]
    public async Task ATodoClosedBefore_Reopened_AndClosedAgainInside_GoesOutOnce_OnTheLaterDay()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Twice", Nov(16));
        await StateAsync(w, mary, key, TodoStates.Done, Nov(17));
        await StateAsync(w, mary, key, TodoStates.Open, Nov(24));
        await StateAsync(w, mary, key, TodoStates.Done, Nov(26));

        var report = await ReadAsync(mary);

        // It was closed when the period began, so it was not open then.
        Assert.Equal((0, 1, 0, 0), (report.Totals.CameIn, report.Totals.Done, report.Totals.OpenAtStart, report.Totals.OpenAtEnd));
        Assert.Equal(Nov(26), Assert.Single(report.WentOut).At);
        Assert.Equal(new DateOnly(2026, 11, 26), Assert.Single(report.Days, d => d.Done > 0).Day);
    }

    [Fact]
    public async Task ATodoClosedInThePeriod_AndReopenedAfterIt_StillCounts()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Undone later", Nov(20));
        await StateAsync(w, mary, key, TodoStates.Done, Nov(24));
        var before = await ReadAsync(mary);

        await StateAsync(w, mary, key, TodoStates.Open, Nov(30));
        var after = await ReadAsync(mary);

        Assert.Equal(new ListReportTotalsDto(0, 1, 0, 1, 0, 4 * 86400), after.Totals);
        Assert.Equal(before.Totals, after.Totals);
        Assert.Equal(before.Days, after.Days);
        Assert.Equal(before.WentOut, after.WentOut);
    }

    [Fact]
    public async Task DoneChangedToDropped_IsOneExit_AtTheFirstClose_WithTheLatestState()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Not after all", Nov(23));
        await StateAsync(w, mary, key, TodoStates.Done, Nov(24));
        await StateAsync(w, mary, key, TodoStates.Dropped, Nov(26));

        var report = await ReadAsync(mary);

        Assert.Equal((0, 1), (report.Totals.Done, report.Totals.Dropped));
        Assert.Null(report.Totals.MedianSecondsToDone);
        var exit = Assert.Single(report.WentOut);
        Assert.Equal((key, TodoStates.Dropped, Nov(24)), (exit.Key, exit.State, exit.At));

        // A period that ends before the change still reads it as done.
        var early = await ReadAsync(mary, From, "2026-11-25");
        Assert.Equal((1, 0), (early.Totals.Done, early.Totals.Dropped));

        // And one that begins after the first close has no second exit to count.
        var late = await ReadAsync(mary, "2026-11-25", To);
        Assert.Empty(late.WentOut);
        Assert.Equal(0, late.Totals.OpenAtStart);
    }

    [Fact]
    public async Task ThePeriod_TakesItsFirstInstant_AndNotItsLast()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        var past = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        await AddAsync(w, mary, "At the start", first);
        await AddAsync(w, mary, "At the end", past);

        var report = await ReadAsync(mary);

        Assert.Equal((1, 0, 1), (report.Totals.CameIn, report.Totals.OpenAtStart, report.Totals.OpenAtEnd));
        Assert.Equal("At the start", Assert.Single(report.OldestOpen).Title);
    }

    [Fact]
    public async Task AnEventAtTheClocksOwnInstant_Counts_AndOneAfterItDoesNot()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        // The routes stamp the clock itself.
        var key = Created(await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Just now", null, null, null), default)).Key;
        await mary.Todos.PutTodoState(key, new TodoStateRequest(TodoStates.Done), default);
        await AddAsync(w, mary, "Not yet", TodoTestClock.Now.AddSeconds(1));

        var report = await ReadAsync(mary, "2026-12-01", "2026-12-08");

        Assert.Equal(new ListReportTotalsDto(1, 1, 0, 0, 0, 0), report.Totals);
        Assert.Equal(key, Assert.Single(report.WentOut).Key);
    }

    [Fact]
    public async Task ACloseSentLate_CountsOnTheDayItHappened()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await TodoChangesControllerTests.Send(mary.Changes,
        [
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-10).ToString("O") },
        ]);

        var results = await TodoChangesControllerTests.Send(mary.Changes,
        [
            new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", happenedAt = TodoTestClock.Now.AddDays(-3).ToString("O") },
        ]);
        Assert.Equal("written", Assert.Single(results).Outcome);

        var report = await ReadAsync(mary, "2026-11-25", "2026-12-06");

        Assert.Equal(new DateOnly(2026, 12, 2), Assert.Single(report.Days, d => d.Done == 1).Day);
        Assert.Equal(TodoTestClock.Now.AddDays(-3), Assert.Single(report.WentOut).At);
    }

    [Fact]
    public async Task AColumnFlagTickedLater_WritesNoEvent_SoTheReportDoesNotSeeIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(w, mary, "Standing", Nov(23));
        await w.EditStatusAsync(w.Inbox.Id, s => s.IsTerminal = true);

        var report = await ReadAsync(mary);

        Assert.Equal((0, 1), (report.Totals.Done, report.Totals.OpenAtEnd));
    }

    // ---- Totals, askers, sources and the two lists ----

    [Fact]
    public async Task TheMedian_OfAnEvenCount_IsTheMeanOfTheMiddleTwo_InWholeSeconds()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        foreach (var seconds in new[] { 10, 100, 201, 5000 })
        {
            var key = await AddAsync(w, mary, $"Took {seconds}", Nov(23));
            await StateAsync(w, mary, key, TodoStates.Done, Nov(23).AddSeconds(seconds));
        }

        // A dropped one is no part of the time to done.
        var dropped = await AddAsync(w, mary, "Dropped", Nov(23));
        await StateAsync(w, mary, dropped, TodoStates.Dropped, Nov(24));

        Assert.Equal(150, (await ReadAsync(mary)).Totals.MedianSecondsToDone);
    }

    [Fact]
    public async Task Askers_AreOneRowAName_IgnoringCaseAndEndSpaces_MostCameInFirst()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        await AddAsync(w, mary, "a", Nov(23), "theo", w.Joe.Id);
        var done = await AddAsync(w, mary, "b", Nov(24), "Theo");
        await w.EditRowAsync(done, row => row.AskedByName = " Theo ");
        await StateAsync(w, mary, done, TodoStates.Done, Nov(25));
        await AddAsync(w, mary, "c", Nov(23), "Zed");
        await AddAsync(w, mary, "d", Nov(23), "abe");
        await AddAsync(w, mary, "e", Nov(23));

        // Asked for before the period and dropped inside it: nothing came in, and it still has a row.
        var old = await AddAsync(w, mary, "f", Nov(2), "Ruth");
        await StateAsync(w, mary, old, TodoStates.Dropped, Nov(24));

        // Nothing counted: no row.
        await AddAsync(w, mary, "g", Nov(2), "Quiet");

        var rows = (await ReadAsync(mary)).AskedBy;

        Assert.Equal(
            [
                new ListReportAskerDto("Theo", w.Joe.Id, 2, 1, 0),
                new ListReportAskerDto("abe", null, 1, 0, 0),
                new ListReportAskerDto("Zed", null, 1, 0, 0),
                new ListReportAskerDto(null, null, 1, 0, 0),
                new ListReportAskerDto("Ruth", null, 0, 0, 1),
            ],
            rows);
    }

    [Fact]
    public async Task ADeletedPerson_IsNoLogin_OnARowOrATodo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(w, mary, "a", Nov(23), "Joey", w.Joe.Id);
        w.Deleted.Add(w.Joe.Id);

        var report = await ReadAsync(await w.OpenAsync(w.Mary));

        Assert.Null(Assert.Single(report.AskedBy).PersonId);
        Assert.Equal(new AskedByDto("Joey", null), Assert.Single(report.OldestOpen).AskedBy);
    }

    [Fact]
    public async Task Sources_CountTheTodosThatCameIn()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        foreach (var kind in new[] { "meeting", "slack", "slack", "email", "other", null })
            await AddAsync(w, mary, kind ?? "nowhere", Nov(24), source: kind);
        var old = await AddAsync(w, mary, "before", Nov(2), source: "meeting");
        await StateAsync(w, mary, old, TodoStates.Done, Nov(24));

        Assert.Equal(new ListReportSourcesDto(1, 2, 1, 1, 1), (await ReadAsync(mary)).Sources);
    }

    [Fact]
    public async Task WentOut_IsOldestFirst_AndOldestOpen_IsTheFiveMadeLongestAgo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var keys = new List<string>();
        foreach (var day in new[] { 20, 14, 18, 16, 14, 26 })
            keys.Add(await AddAsync(w, mary, $"made on the {day}th", Nov(day)));
        var later = await AddAsync(w, mary, "closed later", Nov(23));
        var sooner = await AddAsync(w, mary, "closed sooner", Nov(23));
        await StateAsync(w, mary, later, TodoStates.Done, Nov(27));
        await StateAsync(w, mary, sooner, TodoStates.Dropped, Nov(24));

        var report = await ReadAsync(mary);

        Assert.Equal([sooner, later], report.WentOut.Select(x => x.Key));
        // The two made on the 14th tie, and go by number; the newest of the six is left off.
        Assert.Equal([keys[1], keys[4], keys[3], keys[2], keys[0]], report.OldestOpen.Select(t => t.Key));
        Assert.Equal(Nov(14), report.OldestOpen[0].MadeAt);
        Assert.Equal(6, report.Totals.OpenAtEnd);
    }

    [Fact]
    public async Task ATitle_IsReadAsItStandsNow_AndADeletedTodoLeaves()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var kept = await AddAsync(w, mary, "As first typed", Nov(23));
        var gone = await AddAsync(w, mary, "Thrown away", Nov(23));
        await StateAsync(w, mary, kept, TodoStates.Done, Nov(24));
        await w.EditRowAsync(kept, row => row.Title = "As it reads now");
        await mary.Issues.DeleteIssue(gone, default);

        var report = await ReadAsync(mary);

        Assert.Equal("As it reads now", Assert.Single(report.WentOut).Title);
        Assert.Equal(1, report.Totals.CameIn);
    }

    [Fact]
    public async Task AnotherListsTodos_NeverAppear_AndNothingIsWritten()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("OTHER", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var key = Created(await mary.Lists.AddTodo("OTHER", new TodoCreateRequest("Elsewhere", null, null, null), default)).Key;
        var before = (await w.EventsAsync(key)).Count;
        var updated = (await w.RowAsync(key)).UpdatedAt;

        var report = await ReadAsync(mary, "2026-12-01", "2026-12-08");

        Assert.Equal(0, report.Totals.CameIn);
        Assert.Empty(report.OldestOpen);
        Assert.Equal(before, (await w.EventsAsync(key)).Count);
        Assert.Equal(updated, (await w.RowAsync(key)).UpdatedAt);
        Assert.False(mary.Db.ChangeTracker.HasChanges());
    }

    // ---- Hours ----

    /// <summary>The period under test runs from 00:00 on the 23rd to 00:00 on the 30th, seven days.</summary>
    [Theory]
    [InlineData("2026-11-24T09:00:00Z", 600, 600)] // inside it
    [InlineData("2026-11-22T23:50:00Z", 900, 300)] // starts before and runs into it
    [InlineData("2026-11-29T23:50:00Z", 900, 600)] // runs past its end
    [InlineData("2026-11-22T00:00:00Z", 777600, 604800)] // holds all of it
    [InlineData("2026-11-22T23:00:00Z", 3600, 0)] // ends where it starts
    [InlineData("2026-11-30T00:00:00Z", 600, 0)] // starts where it ends
    [InlineData("2026-11-10T09:00:00Z", 600, 0)] // wholly before
    [InlineData("2026-12-02T09:00:00Z", 600, 0)] // wholly after
    public async Task AStretch_GivesThePeriod_OnlyThePartInsideIt(string startedAt, long seconds, long expected)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Timed", Nov(2));
        await w.KeepTimeAsync(key, w.Mary, DateTimeOffset.Parse(startedAt, CultureInfo.InvariantCulture), seconds, seconds);

        var time = (await ReadAsync(mary)).Time;

        Assert.Equal(expected, time.CountedSeconds);
        if (expected == 0)
        {
            Assert.Empty(time.People);
            Assert.Empty(time.Todos);
        }
        else
        {
            Assert.Equal(new TodoTimePersonDto(w.Mary.Id, "Mary", expected), Assert.Single(time.People));
            Assert.Equal(new ListReportTimeTodoDto(key, "Timed", null, expected), Assert.Single(time.Todos));
        }
    }

    [Fact]
    public async Task NoTimeAtAll_IsZero_AndTwoEmptyLists()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(w, mary, "Untimed", Nov(23));

        var time = (await ReadAsync(mary)).Time;

        Assert.Equal(0, time.CountedSeconds);
        Assert.Empty(time.People);
        Assert.Empty(time.Todos);
    }

    [Fact]
    public async Task AStretchMadeShorter_CountsOnlyWhatCounted()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Cut short", Nov(23));
        await w.KeepTimeAsync(key, w.Mary, Nov(24), ran: 600, counted: 240);

        // And its clock running into the period gives it nothing once what counted has ended.
        await w.KeepTimeAsync(key, w.Mary, new DateTimeOffset(2026, 11, 22, 23, 50, 0, TimeSpan.Zero), ran: 1200, counted: 300);

        Assert.Equal(240, (await ReadAsync(mary)).Time.CountedSeconds);
    }

    [Fact]
    public async Task TwoPeoplesTime_OnOneTodo_BothCount()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Together", Nov(23), "Theo", w.Joe.Id);
        await w.KeepTimeAsync(key, w.Mary, Nov(24), 600, 600);
        await w.KeepTimeAsync(key, w.Joe, Nov(24), 900, 900);

        var time = (await ReadAsync(mary)).Time;

        Assert.Equal(1500, time.CountedSeconds);
        Assert.Equal(
            [new TodoTimePersonDto(w.Joe.Id, "Joe", 900), new TodoTimePersonDto(w.Mary.Id, "Mary", 600)],
            time.People);
        Assert.Equal(
            new ListReportTimeTodoDto(key, "Together", new AskedByDto("Theo", w.Joe.Id), 1500),
            Assert.Single(time.Todos));
    }

    [Fact]
    public async Task APersonWhoLeftTheList_KeepsTheirTimeAndName()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Before leaving", Nov(23));
        await w.KeepTimeAsync(key, w.Joe, Nov(24), 600, 600);
        await mary.Lists.DeleteMember("TODO", w.Joe.Id, default);

        var time = (await ReadAsync(await w.OpenAsync(w.Mary))).Time;

        Assert.Equal(600, time.CountedSeconds);
        Assert.Equal(new TodoTimePersonDto(w.Joe.Id, "Joe", 600), Assert.Single(time.People));
    }

    [Fact]
    public async Task ADeletedPersonsTime_CountsUnderNoName()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Left behind", Nov(23), "Joey", w.Joe.Id);
        await w.KeepTimeAsync(key, w.Joe, Nov(24), 600, 600);
        w.Deleted.Add(w.Joe.Id);

        var time = (await ReadAsync(await w.OpenAsync(w.Mary))).Time;

        Assert.Equal(new TodoTimePersonDto(w.Joe.Id, null, 600), Assert.Single(time.People));
        Assert.Equal(new AskedByDto("Joey", null), Assert.Single(time.Todos).AskedBy);
    }

    [Fact]
    public async Task TimeCounts_WhateverBecameOfTheTodo()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var open = await AddAsync(w, mary, "Open", Nov(23));
        var done = await AddAsync(w, mary, "Done", Nov(23));
        var dropped = await AddAsync(w, mary, "Dropped", Nov(23));
        var leftOut = await AddAsync(w, mary, "Left out", Nov(23));
        await StateAsync(w, mary, done, TodoStates.Done, Nov(25));
        await StateAsync(w, mary, dropped, TodoStates.Dropped, Nov(25));
        await w.EditRowAsync(leftOut, row => row.LeftOutOfReport = true);
        foreach (var key in new[] { open, done, dropped, leftOut })
            await w.KeepTimeAsync(key, w.Mary, Nov(24), 60, 60);

        var time = (await ReadAsync(mary)).Time;

        Assert.Equal(240, time.CountedSeconds);
        Assert.Equal([open, done, dropped, leftOut], time.Todos.Select(t => t.Key));
    }

    [Fact]
    public async Task PeopleAndTodos_AreMostTimeFirst_ATieByNameAndByNumber()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = await AddAsync(w, mary, "First", Nov(23));
        var second = await AddAsync(w, mary, "Second", Nov(23));
        var most = await AddAsync(w, mary, "Most", Nov(23));

        // Kept out of order, so neither list comes back sorted by chance.
        await w.KeepTimeAsync(second, w.Mary, Nov(24), 100, 100);
        await w.KeepTimeAsync(most, w.Joe, Nov(25), 300, 300);
        await w.KeepTimeAsync(first, w.Joe, Nov(26), 100, 100);
        await w.KeepTimeAsync(most, w.Mary, Nov(27), 300, 300);
        await w.KeepTimeAsync(most, w.Admin, Nov(28), 900, 900);

        var time = (await ReadAsync(mary)).Time;

        Assert.Equal([w.Admin.Id, w.Joe.Id, w.Mary.Id], time.People.Select(p => p.PersonId));
        Assert.Equal([900L, 400L, 400L], time.People.Select(p => p.CountedSeconds));
        Assert.Equal([most, first, second], time.Todos.Select(t => t.Key));
    }

    [Fact]
    public async Task AStretchPastTheServersClock_IsCutAtIt()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Running", Nov(23));
        await w.KeepTimeAsync(key, w.Mary, TodoTestClock.Now.AddSeconds(-100), 600, 600);

        Assert.Equal(100, (await ReadAsync(mary, "2026-12-01", "2026-12-08")).Time.CountedSeconds);
    }

    [Fact]
    public async Task AnotherListsTime_IsNeverCounted()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("OTHER", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        var key = Created(await mary.Lists.AddTodo("OTHER", new TodoCreateRequest("Elsewhere", null, null, null), default)).Key;
        await w.KeepTimeAsync(key, w.Mary, Nov(24), 600, 600);

        Assert.Equal(0, (await ReadAsync(mary)).Time.CountedSeconds);
    }

    // ---- Asked again ----

    [Fact]
    public async Task ATodoAskedAgain_CountsOnce_AndItsTimesAskedReachBackPastThePeriod()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Oil the hinge", Nov(16));
        await AddAsync(w, mary, "Asked once", Nov(17));
        var before = await ReadAsync(mary);
        foreach (var day in new[] { 18, 24, 26, 30 }) await AskAgainAsync(w, mary, key, Nov(day));

        var report = await ReadAsync(mary);

        Assert.Equal((1, 2), (report.AskedAgain, report.RepeatAsks));
        Assert.Equal([4, 1], report.OldestOpen.Select(t => t.TimesAsked));
        Assert.Equal(before.Totals, report.Totals);
        Assert.Equal(before.Days, report.Days);
        Assert.Equal(before.AskedBy, report.AskedBy);
        Assert.Equal(before.Sources, report.Sources);
    }

    [Fact]
    public async Task ATodoSinceDoneOrDropped_StillCountsAsAskedAgain()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var done = await AddAsync(w, mary, "Done since", Nov(23));
        var dropped = await AddAsync(w, mary, "Dropped since", Nov(23));
        await AskAgainAsync(w, mary, done, Nov(24));
        await AskAgainAsync(w, mary, dropped, Nov(24));
        await StateAsync(w, mary, done, TodoStates.Done, Nov(25));
        await StateAsync(w, mary, dropped, TodoStates.Dropped, Nov(25));

        var report = await ReadAsync(mary);

        Assert.Equal((2, 2), (report.AskedAgain, report.RepeatAsks));
    }

    [Fact]
    public async Task ARepeatAskSentLate_CountsOnTheDayItHappened()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await TodoChangesControllerTests.Send(mary.Changes,
        [
            new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-10).ToString("O") },
        ]);

        var results = await TodoChangesControllerTests.Send(mary.Changes,
        [
            new { id = Guid.NewGuid(), kind = "comment", todo = "TODO-1", body = "Asked again.", repeat = new { }, happenedAt = TodoTestClock.Now.AddDays(-2).ToString("O") },
        ]);
        Assert.Equal("written", Assert.Single(results).Outcome);

        var thatDay = await ReadAsync(mary, "2026-12-03", "2026-12-04");
        var today = await ReadAsync(mary, "2026-12-05", "2026-12-06");

        Assert.Equal((1, 1), (thatDay.AskedAgain, thatDay.RepeatAsks));
        Assert.Equal((0, 0), (today.AskedAgain, today.RepeatAsks));
        Assert.Equal(2, Assert.Single(today.OldestOpen).TimesAsked);
    }

    [Fact]
    public async Task ARepeatAskOnALeftOutTodo_IsInNeitherCount_OfTheClientRead_ButIsOfThePersons()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var shown = await AddAsync(w, mary, "Shown", Nov(16));
        var hidden = await AddAsync(w, mary, "Hidden", Nov(16));
        await AskAgainAsync(w, mary, shown, Nov(24));
        await AskAgainAsync(w, mary, hidden, Nov(24));
        await AskAgainAsync(w, mary, hidden, Nov(25));
        await w.EditRowAsync(hidden, row => row.LeftOutOfReport = true);

        var person = await ReadAsync(mary);
        var client = await ReadAsync(mary, written: "client");

        Assert.Equal((2, 3), (person.AskedAgain, person.RepeatAsks));
        Assert.Equal((1, 1), (client.AskedAgain, client.RepeatAsks));
        Assert.Equal([shown], client.OldestOpen.Select(t => t.Key));
        Assert.Equal([2], client.OldestOpen.Select(t => t.TimesAsked));
    }

    // ---- Written for the client ----

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("person", false)]
    [InlineData("Person", false)]
    [InlineData("client", true)]
    [InlineData("Client", true)]
    [InlineData("CLIENT", true)]
    public async Task Written_DefaultsToThePerson_AndTheClientReadDropsTheLeftOutTodo(string? written, bool forClient)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(w, mary, "Counted", Nov(24));
        var hidden = await AddAsync(w, mary, "Not for the client", Nov(24));
        await w.EditRowAsync(hidden, row => row.LeftOutOfReport = true);

        var report = await ReadAsync(mary, written: written);

        Assert.Equal(forClient ? 1 : 2, report.Totals.CameIn);
        Assert.Equal(forClient ? 1 : 2, report.OldestOpen.Count);
        Assert.Equal(forClient, report.OldestOpen.All(t => t.Key != hidden));
        Assert.Equal(1, report.LeftOut.Todos);
    }

    [Theory]
    [InlineData("team")]
    [InlineData("everyone")]
    public async Task AnyOtherWritten_IsA400_WithASentence(string written)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        var refused = Assert.IsType<BadRequestObjectResult>((await mary.Lists.GetReport("TODO", From, To, 0, written)).Result);

        Assert.Equal($"written is person or client - not \"{written}\"", refused.Value);
    }

    [Fact]
    public async Task ALeftOutTodo_IsInNoCountRowTitleKeyOrTime_OfTheClientRead()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = await AddAsync(w, mary, "Repaint the vestry door", Nov(24), "Odile", null, "meeting");
        await w.KeepTimeAsync(key, w.Mary, Nov(25), 600, 600);
        var filed = Assert.Single(await TodoChangesControllerTests.Send(mary.Changes, new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(), ["kind"] = "file", ["todo"] = key, ["project"] = "AER", ["type"] = "task",
        }));
        Assert.Equal("written", filed.Outcome);
        await StateAsync(w, mary, key, TodoStates.Done, Nov(26));
        await w.EditRowAsync(key, row => row.LeftOutOfReport = true);

        // A period wide enough for the todo, its time and the ticket (filed on the world's own day) to be in it.
        const string from = "2026-11-01T00:00:00Z";
        const string to = "2026-12-08T00:00:00Z";
        var person = await ReadAsync(mary, from, to);
        var client = await ReadAsync(mary, from, to, written: "client");

        // The control: the person's read does carry all of it.
        var personJson = System.Text.Json.JsonSerializer.Serialize(person);
        Assert.Contains($"\"{key}\"", personJson);
        Assert.Contains("Repaint the vestry door", personJson);
        Assert.Contains($"\"{filed.Key}\"", personJson);

        var json = System.Text.Json.JsonSerializer.Serialize(client);
        Assert.DoesNotContain($"\"{key}\"", json);
        Assert.DoesNotContain("Repaint the vestry door", json);
        Assert.DoesNotContain($"\"{filed.Key}\"", json);
        Assert.DoesNotContain("Odile", json);

        Assert.Equal(new ListReportTotalsDto(0, 0, 0, 0, 0, null), client.Totals);
        Assert.Equal(0, client.Sources.Meeting);
        Assert.Empty(client.AskedBy);
        Assert.Empty(client.WentOut);
        Assert.Empty(client.Sent);
        Assert.Empty(client.Shipped);
        Assert.Equal(0, client.Shelved);
        Assert.All(client.Days, day => Assert.Equal((0, 0, 0), (day.CameIn, day.Done, day.Dropped)));
        Assert.Equal(0, client.Time.CountedSeconds);
        Assert.Empty(client.Time.People);
        Assert.Empty(client.Time.Todos);
        Assert.Equal(new ListReportLeftOutDto(1, 600), client.LeftOut);
        Assert.Equal(client.LeftOut, person.LeftOut);
    }

    [Fact]
    public async Task TheClientHours_ExcludeLeftOutTime_AndLeftOutHoldsIt_InBothReads()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var shown = await AddAsync(w, mary, "Shown", Nov(23));
        var hidden = await AddAsync(w, mary, "Hidden", Nov(23));
        await w.EditRowAsync(hidden, row => row.LeftOutOfReport = true);
        await w.KeepTimeAsync(shown, w.Mary, Nov(24), 600, 600);
        await w.KeepTimeAsync(hidden, w.Mary, Nov(25), 900, 900);
        await w.KeepTimeAsync(hidden, w.Joe, Nov(25), 300, 300);

        var client = await ReadAsync(mary, written: "client");
        Assert.Equal(600, client.Time.CountedSeconds);
        Assert.Equal([new TodoTimePersonDto(w.Mary.Id, "Mary", 600)], client.Time.People);
        Assert.Equal([shown], client.Time.Todos.Select(t => t.Key));
        Assert.Equal(new ListReportLeftOutDto(1, 1200), client.LeftOut);

        var person = await ReadAsync(mary);
        Assert.Equal(1800, person.Time.CountedSeconds);
        Assert.Equal([w.Mary.Id, w.Joe.Id], person.Time.People.Select(p => p.PersonId));
        Assert.Equal([1500L, 300L], person.Time.People.Select(p => p.CountedSeconds));
        Assert.Equal(new ListReportLeftOutDto(1, 1200), person.LeftOut);
    }

    [Fact]
    public async Task LeftOut_CountsEachTodoOnce_ThatCameIn_WentOut_OrHadTime_AndNoneThatStoodStill()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var stoodStill = await AddAsync(w, mary, "Stood still", Nov(10));
        var closedBefore = await AddAsync(w, mary, "Closed before", Nov(10));
        await StateAsync(w, mary, closedBefore, TodoStates.Done, Nov(12));
        var onlyTime = await AddAsync(w, mary, "Only time", Nov(10));
        var onlyCameIn = await AddAsync(w, mary, "Only came in", Nov(24));
        var onlyWentOut = await AddAsync(w, mary, "Only went out", Nov(10));
        await StateAsync(w, mary, onlyWentOut, TodoStates.Dropped, Nov(26));
        var everything = await AddAsync(w, mary, "Everything", Nov(23));
        await StateAsync(w, mary, everything, TodoStates.Done, Nov(25));
        await w.KeepTimeAsync(onlyTime, w.Mary, Nov(24), 100, 100);
        await w.KeepTimeAsync(everything, w.Mary, Nov(24), 200, 200);
        await w.KeepTimeAsync(everything, w.Mary, Nov(27), 50, 50);
        // Time before the period is no time in it.
        await w.KeepTimeAsync(stoodStill, w.Mary, Nov(2), 700, 700);
        foreach (var key in new[] { stoodStill, closedBefore, onlyTime, onlyCameIn, onlyWentOut, everything })
            await w.EditRowAsync(key, row => row.LeftOutOfReport = true);

        foreach (var written in new string?[] { null, "client" })
            Assert.Equal(new ListReportLeftOutDto(4, 350), (await ReadAsync(mary, written: written)).LeftOut);
    }

    [Fact]
    public async Task AReportWithNothingLeftOut_SaysZeros()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await AddAsync(w, mary, "Plain", Nov(24));

        Assert.Equal(new ListReportLeftOutDto(0, 0), (await ReadAsync(mary)).LeftOut);
        Assert.Equal(new ListReportLeftOutDto(0, 0), (await ReadAsync(mary, written: "client")).LeftOut);
    }

    // ---- Helpers ----

    /// <summary>Noon on a day of November, the month the periods here are in.</summary>
    private static DateTimeOffset Nov(int day) => new(2026, 11, day, 12, 0, 0, TimeSpan.Zero);

    private static async Task<ListReportDto> ReadAsync(
        TodoSession s, string from = From, string to = To, int offsetMinutes = 0, string? written = null)
    {
        var result = await s.Lists.GetReport("TODO", from, to, offsetMinutes, written);
        return Assert.IsType<ListReportDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    private static IssueDto Created(ActionResult<IssueDto> result) =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(result.Result).Value);

    private static async Task<string> AddAsync(
        TodoWorld w, TodoSession s, string title, DateTimeOffset at, string? asker = null, Guid? personId = null, string? source = null)
    {
        var key = Created(await s.Lists.AddTodo("TODO", new TodoCreateRequest(
            title, null, null, null,
            asker is null ? null : new AskedByRequest(asker, personId),
            source is null ? null : new SourceRequest(source)), default)).Key;
        await MoveLastAsync(w, key, EfHatchIssueEvent.Created, at);
        return key;
    }

    private static async Task StateAsync(TodoWorld w, TodoSession s, string key, string state, DateTimeOffset at)
    {
        Assert.NotNull((await s.Todos.PutTodoState(key, new TodoStateRequest(state), default)).Value);
        await MoveLastAsync(w, key, EfHatchIssueEvent.StatusChanged, at);
    }

    private static async Task AskAgainAsync(TodoWorld w, TodoSession s, string key, DateTimeOffset at)
    {
        Assert.NotNull((await s.Thread.AddComment(key, new CommentCreateRequest("Asked again.", "repeat"), default)).Value);
        await MoveLastAsync(w, key, EfHatchIssueEvent.RepeatAsked, at);
    }

    /// <summary>Moves the event of <paramref name="kind"/> a route has just written to <paramref name="at"/>.</summary>
    private static async Task MoveLastAsync(TodoWorld w, string key, string kind, DateTimeOffset at)
    {
        var id = (await w.EventsAsync(key)).Last(e => e.Kind == kind).Id;
        await using var db = new HatchContext(w.Options);
        (await db.IssueEvents.IgnoreQueryFilters().SingleAsync(e => e.Id == id)).At = at;
        await db.SaveChangesAsync();
    }
}
