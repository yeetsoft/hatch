using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Closes a finished ticket from a run: moves it into the terminal column to its right, as the close hop does.</summary>
public sealed class CloseFinisher(HatchContext db, IssueMoves moves, ChatLinkRoster roster, IOptions<AuthOptions> auth)
    : MoveFinisher(db, moves, roster, auth)
{
    protected override string Kind => WaitingKinds.Close;
    protected override string VerbOf(int place) => "close";
    protected override int? PlaceOf(string verb) => verb == "close" ? 0 : null;
    protected override string LabelOf(string key, bool grouped) => "Close";
}
