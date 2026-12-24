using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Posting numbers on an area, one at a time and in a batch: what is stored, what is refused
/// and in which words, who may post, and the ten names a project may hold.
/// </summary>
public class AreaNumbersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 18);
    private const string Day = "2026-12-17";

    /// <summary>How the API reads a body.</summary>
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // ---- one number ----

    [Fact]
    public async Task APostedValueIsStored_AndPostingItAgainReplacesItInOneRow()
    {
        var h = await NewAsync();

        var first = (await h.PutAsync(h.Pricing, "visits", Day, "412")).Value!;
        Assert.Equal(
            new AreaNumberDto(h.Pricing, "visits", new DateOnly(2026, 12, 17), 412m, "a person", Now),
            first);

        h.Time.Advance(TimeSpan.FromHours(1));
        h.ActAsKey();
        var second = (await h.PutAsync(h.Pricing, "visits", Day, "-3.5")).Value!;

        Assert.Equal(-3.5m, second.Value);
        Assert.Equal("hatch", second.PostedBy);
        Assert.Equal(Now.AddHours(1), second.PostedAt);
        var row = Assert.Single(await h.RowsAsync());
        Assert.Equal((h.A, h.Pricing, -3.5m, "hatch", Now.AddHours(1)), (row.ProjectId, row.AreaId, row.Value, row.PostedBy, row.PostedAt));

        // No event: the row says who posted it and when.
        Assert.Empty(await h.Db.ProjectEvents.ToListAsync());
    }

    [Theory]
    [InlineData("412", "412")]
    [InlineData("-412", "-412")]
    [InlineData("0", "0")]
    [InlineData("0.0000000", "0")]
    [InlineData("1.50000000", "1.5")]
    [InlineData("4.12e2", "412")]
    [InlineData("-0.0001", "-0.0001")]
    [InlineData("999999999999999.9999", "999999999999999.9999")]
    [InlineData("-999999999999999.9999", "-999999999999999.9999")]
    public async Task AValueWithin15And4Digits_IsStoredExactly(string sent, string stored)
    {
        var h = await NewAsync();

        var answer = (await h.PutAsync(h.Pricing, "visits", Day, sent)).Value!;

        Assert.Equal(decimal.Parse(stored, System.Globalization.CultureInfo.InvariantCulture), answer.Value);
    }

    [Theory]
    [InlineData("\"412\"", "a value is a number")]
    [InlineData("true", "a value is a number")]
    [InlineData("null", "a value is a number")]
    [InlineData("[1]", "a value is a number")]
    [InlineData("1000000000000000", "a value has at most 15 digits before the point")]
    [InlineData("-1000000000000000", "a value has at most 15 digits before the point")]
    [InlineData("1e400", "a value has at most 15 digits before the point")]
    [InlineData("1e99999999999999999999", "a value has at most 15 digits before the point")]
    [InlineData("0.00001", "a value has at most 4 digits after the point")]
    [InlineData("1.00000000000000000000000000000000001", "a value has at most 4 digits after the point")]
    [InlineData("1e-99999999999999999999", "a value has at most 4 digits after the point")]
    public async Task ABadValue_IsRefusedInOneSentence(string sent, string sentence)
    {
        var h = await NewAsync();

        Assert.Equal(sentence, Refusal(await h.PutAsync(h.Pricing, "visits", Day, sent)));
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task ABodyWithNoValue_IsRefusedAsNotANumber()
    {
        var h = await NewAsync();
        var request = JsonSerializer.Deserialize<AreaNumberRequest>("{}", Web)!;

        Assert.Equal("a value is a number", Refusal(await h.Numbers.PutNumber(h.Pricing, "visits", Day, request, default)));
    }

    [Theory]
    [InlineData("Visits")]
    [InlineData("1visits")]
    [InlineData("-visits")]
    [InlineData("visits_a")]
    [InlineData("visits\n")]
    [InlineData("a0123456789012345678901234567890123456789")]
    public async Task ABadName_IsRefused(string name)
    {
        var h = await NewAsync();

        Assert.Equal(
            "a name is 1 to 40 lower-case letters, digits and hyphens, and starts with a letter",
            Refusal(await h.PutAsync(h.Pricing, name, Day, "1")));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("sign-ups-2")]
    [InlineData("a012345678901234567890123456789012345678")]
    public async Task AGoodName_IsTaken(string name)
    {
        var h = await NewAsync();

        Assert.Equal(name, (await h.PutAsync(h.Pricing, name, Day, "1")).Value!.Name);
    }

    [Theory]
    [InlineData("yesterday")]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    [InlineData("2026-2-3")]
    [InlineData("17-12-2026")]
    public async Task ADayThatIsNotADate_IsRefused(string day)
    {
        var h = await NewAsync();

        Assert.Equal("a day is written YYYY-MM-DD", Refusal(await h.PutAsync(h.Pricing, "visits", day, "1")));
    }

    [Fact]
    public async Task ADayRunsFrom400DaysAgoToTomorrow_InUtc()
    {
        var h = await NewAsync();
        var first = Today.AddDays(-400);
        var latest = Today.AddDays(1);

        Assert.NotNull((await h.PutAsync(h.Pricing, "visits", $"{latest:yyyy-MM-dd}", "1")).Value);
        Assert.NotNull((await h.PutAsync(h.Pricing, "visits", $"{first:yyyy-MM-dd}", "1")).Value);

        Assert.Equal(
            "a day is no later than tomorrow in UTC, 2026-12-19",
            Refusal(await h.PutAsync(h.Pricing, "visits", $"{latest.AddDays(1):yyyy-MM-dd}", "1")));
        Assert.Equal(
            $"a day is no earlier than {first:yyyy-MM-dd}, the first day Hatch keeps",
            Refusal(await h.PutAsync(h.Pricing, "visits", $"{first.AddDays(-1):yyyy-MM-dd}", "1")));
    }

    [Fact]
    public async Task AnAreaOrProjectTheCallerCannotSee_Is404()
    {
        var h = await NewAsync();
        var entry = h.Batch(Entry(h.Pricing, null, "visits", Day, "1"));

        Assert.IsType<NotFoundResult>((await h.PutAsync(999_999, "visits", Day, "1")).Result);
        Assert.IsType<NotFoundResult>((await h.Numbers.PostNumbers(999_999, entry, default)).Result);

        // Scoped to the other project alone, the first reads as one that is not there - and so
        // does a bad request about it.
        var scoped = h.ScopedTo(h.B);
        Assert.IsType<NotFoundResult>((await scoped.PutNumber(h.Pricing, "visits", Day, Body("1"), default)).Result);
        Assert.IsType<NotFoundResult>((await scoped.PutNumber(h.Pricing, "BAD", "no", Body("\"x\""), default)).Result);
        Assert.IsType<NotFoundResult>((await scoped.PostNumbers(h.A, entry, default)).Result);
        Assert.IsType<NotFoundResult>((await scoped.PostNumbers(h.A, h.Batch(), default)).Result);
        Assert.Empty(await h.RowsAsync());
    }

    // ---- removing a name ----

    [Fact]
    public async Task RemovingAName_TakesItsValuesOnEveryAreaOfTheProject_AndNothingElse()
    {
        var h = await NewAsync();
        await h.PostAsync(
            Entry(h.Pricing, null, "visits", Day, "1"),
            Entry(h.Pricing, null, "visits", "2026-12-16", "2"),
            Entry(h.Billing, null, "visits", Day, "3"),
            Entry(h.Pricing, null, "signups", Day, "4"));
        await h.Numbers.PostNumbers(h.B, h.Batch(Entry(h.Elsewhere, null, "visits", Day, "5")), default);

        var answer = await h.Numbers.DeleteNumbers(h.A, "visits", default);

        Assert.Equal(new AreaNumbersRemovedDto(3), answer.Value);
        var left = await h.RowsAsync();
        Assert.Equal(["signups:" + h.A, "visits:" + h.B], left.Select(n => $"{n.Name}:{n.ProjectId}").Order().ToArray());

        var ev = await h.Db.ProjectEvents.SingleAsync();
        Assert.Equal(h.A, ev.ProjectId);
        Assert.Equal(EfHatchProjectEvent.NumbersRemoved, ev.Kind);
        Assert.Null(ev.AreaId);
        Assert.Null(ev.CapabilityId);
        Assert.Equal("a person", ev.Actor);
        Assert.Equal(Now, ev.At);
        using var payload = JsonDocument.Parse(ev.Payload!);
        Assert.Equal("visits", payload.RootElement.GetProperty("name").GetString());
        Assert.Equal(3, payload.RootElement.GetProperty("removed").GetInt32());
    }

    [Fact]
    public async Task RemovingANameTheProjectDoesNotHold_AnswersZero_AndWritesNoEvent()
    {
        var h = await NewAsync();
        await h.PostAsync(Entry(h.Pricing, null, "visits", Day, "1"));

        Assert.Equal(new AreaNumbersRemovedDto(0), (await h.Numbers.DeleteNumbers(h.A, "signups", default)).Value);
        Assert.Equal(new AreaNumbersRemovedDto(0), (await h.Numbers.DeleteNumbers(h.A, "Not A Name!", default)).Value);

        Assert.Single(await h.RowsAsync());
        Assert.Empty(await h.Db.ProjectEvents.ToListAsync());
    }

    [Fact]
    public async Task RemovingAName_FreesItsSlot_ForAnEleventh()
    {
        var h = await NewAsync();
        var ten = Enumerable.Range(0, 10).Select(i => $"n{i}").ToArray();
        await h.PostAsync(ten.Select(n => Entry(h.Pricing, null, n, Day, "1")).ToArray());
        Assert.IsType<BadRequestObjectResult>((await h.PutAsync(h.Pricing, "eleventh", Day, "1")).Result);

        Assert.Equal(1, (await h.Numbers.DeleteNumbers(h.A, "n3", default)).Value!.Removed);

        Assert.NotNull((await h.PutAsync(h.Pricing, "eleventh", Day, "1")).Value);
    }

    [Fact]
    public async Task AKeyMayRemoveAName_AndTheEventNamesTheKey()
    {
        var h = await NewAsync();
        await h.PostAsync(Entry(h.Pricing, null, "visits", Day, "1"));
        h.ActAsKey();

        Assert.Equal(1, (await h.Numbers.DeleteNumbers(h.A, "visits", default)).Value!.Removed);

        Assert.Equal("hatch", (await h.Db.ProjectEvents.SingleAsync()).Actor);
    }

    [Fact]
    public async Task AProjectTheCallerCannotSee_AnswersNotFound_ForARemoval()
    {
        var h = await NewAsync();
        await h.PostAsync(Entry(h.Pricing, null, "visits", Day, "1"));

        Assert.IsType<NotFoundResult>((await h.ScopedTo(h.B).DeleteNumbers(h.A, "visits", default)).Result);
        Assert.IsType<NotFoundResult>((await h.Numbers.DeleteNumbers(999_999, "visits", default)).Result);

        Assert.Single(await h.RowsAsync());
        Assert.Empty(await h.Db.ProjectEvents.ToListAsync());
    }

    // ---- the daily prune ----

    [Fact]
    public async Task ThePrune_RemovesValues401DaysOld_AndKeepsThoseExactly400DaysOld()
    {
        var h = await NewAsync();
        var logger = new CountingLogger<AreaNumbersPruneJob>();
        await h.StoreAsync(h.A, h.Pricing, "visits", Today.AddDays(-401));
        await h.StoreAsync(h.A, h.Pricing, "visits", Today.AddDays(-400));
        await h.StoreAsync(h.A, h.Pricing, "visits", Today.AddDays(-1));
        await h.StoreAsync(h.B, h.Elsewhere, "visits", Today.AddDays(-401));

        await new AreaNumbersPruneJob(h.Db, h.Time, logger).RunAsync(default);

        Assert.Equal([Today.AddDays(-400), Today.AddDays(-1)], (await h.RowsAsync()).Select(n => n.Day).Order().ToArray());
        Assert.Equal(1, logger.Infos);
        Assert.Empty(await h.Db.ProjectEvents.ToListAsync());
    }

    [Fact]
    public async Task ThePrune_WithNothingToRemove_WritesAndLogsNothing()
    {
        var h = await NewAsync();
        var logger = new CountingLogger<AreaNumbersPruneJob>();
        await h.StoreAsync(h.A, h.Pricing, "visits", Today.AddDays(-400));
        await h.StoreAsync(h.A, h.Pricing, "visits", Today);

        await new AreaNumbersPruneJob(h.Db, h.Time, logger).RunAsync(default);

        Assert.Equal(2, (await h.RowsAsync()).Count);
        Assert.Equal(0, logger.Infos + logger.Others);
    }

    [Fact]
    public async Task ThePrune_FreesTheSlotOfAName_WhoseLastValueWent()
    {
        var h = await NewAsync();
        var ten = Enumerable.Range(0, 10).Select(i => $"n{i}").ToArray();
        foreach (var n in ten) await h.StoreAsync(h.A, h.Pricing, n, n == "n0" ? Today.AddDays(-401) : Today);

        await new AreaNumbersPruneJob(h.Db, h.Time, new CountingLogger<AreaNumbersPruneJob>()).RunAsync(default);

        Assert.NotNull((await h.PutAsync(h.Pricing, "eleventh", Day, "1")).Value);
    }

    private sealed class CountingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public int Infos { get; private set; }
        public int Others { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Information) Infos++;
            else Others++;
        }
    }

    // ---- who may ----

    [Fact]
    public async Task AKeyPostsOneAndABatch_AndIsStillRefusedAPersonsAreaWrites()
    {
        var h = await NewAsync();
        h.ActAsKey();

        Assert.NotNull((await h.PutAsync(h.Pricing, "visits", Day, "1")).Value);
        Assert.Equal(new AreaNumberBatchDto(1, 0), (await h.PostAsync(Entry(h.Pricing, null, "signups", Day, "2"))).Value);

        var areas = h.Areas;
        object?[] refused =
        [
            (await areas.PostArea(h.A, new AreaCreateRequest("New", Position: 1), default)).Result,
            (await areas.PutOrder(h.A, new AreaOrderRequest(null, [h.Pricing]), default)).Result,
            (await areas.PatchArea(h.Pricing, new AreaPatchRequest { ParentId = null }, default)).Result,
            (await areas.PutNote(h.Pricing, new AreaNoteRequest("a note"), default)).Result,
            await areas.DeleteNote(h.Pricing, default),
            await areas.DeleteArea(h.Pricing, default),
            (await areas.PutGoal(h.Pricing, new AreaGoalRequest(5), default)).Result,
            await areas.DeleteGoal(h.Pricing, default),
        ];
        Assert.All(refused, r => Assert.Equal(403, Assert.IsAssignableFrom<ObjectResult>(r).StatusCode));
    }

    // ---- a batch ----

    [Fact]
    public async Task ABatchOf1000_WritesThemAll_AndPostingItAgainReplacesThemAll()
    {
        var h = await NewAsync();
        var entries = Enumerable.Range(0, 1000)
            .Select(i => Entry(h.Pricing, null, $"n{i % 5}", $"{Today.AddDays(-(i / 5)):yyyy-MM-dd}", $"{i}"))
            .ToArray();

        Assert.Equal(new AreaNumberBatchDto(1000, 0), (await h.PostAsync(entries)).Value);
        Assert.Equal(1000, (await h.RowsAsync()).Count);

        Assert.Equal(new AreaNumberBatchDto(0, 1000), (await h.PostAsync(entries)).Value);
        Assert.Equal(1000, (await h.RowsAsync()).Count);
    }

    [Fact]
    public async Task AnEmptyBatch_NoBatch_OrOneOf1001_IsRefused_AndWritesNothing()
    {
        var h = await NewAsync();
        var tooMany = Enumerable.Range(0, 1001)
            .Select(i => Entry(h.Pricing, null, $"n{i % 5}", $"{Today.AddDays(-(i / 5)):yyyy-MM-dd}", "1"))
            .ToArray();

        Assert.Equal("a batch holds 1 to 1000 numbers", Refusal(await h.PostAsync()));
        Assert.Equal("a batch holds 1 to 1000 numbers", Refusal(await h.PostAsync(tooMany)));
        Assert.Equal("a batch holds 1 to 1000 numbers", Refusal(await h.Numbers.PostNumbers(h.A, new AreaNumberBatchRequest(null), default)));
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task ABatchWithBadEntries_WritesNothing_AndNamesEachBadPositionWithItsFirstFailure()
    {
        var h = await NewAsync();

        var refused = Refused(await h.PostAsync(
            Entry(h.Pricing, null, "visits", Day, "1"),
            Entry(h.Pricing, null, "BAD", "no", "\"x\""),
            Entry(h.Pricing, null, "visits", "no", "\"x\""),
            Entry(h.Pricing, null, "visits", Day, "\"x\""),
            Entry(h.Pricing, null, null, Day, "1"),
            Entry(h.Pricing, null, "visits", null, "1"),
            Entry(h.Pricing, "pricing", "visits", Day, "1"),
            Entry(null, null, "visits", Day, "1"),
            null));

        const string name = "a name is 1 to 40 lower-case letters, digits and hyphens, and starts with a letter";
        const string one = "an entry names its area by areaId or by area, one of the two";
        Assert.Equal(
            [
                new(2, name),
                new(3, "a day is written YYYY-MM-DD"),
                new(4, "a value is a number"),
                new(5, name),
                new(6, "a day is written YYYY-MM-DD"),
                new(7, one),
                new(8, one),
                new AreaNumberRefusalDto(9, one),
            ],
            refused);
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task AnAreaIsFoundByItsNameWhateverItsCase()
    {
        var h = await NewAsync();

        Assert.Equal(new AreaNumberBatchDto(1, 0), (await h.PostAsync(Entry(null, "Pricing", "visits", Day, "7"))).Value);

        Assert.Equal(h.Pricing, Assert.Single(await h.RowsAsync()).AreaId);
    }

    [Fact]
    public async Task AnotherProjectsArea_OrNoArea_IsRefusedByPosition()
    {
        var h = await NewAsync();

        var refused = Refused(await h.PostAsync(
            Entry(h.Elsewhere, null, "visits", Day, "1"),
            Entry(999_999, null, "visits", Day, "1"),
            Entry(null, "elsewhere", "visits", Day, "1"),
            Entry(null, "nothing", "visits", Day, "1")));

        Assert.Equal(
            [
                new(1, $"area {h.Elsewhere} is not an area of this project"),
                new(2, "area 999999 is not an area of this project"),
                new(3, "this project has no area named \"elsewhere\""),
                new AreaNumberRefusalDto(4, "this project has no area named \"nothing\""),
            ],
            refused);
        Assert.Empty(await h.RowsAsync());
    }

    [Fact]
    public async Task TwoEntriesForOneAreaNameAndDay_AreRefused_BothByPosition()
    {
        var h = await NewAsync();

        var refused = Refused(await h.PostAsync(
            Entry(h.Pricing, null, "visits", Day, "1"),
            Entry(h.Pricing, null, "signups", Day, "1"),
            Entry(null, "PRICING", "visits", Day, "2")));

        const string sentence = "positions 1 and 3 name the same area, name and day";
        Assert.Equal([new(1, sentence), new AreaNumberRefusalDto(3, sentence)], refused);
        Assert.Empty(await h.RowsAsync());
    }

    // ---- ten names ----

    [Fact]
    public async Task WithTenNamesHeld_AnEleventhIsRefusedNamingTheTen_AndOneOfTheTenIsTaken()
    {
        var h = await NewAsync();
        var ten = Enumerable.Range(0, 10).Select(i => $"n{i}").ToArray();
        await h.PostAsync(ten.Select(n => Entry(h.Pricing, null, n, Day, "1")).ToArray());

        const string refusal =
            "a project holds at most 10 names: this one holds n0, n1, n2, n3, n4, n5, n6, n7, n8, n9, and this would add eleventh; remove one with DELETE /api/projects/{id}/numbers/{name}";
        Assert.Equal(refusal, Refusal(await h.PutAsync(h.Pricing, "eleventh", Day, "1")));

        // A batch is refused whole, the entry it could have taken included.
        Assert.Equal(refusal, Refusal(await h.PostAsync(
            Entry(h.Pricing, null, "n0", $"{Today:yyyy-MM-dd}", "1"),
            Entry(h.Pricing, null, "eleventh", Day, "1"))));
        Assert.Equal(10, (await h.RowsAsync()).Count);

        // One of the ten, on another day and another area, and replacing what is there.
        Assert.NotNull((await h.PutAsync(h.Pricing, "n3", $"{Today:yyyy-MM-dd}", "5")).Value);
        Assert.NotNull((await h.PutAsync(h.Billing, "n3", Day, "5")).Value);
        Assert.NotNull((await h.PutAsync(h.Pricing, "n3", Day, "5")).Value);

        // The ten are one project's: another has its own.
        Assert.NotNull((await h.PutAsync(h.Elsewhere, "eleventh", Day, "1")).Value);
    }

    [Fact]
    public async Task ABatchOfElevenNewNames_IsRefused_FromAProjectHoldingNone()
    {
        var h = await NewAsync();

        var refusal = Refusal(await h.PostAsync(
            Enumerable.Range(10, 11).Select(i => Entry(h.Pricing, null, $"n{i}", Day, "1")).ToArray()));

        Assert.Equal(
            "a project holds at most 10 names: this one holds none, and this would add "
            + "n10, n11, n12, n13, n14, n15, n16, n17, n18, n19, n20; remove one with DELETE /api/projects/{id}/numbers/{name}",
            refusal);
        Assert.Empty(await h.RowsAsync());
    }

    // ---- the harness ----

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    private static AreaNumberRequest Body(string value) => new(Json(value));

    private static AreaNumberEntry Entry(long? areaId, string? area, string? name, string? day, string value) =>
        new(areaId, area, name, day, Json(value));

    private static string Refusal<T>(ActionResult<T> answer) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(answer.Result).Value);

    private static IReadOnlyList<AreaNumberRefusalDto> Refused(ActionResult<AreaNumberBatchDto> answer) =>
        Assert.IsType<AreaNumbersRefusedDto>(Assert.IsType<BadRequestObjectResult>(answer.Result).Value).Refused;

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var b = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        db.AddRange(a, b);
        await db.SaveChangesAsync();

        EfHatchArea Area(int project, string name, int position) => new()
        {
            ProjectId = project, Name = name, Position = position, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
        };
        var pricing = Area(a.Id, "pricing", 1);
        var billing = Area(a.Id, "Billing", 2);
        var elsewhere = Area(b.Id, "elsewhere", 1);
        db.AddRange(pricing, billing, elsewhere);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now };
        var caller = new StubCallerIdentity { Person = person };

        return new Harness
        {
            Db = db,
            Options = options,
            Caller = caller,
            Time = time,
            Areas = new AreasController(db, new StubActorDirectory(), caller, time),
            Numbers = new AreaNumbersController(db, caller, time),
            A = a.Id,
            B = b.Id,
            Pricing = pricing.Id,
            Billing = billing.Id,
            Elsewhere = elsewhere.Id,
        };
    }

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required AreasController Areas { get; init; }
        public required AreaNumbersController Numbers { get; init; }
        public required int A { get; init; }
        public required int B { get; init; }
        public required long Pricing { get; init; }
        public required long Billing { get; init; }
        public required long Elsewhere { get; init; }

        public void ActAsKey()
        {
            Caller.Person = null;
            Caller.ApiKey = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };
        }

        /// <summary>The routes as a caller who sees only <paramref name="project"/> reaches them, over the same rows.</summary>
        public AreaNumbersController ScopedTo(int project) => new(
            new HatchContext(Options, new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { project }) }),
            Caller, Time);

        /// <summary>A batch body holding these entries.</summary>
        public AreaNumberBatchRequest Batch(params AreaNumberEntry?[] entries) => new(entries);

        public Task<ActionResult<AreaNumberDto>> PutAsync(long area, string name, string day, string value) =>
            Numbers.PutNumber(area, name, day, Body(value), default);

        /// <summary>Posts a batch on project <see cref="A"/>.</summary>
        public Task<ActionResult<AreaNumberBatchDto>> PostAsync(params AreaNumberEntry?[] entries) =>
            Numbers.PostNumbers(A, Batch(entries), default);

        /// <summary>Stores a value on a day directly: a post refuses a day this old.</summary>
        public async Task StoreAsync(int project, long area, string name, DateOnly day)
        {
            Db.AreaNumbers.Add(new EfHatchAreaNumber
            {
                ProjectId = project, AreaId = area, Name = name, Day = day, Value = 1, PostedBy = "a person", PostedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public Task<List<EfHatchAreaNumber>> RowsAsync() => Db.AreaNumbers.AsNoTracking().ToListAsync();
    }
}
