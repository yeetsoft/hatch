namespace Hatch.Contracts;

// ---- Split ----

/// <summary>
/// How a ticket would be split at its blocker - what <c>GET /api/issues/{key}/split</c>
/// answers. It writes nothing. A ticket the reader may not see is counted in
/// <paramref name="Hidden"/> and named nowhere.
/// </summary>
/// <param name="Key">The ticket being split, or null where the reader may not see it.</param>
/// <param name="Moves">Every ticket that would move, flat, in board order.</param>
/// <param name="Cuts">The tickets on the way down that would be split in two.</param>
/// <param name="Stays">The tickets that would stay and are not done, deferred ones included.</param>
/// <param name="Done">How many done tickets would stay.</param>
/// <param name="Elsewhere">Unfinished tickets outside the split one that wait on a ticket that moves.</param>
/// <param name="WaitOnEpic">Unfinished tickets that wait on the split ticket itself.</param>
/// <param name="Stuck">The tickets that cannot move on their own, and why. Listed only where no blocked ticket was named.</param>
/// <param name="Hidden">How many tickets under the split one, or waiting from elsewhere, the reader may not see.</param>
/// <param name="Whole">Nothing is done and no open ticket would stay, so there is nothing to split off from.</param>
/// <param name="Title">What the new ticket would be called, or null where <paramref name="Whole"/>.</param>
/// <param name="Closes">When the split ticket could close, in a sentence; null on a refusal.</param>
/// <param name="Refusal">Why the split cannot be made, in a sentence, or null.</param>
/// <param name="Stamp">Changes only when the tickets under the split one, or what they wait on, do; empty where the split ticket is refused outright.</param>
public sealed record SplitPlanDto(
    string? Key,
    IReadOnlyList<SplitTicketDto> Moves,
    IReadOnlyList<SplitCutDto> Cuts,
    IReadOnlyList<SplitTicketDto> Stays,
    int Done,
    IReadOnlyList<SplitWaiterDto> Elsewhere,
    IReadOnlyList<SplitWaiterDto> WaitOnEpic,
    IReadOnlyList<SplitStuckDto> Stuck,
    int Hidden,
    bool Whole,
    string? Title,
    string? Closes,
    string? Refusal,
    string Stamp);

/// <param name="Status">The name of the column it is in, which a split does not change.</param>
/// <param name="WaitsOn">The ticket whose move makes this one move; null for a blocked one, for one that only follows its parent, and for one that stays.</param>
public sealed record SplitTicketDto(string Key, string Type, string Title, string? ParentKey, string Status, string? WaitsOn);

/// <param name="Goes">The keys of the direct children that move, whole or in part.</param>
/// <param name="Stays">The keys of the direct children that stay, whole or in part, so one that is cut is in both.</param>
public sealed record SplitCutDto(string Key, string Title, IReadOnlyList<string> Goes, IReadOnlyList<string> Stays);

public sealed record SplitWaiterDto(string Key, string Title, string WaitsOn);

public sealed record SplitStuckDto(string Key, string Title, string Why);
