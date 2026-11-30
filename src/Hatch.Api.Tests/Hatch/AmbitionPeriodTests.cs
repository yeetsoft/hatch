using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What an ambition delivered in a period (HA-2867), read through
/// <c>GET /api/ambitions/progress</c>: the capabilities that came to hold, the epics that
/// shipped and the stories that landed. The period is at or after <c>from</c> and before <c>to</c>.
/// </summary>
public class AmbitionPeriodTests
{
    // The clock starts before the period and is only moved forward.
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset From = new(2026, 11, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);

    // ---- Capabilities ----

    [Fact]
    public async Task NothingLanded_IsThreeEmptyLists()
    {
        var h = await NewAsync();
        await h.FileAsync("ambition", "an ambition", h.Todo);

        var period = Assert.Single(await h.ProgressAsync()).Period;

        Assert.Empty(period.Delivered);
        Assert.Empty(period.Epics);
        Assert.Empty(period.Stories);
    }

    [Fact]
    public async Task ACapabilityThatHeldBeforeThePeriod_IsNotListed_OneThatBeganInsideIs()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var early = await h.AddAsync(ambition, "early");
        var inside = await h.AddAsync(ambition, "inside");

        h.Go(From.AddDays(-2));
        await h.JudgeAsync(ambition, early, EfHatchCapabilityVerdict.Holds);
        h.Go(From.AddDays(3));
        await h.JudgeAsync(ambition, inside, EfHatchCapabilityVerdict.Holds);

        var delivered = Assert.Single(await h.ProgressAsync()).Period.Delivered;

        var one = Assert.Single(delivered);
        Assert.Equal((inside, 2, "inside", new DateOnly(2026, 11, 13)), (one.Id, one.Position, one.Statement, one.Day));
    }

    [Fact]
    public async Task ACapabilityThatHeldBrokeAndHeldAgainInsideThePeriod_IsListedOnce_OnTheDayItHeldAgain()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var capability = await h.AddAsync(ambition, "flaky");

        h.Go(From.AddDays(1));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        h.Go(From.AddDays(2));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.DoesNotHold);
        h.Go(From.AddDays(4));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        var one = Assert.Single(Assert.Single(await h.ProgressAsync()).Period.Delivered);

        Assert.Equal(new DateOnly(2026, 11, 14), one.Day);
    }

    [Fact]
    public async Task ACapabilityThatHeldBeforeBrokeAndHeldAgainInside_IsListed_OnTheSecondHold()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var capability = await h.AddAsync(ambition, "flaky");

        h.Go(From.AddDays(-3));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        h.Go(From.AddDays(-2));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.DoesNotHold);
        h.Go(From.AddDays(5));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        var one = Assert.Single(Assert.Single(await h.ProgressAsync()).Period.Delivered);

        Assert.Equal(new DateOnly(2026, 11, 15), one.Day);
    }

    [Fact]
    public async Task ARunStartingAtFrom_IsIn_AndOneStartingAtTo_IsOut()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var atFrom = await h.AddAsync(ambition, "at from");
        var atTo = await h.AddAsync(ambition, "at to");

        h.Go(From);
        await h.JudgeAsync(ambition, atFrom, EfHatchCapabilityVerdict.Holds);
        h.Go(To);
        await h.JudgeAsync(ambition, atTo, EfHatchCapabilityVerdict.Holds);

        var delivered = Assert.Single(await h.ProgressAsync()).Period.Delivered;

        Assert.Equal([atFrom], delivered.Select(d => d.Id));
    }

    [Fact]
    public async Task ACapabilityThatBeganHoldingAfterTo_IsNotListed()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var capability = await h.AddAsync(ambition, "late");

        h.Go(To.AddDays(1));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        Assert.Empty(Assert.Single(await h.ProgressAsync()).Period.Delivered);
    }

    [Fact]
    public async Task ACapabilityThatStoppedHoldingBeforeTo_IsNotListed()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var capability = await h.AddAsync(ambition, "broken");

        h.Go(From.AddDays(1));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);
        h.Go(From.AddDays(2));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.DoesNotHold);

        Assert.Empty(Assert.Single(await h.ProgressAsync()).Period.Delivered);
    }

    [Theory]
    [InlineData(0, "2026-11-12")]
    [InlineData(60, "2026-11-13")]
    [InlineData(-1440, "2026-11-11")]
    public async Task TheOffset_MovesTheDay(int offsetMinutes, string day)
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var capability = await h.AddAsync(ambition, "late in the evening");

        h.Go(new DateTimeOffset(2026, 11, 12, 23, 30, 0, TimeSpan.Zero));
        await h.JudgeAsync(ambition, capability, EfHatchCapabilityVerdict.Holds);

        var one = Assert.Single(Assert.Single(await h.ProgressAsync(offsetMinutes: offsetMinutes)).Period.Delivered);

        Assert.Equal(DateOnly.Parse(day), one.Day);
    }

    [Fact]
    public async Task ACapabilityRemovedSinceTo_IsNotListed()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var kept = await h.AddAsync(ambition, "kept");
        var gone = await h.AddAsync(ambition, "gone");

        h.Go(From.AddDays(1));
        await h.JudgeAsync(ambition, kept, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(ambition, gone, EfHatchCapabilityVerdict.Holds);
        h.Go(To.AddDays(2));
        await h.RemoveAsync(ambition, gone);

        Assert.Equal([kept], Assert.Single(await h.ProgressAsync()).Period.Delivered.Select(d => d.Id));
    }

    [Fact]
    public async Task Delivered_IsInPositionOrder_AndOnlyTheAmbitionsOwn()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("ambition", "mine", h.Todo);
        var theirs = await h.FileAsync("ambition", "theirs", h.Todo);
        var first = await h.AddAsync(mine, "first");
        var second = await h.AddAsync(mine, "second");
        var other = await h.AddAsync(theirs, "other");

        h.Go(From.AddDays(1));
        await h.JudgeAsync(mine, second, EfHatchCapabilityVerdict.Holds);
        h.Go(From.AddDays(2));
        await h.JudgeAsync(mine, first, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(theirs, other, EfHatchCapabilityVerdict.Holds);

        var rows = await h.ProgressAsync();

        Assert.Equal([first, second], rows.Single(r => r.Key == h.Key(mine)).Period.Delivered.Select(d => d.Id));
        Assert.Equal([other], rows.Single(r => r.Key == h.Key(theirs)).Period.Delivered.Select(d => d.Id));
    }

    // ---- Epics ----

    [Fact]
    public async Task AClosedEpic_ShowsItsNote_WhatItServes_AndWhichOfThoseHold()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var one = await h.AddAsync(ambition, "one");
        var two = await h.AddAsync(ambition, "two");
        var three = await h.AddAsync(ambition, "three");
        var epic = await h.FileAsync("epic", "shipped", h.Done, parent: ambition, closedAt: From.AddDays(2), note: "It ships.");
        await h.ServeAsync(epic, one);
        await h.ServeAsync(epic, two);

        h.Go(From.AddDays(3));
        await h.JudgeAsync(ambition, one, EfHatchCapabilityVerdict.Holds);
        await h.JudgeAsync(ambition, two, EfHatchCapabilityVerdict.DoesNotHold);
        await h.JudgeAsync(ambition, three, EfHatchCapabilityVerdict.Holds);

        var shipped = Assert.Single(Assert.Single(await h.ProgressAsync()).Period.Epics);

        Assert.Equal((h.Key(epic), "shipped", From.AddDays(2), "It ships."), (shipped.Key, shipped.Title, shipped.ClosedAt, shipped.ReleaseNote));
        Assert.Equal([1, 2], shipped.Serves);
        Assert.Equal([1], shipped.ServesHolding);
    }

    [Fact]
    public async Task AVerdictAfterTo_ChangesServesHolding_ButNotDelivered()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var one = await h.AddAsync(ambition, "one");
        var epic = await h.FileAsync("epic", "shipped", h.Done, parent: ambition, closedAt: From.AddDays(2));
        await h.ServeAsync(epic, one);

        var before = Assert.Single(await h.ProgressAsync()).Period;

        h.Go(To.AddDays(1));
        await h.JudgeAsync(ambition, one, EfHatchCapabilityVerdict.Holds);

        var after = Assert.Single(await h.ProgressAsync()).Period;

        Assert.Empty(Assert.Single(before.Epics).ServesHolding);
        Assert.Equal([1], Assert.Single(after.Epics).ServesHolding);
        Assert.Empty(after.Delivered);
    }

    [Fact]
    public async Task AnEpicWithNoNote_CarriesNull_AndServesNothing()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        await h.FileAsync("epic", "quiet", h.Done, parent: ambition, closedAt: From.AddDays(2));

        var shipped = Assert.Single(Assert.Single(await h.ProgressAsync()).Period.Epics);

        Assert.Null(shipped.ReleaseNote);
        Assert.Empty(shipped.Serves);
        Assert.Empty(shipped.ServesHolding);
    }

    [Fact]
    public async Task ALinkToAnotherAmbitionsCapability_IsNotAPosition()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("ambition", "mine", h.Todo);
        var theirs = await h.FileAsync("ambition", "theirs", h.Todo);
        await h.AddAsync(mine, "mine one");
        var other = await h.AddAsync(theirs, "theirs one");
        var epic = await h.FileAsync("epic", "shipped", h.Done, parent: mine, closedAt: From.AddDays(2));
        await h.ServeAsync(epic, other);

        var shipped = Assert.Single(Assert.Single(await h.ProgressAsync(key: h.Key(mine))).Period.Epics);

        Assert.Empty(shipped.Serves);
    }

    [Fact]
    public async Task EpicsOutsideThePeriod_OrNotShipped_OrNotDirectChildren_AreNotListed()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var before = await h.FileAsync("epic", "before", h.Done, parent: ambition, closedAt: From.AddTicks(-1));
        var atFrom = await h.FileAsync("epic", "at from", h.Done, parent: ambition, closedAt: From);
        var atTo = await h.FileAsync("epic", "at to", h.Done, parent: ambition, closedAt: To);
        var open = await h.FileAsync("epic", "open", h.Doing, parent: ambition);
        var deferred = await h.FileAsync("epic", "deferred", h.Dropped, parent: ambition, closedAt: From.AddDays(1));
        var sub = await h.FileAsync("epic", "sub-epic", h.Done, parent: open, closedAt: From.AddDays(1));
        var loose = await h.FileAsync("epic", "no ambition", h.Done, closedAt: From.AddDays(1));

        var epics = Assert.Single(await h.ProgressAsync()).Period.Epics;

        Assert.Equal([h.Key(atFrom)], epics.Select(e => e.Key));
        Assert.DoesNotContain(epics, e => new[] { before, atTo, open, deferred, sub, loose }.Select(h.Key).Contains(e.Key));
    }

    [Fact]
    public async Task Epics_AreNewestFirst_AndATieGoesToTheNewerId()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var older = await h.FileAsync("epic", "older", h.Done, parent: ambition, closedAt: From.AddDays(1));
        var tieFirst = await h.FileAsync("epic", "tie first", h.Done, parent: ambition, closedAt: From.AddDays(3));
        var tieSecond = await h.FileAsync("epic", "tie second", h.Done, parent: ambition, closedAt: From.AddDays(3));
        var newest = await h.FileAsync("epic", "newest", h.Done, parent: ambition, closedAt: From.AddDays(5));

        var epics = Assert.Single(await h.ProgressAsync()).Period.Epics;

        Assert.Equal([h.Key(newest), h.Key(tieSecond), h.Key(tieFirst), h.Key(older)], epics.Select(e => e.Key));
    }

    // ---- Stories ----

    [Fact]
    public async Task Stories_UnderAShippedEpicOrAnOpenEpic_AreListed_OthersAreNot()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var shipped = await h.FileAsync("epic", "shipped", h.Done, parent: ambition, closedAt: From.AddDays(4));
        var open = await h.FileAsync("epic", "open", h.Doing, parent: ambition);
        var earlier = await h.FileAsync("epic", "closed earlier", h.Done, parent: ambition, closedAt: From.AddDays(-5));
        var deferred = await h.FileAsync("epic", "deferred", h.Dropped, parent: ambition, closedAt: From.AddDays(1));
        var afterTo = await h.FileAsync("epic", "closed after", h.Done, parent: ambition, closedAt: To.AddDays(1));

        var underShipped = await h.FileAsync("story", "under shipped", h.Done, parent: shipped, closedAt: From.AddDays(3), note: "Landed.");
        var underOpen = await h.FileAsync("story", "under open", h.Done, parent: open, closedAt: From.AddDays(2));
        await h.FileAsync("story", "under earlier", h.Done, parent: earlier, closedAt: From.AddDays(2));
        await h.FileAsync("story", "under deferred", h.Done, parent: deferred, closedAt: From.AddDays(2));
        await h.FileAsync("story", "under later", h.Done, parent: afterTo, closedAt: From.AddDays(2));
        await h.FileAsync("story", "not closed", h.Doing, parent: open);
        await h.FileAsync("story", "closed before", h.Done, parent: open, closedAt: From.AddDays(-1));
        await h.FileAsync("story", "closed at to", h.Done, parent: open, closedAt: To);
        await h.FileAsync("story", "deferred story", h.Dropped, parent: open, closedAt: From.AddDays(2));
        await h.FileAsync("story", "no epic", h.Done, parent: ambition, closedAt: From.AddDays(2));

        var stories = Assert.Single(await h.ProgressAsync()).Period.Stories;

        Assert.Equal([h.Key(underShipped), h.Key(underOpen)], stories.Select(s => s.Key));
        Assert.Equal(
            [("under shipped", From.AddDays(3), h.Key(shipped), "Landed."), ("under open", From.AddDays(2), h.Key(open), (string?)null)],
            stories.Select(s => (s.Title, s.ClosedAt, s.EpicKey, s.ReleaseNote)));
    }

    [Fact]
    public async Task Stories_AreNewestFirst_AndAStoryOfASubEpicIsNotListed()
    {
        var h = await NewAsync();
        var ambition = await h.FileAsync("ambition", "an ambition", h.Todo);
        var open = await h.FileAsync("epic", "open", h.Doing, parent: ambition);
        var sub = await h.FileAsync("epic", "sub", h.Doing, parent: open);
        var older = await h.FileAsync("story", "older", h.Done, parent: open, closedAt: From.AddDays(1));
        var tieFirst = await h.FileAsync("story", "tie first", h.Done, parent: open, closedAt: From.AddDays(3));
        var tieSecond = await h.FileAsync("story", "tie second", h.Done, parent: open, closedAt: From.AddDays(3));
        var newest = await h.FileAsync("story", "newest", h.Done, parent: open, closedAt: From.AddDays(5));
        await h.FileAsync("story", "in the sub-epic", h.Done, parent: sub, closedAt: From.AddDays(2));

        var stories = Assert.Single(await h.ProgressAsync()).Period.Stories;

        Assert.Equal([h.Key(newest), h.Key(tieSecond), h.Key(tieFirst), h.Key(older)], stories.Select(s => s.Key));
    }

    [Fact]
    public async Task TheEpicsAndStoriesOfOneAmbition_AreNotListedUnderAnother()
    {
        var h = await NewAsync();
        var mine = await h.FileAsync("ambition", "mine", h.Todo);
        var theirs = await h.FileAsync("ambition", "theirs", h.Todo);
        var epic = await h.FileAsync("epic", "mine", h.Done, parent: mine, closedAt: From.AddDays(1));
        var story = await h.FileAsync("story", "mine", h.Done, parent: epic, closedAt: From.AddDays(1));

        var rows = await h.ProgressAsync();

        Assert.Equal([h.Key(story)], rows.Single(r => r.Key == h.Key(mine)).Period.Stories.Select(s => s.Key));
        Assert.Empty(rows.Single(r => r.Key == h.Key(theirs)).Period.Epics);
        Assert.Empty(rows.Single(r => r.Key == h.Key(theirs)).Period.Stories);
    }

    // ---- The harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AmbitionsController Ambitions { get; init; }
        public required IssueCapabilitiesController Capabilities { get; init; }
        public required int ProjectId { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Done { get; init; }
        public required int Dropped { get; init; }

        private int next = 1;

        /// <summary>Moves the clock forward to an instant, which is where the next event is written.</summary>
        public void Go(DateTimeOffset at) => Time.SetUtcNow(at);

        public async Task<EfHatchIssue> FileAsync(
            string type, string title, int statusId, EfHatchIssue? parent = null, DateTimeOffset? closedAt = null, string? note = null)
        {
            var issue = new EfHatchIssue
            {
                ProjectId = ProjectId, Number = next++, Type = type, Title = title, Description = "", ParentId = parent?.Id,
                StatusId = statusId, Rank = 1, ClosedAt = closedAt, ReleaseNote = note,
                CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        public string Key(EfHatchIssue issue) => IssueKey.Format("AER", issue.Number);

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

        public async Task ServeAsync(EfHatchIssue epic, long capability)
        {
            Db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = capability, IssueId = epic.Id, Actor = "operator", At = Start });
            await Db.SaveChangesAsync();
        }

        public async Task<AmbitionProgressDto[]> ProgressAsync(string? key = null, int offsetMinutes = 0) =>
            (await Ambitions.GetProgress(null, key, From.ToString("O"), To.ToString("O"), offsetMinutes, default)).Value
                ?? throw new InvalidOperationException("the read was refused");
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Start };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var dropped = new EfHatchStatus { Name = "dropped", SortOrder = 50, IsDeferred = true };
        db.AddRange(project, todo, doing, done, dropped);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Start);
        var caller = new MeScopeTests.StubCaller(null, null, null);

        return new Harness
        {
            Db = db,
            Time = time,
            Ambitions = new AmbitionsController(db, new StubActorDirectory(), caller, time),
            Capabilities = new IssueCapabilitiesController(db, caller, time),
            ProjectId = project.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Done = done.Id,
            Dropped = dropped.Id,
        };
    }
}
