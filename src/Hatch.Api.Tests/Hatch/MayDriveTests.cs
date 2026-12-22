using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="Runners.MayDriveAsync"/>: the driver election's person rule, asked of one person. It is the rule
/// <see cref="DriverWalk"/> applies to a runner's owner, so these cases are the same rows as the election's.
/// </summary>
public class MayDriveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private sealed class Rig
    {
        public required HatchContext Db { get; init; }
        public required int Project { get; init; }
        public required int OtherProject { get; init; }
        public Guid Owner { get; } = Guid.NewGuid();
        public Guid Approver { get; } = Guid.NewGuid();
        public Guid Stranger { get; } = Guid.NewGuid();

        public Runners Runners(bool wall) =>
            new(Options.Create(new HatchOptions()), Options.Create(new AuthOptions { Enabled = wall }), new StubHatchRevision());

        public Task<bool> MayAsync(bool wall, Guid? person, int? project = null) =>
            Runners(wall).MayDriveAsync(Db, project ?? Project, person, default);
    }

    private static async Task<Rig> NewAsync(bool owned = true)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var other = new EfHatchProject { Key = "OTH", Name = "Other", CreatedAt = Now };
        db.AddRange(project, other);
        await db.SaveChangesAsync();

        var rig = new Rig { Db = db, Project = project.Id, OtherProject = other.Id };
        if (owned)
        {
            db.ProjectMembers.AddRange(
                new EfHatchProjectMember { ProjectId = project.Id, PersonId = rig.Owner, Role = ProjectMemberRole.Owner, CreatedAt = Now },
                new EfHatchProjectMember { ProjectId = project.Id, PersonId = rig.Approver, Role = ProjectMemberRole.Approver, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        return rig;
    }

    [Fact]
    public async Task WithTheWallUp_AnOwnerAndAnApprover_MayDrive_AndOtherPeopleMayNot()
    {
        var rig = await NewAsync();

        Assert.True(await rig.MayAsync(wall: true, rig.Owner));
        Assert.True(await rig.MayAsync(wall: true, rig.Approver));
        Assert.False(await rig.MayAsync(wall: true, rig.Stranger));
        Assert.False(await rig.MayAsync(wall: true, null));
    }

    [Fact]
    public async Task WithTheWallUp_AProjectWithNoOwner_IsDrivenByAnybody()
    {
        var rig = await NewAsync(owned: false);

        Assert.True(await rig.MayAsync(wall: true, rig.Stranger));
        Assert.True(await rig.MayAsync(wall: true, null));
    }

    [Fact]
    public async Task WithTheWallUp_AnApproverWithNoOwnerAbove_DoesNotMakeTheProjectOwned()
    {
        var rig = await NewAsync(owned: false);
        rig.Db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = rig.Project, PersonId = rig.Approver, Role = ProjectMemberRole.Approver, CreatedAt = Now,
        });
        await rig.Db.SaveChangesAsync();

        Assert.True(await rig.MayAsync(wall: true, rig.Stranger));
    }

    [Fact]
    public async Task WithTheWallDown_AnybodyMayDrive_AnOwnedProjectIncluded()
    {
        var rig = await NewAsync();

        Assert.True(await rig.MayAsync(wall: false, rig.Stranger));
        Assert.True(await rig.MayAsync(wall: false, null));
    }

    [Fact]
    public async Task AnOwnerScopedOutOfTheProject_MayNotDrive_ButMayWhereTheirScopeNamesIt()
    {
        var rig = await NewAsync();
        rig.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = rig.Owner, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = Now });
        rig.Db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = rig.Owner, ProjectId = rig.OtherProject });
        await rig.Db.SaveChangesAsync();

        Assert.False(await rig.MayAsync(wall: true, rig.Owner));

        rig.Db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = rig.Owner, ProjectId = rig.Project });
        await rig.Db.SaveChangesAsync();

        Assert.True(await rig.MayAsync(wall: true, rig.Owner));
    }

    [Fact]
    public async Task AnOwnerWhoseScopeIsNone_MayNotDrive()
    {
        var rig = await NewAsync();
        rig.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = rig.Owner, Mode = PersonScopeMode.None, UpdatedBy = "test", UpdatedAt = Now });
        await rig.Db.SaveChangesAsync();

        Assert.False(await rig.MayAsync(wall: true, rig.Owner));
    }
}
