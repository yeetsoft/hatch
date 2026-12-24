using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>PUT</c> and <c>DELETE /api/me/away</c>, wired against the in-memory database: the
/// person-only write, the row it leaves, its bounds, and the <see cref="MeDto"/> it answers.
/// </summary>
public class MeAwayControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);

    private const string NotAnAgent = "saying you are away is a person's own, not an agent's";

    [Fact]
    public async Task Setting_LandsOneRow_AnswersIt_AndGetMeReadsIt()
    {
        var h = New();
        var until = Now.AddDays(3);

        var answer = Value(await h.Controller.PutAway(new PutAwayRequest(until), default));

        Assert.Equal(until, answer.AwayUntil);
        var row = Assert.Single(await h.Db.PersonAways.ToListAsync());
        Assert.Equal(h.Person!.Id, row.PersonId);
        Assert.Equal(until, row.Until);
        Assert.Equal(Now, row.SetAt);

        Assert.Equal(until, Value(await h.Me().GetMe(default)).AwayUntil);
    }

    [Fact]
    public async Task ASecondWrite_ChangesTheSameRow()
    {
        var h = New();
        await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(3)), default);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var later = Now.AddDays(10);
        Value(await h.Controller.PutAway(new PutAwayRequest(later), default));

        var row = Assert.Single(await h.Db.PersonAways.ToListAsync());
        Assert.Equal(later, row.Until);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), row.SetAt);
    }

    [Fact]
    public async Task Setting_StartsASpell_AndASecondWriteWhileStillAway_KeepsItsStart()
    {
        var h = New();
        await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(3)), default);
        Assert.Equal(Now, Assert.Single(await h.Db.PersonAways.ToListAsync()).SpellStartedAt);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(10)), default);

        var row = Assert.Single(await h.Db.PersonAways.ToListAsync());
        Assert.Equal(Now, row.SpellStartedAt);
        Assert.Null(row.ReturnToldAt);
    }

    [Fact]
    public async Task SettingAgainAfterReturning_StartsAFreshSpell()
    {
        var h = New();
        await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(1)), default);
        await h.Controller.DeleteAway(default);

        h.Time.Advance(TimeSpan.FromDays(2));
        var restarted = Now + TimeSpan.FromDays(2);
        await h.Controller.PutAway(new PutAwayRequest(restarted.AddDays(1)), default);

        Assert.Equal(restarted, Assert.Single(await h.Db.PersonAways.ToListAsync()).SpellStartedAt);
    }

    [Fact]
    public async Task Clearing_EndsTheRowRatherThanRemovingIt_AndGetMeSaysNothing()
    {
        var h = New();
        await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(3)), default);

        var answer = Value(await h.Controller.DeleteAway(default));

        Assert.Null(answer.AwayUntil);
        var row = Assert.Single(await h.Db.PersonAways.ToListAsync());
        Assert.Equal(Now, row.Until);
        Assert.Equal(Now, row.SpellStartedAt);
        Assert.Null(Value(await h.Me().GetMe(default)).AwayUntil);
    }

    [Fact]
    public async Task ClearingWhenNotAway_IsNotAnError()
    {
        var h = New();

        Assert.Null(Value(await h.Controller.DeleteAway(default)).AwayUntil);
    }

    [Fact]
    public async Task OnceTheTimeHasPassed_GetMeSaysNothing_AndTheRowStays()
    {
        var h = New();
        await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(1)), default);

        h.Time.Advance(TimeSpan.FromDays(1));

        Assert.Null(Value(await h.Me().GetMe(default)).AwayUntil);
        Assert.Single(await h.Db.PersonAways.ToListAsync());
    }

    [Fact]
    public async Task ExactlySixtyDaysAhead_IsAllowed()
    {
        var h = New();
        var until = Now.AddDays(60);

        Assert.Equal(until, Value(await h.Controller.PutAway(new PutAwayRequest(until), default)).AwayUntil);
    }

    [Fact]
    public async Task MoreThanSixtyDaysAhead_IsA400NamingTheBound_AndWritesNothing()
    {
        var h = New();

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(60).AddSeconds(1)), default)).Result);

        Assert.Equal("away until must be no more than 60 days from now", refused.Value);
        Assert.Empty(await h.Db.PersonAways.ToListAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-86400)]
    public async Task ATimeNotAfterNow_IsA400_AndWritesNothing(int seconds)
    {
        var h = New();

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Controller.PutAway(new PutAwayRequest(Now.AddSeconds(seconds)), default)).Result);

        Assert.Equal("away until must be a time after now; to say you are back, clear it", refused.Value);
        Assert.Empty(await h.Db.PersonAways.ToListAsync());
    }

    [Fact]
    public async Task NoTime_IsA400()
    {
        var h = New();

        Assert.IsType<BadRequestObjectResult>((await h.Controller.PutAway(new PutAwayRequest(null), default)).Result);
        Assert.IsType<BadRequestObjectResult>((await h.Controller.PutAway(null!, default)).Result);
        Assert.Empty(await h.Db.PersonAways.ToListAsync());
    }

    [Fact]
    public async Task AKey_IsRefusedWithASentence_OnBothRoutes_AndWritesNothing()
    {
        var h = New(key: NewKey());

        var put = Assert.IsType<ObjectResult>((await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(1)), default)).Result);
        var delete = Assert.IsType<ObjectResult>((await h.Controller.DeleteAway(default)).Result);

        foreach (var refused in new[] { put, delete })
        {
            Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
            Assert.Equal(NotAnAgent, refused.Value);
        }

        Assert.Empty(await h.Db.PersonAways.ToListAsync());
    }

    [Fact]
    public async Task AKeyWithAPastTime_IsRefusedAsAKey_SoItNeverLearnsTheBounds()
    {
        var h = New(key: NewKey());

        var refused = Assert.IsType<ObjectResult>((await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(-1)), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(NotAnAgent, refused.Value);
    }

    [Fact]
    public async Task TheLocalPersonWithTheWallOff_Writes_KeyedByTheLocalPerson()
    {
        var h = New(local: new Actor(ActorKind.Person, LocalCaller.PersonId, "Ada"));

        var answer = Value(await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(2)), default));

        Assert.Equal("local", answer.Kind);
        Assert.Equal(Now.AddDays(2), answer.AwayUntil);
        Assert.Equal(LocalCaller.PersonId, Assert.Single(await h.Db.PersonAways.ToListAsync()).PersonId);
    }

    [Fact]
    public async Task WithNoPrincipalAtAll_IsRefusedWithASentence_NotThrown()
    {
        var h = New(nobody: true);

        var refused = Assert.IsType<ObjectResult>((await h.Controller.PutAway(new PutAwayRequest(Now.AddDays(1)), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Empty(await h.Db.PersonAways.ToListAsync());
    }

    private static EfApiKey NewKey() => new() { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

    private static Harness New(EfApiKey? key = null, Actor? local = null, bool nobody = false)
    {
        var db = MeScopeTests.NewContext();
        var time = new FakeTimeProvider(Now);

        var person = key is null && local is null && !nobody
            ? new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now }
            : null;

        var actors = new StubActorDirectory
        {
            Principal = nobody ? null
                : person is not null ? new Actor(ActorKind.Person, person.Id, person.Name)
                : local,
        };

        return new Harness(db, time, actors, person, local, key);
    }

    private sealed class Harness
    {
        private readonly MeScopeTests.StubCaller caller;

        public Harness(
            HatchContext db, FakeTimeProvider time, StubActorDirectory actors, EfPerson? person, Actor? local, EfApiKey? key)
        {
            Db = db;
            Time = time;
            Person = person;
            caller = new MeScopeTests.StubCaller(local, person, key);
            Controller = new MeAwayController(
                db, caller, actors, time, new StubSiteSettings(),
                new MeScopeTests.FixedScope(VisibleProjects.Everything),
                Options.Create(new AuthOptions { Enabled = false }));
        }

        public HatchContext Db { get; }
        public FakeTimeProvider Time { get; }
        public EfPerson? Person { get; }
        public MeAwayController Controller { get; }

        public MeController Me() =>
            new(caller, new StubSiteSettings(), new MeScopeTests.FixedScope(VisibleProjects.Everything),
                Options.Create(new AuthOptions { Enabled = false }), Db, Time);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
