using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The five routes under <c>/api/me/readiness-views</c>, wired against the in-memory database. None of them reads a
/// project: the controller takes no scope, and a view holds none.
/// </summary>
public class ReadinessViewsControllerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 3, 0, 0, TimeSpan.Zero);

    private const string NotAnAgent = "saved views are a person's own, not an agent's";
    private const string Taken = "you already have a view with that name";

    [Fact]
    public async Task AKey_IsRefusedOnEveryRoute_AndNeverLearnsWhatIsValid()
    {
        var h = New(key: new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now });

        await AssertRefused(h, NotAnAgent);
    }

    [Fact]
    public async Task WithNobodySignedIn_EveryRouteIsRefusedWithASentence()
    {
        var h = New(nobody: true);

        await AssertRefused(h, "saving a view needs somebody signed in");
    }

    [Fact]
    public async Task SaveListRenameRemove()
    {
        var h = New();

        var saved = Value(await h.Controller.PostView(new("  Stuck  ", "order=level&filter=Climbing"), default));

        var view = Assert.Single(saved.Views);
        Assert.Equal("Stuck", view.Name);
        Assert.Equal("filter=climbing&order=level", view.Query);
        Assert.Null(saved.Opens);
        Assert.Equal(view, Assert.Single(Value(await h.Controller.GetViews(default)).Views));

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var renamed = Value(await h.Controller.PatchView(view.Id, new("Moving", null), default));

        Assert.Equal(view with { Name = "Moving" }, Assert.Single(renamed.Views));
        var row = Assert.Single(await h.Db.PersonReadinessViews.ToListAsync());
        Assert.Equal("moving", row.NameKey);
        Assert.Equal(Now, row.CreatedAt);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), row.UpdatedAt);

        var cleared = Value(await h.Controller.PatchView(view.Id, new(null, ""), default));

        Assert.Equal(view with { Name = "Moving", Query = "" }, Assert.Single(cleared.Views));

        Assert.Empty(Value(await h.Controller.DeleteView(view.Id, default)).Views);
        Assert.Empty(await h.Db.PersonReadinessViews.ToListAsync());
    }

    [Fact]
    public async Task ViewsComeInTheOrderTheyWereSaved()
    {
        var h = New();
        await h.Controller.PostView(new("Zed", null), default);
        h.Time.Advance(TimeSpan.FromMinutes(1));

        var saved = Value(await h.Controller.PostView(new("Ada", null), default));

        Assert.Equal(["Zed", "Ada"], saved.Views.Select(v => v.Name));
    }

    [Fact]
    public async Task ADuplicateNameInAnyCase_IsA409_OnASaveAndOnARename()
    {
        var h = New();
        await h.Controller.PostView(new("Stuck", null), default);
        var other = Value(await h.Controller.PostView(new("Other", null), default)).Views.Single(v => v.Name == "Other");

        var again = Assert.IsType<ConflictObjectResult>((await h.Controller.PostView(new(" STUCK ", null), default)).Result);
        var renamed = Assert.IsType<ConflictObjectResult>(
            (await h.Controller.PatchView(other.Id, new("stuck", null), default)).Result);

        Assert.Equal(Taken, again.Value);
        Assert.Equal(Taken, renamed.Value);
        Assert.Equal(2, await h.Db.PersonReadinessViews.CountAsync());

        // Its own name in another case is a rename, not a clash.
        Assert.Contains(Value(await h.Controller.PatchView(other.Id, new("OTHER", null), default)).Views, v => v.Name == "OTHER");
    }

    [Fact]
    public async Task TheFiftyFirstView_IsA400()
    {
        var h = New();
        for (var i = 1; i <= 50; i++)
            Value(await h.Controller.PostView(new($"View {i}", null), default));

        var refused = Assert.IsType<BadRequestObjectResult>(
            (await h.Controller.PostView(new("View 51", null), default)).Result);

        Assert.Equal("a person may keep at most 50 views", refused.Value);
        Assert.Equal(50, await h.Db.PersonReadinessViews.CountAsync());
    }

    [Theory]
    [InlineData("Fine", "filter=stuck")]
    [InlineData("Fine", "filter=much-used-at-rest")]
    [InlineData("Fine", "page=2")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    [InlineData("1234567890123456789012345678901234567890123456789012345678901", "")]
    public async Task ABadValue_IsA400WithASentence_OnASaveAndOnAChange(string? name, string query)
    {
        var h = New();
        var view = Assert.Single(Value(await h.Controller.PostView(new("Kept", "filter=at-rest"), default)).Views);

        var saved = Assert.IsType<BadRequestObjectResult>((await h.Controller.PostView(new(name, query), default)).Result);
        var changed = Assert.IsType<BadRequestObjectResult>(
            (await h.Controller.PatchView(view.Id, new(name ?? " ", query), default)).Result);

        Assert.IsType<string>(saved.Value);
        Assert.IsType<string>(changed.Value);
        Assert.Equal(view, Assert.Single(Value(await h.Controller.GetViews(default)).Views));
    }

    [Fact]
    public async Task AMissingBody_OrAChangeNamingNothing_IsA400()
    {
        var h = New();
        var view = Assert.Single(Value(await h.Controller.PostView(new("Kept", null), default)).Views);

        Assert.IsType<BadRequestObjectResult>((await h.Controller.PostView(null!, default)).Result);
        Assert.IsType<BadRequestObjectResult>((await h.Controller.PatchView(view.Id, null!, default)).Result);
        Assert.IsType<BadRequestObjectResult>((await h.Controller.PatchView(view.Id, new(null, null), default)).Result);
        Assert.IsType<BadRequestObjectResult>((await h.Controller.PutOpens(null!, default)).Result);
    }

    [Fact]
    public async Task AnotherPersonsView_IsNeverListed_AndItsIdIsA404()
    {
        var h = New();
        var theirs = new EfHatchPersonReadinessView
        {
            Id = Guid.NewGuid(), PersonId = Guid.NewGuid(), Name = "Theirs", NameKey = "theirs", Query = "",
            CreatedAt = Now, UpdatedAt = Now,
        };
        h.Db.PersonReadinessViews.Add(theirs);
        await h.Db.SaveChangesAsync();

        Assert.Empty(Value(await h.Controller.GetViews(default)).Views);
        Assert.IsType<NotFoundResult>((await h.Controller.PatchView(theirs.Id, new("Mine", null), default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.DeleteView(theirs.Id, default)).Result);
        Assert.IsType<NotFoundResult>((await h.Controller.DeleteView(Guid.NewGuid(), default)).Result);
        var opened = Assert.IsType<BadRequestObjectResult>(
            (await h.Controller.PutOpens(new($"saved:{theirs.Id}"), default)).Result);

        Assert.Equal("that saved view is not one of yours", opened.Value);
        Assert.Equal("Theirs", Assert.Single(await h.Db.PersonReadinessViews.ToListAsync()).Name);
        // The same name is free to another person.
        Assert.Single(Value(await h.Controller.PostView(new("Theirs", null), default)).Views);
    }

    [Fact]
    public async Task RemovingTheOpeningView_ClearsOpens_AndRemovingAnotherLeavesIt()
    {
        var h = New();
        var first = Assert.Single(Value(await h.Controller.PostView(new("First", null), default)).Views);
        var second = Value(await h.Controller.PostView(new("Second", null), default)).Views.Single(v => v.Name == "Second");

        var chosen = Value(await h.Controller.PutOpens(new($"saved:{first.Id.ToString().ToUpperInvariant()}"), default));
        Assert.Equal($"saved:{first.Id}", chosen.Opens);

        Assert.Equal($"saved:{first.Id}", Value(await h.Controller.DeleteView(second.Id, default)).Opens);
        Assert.Null(Value(await h.Controller.DeleteView(first.Id, default)).Opens);
        Assert.Empty(await h.Db.PersonReadinessOpens.ToListAsync());
    }

    [Fact]
    public async Task ABuiltChoiceIsKept_NullClearsIt_AndAnUnknownWordIsA400()
    {
        var h = New();

        Assert.Equal("built:climbing", Value(await h.Controller.PutOpens(new("built:climbing"), default)).Opens);
        var refused = Assert.IsType<BadRequestObjectResult>((await h.Controller.PutOpens(new("bogus"), default)).Result);
        Assert.Equal("the list opens with saved:<id>, built:<slug> or null", refused.Value);
        Assert.Equal("built:climbing", Value(await h.Controller.GetViews(default)).Opens);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("built:at-rest", Value(await h.Controller.PutOpens(new("built:at-rest"), default)).Opens);
        Assert.Equal(Now + TimeSpan.FromMinutes(1), Assert.Single(await h.Db.PersonReadinessOpens.ToListAsync()).UpdatedAt);

        Assert.Null(Value(await h.Controller.PutOpens(new(null), default)).Opens);
        Assert.Empty(await h.Db.PersonReadinessOpens.ToListAsync());
    }

    private static async Task AssertRefused(Harness h, string sentence)
    {
        var id = Guid.NewGuid();
        ActionResult?[] answers =
        [
            (await h.Controller.GetViews(default)).Result,
            (await h.Controller.PostView(new("", "page=2"), default)).Result,
            (await h.Controller.PatchView(id, new(null, null), default)).Result,
            (await h.Controller.DeleteView(id, default)).Result,
            (await h.Controller.PutOpens(new("bogus"), default)).Result,
        ];

        foreach (var answer in answers)
        {
            var refused = Assert.IsType<ObjectResult>(answer);
            Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
            Assert.Equal(sentence, refused.Value);
        }

        Assert.Empty(await h.Db.PersonReadinessViews.ToListAsync());
        Assert.Empty(await h.Db.PersonReadinessOpens.ToListAsync());
    }

    /// <summary>A signed-in person by default; a key or nobody on request.</summary>
    private static Harness New(EfApiKey? key = null, bool nobody = false)
    {
        var db = MeScopeTests.NewContext();
        var time = new FakeTimeProvider(Now);

        var person = key is null && !nobody
            ? new EfPerson { Id = Guid.NewGuid(), Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now }
            : null;

        var actors = new StubActorDirectory
        {
            Principal = person is null ? null : new Actor(ActorKind.Person, person.Id, person.Name),
        };

        var controller = new MeReadinessViewsController(db, new MeScopeTests.StubCaller(null, person, key), actors, time);

        return new Harness(db, time, controller);
    }

    private sealed record Harness(HatchContext Db, FakeTimeProvider Time, MeReadinessViewsController Controller);

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");
}
