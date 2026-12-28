using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static Hatch.Api.Tests.Hatch.ConversationTakeoverTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the board says of a runner a conversation holds (HA-3606): who holds it, who may give it
/// back, and that its loop is no longer a live runner. The takeover's own rules are
/// <see cref="ConversationTakeoverTests"/>'; this borrows its harness.
///
/// <para>Postgres, for the reason that class is. Skipped without <c>HATCH_TEST_DATABASE_URL</c>.</para>
/// </summary>
public class RunnerTakeoverReadTests
{
    private static async Task<RunnerDto> RunnerAsync(Harness h, string name = "mine") =>
        (await h.RunnersController().GetRunners(default)).Value!.Single(r => r.Name == name);

    private static async Task<RunnerDto> OneAsync(Harness h, string name = "mine") =>
        (await h.RunnersController().GetRunner(name, default)).Value!;

    // ---- the read ----

    [SkippableFact(Timeout = 120_000)]
    public async Task AHeldTakeover_ShowsOnTheRunner_AnAskedOneAndAnEndedOneDoNot()
    {
        await using var h = await NewAsync();
        h.Actors.AddPerson("Ann", h.Ann.Id);
        var (key, id) = await h.StartedAsync();
        Assert.Null((await RunnerAsync(h)).TakenOver);

        // Asked for: the loop has not stood down, so nothing holds the machine yet.
        Assert.Equal(204, Code(await h.TakeAsync(id)));
        Assert.Null((await RunnerAsync(h)).TakenOver);
        var takeover = Assert.Single(await h.TakeoversAsync());
        Assert.Equal(204, Code(await h.Loop(key).Standing(takeover.Id, new(One), default)));

        var held = Assert.IsType<RunnerTakenOverDto>((await RunnerAsync(h)).TakenOver);
        Assert.Equal(("Ann", "held", true, id), (held.By, held.State, held.CanGiveBack, held.ConversationId));
        Assert.Equal(Assert.Single(await h.TakeoversAsync()).HeldAt, held.Since);
        Assert.Equal(held, (await OneAsync(h)).TakenOver);

        // Given back: still its loops' to put right, so it reads as returning, with the same start.
        Assert.Equal(204, Code(await h.Takeover().Give(id, default)));
        var returning = Assert.IsType<RunnerTakenOverDto>((await RunnerAsync(h)).TakenOver);
        Assert.Equal(("returning", held.Since), (returning.State, returning.Since));

        Assert.Equal(204, Code(await h.Loop(key).Returned(takeover.Id, new(One, ""), default)));
        Assert.Null((await RunnerAsync(h)).TakenOver);
        Assert.Null((await OneAsync(h)).TakenOver);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task ATakeover_WhoseConversationHasNoPerson_ReadsAsSomeone()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        // Nobody is in the directory to name.
        Assert.Equal("someone", (await RunnerAsync(h)).TakenOver!.By);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task CanGiveBack_IsTheOwnersAndAnAdminsAlone_AndTheConversationIsThePersonsAlone()
    {
        await using var h = await NewAsync();
        h.Actors.AddPerson("Ann", h.Ann.Id);
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        h.As(h.Ann);
        var own = (await RunnerAsync(h)).TakenOver!;
        Assert.Equal((true, id), (own.CanGiveBack, own.ConversationId));

        h.As(h.Admin);
        var admin = (await RunnerAsync(h)).TakenOver!;
        Assert.Equal((true, (Guid?)null, (string?)null), (admin.CanGiveBack, admin.ConversationId, admin.ConversationTitle));
        Assert.Equal("Ann", admin.By);

        h.As(h.Bob);
        var other = (await RunnerAsync(h)).TakenOver!;
        Assert.Equal((false, (Guid?)null, (string?)null), (other.CanGiveBack, other.ConversationId, other.ConversationTitle));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AKey_NeverGivesBack_WithTheWallOnOrOff_AndSeesNeitherTheIdNorTheTitle()
    {
        await using var h = await NewAsync();
        h.Actors.AddPerson("Ann", h.Ann.Id);
        h.Actors.Principal = new Actor(ActorKind.Person, h.Ann.Id, "Ann");
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        h.As(null);
        h.Caller.ApiKey = key;
        var onTheWall = (await RunnerAsync(h)).TakenOver!;
        Assert.Equal((false, (Guid?)null, (string?)null), (onTheWall.CanGiveBack, onTheWall.ConversationId, onTheWall.ConversationTitle));

        // With the wall off nobody is a person, and everything is the caller's: a key still is not.
        h.Auth.Value.Enabled = false;
        var wallOff = (await RunnerAsync(h)).TakenOver!;
        Assert.Equal((false, (Guid?)null, (string?)null), (wallOff.CanGiveBack, wallOff.ConversationId, wallOff.ConversationTitle));
    }

    // ---- giving it back ----

    [SkippableFact(Timeout = 120_000)]
    public async Task TheRunnersGiveBack_IsTheOwnersAndAnAdminsAlone()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);

        h.As(h.Bob);
        Assert.Equal(404, Code(await h.RunnersController().GiveBack("mine", default)));
        Assert.Equal(404, Code(await h.RunnersController().GiveBack("nowhere", default)));
        Assert.Equal(400, Code(await h.RunnersController().GiveBack(" ", default)));
        Assert.Equal("held", (await RunnerAsync(h)).TakenOver!.State);

        h.As(h.Ann);
        Assert.Equal(204, Code(await h.RunnersController().GiveBack("mine", default)));
        Assert.Equal("returning", (await RunnerAsync(h)).TakenOver!.State);

        // Again is nothing new.
        Assert.Equal(204, Code(await h.RunnersController().GiveBack("mine", default)));
        Assert.Equal(("given", (DateTimeOffset?)null), (Assert.Single(await h.TakeoversAsync()).EndWhy, Assert.Single(await h.TakeoversAsync()).EndedAt));
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AnAdminsGiveBack_StopsTheOpenTurn_AsAPersonsDoes()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        await h.HeldAsync(key, id);
        await h.People().Send(id, new ConversationMessageRequest("fix it"), default);
        await h.Loop(key).Next(One, 0, default);

        h.As(h.Admin);
        Assert.Equal(204, Code(await h.RunnersController().GiveBack("mine", default)));

        h.As(h.Ann);
        Assert.True((await h.ReadAsync(id)).StopRequested);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TheRunnersGiveBack_IsRefusedForAKey_AndWhereNoneIsOpen()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();

        // Nothing taken: 409, as the conversation's own route says.
        Assert.Equal(409, Code(await h.RunnersController().GiveBack("mine", default)));

        await h.HeldAsync(key, id);
        h.As(null);
        h.Caller.ApiKey = key;
        // The role gate refuses a key before this runs; reached anyway, it owns nothing and finds nothing.
        Assert.Equal(404, Code(await h.RunnersController().GiveBack("mine", default)));

        h.Caller.ApiKey = null;
        h.As(h.Ann);
        Assert.Equal("held", (await RunnerAsync(h)).TakenOver!.State);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AGiveBackOfATakeoverJustAskedFor_CancelsIt()
    {
        await using var h = await NewAsync();
        var (_, id) = await h.StartedAsync();
        Assert.Equal(204, Code(await h.TakeAsync(id)));

        Assert.Equal(204, Code(await h.RunnersController().GiveBack("mine", default)));

        Assert.Equal("cancelled", Assert.Single(await h.TakeoversAsync()).EndWhy);
    }

    // ---- liveness ----

    [SkippableFact(Timeout = 120_000)]
    public async Task ALoopStoodDownForATakeover_IsOutOfTheLiveFleet_UntilItReturns()
    {
        await using var h = await NewAsync();
        var (key, id) = await h.StartedAsync();
        Assert.Equal(["mine"], (await h.Dispatch().LiveFleetAsync(default)).Select(d => d.Name));

        await h.HeldAsync(key, id);
        Assert.Empty(await h.Dispatch().LiveFleetAsync(default));

        // Still listed and heard from: only the board's counting changes.
        Assert.Equal("mine", (await RunnerAsync(h)).Name);

        await h.EditSessionsAsync(s => s.HoldingTakeoverId = null);
        Assert.Equal(["mine"], (await h.Dispatch().LiveFleetAsync(default)).Select(d => d.Name));
    }
}
