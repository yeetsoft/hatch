using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Every route that answers a work session carries the board tickets its purpose or its notes
/// name (HA-3285). The keys are found by <see cref="WorkSessions.KeysIn"/>; the tickets, by
/// <see cref="WorkSessions.TicketsOfAsync"/>.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class WorkSessionTicketsTests
{
    private static readonly DateTimeOffset Now = TodoTestClock.Now;

    private static async Task<Guid> SessionAsync(TodoWorld w, Actor person, string? purpose = null, DateTimeOffset? ended = null)
    {
        await using var db = new HatchContext(w.Options);
        var id = Guid.NewGuid();
        db.WorkSessions.Add(new EfHatchWorkSession
        {
            Id = id, PersonId = person.Id, StartedAt = Now.AddHours(-1), EndedAt = ended, Purpose = purpose,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<Guid> NoteAsync(TodoWorld w, Guid sessionId, string text, DateTimeOffset? at = null)
    {
        await using var db = new HatchContext(w.Options);
        var id = Guid.NewGuid();
        db.WorkSessionEntries.Add(new EfHatchWorkSessionEntry
        {
            Id = id, WorkSessionId = sessionId, Kind = WorkSessionEntryKind.Note, At = at ?? Now, Text = text,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static MeWorkSessionsController Sessions(TodoWorld w, TodoSession s, Actor person) =>
        new(s.Db, new MeScopeTests.StubCaller(null, new EfPerson { Id = person.Id, Name = person.Name, CreatedAt = Now, UpdatedAt = Now }, null), s.Actors, s.Time);

    private static WorkSessionDto Only(ActionResult<WorkSessionsDto> result) => Assert.Single(Assert.IsType<WorkSessionsDto>(result.Value).Sessions);

    private static async Task<WorkSessionDto> ReadAsync(TodoWorld w, TodoSession s, Actor person) =>
        Only(await Sessions(w, s, person).List("2026-12-01", "2026-12-31", 0, default));

    /// <summary>A task on the board, moved to <paramref name="column"/> where one is named.</summary>
    private static async Task<IssueDto> TicketAsync(TodoWorld w, TodoSession s, string title, EfHatchStatus? column = null)
    {
        var ticket = Filed(await s.Issues.CreateIssue(new IssueCreateRequest(w.Board.Id, "task", title, null, null, null, null), default));
        if (column is not null) await w.EditRowAsync(ticket.Key, row => row.StatusId = column.Id);
        return ticket;
    }

    /// <summary>An issue of a second board, which <see cref="OnlyTheBoard"/> leaves out of the caller's scope.</summary>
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

    private static IssueDto Filed(ActionResult<IssueDto> result) =>
        Assert.IsType<IssueDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);

    // ---- Finding keys: KeysIn on its own ----

    [Fact]
    public void KeysIn_FindsAKey_LowerCasedOrAtAPageLinksEnd()
    {
        Assert.Equal(["AER-2"], WorkSessions.KeysIn("see aer-2"));
        Assert.Equal(["AER-2"], WorkSessions.KeysIn("https://hatch.example/issues/aer-2"));
    }

    [Fact]
    public void KeysIn_FindsEachAppearance_InOrder_WithNoDeduplication()
    {
        Assert.Equal(["AER-2", "AER-3", "AER-2"], WorkSessions.KeysIn("AER-2, then AER-3, then AER-2 again"));
    }

    [Fact]
    public void KeysIn_DoesNotMatch_ALeadingZero_OrALetterOrDigitEitherSide()
    {
        Assert.Empty(WorkSessions.KeysIn("HA-012"));
        Assert.Empty(WorkSessions.KeysIn("XHA-12x"));
        Assert.DoesNotContain("HA-12", WorkSessions.KeysIn("XHA-12"));
        Assert.DoesNotContain("HA-12", WorkSessions.KeysIn("HA-12x"));
    }

    [Fact]
    public void KeysIn_OnNullOrEmpty_IsEmpty()
    {
        Assert.Empty(WorkSessions.KeysIn(null));
        Assert.Empty(WorkSessions.KeysIn(""));
    }

    // ---- The tickets a session names ----

    [Fact]
    public async Task AKeyInThePurpose_AndOneInANote_BothRead_OnceEach_InOrderOfFirstAppearance()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = await TicketAsync(w, mary, "First");
        var second = await TicketAsync(w, mary, "Second");
        var session = await SessionAsync(w, w.Mary, purpose: $"about {second.Key}");
        await NoteAsync(w, session, $"touches {first.Key} and {second.Key} again");

        var read = await ReadAsync(w, mary, w.Mary);

        Assert.Equal([second.Key, first.Key], read.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task TheSameKeyInPurposeAndANote_ReadsOnce()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "One ticket");
        var session = await SessionAsync(w, w.Mary, purpose: $"about {ticket.Key}");
        await NoteAsync(w, session, $"still {ticket.Key}");

        var read = await ReadAsync(w, mary, w.Mary);

        Assert.Equal([ticket.Key], read.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task AnUnknownKey_ATodosKey_AndAMistypedKey_AreAllDropped()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var todo = Assert.IsType<IssueDto>(Assert.IsType<CreatedResult>(
            (await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Sweep", null, null, null), default)).Result).Value);
        var session = await SessionAsync(w, w.Mary, purpose: $"ZZZZZZ-1 {todo.Key} HA-012 XHA-12 HA-12x");

        var read = await ReadAsync(w, mary, w.Mary);

        Assert.Empty(read.Tickets);
    }

    [Fact]
    public async Task ATicketInAWorkingColumn_DoesNotRead_AsLanded()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var session = await SessionAsync(w, w.Mary, purpose: w.BoardIssueKey);

        var read = await ReadAsync(w, mary, w.Mary);

        var only = Assert.Single(read.Tickets);
        Assert.False(only.Landed);
    }

    [Fact]
    public async Task ATicketInATerminalColumn_AndInADeferredColumn_BothReadAsLanded()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var done = await TicketAsync(w, mary, "Done one", w.Done);
        var parked = await TicketAsync(w, mary, "Parked one", w.Parked);
        var session = await SessionAsync(w, w.Mary, purpose: $"{done.Key} {parked.Key}");

        var read = await ReadAsync(w, mary, w.Mary);

        Assert.All(read.Tickets, t => Assert.True(t.Landed));
        Assert.Equal(2, read.Tickets.Count);
    }

    [Fact]
    public async Task AHiddenTicket_IsOneEntryWithAnEmptyKey_BesideTheVisibleOnesNamed()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var visible = await TicketAsync(w, mary, "Visible");
        var hiddenKey = await AddHiddenTicketAsync(w, 1, "Secret", w.Doing);
        var session = await SessionAsync(w, w.Mary, purpose: $"{visible.Key} {hiddenKey}");
        mary.Scope.Current = OnlyTheBoard(w);

        var read = await ReadAsync(w, mary, w.Mary);

        Assert.Equal(2, read.Tickets.Count);
        var named = Assert.Single(read.Tickets, t => t.Key == visible.Key);
        Assert.Equal("Visible", named.Title);
        var hidden = Assert.Single(read.Tickets, t => t.Key == "");
        Assert.Equal(("", "", "", false), (hidden.Title, hidden.Type, hidden.Column, hidden.Landed));
    }

    [Fact]
    public async Task ARetitledTicket_ReadsRetitled()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Old title");
        var session = await SessionAsync(w, w.Mary, purpose: ticket.Key);

        await w.EditRowAsync(ticket.Key, row => row.Title = "New title");
        var read = await ReadAsync(w, mary, w.Mary);

        Assert.Equal("New title", Assert.Single(read.Tickets).Title);
    }

    [Fact]
    public async Task ANoteEditedToDropTheKey_DropsTheTicket()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var sessions = Sessions(w, mary, w.Mary);
        var ticket = await TicketAsync(w, mary, "Ticket");
        var session = await SessionAsync(w, w.Mary);
        var note = await NoteAsync(w, session, $"about {ticket.Key}");

        Assert.Single((await ReadAsync(w, mary, w.Mary)).Tickets);

        await sessions.PatchEntry(session, note, new WorkSessionEntryPatchRequest("nothing to see here", null), default);
        var read = await ReadAsync(w, mary, w.Mary);

        Assert.Empty(read.Tickets);
    }

    // ---- Every route carries tickets ----

    [Fact]
    public async Task EveryRouteThatAnswersASession_CarriesItsTickets()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Ticket");
        var session = await SessionAsync(w, w.Mary, purpose: ticket.Key);
        var sessions = Sessions(w, mary, w.Mary);

        var listed = Only(await sessions.List("2026-12-01", "2026-12-31", 0, default));
        var running = Assert.IsType<RunningWorkSessionDto>((await sessions.GetRunning(default)).Value).Session!;
        var one = Assert.IsType<WorkSessionAnswerDto>((await sessions.Get(session, default)).Value).Session;
        var patched = Assert.IsType<WorkSessionAnswerDto>((await sessions.Patch(session, new WorkSessionPatchRequest { Purpose = ticket.Key }, default)).Value).Session;

        foreach (var read in new[] { listed, running, one, patched })
            Assert.Equal([ticket.Key], read.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task ClockingInAndOut_CarryTickets()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var ticket = await TicketAsync(w, mary, "Ticket");
        var sessions = Sessions(w, mary, w.Mary);

        var clockedIn = Assert.IsType<WorkSessionAnswerDto>((await sessions.ClockIn(new ClockInRequest(null), default)).Value).Session;
        Assert.Empty(clockedIn.Tickets);

        await sessions.Patch(clockedIn.Id, new WorkSessionPatchRequest { Purpose = ticket.Key }, default);
        var clockedOut = Assert.IsType<WorkSessionAnswerDto>((await sessions.ClockOut(new ClockOutRequest(null), default)).Value).Session;

        Assert.Equal([ticket.Key], clockedOut.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task AddingAWholeSession_CarriesTickets_FromItsPurposeAndItsNotes()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var purposeTicket = await TicketAsync(w, mary, "In the purpose");
        var noteTicket = await TicketAsync(w, mary, "In a note");
        var sessions = Sessions(w, mary, w.Mary);

        var result = await sessions.Add(new AddWorkSessionRequest(
            Guid.NewGuid(), Now.AddHours(-2), Now.AddHours(-1), purposeTicket.Key,
            [new AddWorkSessionNote($"about {noteTicket.Key}", null)]), default);
        var added = Assert.IsType<WorkSessionAnswerDto>(Assert.IsType<ObjectResult>(result.Result).Value).Session;

        Assert.Equal([purposeTicket.Key, noteTicket.Key], added.Tickets.Select(t => t.Key).ToList());
    }

    [Fact]
    public async Task ATwoSessionList_ReadsEachSessionsOwnTickets()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var first = await TicketAsync(w, mary, "First");
        var second = await TicketAsync(w, mary, "Second");
        await SessionAsync(w, w.Mary, purpose: first.Key, ended: Now.AddDays(-1));
        await SessionAsync(w, w.Mary, purpose: second.Key, ended: Now.AddHours(-2));

        var sessions = Assert.IsType<WorkSessionsDto>((await Sessions(w, mary, w.Mary).List("2026-12-01", "2026-12-31", 0, default)).Value).Sessions;

        Assert.Equal(2, sessions.Count);
        Assert.Equal([second.Key], sessions.Single(s => s.Purpose == second.Key).Tickets.Select(t => t.Key).ToList());
        Assert.Equal([first.Key], sessions.Single(s => s.Purpose == first.Key).Tickets.Select(t => t.Key).ToList());
    }
}
