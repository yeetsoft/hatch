using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>/api/me/work-sessions</c> (HA-3259): the four routes and the eight rules of
/// HA-3243, against the in-memory database. The one-running rule is the database's,
/// so its cases at the bottom run on Postgres and skip without one
/// (<c>make test-api-db</c>).
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class MeWorkSessionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    // ---- Clocking in (HA-3244 criteria 1 and 2) ----

    [Fact]
    public async Task ClockIn_WithNoBody_StartsASessionNow_AndAnswersIt()
    {
        var h = New();

        var answer = Answered(await h.Controller.ClockIn(null, default));

        Assert.Equal(Now, answer.StartedAt);
        Assert.Null(answer.EndedAt);
        var row = Assert.Single(await h.Db.WorkSessions.ToListAsync());
        Assert.Equal(h.Person!.Id, row.PersonId);
        Assert.Equal(answer.Id, row.Id);
    }

    [Fact]
    public async Task ClockIn_WithOneRunning_AnswersIt_WithStatus200_AndWritesNothing_WhateverStartedAtSays()
    {
        var h = New();
        var first = Answered(await h.Controller.ClockIn(null, default));
        h.Time.Advance(TimeSpan.FromMinutes(30));

        foreach (var asked in new DateTimeOffset?[] { null, Now.AddMinutes(10), Now.AddHours(-5), Now.AddDays(-9), Now.AddDays(3) })
        {
            var again = Answered(await h.Controller.ClockIn(new ClockInRequest(asked), default));

            Assert.Equal(first.Id, again.Id);
            Assert.Equal(first.StartedAt, again.StartedAt);
            Assert.Equal(first.EndedAt, again.EndedAt);
        }

        var row = Assert.Single(await h.Db.WorkSessions.ToListAsync());
        Assert.Equal(Now, row.StartedAt);
    }

    [Fact]
    public async Task ClockIn_WithStartedAt_StartsThen()
    {
        var h = New();

        var answer = Answered(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default));

        Assert.Equal(Now.AddHours(-2), answer.StartedAt);
        Assert.Null(answer.EndedAt);
    }

    [Fact]
    public async Task ClockIn_WithATimeAheadOfTheClock_TakesItAsNow()
    {
        var h = New();

        var answer = Answered(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(3)), default));

        Assert.Equal(Now, answer.StartedAt);
    }

    [Fact]
    public async Task ClockIn_MoreThan24HoursBack_Is400WithASentence_AndWritesNothing()
    {
        var h = New();

        var refused = Refused(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-24).AddSeconds(-1)), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Contains("24 hours", (string)refused.Value!);
        Assert.Empty(await h.Db.WorkSessions.ToListAsync());
    }

    [Fact]
    public async Task ClockIn_Exactly24HoursBack_Starts()
    {
        var h = New();

        Assert.Equal(Now.AddHours(-24), Answered(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-24)), default)).StartedAt);
    }

    [Fact]
    public async Task ClockIn_ThatWouldRunIntoAnotherSession_Is409NamingIt_AndWritesNothing()
    {
        var h = New();
        var other = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var refused = Refused(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-4)), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.Contains(other.Id.ToString(), (string)refused.Value!);
        Assert.Contains("2026-12-07 07:00 UTC", (string)refused.Value!);
        Assert.Equal(1, await h.Db.WorkSessions.CountAsync());
    }

    [Fact]
    public async Task ClockIn_ThatWouldSwallowAnotherSession_Is409()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-3), Now.AddHours(-2));

        var refused = Refused(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-6)), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
    }

    [Fact]
    public async Task ClockIn_StartingExactlyWhereAnotherEnded_DoesNotOverlap()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var answer = Answered(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-3)), default));

        Assert.Equal(Now.AddHours(-3), answer.StartedAt);
    }

    [Fact]
    public async Task ClockIn_IsNotHeldBackBySomebodyElsesSessions()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());
        await h.AddAsync(Now.AddHours(-2), null, Guid.NewGuid());

        var answer = Answered(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-4)), default));

        Assert.Equal(Now.AddHours(-4), answer.StartedAt);
        Assert.Equal(3, await h.Db.WorkSessions.CountAsync());
    }

    [Fact]
    public async Task ATimeWithAnOffset_IsStoredInUtc()
    {
        var h = New();

        var answer = Answered(await h.Controller.ClockIn(new ClockInRequest(Now.ToOffset(TimeSpan.FromHours(5)).AddHours(-1)), default));

        Assert.Equal(Now.AddHours(-1), answer.StartedAt);
        Assert.Equal(TimeSpan.Zero, answer.StartedAt.Offset);
    }

    // ---- Clocking out (criteria 3 and 4) ----

    [Fact]
    public async Task ClockOut_EndsTheRunningSessionNow_AndAnswersIt()
    {
        var h = New();
        await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default);

        var answer = Answered(await h.Controller.ClockOut(null, default));

        Assert.Equal(Now, answer.EndedAt);
        Assert.Equal(Now.AddHours(-2), answer.StartedAt);
        Assert.Equal(Now, Assert.Single(await h.Db.WorkSessions.ToListAsync()).EndedAt);
    }

    [Fact]
    public async Task ClockOut_WithEndedAt_EndsThen()
    {
        var h = New();
        await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default);

        var answer = Answered(await h.Controller.ClockOut(new ClockOutRequest(Now.AddHours(-1)), default));

        Assert.Equal(Now.AddHours(-1), answer.EndedAt);
    }

    [Fact]
    public async Task ClockOut_EndingExactlyAtTheStartOrExactlyNow_Ends()
    {
        var h = New();
        await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default);

        Assert.Equal(Now.AddHours(-2), Answered(await h.Controller.ClockOut(new ClockOutRequest(Now.AddHours(-2)), default)).EndedAt);

        var second = New();
        await second.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default);
        Assert.Equal(Now, Answered(await second.Controller.ClockOut(new ClockOutRequest(Now), default)).EndedAt);
    }

    [Fact]
    public async Task ClockOut_WithEndedAtBeforeTheStart_Is400_AndLeavesItRunning()
    {
        var h = New();
        await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default);

        var refused = Refused(await h.Controller.ClockOut(new ClockOutRequest(Now.AddHours(-3)), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Null(Assert.Single(await h.Db.WorkSessions.ToListAsync()).EndedAt);
    }

    [Fact]
    public async Task ClockOut_WithEndedAtAfterNow_Is400_AndLeavesItRunning()
    {
        var h = New();
        await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default);

        var refused = Refused(await h.Controller.ClockOut(new ClockOutRequest(Now.AddSeconds(1)), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Null(Assert.Single(await h.Db.WorkSessions.ToListAsync()).EndedAt);
    }

    [Fact]
    public async Task ClockOut_WithNoSessionRunning_Is409WithASentence()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var refused = Refused(await h.Controller.ClockOut(null, default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.Contains("no session running", (string)refused.Value!);
    }

    [Fact]
    public async Task ClockOut_OfASessionThatRanMoreThan24Hours_WithNoEndedAt_Is409AskingWhenItEnded()
    {
        var h = New();
        var stale = await h.AddAsync(Now.AddHours(-25), null);

        var refused = Refused(await h.Controller.ClockOut(null, default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.Contains("when it ended", (string)refused.Value!);
        Assert.Contains("endedAt", (string)refused.Value!);
        Assert.Null((await h.Db.WorkSessions.SingleAsync(w => w.Id == stale.Id)).EndedAt);
    }

    [Fact]
    public async Task ClockOut_OfASessionThatRanMoreThan24Hours_WithEndedAt_EndsThen()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-30), null);

        var answer = Answered(await h.Controller.ClockOut(new ClockOutRequest(Now.AddHours(-10)), default));

        Assert.Equal(Now.AddHours(-10), answer.EndedAt);
    }

    [Fact]
    public async Task ClockOut_WithEndedAtMoreThan24HoursAfterTheStart_Is400_AndLeavesItRunning()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-30), null);

        var refused = Refused(await h.Controller.ClockOut(new ClockOutRequest(Now.AddHours(-5)), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Contains("24 hours", (string)refused.Value!);
        Assert.Null(Assert.Single(await h.Db.WorkSessions.ToListAsync()).EndedAt);
    }

    // ---- Running (criterion 5) ----

    [Fact]
    public async Task Running_WithNothingRunning_AnswersNullSession_NeverA404()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var answer = (await h.Controller.GetRunning(default)).Value;

        Assert.NotNull(answer);
        Assert.Null(answer.Session);
        Assert.Equal("{\"session\":null}", JsonSerializer.Serialize(answer, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Fact]
    public async Task Running_AnswersTheRunningSession_AndNobodyElses()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-1), null, Guid.NewGuid());
        var mine = await h.AddAsync(Now.AddHours(-2), null);

        var answer = (await h.Controller.GetRunning(default)).Value;

        AssertSession(mine.Id, mine.StartedAt, null, answer!.Session!);
    }

    // ---- Listing the days asked for (HA-3246) ----

    [Fact]
    public async Task List_AnswersTheSessionsThatStartedInTheDays_NewestFirst_WithEachOnesFields()
    {
        var h = New();
        var older = await h.AddAsync(Now.AddDays(-3), Now.AddDays(-3).AddHours(2));
        var newer = await h.AddAsync(Now.AddDays(-1), Now.AddDays(-1).AddHours(1));
        var running = await h.AddAsync(Now.AddHours(-1), null);
        h.Db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry
        {
            Id = Guid.NewGuid(), WorkSessionId = newer.Id, Kind = WorkSessionEntryKind.Note, At = newer.StartedAt.AddMinutes(5), Text = "wired it",
        });
        newer.Purpose = "Invoices";
        await h.Db.SaveChangesAsync();

        var answer = Listed(await h.Controller.List("2026-12-01", "2026-12-07", 0, default));

        Assert.Equal([running.Id, newer.Id, older.Id], answer.Sessions.Select(s => s.Id));
        Assert.Null(answer.Sessions[0].EndedAt);
        Assert.Equal("Invoices", answer.Sessions[1].Purpose);
        Assert.Equal(newer.EndedAt, answer.Sessions[1].EndedAt);
        Assert.Equal("wired it", Assert.Single(answer.Sessions[1].Entries).Text);
        Assert.Null(answer.Sessions[2].Purpose);
        Assert.Empty(answer.Sessions[2].Entries);
    }

    [Fact]
    public async Task List_ReadsTheDaysByTheOffset_ASessionAt2330UtcOnThe30thIsInDecemberAtPlus120()
    {
        var h = New();
        var late = await h.AddAsync(new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 0, 30, 0, TimeSpan.Zero));

        var december = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 120, default));
        var november = Listed(await h.Controller.List("2026-11-01", "2026-11-30", 120, default));
        var novemberInUtc = Listed(await h.Controller.List("2026-11-01", "2026-11-30", 0, default));

        Assert.Equal(late.Id, Assert.Single(december.Sessions).Id);
        Assert.Empty(november.Sessions);
        Assert.Equal(late.Id, Assert.Single(novemberInUtc.Sessions).Id);
    }

    [Fact]
    public async Task List_TheLastDayIsInclusive_AndTheMidnightAfterItIsNot()
    {
        var h = New();
        var lastMinute = await h.AddAsync(new DateTimeOffset(2026, 11, 30, 23, 59, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 0, 10, 0, TimeSpan.Zero));
        await h.AddAsync(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.Zero));
        var firstMoment = await h.AddAsync(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 1, 1, 0, 0, TimeSpan.Zero));
        await h.AddAsync(new DateTimeOffset(2026, 10, 31, 23, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 31, 23, 59, 0, TimeSpan.Zero));

        var answer = Listed(await h.Controller.List("2026-11-01", "2026-11-30", 0, default));

        Assert.Equal([lastMinute.Id, firstMoment.Id], answer.Sessions.Select(s => s.Id));
    }

    [Fact]
    public async Task List_NeverAnswersAnotherPersonsSession()
    {
        var h = New();
        var mine = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-4));
        await h.AddAsync(Now.AddHours(-3), Now.AddHours(-2), Guid.NewGuid());
        await h.AddAsync(Now.AddHours(-1), null, Guid.NewGuid());

        var answer = Listed(await h.Controller.List("2026-12-07", "2026-12-07", 0, default));

        Assert.Equal(mine.Id, Assert.Single(answer.Sessions).Id);
    }

    [Fact]
    public async Task List_OfADayWithNoSession_AnswersAnEmptyList_NotARefusal()
    {
        var h = New();

        Assert.Empty(Listed(await h.Controller.List("2026-12-07", "2026-12-07", 0, default)).Sessions);
    }

    [Theory]
    [InlineData(null, "2026-11-30", 0, "both from and to")]
    [InlineData("2026-11-01", null, 0, "both from and to")]
    [InlineData("", "", 0, "both from and to")]
    [InlineData("2026-11-01", "11/30/2026", 0, "not a day")]
    [InlineData("2026-11-01T00:00:00Z", "2026-11-30", 0, "not a day")]
    [InlineData("2026-13-01", "2026-13-02", 0, "not a day")]
    [InlineData("2026-11-30", "2026-11-01", 0, "before the first")]
    [InlineData("2026-11-01", "2026-11-30", 1441, "offset")]
    [InlineData("2026-11-01", "2026-11-30", -1441, "offset")]
    [InlineData("2026-01-01", "2027-01-02", 0, "366 days")]
    public async Task List_RefusesWithA400AndASentence(string? from, string? to, int offset, string says)
    {
        var h = New();

        var refused = Refused(await h.Controller.List(from, to, offset, default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Contains(says, (string)refused.Value!);
    }

    [Fact]
    public async Task List_AllowsExactly366Days_AndRefuses367()
    {
        var h = New();

        Assert.Empty(Listed(await h.Controller.List("2026-01-01", "2027-01-01", 0, default)).Sessions);
        Assert.Equal(StatusCodes.Status400BadRequest, Refused(await h.Controller.List("2026-01-01", "2027-01-02", 0, default)).StatusCode);
    }

    [Fact]
    public async Task List_ChecksTheLastDayBeforeTheFirst_AndTheOffsetBeforeTheLength()
    {
        var h = New();

        Assert.Contains("not a day", (string)Refused(await h.Controller.List("nope", "also nope", 9999, default)).Value!);
        Assert.Contains("before the first", (string)Refused(await h.Controller.List("2027-06-01", "2026-01-01", 9999, default)).Value!);
        Assert.Contains("offset", (string)Refused(await h.Controller.List("2026-01-01", "2028-01-01", 9999, default)).Value!);
    }

    // ---- Rounding (HA-3255) ----

    [Fact]
    public async Task PutRounding_RoundTrips_AndHoldsAcrossCallers()
    {
        var h = New();

        var answer = (await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Quarter), default)).Value;

        Assert.Equal(WorkRoundingStep.Quarter, answer!.Step);
        var again = new MeWorkSessionsController(h.Db, new MeScopeTests.StubCaller(null, h.Person, null),
            new StubActorDirectory { Principal = new Actor(ActorKind.Person, h.Person!.Id, h.Person.Name) }, h.Time);
        Assert.Equal(WorkRoundingStep.Quarter, (await again.List("2026-12-01", "2026-12-31", 0, default)).Value!.Rounding);
    }

    [Fact]
    public async Task PutRounding_SetAgain_Overwrites_WithOneRowPerPerson()
    {
        var h = New();

        await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Quarter), default);
        await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Half), default);

        var row = Assert.Single(await h.Db.PersonRoundings.ToListAsync());
        Assert.Equal(WorkRoundingStep.Half, row.Step);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Quarter")]
    [InlineData("HALF")]
    [InlineData("daily")]
    public async Task PutRounding_WithABadOrMissingStep_Is400WithASentence_AndWritesNothing(string? step)
    {
        var h = New();

        var refused = Refused(await h.Controller.PutRounding(step is null ? null : new PutWorkRoundingRequest(step), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Contains("none", (string)refused.Value!);
        Assert.Empty(await h.Db.PersonRoundings.ToListAsync());
    }

    [Fact]
    public async Task APersonWhoHasNeverSetIt_RoundsNothing()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-2), Now.AddHours(-2).AddSeconds(123));

        var listed = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default));

        Assert.Equal(WorkRoundingStep.None, listed.Rounding);
        Assert.Equal(123, Assert.Single(listed.Sessions, x => x.Id == s.Id).Seconds);
    }

    [Theory]
    [InlineData(WorkRoundingStep.Quarter, 449, 0, 0)]
    [InlineData(WorkRoundingStep.Quarter, 450, 900, 0.25)]
    [InlineData(WorkRoundingStep.Quarter, 1349, 900, 0.25)]
    [InlineData(WorkRoundingStep.Quarter, 1350, 1800, 0.5)]
    [InlineData(WorkRoundingStep.Half, 899, 0, 0)]
    [InlineData(WorkRoundingStep.Half, 900, 1800, 0.5)]
    [InlineData(WorkRoundingStep.Half, 2699, 1800, 0.5)]
    [InlineData(WorkRoundingStep.Half, 2700, 3600, 1)]
    [InlineData(WorkRoundingStep.Half, 0, 0, 0)]
    public async Task EachEndedSessionsHours_RoundToTheNearestStep_ATieGoingUp(string step, int seconds, long roundedSeconds, double hours)
    {
        Assert.Equal(roundedSeconds, WorkSessions.RoundedSeconds(seconds, step));
        Assert.Equal((decimal)hours, WorkSessions.HoursOf(seconds, step));

        var h = New();
        await h.Controller.PutRounding(new PutWorkRoundingRequest(step), default);
        var s = await h.AddAsync(Now.AddHours(-2), Now.AddHours(-2).AddSeconds(seconds));

        var listed = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default));

        var found = Assert.Single(listed.Sessions, x => x.Id == s.Id);
        Assert.Equal(seconds, found.Seconds);
        Assert.Equal((decimal)hours, found.Hours);
    }

    [Fact]
    public async Task ASessionUnderHalfTheQuarterStep_ReadsHoursZero_ButIsStillListed()
    {
        var h = New();
        await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Quarter), default);
        var s = await h.AddAsync(Now.AddHours(-1), Now.AddHours(-1).AddMinutes(7).AddSeconds(29));

        var listed = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default));

        var found = Assert.Single(listed.Sessions, x => x.Id == s.Id);
        Assert.Equal(0m, found.Hours);
    }

    [Fact]
    public async Task ARunningSession_HasNullSecondsAndHours_WhateverTheStep()
    {
        var h = New();
        await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Half), default);
        await h.AddAsync(Now.AddHours(-1), null);

        var running = (await h.Controller.GetRunning(default)).Value!.Session!;

        Assert.Null(running.Seconds);
        Assert.Null(running.Hours);
    }

    [Fact]
    public async Task ATotal_IsTheSumOfTheRoundedSessions()
    {
        var h = New();
        await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Quarter), default);
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-5).AddSeconds(450));
        await h.AddAsync(Now.AddHours(-3), Now.AddHours(-3).AddSeconds(1350));

        var listed = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default));

        Assert.Equal(0.75m, listed.Sessions.Sum(s => s.Hours!.Value));
    }

    // ---- Moving the start or the end (criteria 7 and 8) ----

    [Fact]
    public async Task Patch_MovesTheStart_AndTheEnd()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var moved = Answered(await h.Controller.Patch(s.Id, Req(Now.AddHours(-6), Now.AddHours(-4)), default));

        AssertSession(s.Id, Now.AddHours(-6), Now.AddHours(-4), moved);
        var row = await h.Db.WorkSessions.SingleAsync();
        Assert.Equal(Now.AddHours(-6), row.StartedAt);
        Assert.Equal(Now.AddHours(-4), row.EndedAt);
    }

    [Fact]
    public async Task Patch_MovesOneEnd_AndLeavesTheOther()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var onlyStart = Answered(await h.Controller.Patch(s.Id, Req(Now.AddHours(-7), null), default));
        AssertSession(s.Id, Now.AddHours(-7), Now.AddHours(-3), onlyStart);

        var onlyEnd = Answered(await h.Controller.Patch(s.Id, Req(null, Now.AddHours(-2)), default));
        AssertSession(s.Id, Now.AddHours(-7), Now.AddHours(-2), onlyEnd);
    }

    [Fact]
    public async Task Patch_OfARunningSession_MovesItsStart_AndStaysRunning()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-1), null);

        var moved = Answered(await h.Controller.Patch(s.Id, Req(Now.AddHours(-3), null), default));

        AssertSession(s.Id, Now.AddHours(-3), null, moved);
    }

    [Fact]
    public async Task Patch_WithAnEndOnARunningSession_EndsIt_UnderTheSameRules()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-2), null);

        var ended = Answered(await h.Controller.Patch(s.Id, Req(null, Now.AddHours(-1)), default));

        Assert.Equal(Now.AddHours(-1), ended.EndedAt);
        Assert.Null((await h.Controller.GetRunning(default)).Value!.Session);

        var running = await h.AddAsync(Now.AddMinutes(-30), null);
        var refused = Refused(await h.Controller.Patch(running.Id, Req(null, Now.AddHours(1)), default));
        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
    }

    [Fact]
    public Task Patch_WithAStartAfterTheEnd_Is400() =>
        PatchRefused400(Now.AddHours(-2), null, "before it starts");

    [Fact]
    public Task Patch_WithAnEndAfterNow_Is400() =>
        PatchRefused400(null, Now.AddHours(1), "future");

    [Fact]
    public Task Patch_ToALengthOverTwentyFourHours_Is400() =>
        PatchRefused400(Now.AddHours(-30), null, "24 hours");

    private async Task PatchRefused400(DateTimeOffset? start, DateTimeOffset? end, string says)
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var refused = Refused(await h.Controller.Patch(s.Id, Req(start, end), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Contains(says, (string)refused.Value!);
        var row = await h.Db.WorkSessions.SingleAsync();
        Assert.Equal(Now.AddHours(-5), row.StartedAt);
        Assert.Equal(Now.AddHours(-3), row.EndedAt);
    }

    [Fact]
    public async Task Patch_ThatRunsIntoAnotherSession_Is409NamingIt_AndChangesNothing()
    {
        var h = New();
        var before = await h.AddAsync(Now.AddHours(-10), Now.AddHours(-8));
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var refused = Refused(await h.Controller.Patch(s.Id, Req(Now.AddHours(-9), null), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.Contains(before.Id.ToString(), (string)refused.Value!);
        Assert.Equal(Now.AddHours(-5), (await h.Db.WorkSessions.SingleAsync(w => w.Id == s.Id)).StartedAt);
    }

    [Fact]
    public async Task Patch_ThatTouchesAnotherSessionsEdgeExactly_DoesNotOverlap()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-10), Now.AddHours(-8));
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var moved = Answered(await h.Controller.Patch(s.Id, Req(Now.AddHours(-8), null), default));

        Assert.Equal(Now.AddHours(-8), moved.StartedAt);
    }

    [Fact]
    public async Task Patch_OfARunningSession_ThatRunsIntoAnEndedOne_Is409()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var running = await h.AddAsync(Now.AddHours(-2), null);

        var refused = Refused(await h.Controller.Patch(running.Id, Req(Now.AddHours(-4), null), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
    }

    [Fact]
    public async Task Patch_OfAnotherPersonsSession_Is404_AndChangesNothing()
    {
        var h = New();
        var theirs = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());

        var refused = Refused(await h.Controller.Patch(theirs.Id, Req(Now.AddHours(-6), null), default));

        Assert.Equal(StatusCodes.Status404NotFound, refused.StatusCode);
        Assert.Equal(Now.AddHours(-5), (await h.Db.WorkSessions.SingleAsync()).StartedAt);
    }

    [Fact]
    public async Task Patch_OfASessionThatIsNotThere_Is404()
    {
        var h = New();

        var refused = Refused(await h.Controller.Patch(Guid.NewGuid(), Req(Now.AddHours(-6), null), default));

        Assert.Equal(StatusCodes.Status404NotFound, refused.StatusCode);
    }

    [Fact]
    public async Task Patch_WithNeitherTime_Is400()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        foreach (var body in new[] { Req(null, null), null, Body("{}"), Body("{\"startedAt\":null,\"purpose\":null}") })
        {
            var refused = Refused(await h.Controller.Patch(s.Id, body, default));

            Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
            Assert.Equal("give startedAt, endedAt or purpose", refused.Value);
        }
    }

    [Fact]
    public void ThePatchBody_IgnoresWhatItDoesNotName()
    {
        var body = JsonSerializer.Deserialize<WorkSessionPatchRequest>(
            "{\"startedAt\":\"2026-12-07T01:00:00Z\",\"purpose\":\"x\",\"personId\":\"00000000-0000-0000-0000-000000000001\"}",
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero), body!.StartedAt);
        Assert.Null(body.EndedAt);
        Assert.False(body.EndedAtGiven);
        Assert.Equal("x", body.Purpose);
    }

    [Fact]
    public void ThePatchBody_KnowsAnEndedAtItWasGiven_EvenAsNull()
    {
        Assert.True(Body("{\"endedAt\":null}").EndedAtGiven);
        Assert.True(Body("{\"endedAt\":\"2026-12-07T01:00:00Z\"}").EndedAtGiven);
        Assert.False(Body("{\"startedAt\":null}").EndedAtGiven);
    }

    // ---- Notes (HA-3266) ----

    [Fact]
    public async Task AddEntry_WritesTheNote_AtNow_AndAnswersIt()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-1), null);
        var id = Guid.NewGuid();

        var entry = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(id, "  fixed the gate  ", null), default));

        Assert.Equal(new WorkSessionEntryDto(id, "note", Now, "fixed the gate"), entry);
        var row = await h.Db.WorkSessionEntries.SingleAsync();
        Assert.Equal((id, s.Id, "note", Now, "fixed the gate"), (row.Id, row.WorkSessionId, row.Kind, row.At, row.Text));
    }

    [Fact]
    public async Task AddEntry_AtATime_StoresItInUtc_AtTheStartAndAtNowInclusive()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-2), null);

        var inside = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "a", Now.AddHours(-1).ToOffset(TimeSpan.FromHours(5))), default));
        var atStart = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "b", Now.AddHours(-2)), default));
        var atNow = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "c", Now), default));

        Assert.Equal(Now.AddHours(-1), inside.At);
        Assert.Equal(TimeSpan.Zero, inside.At.Offset);
        Assert.Equal(Now.AddHours(-2), atStart.At);
        Assert.Equal(Now, atNow.At);
    }

    [Fact]
    public async Task AddEntry_WithATimeBeforeTheStartOrAfterNow_Is400WithASentence_AndWritesNothing()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-2), null);

        foreach (var at in new[] { Now.AddHours(-2).AddSeconds(-1), Now.AddSeconds(1), Now.AddDays(1) })
        {
            var refused = Refused(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "x", at), default));

            Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace((string)refused.Value!));
        }

        Assert.Empty(await h.Db.WorkSessionEntries.ToListAsync());
    }

    [Fact]
    public async Task AddEntry_WithAMissingEmptyOrAllZeroId_OrNoBody_Is400_AndWritesNothing()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-1), null);

        foreach (var body in new AddWorkSessionEntryRequest?[]
        {
            null,
            new(null, "x", null),
            new(Guid.Empty, "x", null),
        })
            Assert.Equal(StatusCodes.Status400BadRequest, Refused(await h.Controller.AddEntry(s.Id, body, default)).StatusCode);

        // An empty string never reaches the rule: the body does not bind as a GUID.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<AddWorkSessionEntryRequest>("{\"id\":\"\",\"text\":\"x\"}", options));
        Assert.Null(JsonSerializer.Deserialize<AddWorkSessionEntryRequest>("{\"text\":\"x\"}", options)!.Id);
        Assert.Empty(await h.Db.WorkSessionEntries.ToListAsync());
    }

    [Fact]
    public async Task AddEntry_WithBlankText_OrMoreThanTheLimit_Is400_AndTheLimitItself_Writes()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-1), null);

        foreach (var text in new[] { null, "", "   ", " \t\r\n " })
            Assert.Equal(StatusCodes.Status400BadRequest, Refused(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), text, null), default)).StatusCode);

        var tooLong = Refused(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), new string('x', EfHatchComment.MaxBodyLength + 1), null), default));
        Assert.Equal(StatusCodes.Status400BadRequest, tooLong.StatusCode);
        Assert.Empty(await h.Db.WorkSessionEntries.ToListAsync());

        // The limit counts the trimmed text.
        var atLimit = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), " " + new string('x', EfHatchComment.MaxBodyLength) + " ", null), default));
        Assert.Equal(EfHatchComment.MaxBodyLength, atLimit.Text!.Length);
    }

    [Fact]
    public async Task AddEntry_SentAgainOnTheSameSession_AnswersTheFirst_WritesNothing_WhateverTheTextSays()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-1), null);
        var id = Guid.NewGuid();
        var first = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(id, "one", Now.AddMinutes(-10)), default));
        h.Time.Advance(TimeSpan.FromMinutes(5));

        foreach (var again in new AddWorkSessionEntryRequest[] { new(id, "one", null), new(id, "two", null), new(id, "", null), new(id, null, Now.AddYears(1)) })
            Assert.Equal(first, Noted(await h.Controller.AddEntry(s.Id, again, default)));

        Assert.Equal("one", (await h.Db.WorkSessionEntries.SingleAsync()).Text);
    }

    [Fact]
    public async Task AddEntry_SentAgainAfterTheSessionEnded_StillAnswersTheFirstWith200()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-1), null);
        var id = Guid.NewGuid();
        var first = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(id, "one", null), default));
        await h.Controller.ClockOut(new ClockOutRequest(null), default);

        var again = await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(id, "one", null), default);

        Assert.Equal(first, Noted(again));
        Assert.Single(await h.Db.WorkSessionEntries.ToListAsync());
    }

    [Fact]
    public async Task AddEntry_WithAnIdUsedOnAnotherSession_Is409_ThatDoesNotSayWhose()
    {
        var h = New();
        var ended = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-4));
        var running = await h.AddAsync(Now.AddHours(-1), null);
        var id = Guid.NewGuid();
        h.Db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry { Id = id, WorkSessionId = ended.Id, Kind = "note", At = Now.AddHours(-5), Text = "old" });
        await h.Db.SaveChangesAsync();

        var refused = Refused(await h.Controller.AddEntry(running.Id, new AddWorkSessionEntryRequest(id, "new", null), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        var says = (string)refused.Value!;
        Assert.DoesNotContain(ended.Id.ToString(), says);
        Assert.DoesNotContain(running.Id.ToString(), says);
        Assert.DoesNotContain("old", says);
        Assert.Equal("old", (await h.Db.WorkSessionEntries.SingleAsync()).Text);
    }

    [Fact]
    public async Task AddEntry_OnAnotherPersonsIdFromAnotherPerson_Is409ThatNamesNobody()
    {
        var h = New();
        var theirs = await h.AddAsync(Now.AddHours(-5), null, Guid.NewGuid());
        var mine = await h.AddAsync(Now.AddHours(-1), null);
        var id = Guid.NewGuid();
        h.Db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry { Id = id, WorkSessionId = theirs.Id, Kind = "note", At = Now.AddHours(-4), Text = "theirs" });
        await h.Db.SaveChangesAsync();

        var refused = Refused(await h.Controller.AddEntry(mine.Id, new AddWorkSessionEntryRequest(id, "x", null), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.DoesNotContain(theirs.Id.ToString(), (string)refused.Value!);
    }

    [Fact]
    public async Task AddEntry_OnAnEndedSession_WithinItsSpan_WritesTheNote_AtTheStartAndTheEndInclusive()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-4));

        var inside = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "late", Now.AddHours(-4.5)), default));
        var atStart = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "first", Now.AddHours(-5)), default));
        var atEnd = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "last", Now.AddHours(-4)), default));

        Assert.Equal(Now.AddHours(-4.5), inside.At);
        Assert.Equal(Now.AddHours(-5), atStart.At);
        Assert.Equal(Now.AddHours(-4), atEnd.At);
        Assert.Equal(3, await h.Db.WorkSessionEntries.CountAsync());
    }

    [Fact]
    public async Task AddEntry_OnAnEndedSession_OutsideItsSpan_Is400WithASentence_AndWritesNothing()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-4));

        foreach (var at in new[] { Now.AddHours(-5).AddSeconds(-1), Now.AddHours(-4).AddSeconds(1), Now })
        {
            var refused = Refused(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "x", at), default));

            Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace((string)refused.Value!));
        }

        Assert.Empty(await h.Db.WorkSessionEntries.ToListAsync());
    }

    [Fact]
    public async Task AddEntry_OnAnEndedSession_WithNoTime_IsAtTheSessionsEnd()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-4));

        var entry = Noted(await h.Controller.AddEntry(s.Id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "afterthought", null), default));

        Assert.Equal(Now.AddHours(-4), entry.At);
    }

    [Fact]
    public async Task AddEntry_OnAnotherPersonsSession_OrNone_Is404_AndWritesNothing()
    {
        var h = New();
        var theirs = await h.AddAsync(Now.AddHours(-5), null, Guid.NewGuid());

        foreach (var id in new[] { theirs.Id, Guid.NewGuid() })
            Assert.Equal(StatusCodes.Status404NotFound,
                Refused(await h.Controller.AddEntry(id, new AddWorkSessionEntryRequest(Guid.NewGuid(), "x", null), default)).StatusCode);

        Assert.Empty(await h.Db.WorkSessionEntries.ToListAsync());
    }

    [Fact]
    public async Task AddEntry_ChecksTheSessionBeforeTheBody_SoANoteOnNoSessionIs404NotAn400()
    {
        var h = New();

        var refused = Refused(await h.Controller.AddEntry(Guid.NewGuid(), new AddWorkSessionEntryRequest(Guid.NewGuid(), "  ", null), default));

        Assert.Equal(StatusCodes.Status404NotFound, refused.StatusCode);
    }

    [Fact]
    public async Task EveryAnswerCarriesTheEntries_OldestFirst_ByTimeThenId_AndANewSessionHasNone()
    {
        var h = New();
        var started = Answered(await h.Controller.ClockIn(new ClockInRequest(Now.AddHours(-3)), default));
        Assert.Empty(started.Entries);
        Assert.Contains("\"entries\":[]", JsonSerializer.Serialize(started, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        var low = new Guid("00000000-0000-0000-0000-000000000001");
        var high = new Guid("00000000-0000-0000-0000-000000000002");
        var third = Guid.NewGuid();
        await h.Controller.AddEntry(started.Id, new AddWorkSessionEntryRequest(third, "later", Now.AddHours(-1)), default);
        await h.Controller.AddEntry(started.Id, new AddWorkSessionEntryRequest(high, "tie b", Now.AddHours(-2)), default);
        await h.Controller.AddEntry(started.Id, new AddWorkSessionEntryRequest(low, "tie a", Now.AddHours(-2)), default);
        var expected = new[] { low, high, third };

        Assert.Equal(expected, (await h.Controller.GetRunning(default)).Value!.Session!.Entries.Select(e => e.Id));
        Assert.Equal(expected, Answered(await h.Controller.ClockIn(null, default)).Entries.Select(e => e.Id));
        Assert.Equal(expected, Answered(await h.Controller.Patch(started.Id, Req(Now.AddHours(-4), null), default)).Entries.Select(e => e.Id));
        var clockedOut = Answered(await h.Controller.ClockOut(new ClockOutRequest(null), default));
        Assert.Equal(expected, clockedOut.Entries.Select(e => e.Id));
        Assert.All(clockedOut.Entries, e => Assert.Equal("note", e.Kind));
        Assert.Equal(["tie a", "tie b", "later"], clockedOut.Entries.Select(e => e.Text));
    }

    [Fact]
    public async Task APatchOfAnEndedSession_CarriesItsEntries()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        h.Db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = s.Id, Kind = "note", At = Now.AddHours(-4), Text = "kept" });
        await h.Db.SaveChangesAsync();

        var moved = Answered(await h.Controller.Patch(s.Id, Req(Now.AddHours(-6), null), default));

        Assert.Equal("kept", Assert.Single(moved.Entries).Text);
    }

    [Fact]
    public void TheModel_DeletesASessionsEntriesWithIt_AndKeysThemByTheirOwnId()
    {
        using var db = MeScopeTests.NewContext();
        var type = db.Model.FindEntityType(typeof(EfHatchWorkSessionEntry))!;

        // Two: the session it is in, and (HA-3280) the todo a todo line is about. Both take the line with them.
        Assert.All(type.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Cascade, key.DeleteBehavior));
        Assert.Equal([nameof(EfHatchWorkSessionEntry.TodoId), nameof(EfHatchWorkSessionEntry.WorkSessionId)],
            type.GetForeignKeys().Select(key => Assert.Single(key.Properties).Name).Order());
        Assert.Equal([nameof(EfHatchWorkSessionEntry.Id)], type.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never, type.FindProperty(nameof(EfHatchWorkSessionEntry.Id))!.ValueGenerated);
    }

    [SkippableFact]
    public async Task OnPostgres_DeletingASession_DeletesItsEntries_AndOnlyThose()
    {
        var connection = await PrepareAsync();
        var person = Guid.NewGuid();
        var doomed = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person, StartedAt = Now.AddHours(-9), EndedAt = Now.AddHours(-8) };
        var kept = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person, StartedAt = Now.AddHours(-7), EndedAt = Now.AddHours(-6) };
        await using var db = OpenPostgres(connection);
        db.WorkSessions.AddRange(doomed, kept);
        db.WorkSessionEntries.AddRange(
            new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = doomed.Id, Kind = "note", At = Now.AddHours(-9), Text = "a" },
            new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = doomed.Id, Kind = "note", At = Now.AddHours(-8.5), Text = "b" },
            new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = kept.Id, Kind = "note", At = Now.AddHours(-7), Text = "c" });
        await db.SaveChangesAsync();

        await db.WorkSessions.Where(w => w.Id == doomed.Id).ExecuteDeleteAsync();

        await using var check = OpenPostgres(connection);
        Assert.Equal(kept.Id, Assert.Single(await check.WorkSessionEntries.Where(e => e.WorkSessionId == doomed.Id || e.WorkSessionId == kept.Id).ToListAsync()).WorkSessionId);
    }

    [SkippableFact]
    public async Task OnPostgres_TheDeleteRoute_DeletesTheSessionAndItsEntries_AndOnlyThose()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        var doomed = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person.Id, StartedAt = Now.AddHours(-9), EndedAt = Now.AddHours(-8) };
        var kept = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person.Id, StartedAt = Now.AddHours(-7), EndedAt = Now.AddHours(-6) };
        await using (var seed = OpenPostgres(connection))
        {
            seed.WorkSessions.AddRange(doomed, kept);
            seed.WorkSessionEntries.AddRange(
                new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = doomed.Id, Kind = "note", At = Now.AddHours(-9), Text = "a" },
                new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = kept.Id, Kind = "note", At = Now.AddHours(-7), Text = "c" });
            await seed.SaveChangesAsync();
        }

        await using var db = OpenPostgres(connection);
        Assert.IsType<NoContentResult>(await ControllerFor(db, person).Delete(doomed.Id, default));

        await using var check = OpenPostgres(connection);
        Assert.Null(await check.WorkSessions.FindAsync(doomed.Id));
        Assert.Equal(kept.Id, Assert.Single(await check.WorkSessionEntries.Where(e => e.WorkSessionId == doomed.Id || e.WorkSessionId == kept.Id).ToListAsync()).WorkSessionId);
    }

    [SkippableFact]
    public async Task OnPostgres_ManyPostsOfOneId_LeaveOneRow_AndEveryoneIsAnswered200WithIt()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        var session = Guid.NewGuid();
        await using (var seed = OpenPostgres(connection))
        {
            seed.WorkSessions.Add(new EfHatchWorkSession { Id = session, PersonId = person.Id, StartedAt = Now.AddHours(-1) });
            await seed.SaveChangesAsync();
        }

        var id = Guid.NewGuid();
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            await using var db = OpenPostgres(connection);
            var controller = ControllerFor(db, person);
            await Task.Yield();
            return Noted(await controller.AddEntry(session, new AddWorkSessionEntryRequest(id, "once", null), default));
        }));

        await using var check = OpenPostgres(connection);
        var row = Assert.Single(await check.WorkSessionEntries.Where(e => e.WorkSessionId == session).ToListAsync());
        Assert.All(answers, a => Assert.Equal(new WorkSessionEntryDto(row.Id, "note", row.At, "once"), a));
    }

    [SkippableFact]
    public async Task OnPostgres_ANoteBeatenToTheWrite_AnswersTheWinner_NotAnError()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        var session = Guid.NewGuid();
        var id = Guid.NewGuid();
        await using (var seed = OpenPostgres(connection))
        {
            seed.WorkSessions.Add(new EfHatchWorkSession { Id = session, PersonId = person.Id, StartedAt = Now.AddHours(-1) });
            await seed.SaveChangesAsync();
        }

        await using var db = OpenPostgres(connection, new NoteRival(connection, session, id));
        var answer = Noted(await ControllerFor(db, person).AddEntry(session, new AddWorkSessionEntryRequest(id, "mine", null), default));

        Assert.Equal("rival", answer.Text);
        await using var check = OpenPostgres(connection);
        Assert.Equal("rival", (await check.WorkSessionEntries.SingleAsync(e => e.Id == id)).Text);
    }

    [SkippableFact]
    public async Task OnPostgres_AnAddedSessionBeatenToTheWrite_AnswersTheWinner_AndLeavesNoNotes()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        var id = Guid.NewGuid();

        await using var db = OpenPostgres(connection, new Rival(connection, person.Id, id));
        var body = Add(id, Now.AddHours(-3), Now.AddHours(-2), "mine", new AddWorkSessionNote("note", null));
        var answer = (await ControllerFor(db, person).Add(body, default)).Value!.Session;

        Assert.Equal(Now.AddMinutes(-5), answer.StartedAt);
        await using var check = OpenPostgres(connection);
        Assert.Equal(Now.AddMinutes(-5), (await check.WorkSessions.SingleAsync(w => w.Id == id)).StartedAt);
        Assert.Equal(0, await check.WorkSessionEntries.CountAsync(e => e.WorkSessionId == id));
    }

    // ---- Changing a session's purpose and its notes with its times (HA-3277) ----

    [Fact]
    public async Task Patch_OfThePurposeAlone_WritesIt_AndLeavesTheTimes()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var answer = Answered(await h.Controller.Patch(s.Id, Req(null, null, "  fixing the gate  "), default));

        Assert.Equal("fixing the gate", answer.Purpose);
        AssertSession(s.Id, Now.AddHours(-5), Now.AddHours(-3), answer);
        Assert.Equal("fixing the gate", (await h.Db.WorkSessions.SingleAsync()).Purpose);
    }

    [Fact]
    public async Task Patch_OfAPurpose_TurnsEveryKindOfLineBreakIntoASpace_AndTrims()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        var answer = Answered(await h.Controller.Patch(s.Id, Req(null, null, "\nship\r\nit\nnow\rplease\u2028ok\u2029done\r\n"), default));

        Assert.Equal("ship it now please ok done", answer.Purpose);
    }

    [Fact]
    public async Task Patch_WithABlankPurpose_ClearsIt()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        Answered(await h.Controller.Patch(s.Id, Req(null, null, "something"), default));

        foreach (var blank in new[] { "", "   ", "\r\n\u2028" })
        {
            Answered(await h.Controller.Patch(s.Id, Req(null, null, "again"), default));

            var answer = Answered(await h.Controller.Patch(s.Id, Req(null, null, blank), default));

            Assert.Null(answer.Purpose);
            Assert.Null((await h.Db.WorkSessions.SingleAsync()).Purpose);
        }
    }

    [Fact]
    public async Task Patch_OfAPurpose_AllowsExactly300Characters_AndRefuses301_NamingTheLimit()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));

        Assert.Equal(300, Answered(await h.Controller.Patch(s.Id, Req(null, null, new string('a', 300) + "\n"), default)).Purpose!.Length);

        var refused = Refused(await h.Controller.Patch(s.Id, Req(null, null, new string('b', 301)), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Contains("300", (string)refused.Value!);
        Assert.Equal(new string('a', 300), (await h.Db.WorkSessions.SingleAsync()).Purpose);
    }

    [Fact]
    public async Task Patch_OfThePurposeAlone_IsNeverRefusedOnTheTimes()
    {
        var h = New();
        // Odd by today's rules: longer than 24 hours, and running into another session.
        var odd = await h.AddAsync(Now.AddHours(-40), Now.AddHours(-3));
        await h.AddAsync(Now.AddHours(-20), Now.AddHours(-10));

        var answer = Answered(await h.Controller.Patch(odd.Id, Req(null, null, "old but mine"), default));

        Assert.Equal("old but mine", answer.Purpose);
        AssertSession(odd.Id, Now.AddHours(-40), Now.AddHours(-3), answer);
    }

    [Fact]
    public async Task Patch_OfTheTimes_MovesNotesOutsideTheNewSpanToTheNearerEnd_AndLeavesTheRest()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-6), Now.AddHours(-2));
        var early = await h.AddEntryAsync(s.Id, Now.AddHours(-6), "early");
        var middle = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "middle");
        var late = await h.AddEntryAsync(s.Id, Now.AddHours(-2), "late");

        var answer = Answered(await h.Controller.Patch(s.Id, Req(Now.AddHours(-5), Now.AddHours(-3)), default));

        AssertSession(s.Id, Now.AddHours(-5), Now.AddHours(-3), answer);
        var at = (await h.Db.WorkSessionEntries.ToListAsync()).ToDictionary(e => e.Id, e => e.At);
        Assert.Equal(Now.AddHours(-5), at[early.Id]);
        Assert.Equal(Now.AddHours(-4), at[middle.Id]);
        Assert.Equal(Now.AddHours(-3), at[late.Id]);
        Assert.Equal([Now.AddHours(-5), Now.AddHours(-4), Now.AddHours(-3)], answer.Entries.Select(e => e.At));
    }

    [Fact]
    public async Task Patch_EndingARunningSession_MovesNotesAfterTheEndToTheEnd()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-3), null);
        var note = await h.AddEntryAsync(s.Id, Now.AddMinutes(-10), "still going");

        Answered(await h.Controller.Patch(s.Id, Req(null, Now.AddHours(-1)), default));

        Assert.Equal(Now.AddHours(-1), (await h.Db.WorkSessionEntries.SingleAsync(e => e.Id == note.Id)).At);
    }

    [Fact]
    public async Task Patch_ThatIsRefused_LeavesTheTimesTheNotesAndThePurposeAsTheyWere()
    {
        var h = New();
        var before = await h.AddAsync(Now.AddHours(-10), Now.AddHours(-8));
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var note = await h.AddEntryAsync(s.Id, Now.AddHours(-5), "first");

        // 409: the new start runs into the earlier session. 400: it ends in the future.
        var conflict = Refused(await h.Controller.Patch(s.Id, Req(Now.AddHours(-9), Now.AddHours(-4), "new purpose"), default));
        var future = Refused(await h.Controller.Patch(s.Id, Req(Now.AddHours(-4), Now.AddHours(1), "new purpose"), default));

        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Contains(before.Id.ToString(), (string)conflict.Value!);
        Assert.Equal(StatusCodes.Status400BadRequest, future.StatusCode);
        var row = await h.Db.WorkSessions.SingleAsync(w => w.Id == s.Id);
        Assert.Equal((Now.AddHours(-5), Now.AddHours(-3), (string?)null), (row.StartedAt, row.EndedAt, row.Purpose));
        Assert.Equal(Now.AddHours(-5), (await h.Db.WorkSessionEntries.SingleAsync(e => e.Id == note.Id)).At);

        // Nothing written means nothing left pending in a context that is reused.
        h.Db.ChangeTracker.Clear();
        var fresh = await h.Db.WorkSessions.SingleAsync(w => w.Id == s.Id);
        Assert.Equal((Now.AddHours(-5), Now.AddHours(-3), (string?)null), (fresh.StartedAt, fresh.EndedAt, fresh.Purpose));
    }

    [Fact]
    public async Task Patch_WithAnExplicitNullEnd_OnAnEndedSession_Is400_AndOnARunningOneChangesNothing()
    {
        var h = New();
        var ended = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var running = await h.AddAsync(Now.AddHours(-2), null);

        var refused = Refused(await h.Controller.Patch(ended.Id, Body("{\"endedAt\":null,\"purpose\":\"x\"}"), default));
        var noop = Answered(await h.Controller.Patch(running.Id, Body("{\"endedAt\":null}"), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Equal("a session is started again by clocking in", refused.Value);
        Assert.Equal(Now.AddHours(-3), (await h.Db.WorkSessions.SingleAsync(w => w.Id == ended.Id)).EndedAt);
        Assert.Null((await h.Db.WorkSessions.SingleAsync(w => w.Id == ended.Id)).Purpose);
        AssertSession(running.Id, Now.AddHours(-2), null, noop);
    }

    [Fact]
    public async Task Patch_WithAnExplicitNullStartOrPurpose_LeavesThemAlone()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        Answered(await h.Controller.Patch(s.Id, Req(null, null, "keep me"), default));

        var answer = Answered(await h.Controller.Patch(s.Id, Body("{\"startedAt\":null,\"purpose\":null,\"endedAt\":\"" + Now.AddHours(-2).ToString("o") + "\"}"), default));

        AssertSession(s.Id, Now.AddHours(-5), Now.AddHours(-2), answer);
        Assert.Equal("keep me", answer.Purpose);
    }

    // ---- Reading and deleting one session (HA-3277) ----

    [Fact]
    public async Task Get_AnswersTheCallersSession_WithItsEntries_OldestFirst()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        await h.AddEntryAsync(s.Id, Now.AddHours(-3.5), "second");
        await h.AddEntryAsync(s.Id, Now.AddHours(-4.5), "first");
        await h.AddAsync(Now.AddHours(-2), null);

        var answer = Answered(await h.Controller.Get(s.Id, default));

        AssertSession(s.Id, Now.AddHours(-5), Now.AddHours(-3), answer);
        Assert.Equal(["first", "second"], answer.Entries.Select(e => e.Text));
    }

    [Fact]
    public async Task Get_OfAnotherPersonsSession_OrNone_Is404WithASentence()
    {
        var h = New();
        var theirs = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());

        foreach (var id in new[] { theirs.Id, Guid.NewGuid() })
        {
            var refused = Refused(await h.Controller.Get(id, default));

            Assert.Equal(StatusCodes.Status404NotFound, refused.StatusCode);
            Assert.Equal("no such session", refused.Value);
        }
    }

    [Fact]
    public async Task Delete_RemovesTheSessionAndItsEntries_With204_RunningOrNot()
    {
        var h = New();
        var ended = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var running = await h.AddAsync(Now.AddHours(-2), null);
        var other = await h.AddAsync(Now.AddHours(-9), Now.AddHours(-8));
        await h.AddEntryAsync(ended.Id, Now.AddHours(-4), "a");
        await h.AddEntryAsync(running.Id, Now.AddHours(-1), "b");
        var kept = await h.AddEntryAsync(other.Id, Now.AddHours(-9), "c");

        Assert.IsType<NoContentResult>(await h.Controller.Delete(ended.Id, default));
        Assert.IsType<NoContentResult>(await h.Controller.Delete(running.Id, default));

        h.Db.ChangeTracker.Clear();
        Assert.Equal(other.Id, (await h.Db.WorkSessions.SingleAsync()).Id);
        Assert.Equal(kept.Id, (await h.Db.WorkSessionEntries.SingleAsync()).Id);
        Assert.Null((await h.Controller.GetRunning(default)).Value!.Session);
    }

    [Fact]
    public async Task Delete_OfAnotherPersonsSession_OrNone_Is404_AndTheSessionSurvives()
    {
        var h = New();
        var theirs = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());
        await h.AddEntryAsync(theirs.Id, Now.AddHours(-4), "theirs");

        foreach (var id in new[] { theirs.Id, Guid.NewGuid() })
            Assert.Equal(StatusCodes.Status404NotFound, Refused(await h.Controller.Delete(id, default)).StatusCode);

        h.Db.ChangeTracker.Clear();
        Assert.Equal(theirs.Id, (await h.Db.WorkSessions.SingleAsync()).Id);
        Assert.Single(await h.Db.WorkSessionEntries.ToListAsync());
    }

    // ---- Changing and deleting a note (HA-3277) ----

    [Fact]
    public async Task PatchEntry_ChangesTheText_Trimmed_AndLeavesTheTime()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var note = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "old");

        var entry = Noted(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest("  new  ", null), default));

        Assert.Equal(new WorkSessionEntryDto(note.Id, "note", Now.AddHours(-4), "new"), entry);
        Assert.Equal("new", (await h.Db.WorkSessionEntries.SingleAsync()).Text);
    }

    [Fact]
    public async Task PatchEntry_ChangesTheTime_StoredInUtc_AtEitherEndInclusive_AndLeavesTheText()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var note = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "same");

        var moved = Noted(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest(null, Now.AddHours(-3.5).ToOffset(TimeSpan.FromHours(5))), default));
        var atStart = Noted(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest(null, Now.AddHours(-5)), default));
        var atEnd = Noted(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest(null, Now.AddHours(-3)), default));

        Assert.Equal(Now.AddHours(-3.5), moved.At);
        Assert.Equal(TimeSpan.Zero, moved.At.Offset);
        Assert.Equal(Now.AddHours(-5), atStart.At);
        Assert.Equal(Now.AddHours(-3), atEnd.At);
        Assert.Equal("same", atEnd.Text);
    }

    [Fact]
    public async Task PatchEntry_OnARunningSession_AllowsATimeUpToNow_AndNoLater()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-2), null);
        var note = await h.AddEntryAsync(s.Id, Now.AddHours(-1), "x");

        Assert.Equal(Now, Noted(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest(null, Now), default)).At);
        Assert.Equal(StatusCodes.Status400BadRequest,
            Refused(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest(null, Now.AddSeconds(1)), default)).StatusCode);
    }

    [Fact]
    public async Task PatchEntry_WithATimeOutsideTheSession_Is400WithASentence_AndChangesNothing()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var note = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "old");

        foreach (var at in new[] { Now.AddHours(-5).AddSeconds(-1), Now.AddHours(-3).AddSeconds(1), Now })
        {
            var refused = Refused(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest("new", at), default));

            Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace((string)refused.Value!));
        }

        h.Db.ChangeTracker.Clear();
        var row = await h.Db.WorkSessionEntries.SingleAsync();
        Assert.Equal(("old", Now.AddHours(-4)), (row.Text, row.At));
    }

    [Fact]
    public async Task PatchEntry_WithBlankOrTooLongText_OrNeitherField_OrATodoKind_Is400()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var note = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "old");
        var todo = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "a todo", WorkSessionEntryKind.TodoMade);

        foreach (var (entry, body) in new[]
        {
            (note.Id, new WorkSessionEntryPatchRequest("", null)),
            (note.Id, new WorkSessionEntryPatchRequest("   ", null)),
            (note.Id, new WorkSessionEntryPatchRequest(new string('x', EfHatchComment.MaxBodyLength + 1), null)),
            (note.Id, new WorkSessionEntryPatchRequest(null, null)),
            (todo.Id, new WorkSessionEntryPatchRequest("rewritten", null)),
        })
            Assert.Equal(StatusCodes.Status400BadRequest, Refused(await h.Controller.PatchEntry(s.Id, entry, body, default)).StatusCode);

        Assert.Equal(StatusCodes.Status400BadRequest, Refused(await h.Controller.PatchEntry(s.Id, note.Id, null, default)).StatusCode);

        // The limit itself writes. A todo line is never changed, its time included (HA-3280).
        Assert.Equal(EfHatchComment.MaxBodyLength,
            Noted(await h.Controller.PatchEntry(s.Id, note.Id, new WorkSessionEntryPatchRequest(new string('x', EfHatchComment.MaxBodyLength), null), default)).Text!.Length);
        Assert.Equal("a todo line has no text of its own - delete it instead",
            Refused(await h.Controller.PatchEntry(s.Id, todo.Id, new WorkSessionEntryPatchRequest(null, Now.AddHours(-4.5)), default)).Value);
        var kept = await h.Db.WorkSessionEntries.SingleAsync(e => e.Id == todo.Id);
        Assert.Equal(("a todo", Now.AddHours(-4)), (kept.Text, kept.At));
    }

    [Fact]
    public async Task PatchEntry_OfAnotherSessionsEntry_OrAnotherPersonsSession_OrNone_Is404_AndChangesNothing()
    {
        var h = New();
        var mine = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var alsoMine = await h.AddAsync(Now.AddHours(-9), Now.AddHours(-8));
        var theirs = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());
        var onAlsoMine = await h.AddEntryAsync(alsoMine.Id, Now.AddHours(-9), "other session");
        var onTheirs = await h.AddEntryAsync(theirs.Id, Now.AddHours(-4), "theirs");
        var body = new WorkSessionEntryPatchRequest("changed", null);

        foreach (var (session, entry) in new[]
        {
            (mine.Id, onAlsoMine.Id),
            (mine.Id, Guid.NewGuid()),
            (theirs.Id, onTheirs.Id),
            (Guid.NewGuid(), onTheirs.Id),
        })
            Assert.Equal(StatusCodes.Status404NotFound, Refused(await h.Controller.PatchEntry(session, entry, body, default)).StatusCode);

        Assert.Equal(["other session", "theirs"], (await h.Db.WorkSessionEntries.OrderBy(e => e.At).ToListAsync()).Select(e => e.Text));
    }

    [Fact]
    public async Task DeleteEntry_Removes_Only_ThatEntry_With204()
    {
        var h = New();
        var s = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var gone = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "gone");
        var kept = await h.AddEntryAsync(s.Id, Now.AddHours(-4), "kept");

        Assert.IsType<NoContentResult>(await h.Controller.DeleteEntry(s.Id, gone.Id, default));

        h.Db.ChangeTracker.Clear();
        Assert.Equal(kept.Id, (await h.Db.WorkSessionEntries.SingleAsync()).Id);
        Assert.Equal(StatusCodes.Status404NotFound, Refused(await h.Controller.DeleteEntry(s.Id, gone.Id, default)).StatusCode);
    }

    [Fact]
    public async Task DeleteEntry_OfAnotherSessionsEntry_OrAnotherPersonsSession_OrNone_Is404_AndDeletesNothing()
    {
        var h = New();
        var mine = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3));
        var theirs = await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());
        var onTheirs = await h.AddEntryAsync(theirs.Id, Now.AddHours(-4), "theirs");

        foreach (var (session, entry) in new[] { (mine.Id, onTheirs.Id), (theirs.Id, onTheirs.Id), (Guid.NewGuid(), onTheirs.Id), (mine.Id, Guid.NewGuid()) })
            Assert.Equal(StatusCodes.Status404NotFound, Refused(await h.Controller.DeleteEntry(session, entry, default)).StatusCode);

        Assert.Single(await h.Db.WorkSessionEntries.ToListAsync());
    }

    // ---- Adding a session after the fact (HA-3248) ----

    [Fact]
    public async Task Add_WritesTheSessionAndItsNotes_AnswersItWith201()
    {
        var h = New();
        var id = Guid.NewGuid();
        var start = Now.AddDays(-2);
        var body = Add(id, start, start.AddHours(2), "  Wiring\nthe porch ", new AddWorkSessionNote(" first ", start.AddMinutes(30)), new AddWorkSessionNote("last", null));

        var result = await h.Controller.Add(body, default);

        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var answer = Assert.IsType<WorkSessionAnswerDto>(created.Value).Session;
        AssertSession(id, start, start.AddHours(2), answer);
        Assert.Equal("Wiring the porch", answer.Purpose);
        Assert.Equal(["first", "last"], answer.Entries.Select(e => e.Text).ToArray());
        Assert.Equal(start.AddHours(2), answer.Entries[1].At);
        Assert.All(answer.Entries, e => Assert.Equal(WorkSessionEntryKind.Note, e.Kind));
        Assert.Equal(7200, answer.Seconds);

        var row = await h.Db.WorkSessions.Include(w => w.Entries).SingleAsync();
        Assert.Equal(h.Person!.Id, row.PersonId);
        Assert.Equal(2, row.Entries.Count);
    }

    [Fact]
    public async Task Add_WithNoPurposeOrNotes_Writes_AndTheSessionIsListed()
    {
        var h = New();
        var start = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

        Created(await h.Controller.Add(Add(Guid.NewGuid(), start, start.AddHours(1.5)), default));

        var listed = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default));
        var one = Assert.Single(listed.Sessions);
        Assert.Null(one.Purpose);
        Assert.Empty(one.Entries);
        Assert.Equal(5400, one.Seconds);
    }

    [Fact]
    public async Task Add_BothTimesAreRequired_AndANeededIdIsToo()
    {
        var h = New();

        foreach (var body in new[]
        {
            Add(Guid.NewGuid(), null, Now.AddHours(-1)),
            Add(Guid.NewGuid(), Now.AddHours(-2), null),
            Add(Guid.Empty, Now.AddHours(-2), Now.AddHours(-1)),
            Add(null, Now.AddHours(-2), Now.AddHours(-1)),
            null,
        })
        {
            var refused = Refused(await h.Controller.Add(body, default));
            Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        }

        Assert.Empty(await h.Db.WorkSessions.ToListAsync());
    }

    [Fact]
    public async Task Add_AnEndAheadOfTheClock_Is400_AndAnEndBeforeTheStartToo()
    {
        var h = New();

        var future = Refused(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-1), Now.AddSeconds(1)), default));
        var backwards = Refused(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-1), Now.AddHours(-2)), default));
        var long_ = Refused(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-26), Now.AddHours(-1)), default));

        Assert.Equal(StatusCodes.Status400BadRequest, future.StatusCode);
        Assert.Equal("a session cannot end in the future", future.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, backwards.StatusCode);
        Assert.Equal(StatusCodes.Status400BadRequest, long_.StatusCode);
        Assert.Empty(await h.Db.WorkSessions.ToListAsync());
    }

    [Fact]
    public async Task Add_AnEndExactlyNow_IsAccepted()
    {
        var h = New();

        Created(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-1), Now), default));

        Assert.Single(await h.Db.WorkSessions.ToListAsync());
    }

    [Fact]
    public async Task Add_ThatRunsIntoAnotherSession_Is409NamingIt_InTheOffsetsClock_AndWritesNothing()
    {
        var h = New();
        var other = await h.AddAsync(new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        var body = Add(Guid.NewGuid(), other.StartedAt.AddHours(1), other.StartedAt.AddHours(3), offsetMinutes: -300);

        var refused = Refused(await h.Controller.Add(body, default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        var sentence = (string)refused.Value!;
        Assert.Contains(other.Id.ToString(), sentence);
        Assert.Contains("2026-12-05 03:00", sentence);
        Assert.Contains("ended 2026-12-05 05:00", sentence);
        Assert.DoesNotContain("UTC", sentence);
        Assert.Equal(1, await h.Db.WorkSessions.CountAsync());

        var inUtc = Refused(await h.Controller.Add(Add(Guid.NewGuid(), other.StartedAt.AddHours(1), other.StartedAt.AddHours(3)), default));
        Assert.Contains("2026-12-05 08:00 UTC", (string)inUtc.Value!);
    }

    [Fact]
    public async Task Add_WithEndsThatTouch_DoesNotOverlap()
    {
        var h = New();
        var start = Now.AddHours(-6);
        await h.AddAsync(start, start.AddHours(2));

        Created(await h.Controller.Add(Add(Guid.NewGuid(), start.AddHours(-1), start), default));
        Created(await h.Controller.Add(Add(Guid.NewGuid(), start.AddHours(2), start.AddHours(3)), default));

        Assert.Equal(3, await h.Db.WorkSessions.CountAsync());
    }

    [Fact]
    public async Task Add_AnotherPersonsSessionInTheSameHours_IsNoOverlap()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-5), Now.AddHours(-3), Guid.NewGuid());

        Created(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-4), Now.AddHours(-3.5)), default));
    }

    [Fact]
    public async Task Add_ADayInAnyPastMonthOrYear_IsAccepted()
    {
        var h = New();

        foreach (var day in new[] { new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2019, 7, 30, 22, 0, 0, TimeSpan.Zero) })
            Created(await h.Controller.Add(Add(Guid.NewGuid(), day, day.AddHours(3)), default));

        Assert.Equal(2, await h.Db.WorkSessions.CountAsync());
    }

    [Fact]
    public async Task Add_BesideARunningSession_IsAccepted_ButNotInsideIt()
    {
        var h = New();
        var running = await h.AddAsync(Now.AddHours(-1), null);

        Created(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-5), Now.AddHours(-2)), default));
        Created(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-2), Now.AddHours(-1)), default));
        var refused = Refused(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddMinutes(-40), Now.AddMinutes(-20)), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.Contains("is still running", (string)refused.Value!);
        Assert.Contains(running.Id.ToString(), (string)refused.Value!);
        Assert.Equal(3, await h.Db.WorkSessions.CountAsync());
        Assert.Equal(running.Id, (await h.Controller.GetRunning(default)).Value!.Session!.Id);
    }

    [Fact]
    public async Task Add_TheSameIdAgain_AnswersTheSessionWritten_With200_AndWritesNothing_WhateverTheBodySays()
    {
        var h = New();
        var id = Guid.NewGuid();
        var start = Now.AddDays(-1);
        var first = Created(await h.Controller.Add(Add(id, start, start.AddHours(1), "one", new AddWorkSessionNote("a", null)), default));

        foreach (var again in new[]
        {
            Add(id, start, start.AddHours(1), "one", new AddWorkSessionNote("a", null)),
            Add(id, start.AddHours(-9), start.AddHours(-8), "two"),
            Add(id, null, null),
        })
        {
            var replay = await h.Controller.Add(again, default);
            Assert.Null(replay.Result);
            var answered = replay.Value!.Session;
            Assert.Equal(first.Id, answered.Id);
            Assert.Equal(first.StartedAt, answered.StartedAt);
            Assert.Equal("one", answered.Purpose);
            Assert.Single(answered.Entries);
        }

        Assert.Equal(1, await h.Db.WorkSessions.CountAsync());
        Assert.Equal(1, await h.Db.WorkSessionEntries.CountAsync());
    }

    [Fact]
    public async Task Add_AnIdAnotherPersonUsed_Is409_AndDoesNotSayWhose()
    {
        var h = New();
        var theirs = await h.AddAsync(Now.AddHours(-9), Now.AddHours(-8), Guid.NewGuid());

        var refused = Refused(await h.Controller.Add(Add(theirs.Id, Now.AddHours(-3), Now.AddHours(-2)), default));

        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.DoesNotContain(theirs.PersonId.ToString(), (string)refused.Value!);
        Assert.Equal(1, await h.Db.WorkSessions.CountAsync());
    }

    [Fact]
    public async Task Add_ARefusedNote_ABlankNote_OrALongPurpose_WritesNoRow()
    {
        var h = New();
        var start = Now.AddHours(-4);
        var end = Now.AddHours(-2);

        foreach (var body in new[]
        {
            Add(Guid.NewGuid(), start, end, null, new AddWorkSessionNote("fine", null), new AddWorkSessionNote("   ", null)),
            Add(Guid.NewGuid(), start, end, null, new AddWorkSessionNote("fine", null), new AddWorkSessionNote(null, null)),
            Add(Guid.NewGuid(), start, end, null, new AddWorkSessionNote("fine", null), new AddWorkSessionNote("early", start.AddMinutes(-1))),
            Add(Guid.NewGuid(), start, end, null, new AddWorkSessionNote("fine", null), new AddWorkSessionNote("late", end.AddMinutes(1))),
            Add(Guid.NewGuid(), start, end, null, new AddWorkSessionNote(new string('x', EfHatchComment.MaxBodyLength + 1), null)),
            Add(Guid.NewGuid(), start, end, new string('p', WorkSessions.MaxPurposeLength + 1), new AddWorkSessionNote("fine", null)),
            Add(Guid.NewGuid(), start, end, null, Enumerable.Range(0, WorkSessions.MaxAddedNotes + 1).Select(i => new AddWorkSessionNote("n" + i, null)).ToArray()),
        })
        {
            var refused = Refused(await h.Controller.Add(body, default));
            Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        }

        Assert.Equal(0, await h.Db.WorkSessions.CountAsync());
        Assert.Equal(0, await h.Db.WorkSessionEntries.CountAsync());
    }

    [Fact]
    public async Task Add_WithTwoHundredNotes_Writes_AllOfThem()
    {
        var h = New();
        var notes = Enumerable.Range(0, WorkSessions.MaxAddedNotes).Select(i => new AddWorkSessionNote("n" + i, null)).ToArray();

        Created(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-4), Now.AddHours(-2), null, notes), default));

        Assert.Equal(WorkSessions.MaxAddedNotes, await h.Db.WorkSessionEntries.CountAsync());
    }

    [Fact]
    public async Task Add_WithAnOffsetOutsideADay_Is400()
    {
        var h = New();

        var refused = Refused(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-3), Now.AddHours(-2), offsetMinutes: 1441), default));

        Assert.Equal(StatusCodes.Status400BadRequest, refused.StatusCode);
        Assert.Empty(await h.Db.WorkSessions.ToListAsync());
    }

    // ---- Each route is the person's own (criterion 7) ----

    [Fact]
    public async Task AKey_IsRefusedWithASentence_OnEveryRoute_AndWritesNothing()
    {
        var h = New(key: NewKey());
        await h.AddAsync(Now.AddHours(-5), null, Guid.NewGuid());
        var before = await h.Db.WorkSessions.CountAsync();

        foreach (var refused in new[]
        {
            Refused(await h.Controller.GetRunning(default)),
            Refused(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)),
            Refused(await h.Controller.MonthCsv("2026-12", 0, default)),
            // A bad range is refused as a key too, so a key never learns what is valid.
            Refused(await h.Controller.List(null, null, 9999, default)),
            Refused(await h.Controller.MonthTickets("2026-11", 0, default)),
            // A bad month is refused as a key too, so a key never learns what is valid.
            Refused(await h.Controller.MonthTickets("2026-13", 9999, default)),
            Refused(await h.Controller.MonthCsv(null, 9999, default)),
            Refused(await h.Controller.ClockIn(new ClockInRequest(null), default)),
            Refused(await h.Controller.Add(Add(Guid.NewGuid(), Now.AddHours(-3), Now.AddHours(-2)), default)),
            // A bad body is refused as a key too, so a key never learns what is valid.
            Refused(await h.Controller.Add(null, default)),
            Refused(await h.Controller.ClockOut(new ClockOutRequest(null), default)),
            Refused(await h.Controller.Patch(Guid.NewGuid(), Req(Now, null), default)),
            // A bad body is refused as a key too, so a key never learns what is valid.
            Refused(await h.Controller.Patch(Guid.NewGuid(), null, default)),
            Refused(await h.Controller.AddEntry(Guid.NewGuid(), new AddWorkSessionEntryRequest(Guid.NewGuid(), "x", null), default)),
            Refused(await h.Controller.AddEntry(Guid.NewGuid(), null, default)),
            Refused(await h.Controller.Get(Guid.NewGuid(), default)),
            Refused(await h.Controller.Delete(Guid.NewGuid(), default)),
            Refused(await h.Controller.PatchEntry(Guid.NewGuid(), Guid.NewGuid(), new WorkSessionEntryPatchRequest("x", null), default)),
            Refused(await h.Controller.PatchEntry(Guid.NewGuid(), Guid.NewGuid(), null, default)),
            Refused(await h.Controller.DeleteEntry(Guid.NewGuid(), Guid.NewGuid(), default)),
            Refused(await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Quarter), default)),
            // A bad step is refused as a key too, so a key never learns what is valid.
            Refused(await h.Controller.PutRounding(null, default)),
        })
        {
            Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
            Assert.Equal(MeWorkSessionsController.NotAnAgent, refused.Value);
        }

        Assert.Equal(before, await h.Db.WorkSessions.CountAsync());
        Assert.Empty(await h.Db.PersonRoundings.ToListAsync());
    }

    [Fact]
    public async Task ARunnerWithNoKeyThatNamesItself_IsRefusedAsAnAgent()
    {
        var h = New(program: true);

        var refused = Refused(await h.Controller.ClockIn(null, default));

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(MeWorkSessionsController.NotAnAgent, refused.Value);
        Assert.Empty(await h.Db.WorkSessions.ToListAsync());
    }

    [Fact]
    public async Task WithNoPrincipalAtAll_IsRefusedWithASentence_OnEveryRoute()
    {
        var h = New(nobody: true);

        foreach (var refused in new[]
        {
            Refused(await h.Controller.GetRunning(default)),
            Refused(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)),
            Refused(await h.Controller.MonthTickets("2026-11", 0, default)),
            Refused(await h.Controller.MonthCsv("2026-12", 0, default)),
            Refused(await h.Controller.ClockIn(null, default)),
            Refused(await h.Controller.Add(null, default)),
            Refused(await h.Controller.ClockOut(null, default)),
            Refused(await h.Controller.Patch(Guid.NewGuid(), null, default)),
            Refused(await h.Controller.AddEntry(Guid.NewGuid(), null, default)),
            Refused(await h.Controller.Get(Guid.NewGuid(), default)),
            Refused(await h.Controller.Delete(Guid.NewGuid(), default)),
            Refused(await h.Controller.PatchEntry(Guid.NewGuid(), Guid.NewGuid(), null, default)),
            Refused(await h.Controller.DeleteEntry(Guid.NewGuid(), Guid.NewGuid(), default)),
            Refused(await h.Controller.PutRounding(new PutWorkRoundingRequest(WorkRoundingStep.Quarter), default)),
        })
        {
            Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
            Assert.Equal(MeWorkSessionsController.NeedsSomebody, refused.Value);
        }

        Assert.Empty(await h.Db.WorkSessions.ToListAsync());
    }

    [Fact]
    public async Task TheLocalPersonWithTheWallOff_ClocksIn_KeyedByTheLocalPerson()
    {
        var local = new Actor(ActorKind.Person, LocalCaller.PersonId, "Ada");
        var h = New(local: local);

        await h.Controller.ClockIn(null, default);

        Assert.Equal(LocalCaller.PersonId, Assert.Single(await h.Db.WorkSessions.ToListAsync()).PersonId);
    }

    [Fact]
    public void EveryRoute_WearsRequireRoleUserAndRequirePeck()
    {
        var actions = typeof(MeWorkSessionsController).GetMethods()
            .Where(m => m.DeclaringType == typeof(MeWorkSessionsController) && m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0)
            .ToList();

        Assert.Equal(14, actions.Count);
        Assert.All(actions, m =>
        {
            Assert.True(m.IsDefined(typeof(RequirePeckAttribute), true), $"{m.Name} must wear [RequirePeck]");
            Assert.Equal(PersonRole.User, ((RequireRoleAttribute)m.GetCustomAttributes(typeof(RequireRoleAttribute), true).Single()).Minimum);
        });
    }

    // ---- One running at a time, held by the database (criterion 6) ----

    [Fact]
    public void TheModel_HoldsOneRunningSessionPerPerson_WithAUniquePartialIndex()
    {
        using var db = MeScopeTests.NewContext();

        var running = db.Model.FindEntityType(typeof(EfHatchWorkSession))!.GetIndexes()
            .Single(i => i.IsUnique);

        Assert.Equal([nameof(EfHatchWorkSession.PersonId)], running.Properties.Select(p => p.Name));
        Assert.Equal("\"EndedAt\" IS NULL", running.GetFilter());
    }

    [SkippableFact]
    public async Task OnPostgres_TheDatabaseRefusesASecondRunningSession_ButNotAnEndedOne()
    {
        var connection = await PrepareAsync();
        var person = Guid.NewGuid();

        await using var db = OpenPostgres(connection);
        db.WorkSessions.Add(new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person, StartedAt = Now.AddHours(-3) });
        db.WorkSessions.Add(new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person, StartedAt = Now.AddHours(-9), EndedAt = Now.AddHours(-8) });
        db.WorkSessions.Add(new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person, StartedAt = Now.AddHours(-7), EndedAt = Now.AddHours(-6) });
        db.WorkSessions.Add(new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = Guid.NewGuid(), StartedAt = Now.AddHours(-3) });
        await db.SaveChangesAsync();

        db.WorkSessions.Add(new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = person, StartedAt = Now.AddHours(-1) });
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(refused.InnerException).SqlState);
    }

    [SkippableFact]
    public async Task OnPostgres_ManyClockInsAtOnce_LeaveOneRow_AndEveryoneIsAnswered200WithIt()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            await using var db = OpenPostgres(connection);
            var controller = ControllerFor(db, person);
            await Task.Yield();
            return Answered(await controller.ClockIn(null, default));
        }));

        await using var check = OpenPostgres(connection);
        var row = Assert.Single(await check.WorkSessions.Where(w => w.PersonId == person.Id).ToListAsync());
        Assert.All(answers, a => Assert.Equal(row.Id, a.Id));
    }

    [SkippableFact]
    public async Task OnPostgres_AClockInBeatenToTheWrite_AnswersTheWinner_NotAnError()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        var winner = Guid.NewGuid();

        // The competitor lands after this request has read "nobody is running" and
        // before it writes: exactly the window the unique index exists for.
        await using var db = OpenPostgres(connection, new Rival(connection, person.Id, winner));
        var answer = Answered(await ControllerFor(db, person).ClockIn(new ClockInRequest(Now.AddHours(-1)), default));

        Assert.Equal(winner, answer.Id);
        await using var check = OpenPostgres(connection);
        Assert.Equal(winner, (await check.WorkSessions.SingleAsync(w => w.PersonId == person.Id)).Id);
    }

    [SkippableFact]
    public async Task OnPostgres_TheRulesHoldWithRealTimestamps()
    {
        var connection = await PrepareAsync();
        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        await using var db = OpenPostgres(connection);
        var controller = ControllerFor(db, person);

        var started = Answered(await controller.ClockIn(new ClockInRequest(Now.ToOffset(TimeSpan.FromHours(-7)).AddHours(-4)), default));
        Assert.Equal(Now.AddHours(-4), started.StartedAt);

        var ended = Answered(await controller.ClockOut(new ClockOutRequest(Now.AddHours(-2)), default));
        Assert.Equal(Now.AddHours(-2), ended.EndedAt);

        var refused = Refused(await controller.ClockIn(new ClockInRequest(Now.AddHours(-3)), default));
        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);

        var next = Answered(await controller.ClockIn(new ClockInRequest(Now.AddHours(-2)), default));
        Assert.Equal(Now.AddHours(-2), next.StartedAt);
    }

    // ---- Focus time inside a session (HA-3254) ----

    [Fact]
    public async Task ASessionWithNoFocusTime_HasFocusNull()
    {
        var h = New();
        await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));

        var listed = Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default));

        Assert.Null(Assert.Single(listed.Sessions).Focus);
    }

    [Fact]
    public async Task AStretchInsideTheSession_CountsInFull_AndNamesTheTodo()
    {
        var scope = new RequestScope();
        var h = New(scope: scope);
        var (listId, issueId, key) = await SeedTodoAsync(h.Db);
        await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));
        await AddTimeAsync(h.Db, issueId, h.Person!.Id, Now.AddMinutes(-90), 600);
        scope.AllowedLists = new HashSet<int> { listId };

        var focus = Assert.Single(Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)).Sessions).Focus;

        Assert.NotNull(focus);
        Assert.Equal(600, focus!.Seconds);
        var todo = Assert.Single(focus.Todos);
        Assert.Equal(600, todo.Seconds);
        Assert.Equal(key, todo.Todo!.Key);
    }

    [Fact]
    public async Task AStretchCrossingTheStart_CountsOnlyThePartInside()
    {
        var h = New();
        var (_, issueId, _) = await SeedTodoAsync(h.Db);
        await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));
        // Starts 20 minutes before the session and runs for 30, so 10 minutes (600s) fall inside it.
        await AddTimeAsync(h.Db, issueId, h.Person!.Id, Now.AddHours(-2).AddMinutes(-20), 30 * 60);

        var focus = Assert.Single(Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)).Sessions).Focus;

        Assert.NotNull(focus);
        Assert.Equal(600, focus!.Seconds);
        Assert.Null(Assert.Single(focus.Todos).Todo);
    }

    [Fact]
    public async Task AStretchCrossingTheEnd_CountsOnlyThePartInside()
    {
        var h = New();
        var (_, issueId, _) = await SeedTodoAsync(h.Db);
        await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));
        // Starts 10 minutes before the session ends and runs for 30, so 10 minutes (600s) fall inside it.
        await AddTimeAsync(h.Db, issueId, h.Person!.Id, Now.AddHours(-1).AddMinutes(-10), 30 * 60);

        var focus = Assert.Single(Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)).Sessions).Focus;

        Assert.NotNull(focus);
        Assert.Equal(600, focus!.Seconds);
    }

    [Fact]
    public async Task ARunningSession_CountsFocusUpToNow()
    {
        var h = New();
        var (_, issueId, _) = await SeedTodoAsync(h.Db);
        await h.Controller.ClockIn(new ClockInRequest(Now.AddMinutes(-30)), default);
        // Runs for 10 minutes starting 5 minutes ago, so it would reach 5 minutes past now were it not clipped there.
        await AddTimeAsync(h.Db, issueId, h.Person!.Id, Now.AddMinutes(-5), 10 * 60);

        var running = (await h.Controller.GetRunning(default)).Value!.Session!;

        Assert.NotNull(running.Focus);
        Assert.Equal(5 * 60, running.Focus!.Seconds);
    }

    [Fact]
    public async Task TwoTodos_AreSummedSeparately_AndOrderedMostTimeFirst()
    {
        var scope = new RequestScope();
        var h = New(scope: scope);
        var (listId, lessId, lessKey) = await SeedTodoAsync(h.Db, number: 1, title: "Sweep the hall");
        var (_, moreId, moreKey) = await SeedTodoAsync(h.Db, listId, number: 2, title: "Mop the floor");
        await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));
        await AddTimeAsync(h.Db, lessId, h.Person!.Id, Now.AddMinutes(-90), 300);
        await AddTimeAsync(h.Db, moreId, h.Person.Id, Now.AddMinutes(-80), 900);
        scope.AllowedLists = new HashSet<int> { listId };

        var focus = Assert.Single(Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)).Sessions).Focus!;

        Assert.Equal(1200, focus.Seconds);
        Assert.Equal([moreKey, lessKey], focus.Todos.Select(t => t.Todo!.Key));
        Assert.Equal([900, 300], focus.Todos.Select(t => t.Seconds));
    }

    [Fact]
    public async Task TimeOnATodoTheCallerCanNoLongerSee_IsAddedUnderTheHiddenRow_AlongsideANamedOne()
    {
        var scope = new RequestScope();
        var h = New(scope: scope);
        var (visibleListId, visibleId, visibleKey) = await SeedTodoAsync(h.Db, "VIS", "Visible");
        var (_, hiddenId, _) = await SeedTodoAsync(h.Db, "HID", "Hidden");
        await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));
        await AddTimeAsync(h.Db, visibleId, h.Person!.Id, Now.AddMinutes(-90), 200);
        await AddTimeAsync(h.Db, hiddenId, h.Person.Id, Now.AddMinutes(-80), 500);
        scope.AllowedLists = new HashSet<int> { visibleListId };

        var focus = Assert.Single(Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)).Sessions).Focus!;

        Assert.Equal(700, focus.Seconds);
        Assert.Equal([500, 200], focus.Todos.Select(t => t.Seconds));
        Assert.Null(focus.Todos[0].Todo);
        Assert.Equal(visibleKey, focus.Todos[1].Todo!.Key);
    }

    [Fact]
    public async Task Focus_AddsNothingToSecondsOrHours()
    {
        var h = New();
        var (_, issueId, _) = await SeedTodoAsync(h.Db);
        var s = await h.AddAsync(Now.AddHours(-2), Now.AddHours(-1));
        await AddTimeAsync(h.Db, issueId, h.Person!.Id, Now.AddMinutes(-90), 3000);

        var session = Assert.Single(Listed(await h.Controller.List("2026-12-01", "2026-12-31", 0, default)).Sessions);

        Assert.Equal((long)(s.EndedAt!.Value - s.StartedAt).TotalSeconds, session.Seconds);
        Assert.Equal(1.00m, session.Hours);
    }

    // ---- Harness ----

    private static EfApiKey NewKey() => new() { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

    private static DbContextOptions<HatchContext> InMemoryOptions() =>
        new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    /// <summary>A list with one todo in it, visible only once the caller's <c>AllowedLists</c> names the list.</summary>
    private static async Task<(int ListId, long IssueId, string Key)> SeedTodoAsync(
        HatchContext db, string listKey = "TODO", string listName = "Todos", int number = 1, string title = "Sweep the hall")
    {
        var list = new EfHatchProject { Key = listKey, Name = listName, Kind = ProjectKinds.List, CreatedAt = Now };
        db.Projects.Add(list);
        await db.SaveChangesAsync();
        var (_, issueId, key) = await SeedTodoAsync(db, list.Id, number, title);
        return (list.Id, issueId, key);
    }

    /// <summary>A second todo in a list already seeded.</summary>
    private static async Task<(int ListId, long IssueId, string Key)> SeedTodoAsync(
        HatchContext db, int listId, int number, string title)
    {
        var listKey = (await db.Projects.IgnoreQueryFilters().AsNoTracking().FirstAsync(p => p.Id == listId)).Key;
        var issue = new EfHatchIssue
        {
            ProjectId = listId, Number = number, Type = EfHatchIssue.Todo, Title = title, StatusId = 1, Rank = 1000,
            CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();
        return (listId, issue.Id, IssueKey.Format(listKey, number));
    }

    private static async Task AddTimeAsync(HatchContext db, long issueId, Guid personId, DateTimeOffset start, long countedSeconds)
    {
        db.TodoTimes.Add(new EfHatchTodoTime
        {
            IssueId = issueId, PersonId = personId, StartedAt = start, RanSeconds = countedSeconds, CountedSeconds = countedSeconds,
            ChangeId = Guid.NewGuid(), ReceivedAt = start,
        });
        await db.SaveChangesAsync();
    }

    private static WorkSessionDto Answered(ActionResult<WorkSessionAnswerDto> result) =>
        (result.Value ?? throw new InvalidOperationException(
            $"expected an answer, got {result.Result?.GetType().Name ?? "nothing"}: {(result.Result as ObjectResult)?.Value}")).Session;

    private static AddWorkSessionRequest Add(
        Guid? id, DateTimeOffset? start, DateTimeOffset? end, string? purpose = null, params AddWorkSessionNote[] notes) =>
        new(id, start, end, purpose, notes, 0);

    private static AddWorkSessionRequest Add(
        Guid? id, DateTimeOffset? start, DateTimeOffset? end, int offsetMinutes) =>
        new(id, start, end, null, null, offsetMinutes);

    /// <summary>The session of an answer that was a 201, the first write.</summary>
    private static WorkSessionDto Created(ActionResult<WorkSessionAnswerDto> result)
    {
        var made = result.Result as ObjectResult
            ?? throw new InvalidOperationException($"expected a 201, got {result.Value?.GetType().Name ?? "nothing"}");
        Assert.Equal(StatusCodes.Status201Created, made.StatusCode);
        return Assert.IsType<WorkSessionAnswerDto>(made.Value).Session;
    }

    /// <summary>A patch body the way the compiler no longer lets a record say it: an end is named only when it is not null.</summary>
    private static WorkSessionPatchRequest Req(DateTimeOffset? start, DateTimeOffset? end, string? purpose = null) =>
        end is null
            ? new WorkSessionPatchRequest { StartedAt = start, Purpose = purpose }
            : new WorkSessionPatchRequest { StartedAt = start, EndedAt = end, Purpose = purpose };

    private static WorkSessionPatchRequest Body(string json) =>
        JsonSerializer.Deserialize<WorkSessionPatchRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static ObjectResult Refused(ActionResult result) =>
        result as ObjectResult ?? throw new InvalidOperationException($"expected a refusal, got {result.GetType().Name}");

    private static WorkSessionEntryDto Noted(ActionResult<WorkSessionEntryAnswerDto> result) =>
        (result.Value ?? throw new InvalidOperationException(
            $"expected an answer, got {result.Result?.GetType().Name ?? "nothing"}: {(result.Result as ObjectResult)?.Value}")).Entry;

    private static void AssertSession(Guid id, DateTimeOffset start, DateTimeOffset? end, WorkSessionDto actual)
    {
        Assert.Equal(id, actual.Id);
        Assert.Equal(start, actual.StartedAt);
        Assert.Equal(end, actual.EndedAt);
    }

    private static WorkSessionsDto Listed(ActionResult<WorkSessionsDto> result) =>
        result.Value ?? throw new InvalidOperationException($"expected the sessions, got {result.Result?.GetType().Name ?? "nothing"}");

    private static ObjectResult Refused<T>(ActionResult<T> result) =>
        result.Result as ObjectResult ?? throw new InvalidOperationException($"expected a refusal, got {result.Value?.GetType().Name ?? "nothing"}");

    private static async Task<string> PrepareAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        return await HatchDatabase.PrepareAsync();
    }

    private static HatchContext OpenPostgres(string connection, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).AddInterceptors(interceptors).Options);

    private static MeWorkSessionsController ControllerFor(HatchContext db, EfPerson person) =>
        new(db, new MeScopeTests.StubCaller(null, person, null),
            new StubActorDirectory { Principal = new Actor(ActorKind.Person, person.Id, person.Name) },
            new FakeTimeProvider(Now));

    /// <summary>Writes a running session for somebody else's request, once, just before it saves its own.</summary>
    private sealed class Rival(string connection, Guid personId, Guid id) : SaveChangesInterceptor
    {
        private int done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref done, 1) == 0)
            {
                await using var other = OpenPostgres(connection);
                other.WorkSessions.Add(new EfHatchWorkSession { Id = id, PersonId = personId, StartedAt = Now.AddMinutes(-5) });
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>Writes a note with the same id for somebody else's request, once, just before it saves its own.</summary>
    private sealed class NoteRival(string connection, Guid sessionId, Guid id) : SaveChangesInterceptor
    {
        private int done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref done, 1) == 0)
            {
                await using var other = OpenPostgres(connection);
                other.WorkSessionEntries.Add(new EfHatchWorkSessionEntry
                {
                    Id = id, WorkSessionId = sessionId, Kind = "note", At = Now.AddMinutes(-5), Text = "rival",
                });
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }

    private static Harness New(EfApiKey? key = null, Actor? local = null, bool nobody = false, bool program = false, RequestScope? scope = null)
    {
        var db = scope is null ? MeScopeTests.NewContext() : new HatchContext(InMemoryOptions(), scope);
        var time = new FakeTimeProvider(Now);

        var person = key is null && local is null && !nobody && !program
            ? new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now }
            : null;

        var actors = new StubActorDirectory
        {
            Principal = nobody ? null
                : person is not null ? new Actor(ActorKind.Person, person.Id, person.Name)
                : local ?? new Actor(ActorKind.Person, Guid.NewGuid(), "Ada"),
        };

        ICallerIdentity caller = program
            ? new StubCallerIdentity { Local = new Actor(ActorKind.Key, Guid.NewGuid(), "Riker-MBP") }
            : new MeScopeTests.StubCaller(local, person, key);

        return new Harness(db, time, person, actors.Principal, new MeWorkSessionsController(db, caller, actors, time));
    }

    private sealed class Harness(HatchContext db, FakeTimeProvider time, EfPerson? person, Actor? principal, MeWorkSessionsController controller)
    {
        public HatchContext Db { get; } = db;
        public FakeTimeProvider Time { get; } = time;
        public EfPerson? Person { get; } = person;
        public MeWorkSessionsController Controller { get; } = controller;

        /// <summary>An entry already in the table.</summary>
        public async Task<EfHatchWorkSessionEntry> AddEntryAsync(Guid sessionId, DateTimeOffset at, string text, string kind = "note")
        {
            var row = new EfHatchWorkSessionEntry { Id = Guid.NewGuid(), WorkSessionId = sessionId, Kind = kind, At = at, Text = text };
            Db.WorkSessionEntries.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        /// <summary>A session already in the table, the caller's unless <paramref name="of"/> says whose.</summary>
        public async Task<EfHatchWorkSession> AddAsync(DateTimeOffset start, DateTimeOffset? end, Guid? of = null)
        {
            var row = new EfHatchWorkSession { Id = Guid.NewGuid(), PersonId = of ?? Person?.Id ?? principal!.Id, StartedAt = start, EndedAt = end };
            Db.WorkSessions.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }
    }
}
