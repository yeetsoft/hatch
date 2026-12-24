using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The note on a human work ticket: what the route writes and refuses, what the trail says, that a key may
/// write it, and that a key which may still cannot set or lift a person's <c>human</c>. The filing's own
/// cases are here too, since the note is born in the same save as the ticket.
/// </summary>
public class IssueHumanNoteControllerTests
{
    // ---- Setting ----

    [Fact]
    public async Task ATicket_HasNoNoteUntilSomebodyWritesOne()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.Null(issue.HumanNote);
        Assert.Null((await h.ReadAsync(issue.Key)).HumanNote);
    }

    [Fact]
    public async Task ANote_IsSetWhole_AndReadBack()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, "Letters"));

        Assert.Equal(new HumanNoteDto("Write the letter.", 20, "Letters"), set.HumanNote);
        Assert.Equal(new HumanNoteDto("Write the letter.", 20, "Letters"), (await h.ReadAsync(issue.Key)).HumanNote);
        var row = await h.RowAsync(issue.Key);
        Assert.Equal(("Write the letter.", 20, "Letters"), (row.HumanNoteDo, row.HumanNoteMinutes, row.HumanNoteWith));
    }

    [Fact]
    public async Task EachPart_IsTrimmed_WithNewlinesAndRunsOfSpaceMadeOneSpace()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var set = await h.SetAsync(issue.Key, new HumanNoteDto("  Write\nthe   letter.\r\n  Post it. ", null, " Letters\tfor  leave "));

        Assert.Equal(new HumanNoteDto("Write the letter. Post it.", null, "Letters for leave"), set.HumanNote);
    }

    [Fact]
    public async Task APart_MayBeLeftOut()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        Assert.Equal(new HumanNoteDto(null, 15, null), (await h.SetAsync(issue.Key, new HumanNoteDto(null, 15, null))).HumanNote);
        Assert.Equal(new HumanNoteDto("Ring them.", null, null), (await h.SetAsync(issue.Key, new HumanNoteDto("Ring them.", null, "   "))).HumanNote);
    }

    [Fact]
    public async Task ANote_ReplacesTheWholeNote_SoAPartLeftOutIsGone()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, "Letters"));

        var set = await h.SetAsync(issue.Key, new HumanNoteDto(null, 5, null));

        Assert.Equal(new HumanNoteDto(null, 5, null), set.HumanNote);
    }

    [Fact]
    public async Task AllThreePartsBlank_ClearsTheNote()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, "Letters"));

        var cleared = await h.SetAsync(issue.Key, new HumanNoteDto("  ", null, "\n"));

        Assert.Null(cleared.HumanNote);
        var row = await h.RowAsync(issue.Key);
        Assert.Null(row.HumanNoteDo);
        Assert.Null(row.HumanNoteMinutes);
        Assert.Null(row.HumanNoteWith);
    }

    [Fact]
    public async Task AnyTicket_AcceptsANote_HumanWorkOrNot()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        Assert.Equal(HumanWorkValues.Agent, issue.HumanWork);

        var set = await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", null, null));

        Assert.Equal("Write the letter.", set.HumanNote!.Do);
        Assert.Equal(HumanWorkValues.Agent, set.HumanWork);
    }

    [Fact]
    public async Task ANote_ChangesNothingAboutWhoWorksTheTicket()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest(HumanWorkValues.Human), default);

        var set = await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", null, null));
        var cleared = await h.SetAsync(issue.Key, new HumanNoteDto(null, null, null));

        Assert.Equal(HumanWorkValues.Human, set.HumanWork);
        Assert.Equal(HumanWorkValues.Human, cleared.HumanWork);
    }

    [Fact]
    public async Task AnIssueThatIsNotThere_IsNotFound()
    {
        var h = await NewAsync();

        Assert.IsType<NotFoundResult>((await h.Note.PutIssueHumanNote("AER-404", new HumanNoteDto("x", null, null), default)).Result);
    }

    // ---- The limits ----

    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public async Task WhatToDo_IsAtMostThreeHundredCharacters(int length, bool accepted)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.Note.PutIssueHumanNote(issue.Key, new HumanNoteDto(new string('a', length), null, null), default);

        if (accepted) Assert.Equal(length, Value(result).HumanNote!.Do!.Length);
        else AssertRefused(result, "what to do is at most 300 characters");
        if (!accepted) Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task DoneWith_IsAtMostSixtyCharacters(int length, bool accepted)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.Note.PutIssueHumanNote(issue.Key, new HumanNoteDto(null, null, new string('a', length)), default);

        if (accepted) Assert.Equal(length, Value(result).HumanNote!.With!.Length);
        else AssertRefused(result, "what it is done with is at most 60 characters");
        if (!accepted) Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(480, true)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    [InlineData(481, false)]
    public async Task Minutes_AreAWholeNumberFromOneToFourHundredAndEighty(int minutes, bool accepted)
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        var result = await h.Note.PutIssueHumanNote(issue.Key, new HumanNoteDto(null, minutes, null), default);

        if (accepted) Assert.Equal(minutes, Value(result).HumanNote!.Minutes);
        else AssertRefused(result, "minutes is a whole number from 1 to 480");
        if (!accepted) Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task ARefusedNote_LeavesTheOneThereUntouched()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, null));

        await h.Note.PutIssueHumanNote(issue.Key, new HumanNoteDto("Other.", 9999, null), default);

        Assert.Equal(new HumanNoteDto("Write the letter.", 20, null), (await h.ReadAsync(issue.Key)).HumanNote);
    }

    // ---- The trail ----

    [Fact]
    public async Task ANoteSet_ChangedAndCleared_WritesOneEventEach_NamingBothSides()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, "Letters"));
        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 25, "Letters"));
        await h.SetAsync(issue.Key, new HumanNoteDto(null, null, null));

        var events = await h.EventsAsync(issue.Key);
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal("Nathan", e.Actor));

        var (from0, to0) = Sides(events[0]);
        Assert.Equal(JsonValueKind.Null, from0.ValueKind);
        Assert.Equal("Write the letter.", to0.GetProperty("do").GetString());
        Assert.Equal(20, to0.GetProperty("minutes").GetInt32());
        Assert.Equal("Letters", to0.GetProperty("with").GetString());

        var (from1, to1) = Sides(events[1]);
        Assert.Equal(20, from1.GetProperty("minutes").GetInt32());
        Assert.Equal(25, to1.GetProperty("minutes").GetInt32());

        var (from2, to2) = Sides(events[2]);
        Assert.Equal(25, from2.GetProperty("minutes").GetInt32());
        Assert.Equal(JsonValueKind.Null, to2.ValueKind);
    }

    [Fact]
    public async Task SettingTheNoteItAlreadyHolds_WritesNothing_AndDoesNotMoveUpdatedAt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, "Letters"));

        var was = (await h.RowAsync(issue.Key)).UpdatedAt;
        h.Time.Advance(TimeSpan.FromHours(1));
        // The same note, said with other whitespace: it cleans to the same thing.
        await h.SetAsync(issue.Key, new HumanNoteDto(" Write  the letter. ", 20, "Letters"));

        Assert.Single(await h.EventsAsync(issue.Key));
        Assert.Equal(was, (await h.RowAsync(issue.Key)).UpdatedAt);
    }

    [Fact]
    public async Task ClearingNothing_WritesNothing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();

        await h.SetAsync(issue.Key, new HumanNoteDto(null, null, null));

        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    // ---- A key ----

    [Fact]
    public async Task AKey_MayWriteTheNote_WithNoClaim_AndItsNameIsTheActor()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        h.AsKey();

        var set = await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, "Letters"));

        Assert.Equal("Write the letter.", set.HumanNote!.Do);
        Assert.Equal("a-runner", Assert.Single(await h.EventsAsync(issue.Key)).Actor);
    }

    [Fact]
    public async Task AKeyThatMayWriteANote_StillCannotSetOrLiftAPersonsHuman()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest(HumanWorkValues.Human), default);
        h.AsKey();

        await h.SetAsync(issue.Key, new HumanNoteDto("Write the letter.", 20, null));

        foreach (var name in new[] { HumanWorkValues.Agent, HumanWorkValues.Inherit, HumanWorkValues.Human })
        {
            var refused = await h.HumanWork.PutIssueHumanWork(issue.Key, new HumanWorkRequest(name), default);
            Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(refused.Result).StatusCode);
        }

        Assert.Equal(HumanWorkValues.Human, (await h.ReadAsync(issue.Key)).HumanWork);
    }

    // ---- Filing ----

    [Fact]
    public async Task ATicket_CanBeFiledWithItsNote_AndWritesNoNoteEvent()
    {
        var h = await NewAsync();

        var issue = await h.FileAsync(note: new HumanNoteDto(" Write\nthe letter. ", 20, "Letters"));

        Assert.Equal(new HumanNoteDto("Write the letter.", 20, "Letters"), issue.HumanNote);
        Assert.Equal(new HumanNoteDto("Write the letter.", 20, "Letters"), (await h.ReadAsync(issue.Key)).HumanNote);
        Assert.Empty(await h.EventsAsync(issue.Key));
    }

    [Fact]
    public async Task ATicketFiledWithABlankNote_HasNone()
    {
        var h = await NewAsync();

        var issue = await h.FileAsync(note: new HumanNoteDto("  ", null, ""));

        Assert.Null(issue.HumanNote);
    }

    [Fact]
    public async Task ANoteOutOfLimitsAtFiling_Is400_AndNothingIsFiled()
    {
        var h = await NewAsync();

        var result = await h.Issues.CreateIssue(Filing(h.ProjectId, new HumanNoteDto(new string('a', 301), null, null)), default);

        Assert.Equal("what to do is at most 300 characters", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Empty(h.Db.Issues);

        var minutes = await h.Issues.CreateIssue(Filing(h.ProjectId, new HumanNoteDto(null, 481, null)), default);
        Assert.IsType<BadRequestObjectResult>(minutes.Result);
        Assert.Empty(h.Db.Issues);
    }

    [Fact]
    public async Task AKey_MayFileATicketWithANote()
    {
        var h = await NewAsync();
        h.AsKey();

        var issue = await h.FileAsync(note: new HumanNoteDto("Write the letter.", null, null));

        Assert.Equal("Write the letter.", issue.HumanNote!.Do);
        Assert.Equal(HumanWorkValues.Agent, issue.HumanWork);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private static IssueCreateRequest Filing(int projectId, HumanNoteDto? note) =>
        new(projectId, "task", "a thing", null, null, null, null, HumanNote: note);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required IssueHumanNoteController Note { get; init; }
        public required IssueHumanWorkController HumanWork { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueThreadController Thread { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }

        public async Task<IssueDto> FileAsync(HumanNoteDto? note = null) =>
            Created(await Issues.CreateIssue(Filing(ProjectId, note), default));

        public async Task<IssueDto> SetAsync(string key, HumanNoteDto note) =>
            Value(await Note.PutIssueHumanNote(key, note, default));

        public async Task<IssueDto> ReadAsync(string key) => Value(await Issues.GetIssue(key, default));

        /// <summary>The caller becomes a key named <c>a-runner</c>, as a program is.</summary>
        public void AsKey()
        {
            Caller.Person = null;
            Caller.Key = new EfApiKey { Name = "a-runner", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        }

        public async Task<EfHatchIssue> RowAsync(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.AsNoTracking().WithKey(projectKey, number).FirstAsync();
        }

        /// <summary>The note's own events, oldest first.</summary>
        public async Task<IReadOnlyList<IssueEventDto>> EventsAsync(string key) =>
            Value(await Thread.GetEvents(key, default))
                .Where(e => e.Kind == EfHatchIssueEvent.HumanNoteChanged)
                .Reverse()
                .ToList();
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        db.Add(new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Caller = caller,
            Note = new IssueHumanNoteController(db, actors, TestClaims.With(), caller, time),
            HumanWork = new IssueHumanWorkController(db, actors, TestClaims.With(), caller, time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Thread = new IssueThreadController(db, caller, time),
            Time = time,
            ProjectId = project.Id,
        };
    }

    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    /// <summary>The two sides a <c>human_note_changed</c> event carries, as JSON.</summary>
    private static (JsonElement From, JsonElement To) Sides(IssueEventDto e)
    {
        var payload = e.Payload!.Value;
        return (payload.GetProperty("from"), payload.GetProperty("to"));
    }

    private static void AssertRefused(ActionResult<IssueDto> result, string sentence) =>
        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
