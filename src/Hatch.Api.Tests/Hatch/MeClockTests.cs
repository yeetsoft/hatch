using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <c>GET /api/me</c> says of the caller's clock: their own row, their
/// owner's for a key, and on wherever there is no row to read.
/// </summary>
public class MeClockTests
{
    [Fact]
    public async Task APersonWithNoRow_ReadsOn()
    {
        var me = await MeAsync(person: NewPerson());

        Assert.Equal("person", me.Kind);
        Assert.True(me.Clock);
    }

    [Fact]
    public async Task APersonWithAnOffRow_ReadsOff_AndAnOnRow_ReadsOn()
    {
        var off = NewPerson();
        var on = NewPerson();
        var db = await WithRowsAsync((off.Id, false), (on.Id, true));

        Assert.False((await MeAsync(person: off, db: db)).Clock);
        Assert.True((await MeAsync(person: on, db: db)).Clock);
    }

    [Fact]
    public async Task AKey_ReadsItsOwnersRow_AndNobodyElses()
    {
        var owner = NewPerson();
        var other = NewPerson();
        var db = await WithRowsAsync((owner.Id, false), (other.Id, true));

        var me = await MeAsync(key: NewKey(owner), db: db, enabled: true);

        Assert.Equal("key", me.Kind);
        Assert.False(me.Clock);
    }

    [Fact]
    public async Task AKeyWithNoOwner_ReadsOn_EvenWhereOthersHaveOffRows()
    {
        var db = await WithRowsAsync((Guid.NewGuid(), false));

        var me = await MeAsync(key: NewKey(owner: null), db: db, enabled: true);

        Assert.True(me.Clock);
    }

    [Fact]
    public async Task TheLocalPerson_ReadsOnWithNoRow_AndTheirOwnRowOtherwise()
    {
        var local = new Actor(ActorKind.Person, LocalCaller.PersonId, "Ada");

        var fresh = await MeAsync(local: local);
        Assert.Equal("local", fresh.Kind);
        Assert.True(fresh.Clock);

        var db = await WithRowsAsync((LocalCaller.PersonId, false));
        Assert.False((await MeAsync(local: local, db: db)).Clock);
    }

    [Fact]
    public async Task NobodyAtAll_ReadsOn_EvenWhereTheLocalPersonHasAnOffRow()
    {
        var db = await WithRowsAsync((LocalCaller.PersonId, false));

        var me = await MeAsync(db: db);

        Assert.Equal("none", me.Kind);
        Assert.True(me.Clock);
    }

    private static async Task<MeDto> MeAsync(
        Actor? local = null, EfPerson? person = null, EfApiKey? key = null, bool enabled = false,
        HatchContext? db = null)
    {
        var result = await MeScopeTests.Controller(VisibleProjects.Everything, local, person, key, enabled, db).GetMe(default);
        return result.Value ?? throw new InvalidOperationException("expected a value");
    }

    private static EfPerson NewPerson() =>
        new() { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = default, UpdatedAt = default };

    private static EfApiKey NewKey(EfPerson? owner) =>
        new()
        {
            Name = "Runner", Prefix = "p", Hash = [], CreatedAt = default,
            Owner = owner, OwnerPersonId = owner?.Id,
        };

    private static async Task<HatchContext> WithRowsAsync(params (Guid PersonId, bool On)[] rows)
    {
        var db = MeScopeTests.NewContext();
        foreach (var (personId, on) in rows)
            db.PersonClocks.Add(new EfHatchPersonClock { PersonId = personId, ClockOn = on, UpdatedAt = DateTimeOffset.UnixEpoch });
        await db.SaveChangesAsync();
        return db;
    }
}
