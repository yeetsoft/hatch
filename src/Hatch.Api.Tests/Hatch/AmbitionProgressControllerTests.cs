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
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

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
    public async Task AnOffsetWithinADay_IsAccepted_AndChangesNothing_WhereScopeDidNotChange(int offsetMinutes)
    {
        var h = await NewAsync();
        await h.FileAmbitionAsync("an ambition");

        var plain = Assert.Single(await h.ProgressAsync());
        var offset = Assert.Single(Assert.IsType<AmbitionProgressDto[]>((await h.Ambitions.GetProgress(null, null, null, null, offsetMinutes, default)).Value));

        // A record compares its lists by reference, so the lists are compared apart.
        Assert.Empty(plain.Because);
        Assert.Empty(offset.Because);
        Assert.Equal(JsonSerializer.Serialize(plain.Period), JsonSerializer.Serialize(offset.Period));
        Assert.Equal(plain with { Because = offset.Because, Period = offset.Period }, offset);
    }

    [Fact]
    public async Task AnOffset_DecidesTheDayABecauseEntryIsDated_AndNothingElse()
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
        Assert.Equal(JsonSerializer.Serialize(plain.Period), JsonSerializer.Serialize(east.Period));
        Assert.Equal(plain with { Because = east.Because, Period = east.Period }, east);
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

    // ---- The harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AmbitionsController Ambitions { get; init; }
        public required IssueCapabilitiesController Capabilities { get; init; }
        public required int ProjectId { get; init; }
        public required int Other { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }

        private int next = 1;

        public async Task<EfHatchIssue> FileAsync(string type, string title, int statusId, int? project = null, int rank = 1, DateTimeOffset? startedAt = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = project ?? ProjectId, Number = next++, Type = type, Title = title, Description = "",
                StatusId = statusId, Rank = rank, StartedAt = startedAt, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public Task<EfHatchIssue> FileAmbitionAsync(string title, int? statusId = null, int? project = null, int rank = 1, DateTimeOffset? startedAt = null) =>
            FileAsync("ambition", title, statusId ?? Todo, project, rank, startedAt);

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
            List<int>? projectIds = null, string? key = null, string? from = null, string? to = null) =>
            (await Ambitions.GetProgress(projectIds, key, from, to, 0, default)).Value
                ?? throw new InvalidOperationException("the read was refused");

        public async Task<AmbitionRowDto[]> AmbitionsAsync() =>
            (await Ambitions.GetAmbitions(null, null, default)).Value ?? throw new InvalidOperationException("the read was refused");
    }

    private static async Task<Harness> NewAsync()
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
        };
    }
}
