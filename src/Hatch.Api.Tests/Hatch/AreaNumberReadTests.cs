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
/// Reading numbers on areas: what the readiness read says of each area, and an area's history.
///
/// <para>Each case runs twice. In memory the read takes its LINQ branch; against Postgres it takes
/// the statement production sends. <b>The second run skips without a database:</b> point
/// <c>HATCH_TEST_DATABASE_URL</c> at a scratch one, or run <c>make test-api-db</c>.</para>
/// </summary>
public class AreaNumberReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    // ---- the readiness read ----

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEarlierValues_AreReadOnTheirExactDaysOnly(bool postgres)
    {
        await using var h = await NewAsync(postgres);
        await h.PutAsync(h.Pricing, "visits", "2026-11-01", "1");
        await h.PutAsync(h.Pricing, "visits", "2026-11-08", "8");
        await h.PutAsync(h.Pricing, "visits", "2026-11-29", "29");
        await h.PutAsync(h.Pricing, "visits", "2026-11-30", "30");

        Assert.Equal(new ReadinessNumberDto("visits", Day(30), 30m, null, null), Assert.Single(await h.NumbersOfAsync(h.Pricing)));

        await h.PutAsync(h.Pricing, "visits", "2026-11-23", "23");
        Assert.Equal(new ReadinessNumberDto("visits", Day(30), 30m, 23m, null), Assert.Single(await h.NumbersOfAsync(h.Pricing)));

        await h.PutAsync(h.Pricing, "visits", "2026-11-02", "2.5");
        var number = Assert.Single(await h.NumbersOfAsync(h.Pricing));
        Assert.Equal(new ReadinessNumberDto("visits", Day(30), 30m, 23m, 2.5m), number);

        // Without the zeros the column pads with.
        Assert.Equal("[30,23,2.5]", JsonSerializer.Serialize(new[] { number.Value, number.SevenDaysBefore, number.TwentyEightDaysBefore }));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachArea_ReadsAnEntryForEachNameItHolds_ByName(bool postgres)
    {
        await using var h = await NewAsync(postgres);
        await h.PutAsync(h.Pricing, "visits", "2026-11-30", "412");
        await h.PutAsync(h.Pricing, "signups", "2026-11-23", "3");
        // A heading carries numbers like any other area, and another project's names are its own.
        await h.PutAsync(h.Heading, "uptime", "2026-11-30", "99");
        await h.PutAsync(h.Elsewhere, "visits", "2026-11-29", "7");

        Assert.Equal(
            [
                new("signups", Day(23), 3m, null, null),
                new ReadinessNumberDto("visits", Day(30), 412m, null, null),
            ],
            await h.NumbersOfAsync(h.Pricing));
        Assert.Empty(await h.NumbersOfAsync(h.Billing));
        Assert.Equal("uptime", Assert.Single(await h.NumbersOfAsync(h.Heading)).Name);
        Assert.Equal(7m, Assert.Single(await h.NumbersOfAsync(h.Elsewhere)).Value);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AValueForALaterDay_IsTheLatestOnTheNextRead(bool postgres)
    {
        await using var h = await NewAsync(postgres);
        await h.PutAsync(h.Pricing, "visits", "2026-11-23", "23");
        Assert.Equal(Day(23), Assert.Single(await h.NumbersOfAsync(h.Pricing)).Day);

        await h.PutAsync(h.Pricing, "visits", "2026-11-30", "30");

        Assert.Equal(new ReadinessNumberDto("visits", Day(30), 30m, 23m, null), Assert.Single(await h.NumbersOfAsync(h.Pricing)));
    }

    // ---- one area's history ----

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHistory_IsOldestFirstThenByName_AndNarrowsByNameAndByDays(bool postgres)
    {
        await using var h = await NewAsync(postgres);
        await h.PutAsync(h.Pricing, "visits", "2026-11-30", "30");
        await h.PutAsync(h.Pricing, "visits", "2026-11-01", "1");
        await h.PutAsync(h.Pricing, "signups", "2026-11-30", "3");
        await h.PutAsync(h.Pricing, "visits", "2026-11-08", "8.5");
        await h.PutAsync(h.Billing, "visits", "2026-11-08", "99");

        async Task<string[]> Read(string? name = null, string? from = null, string? to = null) =>
            (await h.HistoryAsync(h.Pricing, name, from, to)).Value!.Select(n => $"{n.Day.Day} {n.Name} {n.Value}").ToArray();

        Assert.Equal(["1 visits 1", "8 visits 8.5", "30 signups 3", "30 visits 30"], await Read());
        Assert.Equal(["30 signups 3"], await Read(name: "signups"));
        Assert.Equal(["8 visits 8.5", "30 signups 3", "30 visits 30"], await Read(from: "2026-11-08"));
        Assert.Equal(["1 visits 1", "8 visits 8.5"], await Read(to: "2026-11-08"));
        Assert.Equal(["8 visits 8.5"], await Read(from: "2026-11-08", to: "2026-11-08"));
        Assert.Equal(["30 visits 30"], await Read(name: "visits", from: "2026-11-09", to: "2026-11-30"));
        Assert.Empty(await Read(name: "nothing"));

        var row = (await h.HistoryAsync(h.Pricing, "signups", null, null)).Value!.Single();
        Assert.Equal(new AreaNumberDto(h.Pricing, "signups", Day(30), 3m, "a person", Now), row);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHistory_RefusesABadRangeInOneSentence(bool postgres)
    {
        await using var h = await NewAsync(postgres);

        async Task<string> Refusal(string? from, string? to) => Assert.IsType<string>(
            Assert.IsType<BadRequestObjectResult>((await h.HistoryAsync(h.Pricing, null, from, to)).Result).Value);

        Assert.Equal("from is after to", await Refusal("2026-11-09", "2026-11-08"));
        Assert.Equal("a day is written YYYY-MM-DD", await Refusal("yesterday", null));
        Assert.Equal("a day is written YYYY-MM-DD", await Refusal(null, "2026-02-30"));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHistory_OfAnAreaTheCallerCannotSee_IsNotFound(bool postgres)
    {
        await using var h = await NewAsync(postgres);
        await h.PutAsync(h.Pricing, "visits", "2026-11-30", "30");

        Assert.IsType<NotFoundResult>((await h.HistoryAsync(999_999, null, null, null)).Result);

        await using var scoped = h.NewContext(new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { h.B }) });
        var controller = new AreaNumbersController(scoped, Caller(), new FakeTimeProvider(Now));
        Assert.IsType<NotFoundResult>((await controller.GetNumbers(h.Pricing, null, null, null, default)).Result);
    }

    // ---- the harness ----

    private static DateOnly Day(int ofNovember) => new(2026, 11, ofNovember);

    private static StubCallerIdentity Caller() => new()
    {
        Person = new EfPerson { Name = "a person", CreatedAt = Now, UpdatedAt = Now },
    };

    private static async Task<Harness> NewAsync(bool postgres)
    {
        Skip.If(
            postgres && !HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the read's own SQL needs a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database.");

        var builder = new DbContextOptionsBuilder<HatchContext>();
        var options = postgres
            ? builder.UseNpgsql(await HatchDatabase.PrepareAsync()).Options
            : builder.UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var a = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var b = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        db.AddRange(a, b);
        await db.SaveChangesAsync();

        EfHatchArea Area(int project, string name, int position, long? parent = null) => new()
        {
            ProjectId = project, ParentId = parent, Name = name, Position = position,
            CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
        };
        var heading = Area(a.Id, "money", 1);
        db.Add(heading);
        await db.SaveChangesAsync();

        var pricing = Area(a.Id, "pricing", 1, heading.Id);
        var billing = Area(a.Id, "billing", 2, heading.Id);
        var elsewhere = Area(b.Id, "elsewhere", 1);
        db.AddRange(pricing, billing, elsewhere);
        await db.SaveChangesAsync();

        return new Harness(db, options)
        {
            B = b.Id,
            Heading = heading.Id,
            Pricing = pricing.Id,
            Billing = billing.Id,
            Elsewhere = elsewhere.Id,
        };
    }

    private sealed class Harness(HatchContext db, DbContextOptions<HatchContext> options) : IAsyncDisposable
    {
        public required int B { get; init; }
        public required long Heading { get; init; }
        public required long Pricing { get; init; }
        public required long Billing { get; init; }
        public required long Elsewhere { get; init; }

        /// <summary>A context of its own on the same rows, seeing what <paramref name="scope"/> allows.</summary>
        public HatchContext NewContext(RequestScope scope) => new(options, scope);

        private AreaNumbersController Numbers => new(db, Caller(), new FakeTimeProvider(Now));

        public async Task PutAsync(long area, string name, string day, string value) =>
            Assert.NotNull((await Numbers.PutNumber(area, name, day, new(JsonDocument.Parse(value).RootElement.Clone()), default)).Value);

        public Task<ActionResult<List<AreaNumberDto>>> HistoryAsync(long area, string? name, string? from, string? to) =>
            Numbers.GetNumbers(area, name, from, to, default);

        /// <summary>The area's numbers as <c>GET /api/readiness</c> answers them.</summary>
        public async Task<IReadOnlyList<ReadinessNumberDto>> NumbersOfAsync(long area)
        {
            var read = (await new ReadinessController(db, new StubActorDirectory(), new StubCallerIdentity(), new FakeTimeProvider(Now), RosterSeed.For(db, RosterSeed.NewAppDb()))
                .Get(null, null, default)).Value!;

            return read.Projects.SelectMany(p => p.Areas).Single(a => a.Id == area).Numbers!;
        }

        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
