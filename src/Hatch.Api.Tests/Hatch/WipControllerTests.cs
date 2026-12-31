using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The WIP section: what the limit and the flagged columns round-trip to, the
/// three refusals, and the one property the control surface rests on - that an
/// agent cannot raise its own ceiling.
/// </summary>
public class WipControllerTests
{
    // ---- The one narrowing ----

    [Fact]
    public void TheRoutesAcceptKeysTheWayTheClaimAndTheRunnerBoundDo()
    {
        Assert.True(Guard(nameof(WipController.GetWip))!.AcceptKey);

        var put = Guard(nameof(WipController.PutWip));
        Assert.NotNull(put);
        Assert.False(put.AcceptKey);

        // No class-level attribute for the PUT to inherit a key acceptance from.
        Assert.Empty(typeof(WipController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    [Fact]
    public async Task AProgramCaller_IsRefusedOnThePutAndWritesNothing()
    {
        var h = await NewAsync(program: true);

        var refusal = await h.Wip.PutWip(new WipSectionRequest(Limit: "5"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Null(StoryLimit(await h.GetAsync()));
    }

    [Fact]
    public async Task AKeylessRunnerWhereTheWallIsOff_IsTheSame403()
    {
        var h = await NewAsync();
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");

        var refusal = await h.Wip.PutWip(new WipSectionRequest(Limit: "5"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Null(StoryLimit(await h.GetAsync()));
    }

    // ---- The limit ----

    [Fact]
    public async Task TheLimitIsSetReadBackAndClearedWithAnEmptyString()
    {
        var h = await NewAsync();

        var set = await h.PutAsync(new WipSectionRequest(Limit: "5"));
        Assert.Equal(5, StoryLimit(set));
        Assert.Equal(5, StoryLimit(await h.GetAsync()));

        var cleared = await h.PutAsync(new WipSectionRequest(Limit: ""));
        Assert.Null(StoryLimit(cleared));
        Assert.Null(StoryLimit(await h.GetAsync()));
    }

    [Fact]
    public async Task AWholeNumberBelowOne_IsRefusedWithASentence()
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(Limit: "0"), default);

        Assert.Equal("a WIP limit is a whole number of one or more, or a whole multiple of runners like 3x - not \"0\"", BadRequestValue(result.Result));
        Assert.Null(StoryLimit(await h.GetAsync()));
    }

    [Theory]
    [InlineData("30", 30, null)]
    [InlineData("3x", 3, 3)]
    [InlineData("3 x", 3, 3)]
    [InlineData("3×", 3, 3)]
    [InlineData("3 x runners", 3, 3)]
    [InlineData(" 3 X Runner ", 3, 3)]
    public async Task TheAcceptedForms_ReadBackWithTheMultipleOrWithout(string field, int limit, int? perRunner)
    {
        var h = await NewAsync();

        var set = await h.PutAsync(new WipSectionRequest(Limit: field));

        Assert.Equal((limit, perRunner), (set.Slices[0].Limit, set.Slices[0].PerRunner));
        var read = await h.GetAsync();
        Assert.Equal((limit, perRunner), (read.Slices[0].Limit, read.Slices[0].PerRunner));
        Assert.Equal(perRunner is null ? null : 0, read.Slices[0].Runners);
    }

    [Theory]
    [InlineData("0x")]
    [InlineData("1.5x")]
    [InlineData("x")]
    [InlineData("-2x")]
    [InlineData("3 x robots")]
    public async Task TheRefusedForms_AreRefusedWithASentenceAndWriteNothing(string bad)
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(Limit: bad), default);

        Assert.Equal(
            $"a WIP limit is a whole number of one or more, or a whole multiple of runners like 3x - not \"{bad.Trim()}\"",
            BadRequestValue(result.Result));
        Assert.Empty(await h.Db.WipLimits.ToListAsync());
    }

    [Fact]
    public async Task TheEpicLimit_TakesAMultipleToo()
    {
        var h = await NewAsync();

        var set = await h.PutAsync(new WipSectionRequest(EpicLimit: "2x"));

        Assert.Equal((2, 2), (set.Slices[1].Limit, set.Slices[1].PerRunner));
    }

    [Fact]
    public async Task SwitchingAFixedLimitToAMultipleAndBack_ChangesTheRowInPlace()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(Limit: "3"));

        var multiple = await h.PutAsync(new WipSectionRequest(Limit: "3x"));
        Assert.Equal((3, 3), (multiple.Slices[0].Limit, multiple.Slices[0].PerRunner));
        Assert.Equal(3, (await h.Db.WipLimits.SingleAsync()).PerRunner);

        var fixedAgain = await h.PutAsync(new WipSectionRequest(Limit: "3"));
        Assert.Equal((3, null), (fixedAgain.Slices[0].Limit, fixedAgain.Slices[0].PerRunner));
        Assert.Null((await h.Db.WipLimits.SingleAsync()).PerRunner);
    }

    [Fact]
    public async Task ResendingTheSameLimit_KeepsTheRowsIdAndWritesNothing()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(Limit: "5"));
        var idBefore = await h.Db.WipLimits.Select(w => w.Id).SingleAsync();

        await h.PutAsync(new WipSectionRequest(Limit: "5"));
        var idAfter = await h.Db.WipLimits.Select(w => w.Id).SingleAsync();

        Assert.Equal(idBefore, idAfter);
    }

    // ---- The epic limit ----

    [Fact]
    public async Task TheEpicLimitIsSetReadBackAndClearedWithAnEmptyString()
    {
        var h = await NewAsync();

        var set = await h.PutAsync(new WipSectionRequest(EpicLimit: "2"));
        Assert.Equal(2, EpicLimit(set));
        Assert.Equal(2, EpicLimit(await h.GetAsync()));

        var cleared = await h.PutAsync(new WipSectionRequest(EpicLimit: ""));
        Assert.Null(EpicLimit(cleared));
        Assert.Null(EpicLimit(await h.GetAsync()));
    }

    [Fact]
    public async Task SettingTheEpicLimitLeavesTheStoryAndBugLimitAlone()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(Limit: "5"));

        var result = await h.PutAsync(new WipSectionRequest(EpicLimit: "2"));

        Assert.Equal(5, StoryLimit(result));
        Assert.Equal(2, EpicLimit(result));
    }

    [Fact]
    public async Task AnEpicLimitBelowOne_IsRefusedNamingTheEpicLimitAndWritesNothing()
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(EpicLimit: "0"), default);

        Assert.Equal("an epic limit is a whole number of one or more, or a whole multiple of runners like 3x - not \"0\"", BadRequestValue(result.Result));
        Assert.Null(EpicLimit(await h.GetAsync()));
    }

    [Fact]
    public async Task AGoodLimitBesideABadEpicLimit_ChangesNeither()
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(Limit: "5", EpicLimit: "x"), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Null(StoryLimit(await h.GetAsync()));
        Assert.Null(EpicLimit(await h.GetAsync()));
    }

    // ---- The section ----

    [Fact]
    public async Task AnAbsentFieldIsLeftAlone()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(Limit: "5", StatusIds: [h.InProgress]));

        var result = await h.PutAsync(new WipSectionRequest());

        Assert.Equal(5, StoryLimit(result));
        Assert.Equal([h.InProgress], result.StatusIds);
    }

    [Fact]
    public async Task AnEmptyArrayClearsTheSection()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(StatusIds: [h.InProgress, h.InReview]));

        var result = await h.PutAsync(new WipSectionRequest(StatusIds: []));

        Assert.Empty(result.StatusIds);
    }

    [Fact]
    public async Task DuplicateIdsCollapse()
    {
        var h = await NewAsync();

        var result = await h.PutAsync(new WipSectionRequest(StatusIds: [h.InProgress, h.InProgress]));

        Assert.Equal([h.InProgress], result.StatusIds);
    }

    [Fact]
    public async Task AColumnThatDoesNotExist_IsRefusedWithItsId()
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(StatusIds: [99999]), default);

        Assert.Equal("there is no column 99999", BadRequestValue(result.Result));
        Assert.Empty((await h.GetAsync()).StatusIds);
    }

    [Fact]
    public async Task ADeferredColumn_IsRefusedByName()
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(StatusIds: [h.Shelved]), default);

        Assert.Equal("\"shelved\" is deferred - shelved work is never in progress", BadRequestValue(result.Result));
        Assert.Empty((await h.GetAsync()).StatusIds);
    }

    [Fact]
    public async Task ATerminalColumn_IsRefusedByName()
    {
        var h = await NewAsync();

        var result = await h.Wip.PutWip(new WipSectionRequest(StatusIds: [h.Done]), default);

        Assert.Equal("\"done\" is a done column - shipped work is never in progress", BadRequestValue(result.Result));
        Assert.Empty((await h.GetAsync()).StatusIds);
    }

    [Fact]
    public async Task ARefusedStatusIds_LeavesAGoodLimitUntouchedToo()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(Limit: "3"));

        var result = await h.Wip.PutWip(new WipSectionRequest(Limit: "10", StatusIds: [h.Done]), default);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(3, StoryLimit(await h.GetAsync()));
    }

    [Fact]
    public async Task AStrandedFlagOnAColumnThatHasBecomeDeferred_IsLeftOutOfTheReadAndClearedByTheNextWrite()
    {
        var h = await NewAsync();
        await h.PutAsync(new WipSectionRequest(StatusIds: [h.InReview]));

        // The column becomes deferred underneath the section, the way an
        // edit on the Statuses page would.
        var row = await h.Db.Statuses.SingleAsync(s => s.Id == h.InReview);
        row.IsDeferred = true;
        await h.Db.SaveChangesAsync();

        Assert.DoesNotContain(h.InReview, (await h.GetAsync()).StatusIds);
        Assert.True((await h.Db.Statuses.AsNoTracking().SingleAsync(s => s.Id == h.InReview)).IsWip);

        await h.PutAsync(new WipSectionRequest(StatusIds: [h.InProgress]));

        Assert.False((await h.Db.Statuses.AsNoTracking().SingleAsync(s => s.Id == h.InReview)).IsWip);
    }

    [Fact]
    public async Task TheReadIsInBoardOrder()
    {
        var h = await NewAsync();

        var result = await h.PutAsync(new WipSectionRequest(StatusIds: [h.InReview, h.InProgress]));

        Assert.Equal([h.InProgress, h.InReview], result.StatusIds);
    }

    [Fact]
    public async Task TheReadNamesBothSlicesInOrder()
    {
        var h = await NewAsync();

        var result = await h.GetAsync();

        Assert.Equal(2, result.Slices.Count);
        Assert.Equal(["story", "bug"], result.Slices[0].Types);
        Assert.Equal(["epic"], result.Slices[1].Types);
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 28, 12, 0, 0, TimeSpan.Zero);

    private static int? StoryLimit(WipSectionDto dto) => dto.Slices[0].Limit;

    private static int? EpicLimit(WipSectionDto dto) => dto.Slices[1].Limit;

    private static string BadRequestValue(ActionResult? result) =>
        Assert.IsType<BadRequestObjectResult>(result).Value as string ?? "";

    private static RequireRoleAttribute? Guard(string method) =>
        typeof(WipController).GetMethod(method)!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

    private sealed class Harness
    {
        public required WipController Wip { get; init; }
        public required HatchContext Db { get; init; }
        public required StubCaller Caller { get; init; }
        public required int InProgress { get; init; }
        public required int InReview { get; init; }
        public required int Done { get; init; }
        public required int Shelved { get; init; }

        public async Task<WipSectionDto> GetAsync() => Value(await Wip.GetWip(default));

        public async Task<WipSectionDto> PutAsync(WipSectionRequest request) => Value(await Wip.PutWip(request, default));

        private static T Value<T>(ActionResult<T> result) =>
            result.Value ?? throw new InvalidOperationException("expected a value, got a refusal");
    }

    private static async Task<Harness> NewAsync(bool program = false)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        var inProgress = new EfHatchStatus { Name = "in progress", SortOrder = 20 };
        var inReview = new EfHatchStatus { Name = "in review", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        db.AddRange(todo, inProgress, inReview, done, shelved);
        await db.SaveChangesAsync();

        var caller = program
            ? new StubCaller
            {
                Key = new EfApiKey
                {
                    Name = "hatch",
                    Hash = [1],
                    Prefix = "hatch_ak_x",
                    CreatedAt = Now,
                },
            }
            : new StubCaller { Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now } };

        return new Harness
        {
            Wip = new WipController(db, caller),
            Db = db,
            Caller = caller,
            InProgress = inProgress.Id,
            InReview = inReview.Id,
            Done = done.Id,
            Shelved = shelved.Id,
        };
    }

    /// <summary>Whoever is holding the phone: a person, the key an agent carries, or a keyless runner where the wall is off.</summary>
    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; init; }

        public EfApiKey? Key { get; set; }

        public Actor? Local { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }
}
