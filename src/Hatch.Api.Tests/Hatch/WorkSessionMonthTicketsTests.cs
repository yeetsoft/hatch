using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/me/work-sessions/tickets</c> (HA-3288) answers every board ticket a month's sessions named,
/// once each, with the days it was named and a count of those the caller may not see.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class WorkSessionMonthTicketsTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;
    private const string November = "2026-11";

    private static DateTimeOffset At(int month, int day, int hour = 12) => new(2026, month, day, hour, 0, 0, TimeSpan.Zero);

    private static async Task<Guid> SessionAsync(
        TodoWorld w, Actor person, DateTimeOffset startedAt, string? purpose = null, bool running = false)
    {
        await using var db = new HatchContext(w.Options);
        var id = Guid.NewGuid();
        db.WorkSessions.Add(new EfHatchWorkSession
        {
            Id = id, PersonId = person.Id, StartedAt = startedAt, EndedAt = running ? null : startedAt.AddHours(1), Purpose = purpose,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<Guid> NoteAsync(TodoWorld w, Guid sessionId, string text, DateTimeOffset at)
    {
        await using var db = new HatchContext(w.Options);
        var id = Guid.NewGuid();
        db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry
        {
            Id = id, WorkSessionId = sessionId, Kind = WorkSessionEntryKind.Note, At = at, Text = text,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static MeWorkSessionsController Sessions(TodoSession s, Actor person) =>
        new(s.Db, new MeScopeTests.StubCaller(null, new EfPerson { Id = person.Id, Name = person.Name, CreatedAt = Now, UpdatedAt = Now }, null), s.Actors, s.Time);

    private static async Task<WorkSessionMonthTicketsDto> ReadAsync(TodoSession s, Actor person, string month = November, int offsetMinutes = 0)
    {
        var result = await Sessions(s, person).MonthTickets(month, offsetMinutes, default);
        return result.Value ?? throw new InvalidOperationException(
            $"expected the tickets, got {result.Result?.GetType().Name}: {(result.Result as ObjectResult)?.Value}");
    }

    private static async Task<string> RefusedAsync(TodoSession s, Actor person, string? month, int offsetMinutes = 0)
    {
        var refused = Assert.IsType<BadRequestObjectResult>((await Sessions(s, person).MonthTickets(month, offsetMinutes, default)).Result);
        return Assert.IsType<string>(refused.Value);
    }

    private static async Task<IssueDto> TicketAsync(TodoWorld w, TodoSession s, string title, EfHatchStatus? column = null)
    {
        var ticket = Assert.IsType<IssueDto>(Assert.IsType<CreatedAtActionResult>(
            (await s.Issues.CreateIssue(new IssueCreateRequest(w.Board.Id, "task", title, null, null, null, null), default)).Result).Value);
        if (column is not null) await w.EditRowAsync(ticket.Key, row => row.StatusId = column.Id);
        return ticket;
    }

    private static async Task<string> AddHiddenTicketAsync(TodoWorld w, int number, string title, EfHatchStatus column)
    {
        await using var db = new HatchContext(w.Options);
        var board = await db.Projects.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Key == "SEC");
        if (board is null)
        {
            board = new EfHatchProject { Key = "SEC", Name = "Secret", CreatedAt = Now, NextIssueNumber = 1 };
            db.Projects.Add(board);
            await db.SaveChangesAsync();
        }

        db.Issues.Add(new EfHatchIssue
        {
            ProjectId = board.Id, Number = number, Type = "task", Title = title, StatusId = column.Id, Rank = 1000 * number,
            CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
        });
        await db.SaveChangesAsync();
        return IssueKey.Format("SEC", number);
    }

    private static VisibleProjects OnlyTheBoard(TodoWorld w) => new(false, new HashSet<int> { w.Board.Id });

    [Fact]
    public async Task TwoSessionsNamingOneTicket_OnTwoDays_AreOneEntry_WithTwoDaysAscending()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Shared");
        // Saved newest first, so the order of the days is the answer's, not the table's.
        await SessionAsync(w, w.Mary, At(11, 20), purpose: ticket.Key);
        var older = await SessionAsync(w, w.Mary, At(11, 3));
        await NoteAsync(w, older, $"on {ticket.Key}", At(11, 3));

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal(November, read.Month);
        var only = Assert.Single(read.Tickets);
        Assert.Equal((ticket.Key, "Shared", "task"), (only.Key, only.Title, only.Type));
        Assert.Equal(["2026-11-03", "2026-11-20"], only.Days);
        Assert.Equal(0, read.Hidden);
    }

    [Fact]
    public async Task TicketsComeInTheOrderFirstNamed_OlderSessionFirst_WhateverOrderTheRowsWereSaved()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var a = await TicketAsync(w, mary, "A");
        var b = await TicketAsync(w, mary, "B");
        var c = await TicketAsync(w, mary, "C");
        await SessionAsync(w, w.Mary, At(11, 15), purpose: $"{c.Key} then {a.Key}");
        var older = await SessionAsync(w, w.Mary, At(11, 2), purpose: b.Key);
        await NoteAsync(w, older, $"also {a.Key}", At(11, 2));

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal([b.Key, a.Key, c.Key], read.Tickets.Select(t => t.Key).ToList());
        Assert.Equal(["2026-11-02", "2026-11-15"], read.Tickets[1].Days);
    }

    [Fact]
    public async Task ARunningSessionsTickets_AreIncluded()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Running");
        await SessionAsync(w, w.Mary, At(11, 28), purpose: ticket.Key, running: true);

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal([ticket.Key], read.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task TheWindowIsTheMonth_FirstInstantIn_NextMonthsFirstInstantOut_AndTheMonthBeforeOut()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = await TicketAsync(w, mary, "Before");
        var first = await TicketAsync(w, mary, "First instant");
        var last = await TicketAsync(w, mary, "Last instant");
        var after = await TicketAsync(w, mary, "After");
        await SessionAsync(w, w.Mary, At(10, 31, 23), purpose: before.Key);
        await SessionAsync(w, w.Mary, At(11, 1, 0), purpose: first.Key);
        await SessionAsync(w, w.Mary, At(11, 30, 23), purpose: last.Key);
        await SessionAsync(w, w.Mary, At(12, 1, 0), purpose: after.Key);

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal([first.Key, last.Key], read.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task WithAnOffset_TheMonthAndTheDayFollowThePersonsClock()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var before = await TicketAsync(w, mary, "Late October there");
        var first = await TicketAsync(w, mary, "First instant there");
        var last = await TicketAsync(w, mary, "Late November there");
        var after = await TicketAsync(w, mary, "First instant of December there");
        // Five hours east: November there begins at 2026-10-31T19:00Z and ends at 2026-11-30T19:00Z.
        await SessionAsync(w, w.Mary, At(10, 31, 18), purpose: before.Key);
        await SessionAsync(w, w.Mary, At(10, 31, 19), purpose: first.Key);
        await SessionAsync(w, w.Mary, At(11, 30, 18), purpose: last.Key);
        await SessionAsync(w, w.Mary, At(11, 30, 19), purpose: after.Key);

        var read = await ReadAsync(mary, w.Mary, offsetMinutes: 300);

        Assert.Equal([first.Key, last.Key], read.Tickets.Select(t => t.Key).ToList());
        Assert.Equal(["2026-11-01"], read.Tickets[0].Days);
        Assert.Equal(["2026-11-30"], read.Tickets[1].Days);
    }

    [Fact]
    public async Task ADayIsTheDayTheSessionStarted_NotTheTimeOfTheNote()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Overnight");
        var session = await SessionAsync(w, w.Mary, At(11, 10, 23));
        await NoteAsync(w, session, $"late on {ticket.Key}", At(11, 11, 0).AddMinutes(30));

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal(["2026-11-10"], Assert.Single(read.Tickets).Days);
    }

    [Fact]
    public async Task AHiddenTicketNamedInTwoSessions_IsCountedOnce_AndNeverNamed()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var visible = await TicketAsync(w, mary, "Visible");
        var hiddenKey = await AddHiddenTicketAsync(w, 1, "Secret title", w.Doing);
        await SessionAsync(w, w.Mary, At(11, 4), purpose: $"{visible.Key} {hiddenKey}");
        await SessionAsync(w, w.Mary, At(11, 5), purpose: hiddenKey);
        mary.Scope.Current = OnlyTheBoard(w);

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal(1, read.Hidden);
        Assert.Equal([visible.Key], read.Tickets.Select(t => t.Key).ToList());
        Assert.DoesNotContain(read.Tickets, t => t.Key.Contains("SEC") || t.Title.Contains("Secret"));
    }

    [Fact]
    public async Task AnUnknownKey_ATodosKey_AndMistypedKeys_AddNothing()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default)).Result).Value);
        await SessionAsync(w, w.Mary, At(11, 6), purpose: $"ZZZZZZ-1 {todo.Key} HA-012 XHA-12 HA-12x");

        var read = await ReadAsync(mary, w.Mary);

        Assert.Empty(read.Tickets);
        Assert.Equal(0, read.Hidden);
    }

    [Fact]
    public async Task AnotherPersonsSession_IsNeverRead()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Joe's");
        await SessionAsync(w, w.Joe, At(11, 6), purpose: ticket.Key);

        var read = await ReadAsync(mary, w.Mary);

        Assert.Empty(read.Tickets);
        Assert.Equal(0, read.Hidden);
    }

    [Fact]
    public async Task ATicketInADoneColumn_IsLanded_AndOneInAWorkingColumn_IsNot()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var done = await TicketAsync(w, mary, "Done one", w.Done);
        var working = await TicketAsync(w, mary, "Working one", w.Doing);
        await SessionAsync(w, w.Mary, At(11, 7), purpose: $"{done.Key} {working.Key}");

        var read = await ReadAsync(mary, w.Mary);

        Assert.True(read.Tickets.Single(t => t.Key == done.Key).Landed);
        var open = read.Tickets.Single(t => t.Key == working.Key);
        Assert.False(open.Landed);
        Assert.Equal(w.Doing.Name, open.Column);
    }

    [Fact]
    public async Task AMonthWithNoTicket_AnswersAnEmptyList_AndNoneHidden()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        await SessionAsync(w, w.Mary, At(11, 8), purpose: "nothing named");

        var read = await ReadAsync(mary, w.Mary);

        Assert.Equal(November, read.Month);
        Assert.Empty(read.Tickets);
        Assert.Equal(0, read.Hidden);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-1")]
    [InlineData("2026-11-01")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData(" 2026-11")]
    public async Task ABadMonth_IsRefusedWithASentence(string? month)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        Assert.False(string.IsNullOrWhiteSpace(await RefusedAsync(mary, w.Mary, month)));
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_IsRefusedWithASentence(int offsetMinutes)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);

        Assert.Equal(AmbitionReads.OffsetRefusal(offsetMinutes), await RefusedAsync(mary, w.Mary, November, offsetMinutes));
    }

    [Fact]
    public async Task ARead_StoresNothing()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Read only");
        await SessionAsync(w, w.Mary, At(11, 9), purpose: ticket.Key);
        var before = await mary.Db.WorkSessions.CountAsync();

        await ReadAsync(mary, w.Mary);

        Assert.Equal(before, await mary.Db.WorkSessions.CountAsync());
    }
}
