using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The part's proposals over a test's own context, with a roster on a database of people of its own.</summary>
internal static class PartTestWorld
{
    public static PartProposals Proposals(HatchContext db, TimeProvider time, AppDbContext? appDb = null, bool wallOn = false) =>
        new(db, RosterSeed.For(db, appDb ?? RosterSeed.NewAppDb(), wallOn), Options.Create(new AuthOptions { Enabled = wallOn }), time,
            Moves(db, time), new StubActorDirectory());

    public static IssueMoves Moves(HatchContext db, TimeProvider time) =>
        new(db, new StubActorDirectory(), TestClaims.With(), new RankService(db), time);
}
