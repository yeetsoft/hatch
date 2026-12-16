using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Whether the caller may press a project's own election - change who drives
/// it: an admin or an owner, signed in as a person, with the wall on; the
/// local person with the wall off; a key never.
/// </summary>
public class DriverPressTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task WithTheWallOff_TheLocalPersonMay_WithNoOwnerRow()
    {
        var h = await NewAsync(wallEnabled: false);
        var local = h.Actors.AddPerson("local");
        h.Actors.Me = local;

        var reach = await h.Press.ForAsync(default);

        Assert.True(reach.May(h.ProjectId));
    }

    [Fact]
    public async Task WithTheWallOn_AnOwner_May()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Me = ada;
        h.Caller.Person = Person(ada.Id, "Ada", PersonRole.User);
        await h.AddMemberAsync(ada.Id, ProjectMemberRole.Owner);

        var reach = await h.Press.ForAsync(default);

        Assert.True(reach.May(h.ProjectId));
    }

    [Fact]
    public async Task WithTheWallOn_ANonOwner_MayNot_AndGetsTheRefusal()
    {
        var h = await NewAsync();
        var bea = h.Actors.AddPerson("Bea");
        h.Actors.Me = bea;
        h.Caller.Person = Person(bea.Id, "Bea", PersonRole.User);

        var reach = await h.Press.ForAsync(default);

        Assert.False(reach.May(h.ProjectId));
        Assert.Equal("Only an owner of AER, or an admin, may change who drives it.", reach.Refusal("AER"));
    }

    [Fact]
    public async Task WithTheWallOn_AnAdmin_May_WithNoOwnerRow()
    {
        var h = await NewAsync();
        var admin = h.Actors.AddPerson("Admin");
        h.Actors.Me = admin;
        h.Caller.Person = Person(admin.Id, "Admin", PersonRole.Admin);

        var reach = await h.Press.ForAsync(default);

        Assert.True(reach.May(h.ProjectId));
    }

    /// <summary>A key is never a person, so it never may - even one whose owner is an admin.</summary>
    [Fact]
    public async Task AKey_MayNot_EvenAnAdminsOwnKey()
    {
        var h = await NewAsync();
        var claude = h.Actors.AddKey("Claude");
        h.Actors.Me = claude;
        h.Caller.ApiKey = new EfApiKey
        {
            Name = "Claude", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now,
            Owner = Person(Guid.NewGuid(), "Admin", PersonRole.Admin),
        };

        var reach = await h.Press.ForAsync(default);

        Assert.False(reach.May(h.ProjectId));
    }

    [Fact]
    public async Task MayAsync_AgreesWithForAsync()
    {
        var h = await NewAsync();
        var ada = h.Actors.AddPerson("Ada");
        h.Actors.Me = ada;
        h.Caller.Person = Person(ada.Id, "Ada", PersonRole.User);
        await h.AddMemberAsync(ada.Id, ProjectMemberRole.Owner);

        Assert.True(await h.Press.MayAsync(h.ProjectId, default));
    }

    private static EfPerson Person(Guid id, string name, PersonRole role) =>
        new() { Id = id, Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required StubCallerIdentity Caller { get; init; }
        public required DriverPress Press { get; init; }
        public required int ProjectId { get; init; }

        public async Task AddMemberAsync(Guid personId, string role)
        {
            Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = ProjectId, PersonId = personId, Role = role, CreatedAt = Now });
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Harness> NewAsync(bool wallEnabled = true)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(project);
        await db.SaveChangesAsync();

        var actors = new StubActorDirectory();
        var caller = new StubCallerIdentity();
        var auth = Options.Create(new AuthOptions { Enabled = wallEnabled });

        return new Harness
        {
            Db = db,
            Actors = actors,
            Caller = caller,
            Press = new DriverPress(db, actors, caller, auth),
            ProjectId = project.Id,
        };
    }
}
