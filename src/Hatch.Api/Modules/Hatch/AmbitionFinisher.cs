using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Starts an ambition from a run: moves it into the implementation column, as its stage does.</summary>
public sealed class AmbitionFinisher(HatchContext db, IssueMoves moves, ChatLinkRoster roster, IOptions<AuthOptions> auth)
    : MoveFinisher(db, moves, roster, auth)
{
    protected override string Kind => WaitingKinds.Ambition;
    protected override string VerbOf(int place) => "start";
    protected override int? PlaceOf(string verb) => verb == "start" ? 0 : null;
    protected override string LabelOf(string key, bool grouped) => "Start it";
}
