using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Whether the local person counts as a live setter for whoever is reading: a person, a runner's key, a job. It is
/// the local person only where nobody else could sign in, and that is the install's state, not the caller's.
/// </summary>
public class LocalSetterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A real directory over a real caller identity whose request carries a key that belongs to nobody.</summary>
    private static async Task<(ActorDirectory Actors, AppDbContext Db)> DirectoryAsync(
        bool wallOn = false, bool googleConfigured = false, bool enrolled = false, bool request = true)
    {
        var db = RosterSeed.NewAppDb();
        if (enrolled)
        {
            db.People.Add(new EfPerson { Name = "Grace", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now });
            await db.SaveChangesAsync();
        }

        var options = Options.Create(new AuthOptions
        {
            Enabled = wallOn,
            Google = new GoogleAuthOptions { ClientId = googleConfigured ? "id" : "", ClientSecret = googleConfigured ? "secret" : "" },
        });

        var context = new DefaultHttpContext();
        context.SetApiKey(new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now });
        var accessor = new HttpContextAccessor { HttpContext = request ? context : null };

        var auth = new StubAuthService { AnyPerson = enrolled };
        var settings = new StubSiteSettings();
        var caller = new CallerIdentity(accessor, auth, options, settings);

        return (new ActorDirectory(db, caller, new FakeTimeProvider(Now), settings, options), db);
    }

    [Fact]
    public async Task WithSignInOffAndNobodyEnrolled_TheLocalPersonIsTheSetter_ForAKey()
    {
        var (actors, _) = await DirectoryAsync();

        Assert.Equal(LocalCaller.PersonId, await actors.LocalSetterAsync(default));

        // The picker's list is a different question and stays as it was: a key is not offered the local person.
        Assert.DoesNotContain(await actors.LiveAsync(default), a => a.Id == LocalCaller.PersonId);
    }

    [Fact]
    public async Task WithAPersonEnrolled_NobodyIsTheLocalSetter()
    {
        var (actors, _) = await DirectoryAsync(enrolled: true);

        Assert.Null(await actors.LocalSetterAsync(default));
    }

    [Fact]
    public async Task WithGoogleSignInConfigured_NobodyIsTheLocalSetter()
    {
        var (actors, _) = await DirectoryAsync(googleConfigured: true);

        Assert.Null(await actors.LocalSetterAsync(default));
    }

    [Fact]
    public async Task WithTheWallOn_NobodyIsTheLocalSetter()
    {
        var (actors, _) = await DirectoryAsync(wallOn: true);

        Assert.Null(await actors.LocalSetterAsync(default));
    }

    [Fact]
    public async Task ForAJobWithNoRequest_TheLocalPersonIsTheSetter()
    {
        var (actors, _) = await DirectoryAsync(request: false);

        Assert.Equal(LocalCaller.PersonId, await actors.LocalSetterAsync(default));
    }
}
