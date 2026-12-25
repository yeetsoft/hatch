using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The level history (HA-3617): one row where an area's level changes, written by the same routes that
/// change it, and read back as <c>levelThen</c> and <c>movedAt</c>. One group of tests for each line of the
/// ticket's "Done when"; the cost line is <see cref="ReportReadCostTests"/>'s.
/// </summary>
public class AreaLevelLedgerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    // ---- 1: a verdict that raises an area ----

    [Fact]
    public async Task AVerdictThatRaisesTheArea_WritesOneRow_WithTheCapability_AndOneThatLeavesItAlone_WritesNone()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var four = await h.CapabilityAsync(area, 4);
        var five = await h.CapabilityAsync(area, 5);
        var before = (await h.RowsAsync(area)).Count;

        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(four, EfHatchCapabilityVerdict.Holds);

        // Four holds and five is not checked: the level is 4, up from 3 (four alone stopped it at 3).
        var rows = await h.RowsAsync(area);
        Assert.Equal(before + 1, rows.Count);
        var row = rows[^1];
        Assert.Equal((4, AreaLevelCause.Verdict, four, h.Time.GetUtcNow()), (row.Level, row.Cause, row.CapabilityId, row.At));

        // Five failing again leaves the level at 4: no row.
        await h.JudgeAsync(five, EfHatchCapabilityVerdict.DoesNotHold);
        await h.JudgeAsync(four, EfHatchCapabilityVerdict.Holds);
        Assert.Equal(before + 1, (await h.RowsAsync(area)).Count);
    }

    // ---- A draft never raises a level ----

    [Fact]
    public async Task ADraftThatMovesNothing_WritesNoRow_AndAPersonReplacingItWritesTheRiseIfItMovedTheLevel()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        foreach (var level in new[] { 1, 2, 3, 4 })
        {
            var proven = await h.CapabilityAsync(area, level);
            await h.JudgeAsync(proven, EfHatchCapabilityVerdict.Holds);
        }
        var before = (await h.RowsAsync(area)).Count;
        Assert.Equal(4, (await h.RowsAsync(area))[^1].Level);

        // A key drafts a capability at 9: the level is as it was, so there is no row.
        h.Caller.Person = null;
        h.Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Start };
        var draft = await h.CapabilityAsync(area, 9);
        Assert.Equal(before, (await h.RowsAsync(area)).Count);

        // A person places it where it already is: it is theirs now, and counts - the area stops at 9, so reads 8.
        h.Caller.ApiKey = null;
        h.Caller.Person = h.Person;
        h.Time.Advance(TimeSpan.FromDays(1));
        var row = await h.Db.Capabilities.SingleAsync(c => c.Id == draft);
        var (refusal, changed) = await CapabilityWrites.EditAsync(
            h.Db, h.Caller, h.Time, row, null, new CapabilityPatchRequest { AreaId = area, Level = 9 }, default);

        Assert.Null(refusal);
        Assert.True(changed);
        var last = (await h.RowsAsync(area))[^1];
        Assert.Equal((8, AreaLevelCause.Placed, draft), (last.Level, last.Cause, last.CapabilityId));
        Assert.Equal(before + 1, (await h.RowsAsync(area)).Count);
    }

    [Fact]
    public async Task ADraftThatDoesNotHold_BelowTheProvenLevels_HoldsTheAreaDown_AndWritesTheRow()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        foreach (var level in new[] { 1, 3, 4 })
        {
            var proven = await h.CapabilityAsync(area, level);
            await h.JudgeAsync(proven, EfHatchCapabilityVerdict.Holds);
        }

        h.Caller.Person = null;
        h.Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Start };
        var draft = await h.CapabilityAsync(area, 2);

        var last = (await h.RowsAsync(area))[^1];
        Assert.Equal((1, AreaLevelCause.Placed, draft), (last.Level, last.Cause, last.CapabilityId));
    }

    // ---- 2: a capability that stops holding ----

    [Fact]
    public async Task ACapabilityThatStopsHolding_DropsItsArea_OneRowAtTheLowerLevel()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 6);
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);
        Assert.Equal(6, (await h.RowsAsync(area))[^1].Level);

        h.Time.Advance(TimeSpan.FromHours(3));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);

        var row = (await h.RowsAsync(area))[^1];
        Assert.Equal((5, AreaLevelCause.Verdict, capability), (row.Level, row.Cause, row.CapabilityId));
    }

    // ---- 3: adding an area, and a heading ----

    [Fact]
    public async Task AddingAnArea_WritesARowAtZero_AndAHeadingGetsNoneUntilItHasALevel()
    {
        var h = New();
        var area = await h.AreaAsync("Platform");

        var row = Assert.Single(await h.RowsAsync(area));
        Assert.Equal((0, AreaLevelCause.Added, (long?)null), (row.Level, row.Cause, row.CapabilityId));

        // An area with areas under it and nothing of its own has no level, so the ledger writes nothing for it.
        var heading = await h.SeedAreaAsync("Old heading");
        await h.SeedAreaAsync("Under it", parent: heading);
        h.Db.ChangeTracker.Clear();
        await AreaLevelLedger.RecordAsync(h.Db, [heading], AreaLevelCause.Regrouped, null, h.Time.GetUtcNow(), default);
        await h.Db.SaveChangesAsync();
        Assert.Empty(await h.RowsAsync(heading));

        // Once it holds a capability of its own it has a level, and gets its row.
        await h.CapabilityAsync(heading, 2);
        var rows = await h.RowsAsync(heading);
        Assert.Equal((1, AreaLevelCause.Placed), (Assert.Single(rows).Level, rows[0].Cause));
    }

    [Fact]
    public async Task AnAreaAddedUnderAnother_LeavesTheParentsLevelAlone()
    {
        var h = New();
        var parent = await h.AreaAsync("Platform");
        await h.CapabilityAsync(parent, 3);
        await h.JudgeAsync((await h.Db.Capabilities.SingleAsync()).Id, EfHatchCapabilityVerdict.Holds);
        var parentRows = (await h.RowsAsync(parent)).Count;

        var child = await h.AreaAsync("Alerts", parent);

        Assert.Equal(parentRows, (await h.RowsAsync(parent)).Count);
        Assert.Equal(0, Assert.Single(await h.RowsAsync(child)).Level);
    }

    [Fact]
    public async Task APlacementTakenOutOrMovedOrDeleted_WritesTheRowThatMovedTheLevel()
    {
        var h = New();
        var one = await h.AreaAsync("One");
        var two = await h.AreaAsync("Two");
        var capability = await h.CapabilityAsync(one, 4);
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);
        Assert.Equal(4, (await h.RowsAsync(one))[^1].Level);

        // Moved to the other area: One falls to 0 (removed), Two rises to 4 (placed).
        await h.PlaceAsync(capability, two, 4);
        Assert.Equal((0, AreaLevelCause.Removed, capability), Shape((await h.RowsAsync(one))[^1]));
        Assert.Equal((4, AreaLevelCause.Placed, capability), Shape((await h.RowsAsync(two))[^1]));

        // Taken out altogether: Two falls.
        await h.PlaceAsync(capability, null, null);
        Assert.Equal((0, AreaLevelCause.Removed, capability), Shape((await h.RowsAsync(two))[^1]));

        // Put back, then deleted.
        await h.PlaceAsync(capability, two, 4);
        await h.DeleteAsync(capability);
        Assert.Equal((0, AreaLevelCause.Removed, capability), Shape((await h.RowsAsync(two))[^1]));
    }

    [Fact]
    public async Task AnAreaThatLosesItsLastChild_WithNothingOfItsOwn_StandsAtZeroAgain()
    {
        var h = New();
        var parent = await h.SeedAreaAsync("Platform");
        var child = await h.SeedAreaAsync("Alerts", parent);
        await h.CapabilityAsync(child, 2);

        var refused = await AreaWrites.DeleteAsync(h.Db, h.Caller, h.Time, await h.Db.Areas.SingleAsync(a => a.Id == child), default);

        // The child still holds a capability: refused, and nothing is written.
        Assert.IsType<ConflictObjectResult>(refused);
        Assert.Empty(await h.RowsAsync(parent));

        h.Db.Capabilities.RemoveRange(await h.Db.Capabilities.ToListAsync());
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();
        Assert.Null(await AreaWrites.DeleteAsync(h.Db, h.Caller, h.Time, await h.Db.Areas.SingleAsync(a => a.Id == child), default));

        var row = Assert.Single(await h.RowsAsync(parent));
        Assert.Equal((0, AreaLevelCause.Regrouped), (row.Level, row.Cause));
    }

    // ---- 4: the first rows ----

    [Fact]
    public async Task TheFirstRowsStep_RunTwice_LeavesEachExistingAreaOneRecordedRow()
    {
        var h = New();
        var plain = await h.SeedAreaAsync("Plain");
        var rated = await h.SeedAreaAsync("Rated");
        var heading = await h.SeedAreaAsync("Heading");
        await h.SeedAreaAsync("Under", parent: heading);
        var capability = await h.SeedCapabilityAsync(rated, 5);
        await h.SeedVerdictAsync(capability, EfHatchCapabilityVerdict.Holds);

        Assert.Equal(3, await AreaLevelFirstRowsStep.RunAsync(h.Db, Start, default));
        Assert.Equal(0, await AreaLevelFirstRowsStep.RunAsync(h.Db, Start.AddDays(1), default));

        foreach (var (id, level) in new[] { (plain, 0), (rated, 5) })
        {
            var row = Assert.Single(await h.RowsAsync(id));
            Assert.Equal((level, AreaLevelCause.Recorded, (long?)null), (row.Level, row.Cause, row.CapabilityId));
        }

        Assert.Empty(await h.RowsAsync(heading));
        Assert.Equal(3, await h.Db.AreaLevels.CountAsync(l => l.Cause == AreaLevelCause.Recorded));
    }

    [Fact]
    public async Task TheFirstRowsStep_TakesMoreThanOneBatch()
    {
        var h = New();
        for (var i = 0; i < AreaLevelFirstRowsStep.BatchSize + 5; i++) await h.SeedAreaAsync($"Area {i}");

        Assert.Equal(AreaLevelFirstRowsStep.BatchSize + 5, await AreaLevelFirstRowsStep.RunAsync(h.Db, Start, default));
        Assert.Equal(AreaLevelFirstRowsStep.BatchSize + 5, await h.Db.AreaLevels.CountAsync());
    }

    // ---- 5: the read with since ----

    [Fact]
    public async Task ASinceBeforeARise_AnswersTheOldLevel_AndTheInstantItRose()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 4);

        h.Time.Advance(TimeSpan.FromDays(2));
        var rose = h.Time.GetUtcNow();
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);

        h.Time.Advance(TimeSpan.FromDays(1));
        var read = (await h.ReadAsync(Start.AddDays(1))).Value!;

        var dto = read.Projects.Single().Areas.Single();
        Assert.Equal((4, 3, (DateTimeOffset?)rose), (dto.Level!.Value, dto.LevelThen!.Value, dto.MovedAt));
        Assert.Equal(AmbitionChangeBasis.Given, read.Basis);
        Assert.Equal(Start.AddDays(1), read.Since);
    }

    [Fact]
    public async Task ASinceBeforeAFall_AnswersTheHigherLevel_AndTheInstantItFell()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 4);
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);

        h.Time.Advance(TimeSpan.FromDays(3));
        var fell = h.Time.GetUtcNow();
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);

        var dto = (await h.ReadAsync(Start.AddDays(1))).Value!.Projects.Single().Areas.Single();
        Assert.Equal((3, 4, (DateTimeOffset?)fell), (dto.Level!.Value, dto.LevelThen!.Value, dto.MovedAt));
    }

    [Fact]
    public async Task UpAndBack_AnswersNullForMovedAt_ButStillTheLevelThen()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 4);

        h.Time.Advance(TimeSpan.FromDays(2));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);
        h.Time.Advance(TimeSpan.FromDays(1));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.DoesNotHold);

        var dto = (await h.ReadAsync(Start.AddDays(1))).Value!.Projects.Single().Areas.Single();
        Assert.Equal((3, 3, (DateTimeOffset?)null), (dto.Level!.Value, dto.LevelThen!.Value, dto.MovedAt));
    }

    [Fact]
    public async Task ASinceAfterTheLastRow_AnswersTheLevelNow_AndNoMove()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 4);
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);

        var dto = (await h.ReadAsync(Start.AddDays(5))).Value!.Projects.Single().Areas.Single();
        Assert.Equal((4, 4, (DateTimeOffset?)null), (dto.Level!.Value, dto.LevelThen!.Value, dto.MovedAt));
    }

    [Fact]
    public async Task AnAreaAddedAfterSince_ReadsItsFirstRowAsThen_AndAHeadingHasNoHistory()
    {
        var h = New();
        h.Time.Advance(TimeSpan.FromDays(3));
        var area = await h.AreaAsync("New");
        var heading = await h.SeedAreaAsync("Heading");
        await h.SeedAreaAsync("Under", parent: heading);

        var read = (await h.ReadAsync(Start)).Value!.Projects.Single().Areas;

        var added = read.Single(a => a.Id == area);
        Assert.Equal(0, added.LevelThen);
        Assert.Null(added.MovedAt);

        var head = read.Single(a => a.Id == heading);
        Assert.Null(head.Level);
        Assert.Null(head.LevelThen);
        Assert.Null(head.MovedAt);
    }

    [Fact]
    public void Moved_IsTheLastRowAtOrBeforeSince_ElseTheFirst()
    {
        var rows = new (int Level, DateTimeOffset At)[] { (0, Start), (3, Start.AddDays(2)), (5, Start.AddDays(4)) };

        Assert.Equal(Moved(0, Start.AddDays(4)), ReadinessReads.Moved(rows, 5, Start.AddDays(1)));
        Assert.Equal(Moved(3, Start.AddDays(4)), ReadinessReads.Moved(rows, 5, Start.AddDays(2)));
        Assert.Equal(Moved(0, Start.AddDays(4)), ReadinessReads.Moved(rows, 5, Start.AddDays(-9)));
        Assert.Equal(Moved(5, null), ReadinessReads.Moved(rows, 5, Start.AddDays(4)));
        Assert.Equal(Moved(null, null), ReadinessReads.Moved([], 0, Start));
    }

    // ---- 6: without since ----

    [Fact]
    public async Task WithoutSince_ItReadsTheStoredVisit_ElseSevenDays_AndSaysWhich()
    {
        var h = New();
        await h.AreaAsync("Alerts");

        var week = (await h.ReadAsync(null)).Value!;
        Assert.Equal((AmbitionChangeBasis.Week, h.Time.GetUtcNow().AddDays(-7)), (week.Basis, week.Since));

        var visited = h.Time.GetUtcNow().AddDays(-2);
        h.Db.PersonVisits.Add(new EfHatchPersonVisit { PersonId = h.Person.Id, Page = PersonVisitPage.Readiness, VisitedAt = visited });
        // A visit to another page is not this page's.
        h.Db.PersonVisits.Add(new EfHatchPersonVisit { PersonId = h.Person.Id, Page = PersonVisitPage.Ambitions, VisitedAt = visited.AddDays(-1) });
        await h.Db.SaveChangesAsync();

        var visit = (await h.ReadAsync(null)).Value!;
        Assert.Equal((AmbitionChangeBasis.Visit, visited), (visit.Basis, visit.Since));

        // A key has no visit, so it reads the week.
        var keyed = (await h.ReadAsync(null, asKey: true)).Value!;
        Assert.Equal(AmbitionChangeBasis.Week, keyed.Basis);
    }

    [Fact]
    public async Task ASinceThatIsNotATime_Is400()
    {
        var h = New();

        Assert.IsType<BadRequestObjectResult>((await h.ReadTextAsync("last tuesday-ish")).Result);
    }

    // ---- The area's events ----

    [Fact]
    public async Task TheAreasEvents_CarryEachLevelChange_AsLevelChanged_NewestFirst()
    {
        var h = New();
        var area = await h.AreaAsync("Alerts");
        var capability = await h.CapabilityAsync(area, 3);
        h.Time.Advance(TimeSpan.FromHours(1));
        await h.JudgeAsync(capability, EfHatchCapabilityVerdict.Holds);

        var events = (await new AreasController(h.Db, new StubActorDirectory(), h.Caller, h.Time).GetEvents(area, default)).Value!;

        var changes = events.Where(e => e.Kind == EfHatchProjectEvent.LevelChanged).ToList();
        Assert.Equal(3, changes.Count); // added at 0, placed (a capability at 3 not yet holding: 2), judged (3)
        Assert.All(changes, e => Assert.True(e.Id < 0));
        Assert.All(changes, e => Assert.Equal("board", e.Actor));
        Assert.Equal(h.Time.GetUtcNow(), changes[0].At);

        var newest = changes[0].Payload!.Value;
        Assert.Equal(2, newest.GetProperty("from").GetInt32());
        Assert.Equal(3, newest.GetProperty("to").GetInt32());
        Assert.Equal(AreaLevelCause.Verdict, newest.GetProperty("cause").GetString());

        var first = changes[^1].Payload!.Value;
        Assert.Equal(JsonValueKind.Null, first.GetProperty("from").ValueKind);
        Assert.Equal(AreaLevelCause.Added, first.GetProperty("cause").GetString());

        Assert.True(events.Zip(events.Skip(1)).All(p => p.First.At >= p.Second.At));
    }

    // ---- The heading rule, once ----

    [Fact]
    public void OfArea_IsNullForAHeading_AndTheLevelOtherwise()
    {
        Assert.Null(AreaLevel.OfArea([], hasChildren: true));
        Assert.Null(AreaLevel.OfArea([(0, true), (12, true)], hasChildren: true));
        Assert.Equal(0, AreaLevel.OfArea([], hasChildren: false));
        Assert.Equal(4, AreaLevel.OfArea([(4, true)], hasChildren: true));
    }

    // ---- The harness ----

    private static (int? Then, DateTimeOffset? MovedAt) Moved(int? then, DateTimeOffset? movedAt) => (then, movedAt);

    private static (int Level, string Cause, long? CapabilityId) Shape(EfHatchAreaLevel row) => (row.Level, row.Cause, row.CapabilityId);

    private static Harness New()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Start };
        db.Projects.Add(project);
        db.SaveChanges();

        var person = new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Start, UpdatedAt = Start };
        return new Harness(db, new FakeTimeProvider(Start), project.Id, person);
    }

    private sealed class Harness(HatchContext db, FakeTimeProvider time, int projectId, EfPerson person)
    {
        public HatchContext Db { get; } = db;
        public FakeTimeProvider Time { get; } = time;
        public EfPerson Person { get; } = person;
        public StubCallerIdentity Caller { get; } = new() { Person = person };

        public async Task<List<EfHatchAreaLevel>> RowsAsync(long area) =>
            await Db.AreaLevels.AsNoTracking().Where(l => l.AreaId == area).OrderBy(l => l.At).ThenBy(l => l.Id).ToListAsync();

        /// <summary>An area added the way the route adds one: its Added row, and its parent's.</summary>
        public async Task<long> AreaAsync(string name, long? parent = null)
        {
            var (refusal, row) = await AreaWrites.AddAsync(Db, Caller, Time, projectId, new AreaCreateRequest(name, null, parent), false, default);
            Assert.Null(refusal);
            return row!.Id;
        }

        /// <summary>An area as an older build left it: no row in the ledger.</summary>
        public async Task<long> SeedAreaAsync(string name, long? parent = null)
        {
            var siblings = await Db.Areas.CountAsync(a => a.ParentId == parent);
            var area = new EfHatchArea
            {
                ProjectId = projectId, ParentId = parent, Position = siblings + 1, Name = name,
                CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Areas.Add(area);
            await Db.SaveChangesAsync();
            return area.Id;
        }

        /// <summary>A capability placed the way the route places one.</summary>
        public async Task<long> CapabilityAsync(long area, int level)
        {
            var (refusal, row) = await CapabilityWrites.AddAsync(
                Db, Caller, Time, projectId, null, null,
                new CapabilityCreateRequest($"statement {level}", "run it") { AreaId = area, Level = level }, null, default);
            Assert.Null(refusal);
            return row!.Id;
        }

        public async Task<long> SeedCapabilityAsync(long area, int level)
        {
            var row = new EfHatchCapability
            {
                ProjectId = projectId, Position = null, Statement = $"statement {level}", HowToTell = "run it", AreaId = area, Level = level,
                CreatedBy = "operator", CreatedAt = Start, UpdatedAt = Start,
            };
            Db.Capabilities.Add(row);
            await Db.SaveChangesAsync();
            return row.Id;
        }

        public async Task SeedVerdictAsync(long capability, string verdict)
        {
            Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
            {
                CapabilityId = capability, Verdict = verdict, LookedAt = "the code", Sha = "abc1234", Author = "operator", CreatedAt = Start,
            });
            await Db.SaveChangesAsync();
        }

        public async Task JudgeAsync(long capability, string verdict)
        {
            var row = await Db.Capabilities.SingleAsync(c => c.Id == capability);
            var (refusal, _) = await CapabilityWrites.JudgeAsync(Db, Caller, Time, row, null, new CapabilityVerdictRequest(verdict, "the code", "abc1234"), default);
            Assert.Null(refusal);
        }

        public async Task PlaceAsync(long capability, long? area, int? level)
        {
            var row = await Db.Capabilities.SingleAsync(c => c.Id == capability);
            var (refusal, changed) = await CapabilityWrites.EditAsync(
                Db, Caller, Time, row, null, new CapabilityPatchRequest { AreaId = area, Level = level }, default);
            Assert.Null(refusal);
            Assert.True(changed);
        }

        public async Task DeleteAsync(long capability)
        {
            var row = await Db.Capabilities.SingleAsync(c => c.Id == capability);
            await CapabilityWrites.DeleteAsync(Db, Caller, Time, row, null, default);
        }

        /// <summary>The read, from <paramref name="since"/> as a time, or as sent text, or none; as a person unless a key.</summary>
        public Task<ActionResult<ReadinessDto>> ReadAsync(DateTimeOffset? since, bool asKey = false) =>
            Controller(asKey).Get(null, since?.ToString("o"), default);

        public Task<ActionResult<ReadinessDto>> ReadTextAsync(string since) =>
            Controller(false).Get(null, since, default);

        private ReadinessController Controller(bool asKey)
        {
            var caller = asKey
                ? new StubCallerIdentity { ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Start } }
                : Caller;
            var actors = new StubActorDirectory { Principal = new Actor(ActorKind.Person, Person.Id, Person.Name) };
            return new ReadinessController(Db, actors, caller, Time, RosterSeed.For(Db, RosterSeed.NewAppDb()));
        }
    }
}
