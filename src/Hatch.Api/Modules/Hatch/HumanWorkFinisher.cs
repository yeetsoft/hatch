using System.Globalization;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Marks human work done from a run, by moving the ticket where a close moves it (<see cref="RunMoves"/>). An item
/// of several tickets done in one sitting gets one button for each, <c>d0</c>, <c>d1</c>, in the item's order;
/// pressing one moves that ticket alone, and the others are given out again as what is left.
/// </summary>
public sealed class HumanWorkFinisher(HatchContext db, IssueMoves moves, ChatLinkRoster roster, IOptions<AuthOptions> auth)
    : MoveFinisher(db, moves, roster, auth)
{
    private const string Prefix = "d";

    protected override string Kind => WaitingKinds.HumanWork;
    protected override string VerbOf(int place) => Prefix + place.ToString(CultureInfo.InvariantCulture);

    protected override int? PlaceOf(string verb) =>
        verb.StartsWith(Prefix, StringComparison.Ordinal)
        && int.TryParse(verb[Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var place) ? place : null;

    protected override string LabelOf(string key, bool grouped) => grouped ? $"Done: {key}" : "Done";
}
