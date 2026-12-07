using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>PUT /api/me/clock</c>, wired against the in-memory database: the
/// person-only write, the row it leaves, and the <see cref="MeDto"/> it answers.
/// </summary>
public class MeClockControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);

    private const string NotAnAgent = "turning the clock off is a person's own, not an agent's";
    private const string NeedsSomebody = "turning the clock off needs somebody signed in";
    private const string BothForms = "the clock is set with on: true or on: false";

    [Fact]
    public async Task TurningItOff_LandsOneRow_AnswersIt_AndGetMeReadsIt()
    {
        var h = New();

        var answer = Value(await h.Controller.PutClock(new PutClockRequest(false), default));

        Assert.False(answer.Clock);
        var row = Assert.Single(await h.Db.PersonClocks.ToListAsync());
        Assert.Equal(h.Person!.Id, row.PersonId);
        Assert.False(row.ClockOn);
        Assert.Equal(Now, row.UpdatedAt);

        Assert.False(Value(await h.Me().GetMe(default)).Clock);
    }

    [Fact]
    public async Task TurningItOnAgain_ChangesTheSameRow()
    {
        var h = New();
        await h.Controller.PutClock(new PutClockRequest(false), default);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var answer = Value(await h.Controller.PutClock(new PutClockRequest(true), default));

        Assert.True(answer.Clock);
        var row = Assert.Single(await h.Db.PersonClocks.ToListAsync());
        Assert.True(row.ClockOn);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), row.UpdatedAt);
    }

    [Fact]
    public async Task ASecondWriteOfTheSameValue_ChangesNothingButTheTime()
    {
        var h = New();
        await h.Controller.PutClock(new PutClockRequest(false), default);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var answer = Value(await h.Controller.PutClock(new PutClockRequest(false), default));

        Assert.False(answer.Clock);
        var row = Assert.Single(await h.Db.PersonClocks.ToListAsync());
        Assert.False(row.ClockOn);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), row.UpdatedAt);
    }

    [Fact]
    public async Task OnForSomebodyWithNoRow_CreatesAnOnRow()
    {
        var h = New();

        var answer = Value(await h.Controller.PutClock(new PutClockRequest(true), default));

        Assert.True(answer.Clock);
        Assert.True(Assert.Single(await h.Db.PersonClocks.ToListAsync()).ClockOn);
    }

    [Fact]
    public async Task NobodyElsesSettingMoves()
    {
        var h = New();
        var other = Guid.NewGuid();
        h.Db.PersonClocks.Add(new EfHatchPersonClock { PersonId = other, ClockOn = true, UpdatedAt = Now.AddDays(-1) });
        await h.Db.SaveChangesAsync();

        await h.Controller.PutClock(new PutClockRequest(false), default);

        var theirs = await h.Db.PersonClocks.SingleAsync(c => c.PersonId == other);
        Assert.True(theirs.ClockOn);
        Assert.Equal(Now.AddDays(-1), theirs.UpdatedAt);
        Assert.Equal(2, await h.Db.PersonClocks.CountAsync());
    }

    [Fact]
    public async Task AKey_IsRefusedWithASentence_AndWritesNothing()
    {
        var h = New(key: NewKey());

        var refused = Assert.IsType<ObjectResult>((await h.Controller.PutClock(new PutClockRequest(false), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(NotAnAgent, refused.Value);
        Assert.Empty(await h.Db.PersonClocks.ToListAsync());
    }

    [Fact]
    public async Task AKeyWithNoBoolean_IsRefusedAsAKey_SoItNeverLearnsWhatIsValid()
    {
        var h = New(key: NewKey());

        var refused = Assert.IsType<ObjectResult>((await h.Controller.PutClock(new PutClockRequest(null), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(NotAnAgent, refused.Value);
    }

    [Fact]
    public async Task ARunnerWithNoKeyThatNamesItself_IsRefusedAsAnAgent()
    {
        var h = New(program: true);

        var refused = Assert.IsType<ObjectResult>((await h.Controller.PutClock(new PutClockRequest(false), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(NotAnAgent, refused.Value);
        Assert.Empty(await h.Db.PersonClocks.ToListAsync());
    }

    [Fact]
    public async Task WithNoPrincipalAtAll_IsRefusedWithASentence_NotThrown()
    {
        var h = New(nobody: true);

        var refused = Assert.IsType<ObjectResult>((await h.Controller.PutClock(new PutClockRequest(false), default)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        Assert.Equal(NeedsSomebody, refused.Value);
        Assert.Empty(await h.Db.PersonClocks.ToListAsync());
    }

    [Fact]
    public async Task NoBoolean_IsA400NamingBothForms_AndWritesNothing()
    {
        var h = New();

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Controller.PutClock(new PutClockRequest(null), default)).Result);

        Assert.Equal(BothForms, refused.Value);
        Assert.Empty(await h.Db.PersonClocks.ToListAsync());
    }

    [Fact]
    public async Task ANullBody_IsA400_AndWritesNothing()
    {
        var h = New();

        var refused = Assert.IsType<BadRequestObjectResult>((await h.Controller.PutClock(null!, default)).Result);

        Assert.Equal(BothForms, refused.Value);
        Assert.Empty(await h.Db.PersonClocks.ToListAsync());
    }

    [Fact]
    public async Task TheLocalPersonWithTheWallOff_Writes_KeyedByTheLocalPerson()
    {
        var local = new Actor(ActorKind.Person, LocalCaller.PersonId, "Ada");
        var h = New(local: local);

        var answer = Value(await h.Controller.PutClock(new PutClockRequest(false), default));

        Assert.Equal("local", answer.Kind);
        Assert.False(answer.Clock);
        Assert.Equal(LocalCaller.PersonId, Assert.Single(await h.Db.PersonClocks.ToListAsync()).PersonId);
    }

    private static EfApiKey NewKey() => new() { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

    /// <summary>A signed-in person by default; a key, the local person, a keyless runner, or nobody on request.</summary>
    private static Harness New(EfApiKey? key = null, Actor? local = null, bool nobody = false, bool program = false)
    {
        var db = MeScopeTests.NewContext();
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

        return new Harness(db, time, actors, person, local, key, program);
    }

    private sealed class Harness
    {
        private readonly ICallerIdentity caller;

        public Harness(
            HatchContext db, FakeTimeProvider time, StubActorDirectory actors, EfPerson? person, Actor? local, EfApiKey? key, bool program)
        {
            Db = db;
            Time = time;
            Person = person;
            // A runner with no key that names itself is a program the caller identity can see and no key backs.
            caller = program
                ? new StubCallerIdentity { Local = new Actor(ActorKind.Key, Guid.NewGuid(), "Riker-MBP") }
                : new MeScopeTests.StubCaller(local, person, key);
            Controller = new MeClockController(
                db, caller, actors, time, new StubSiteSettings(),
                new MeScopeTests.FixedScope(VisibleProjects.Everything),
                Options.Create(new AuthOptions { Enabled = false }));
        }

        public HatchContext Db { get; }
        public FakeTimeProvider Time { get; }
        public EfPerson? Person { get; }
        public MeClockController Controller { get; }

        public MeController Me() =>
            new(caller, new StubSiteSettings(), new MeScopeTests.FixedScope(VisibleProjects.Everything),
                Options.Create(new AuthOptions { Enabled = false }), Db);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
