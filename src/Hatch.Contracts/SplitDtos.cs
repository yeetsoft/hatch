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
/// <param name="Stamp">
/// Changes only when the tickets under the split one, or what they wait on, do, and for a cut when the cut ticket
/// or the text of its brief does; empty where the split ticket, or the ticket to cut, is refused outright.
/// </param>
/// <param name="Criteria">The acceptance criteria of the ticket asked about, numbered; null where it has tickets under it.</param>
/// <param name="AlsoSaid">The paragraphs written beside the list of criteria; null where <paramref name="Criteria"/> is.</param>
/// <param name="NewHalf">Where a cut's new half goes; null without a cut, and on a refusal.</param>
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
    string Stamp,
    IReadOnlyList<SplitCriterionDto>? Criteria = null,
    IReadOnlyList<string>? AlsoSaid = null,
    SplitNewHalfDto? NewHalf = null);

/// <summary>One acceptance criterion, counted from 1, with its words as written.</summary>
public sealed record SplitCriterionDto(int Number, string Text);

/// <summary>Where the new half of a cut goes.</summary>
/// <param name="Kind">
/// <c>epic</c> for a new parked epic, <c>parent</c> for a new parked parent, or <c>ticket</c> for a parked
/// ticket of its own, where the cut ticket is the one split.
/// </param>
/// <param name="Status">The name of the column the new half is put in.</param>
public sealed record SplitNewHalfDto(string Kind, string Status);

/// <param name="Status">The name of the column it is in, which a split does not change.</param>
/// <param name="WaitsOn">The ticket whose move makes this one move; null for a blocked one, for one that only follows its parent, and for one that stays.</param>
public sealed record SplitTicketDto(string Key, string Type, string Title, string? ParentKey, string Status, string? WaitsOn);

/// <param name="Goes">The keys of the direct children that move, whole or in part.</param>
/// <param name="Stays">The keys of the direct children that stay, whole or in part, so one that is cut is in both.</param>
public sealed record SplitCutDto(string Key, string Title, IReadOnlyList<string> Goes, IReadOnlyList<string> Stays);

public sealed record SplitWaiterDto(string Key, string Title, string WaitsOn);

public sealed record SplitStuckDto(string Key, string Title, string Why);

/// <summary>
/// What a person asks the split to do. The plan is read again inside the write, so
/// <paramref name="Stamp"/> is how it knows the board still looks as the person saw it.
/// </summary>
/// <param name="Blocked">The tickets that cannot be finished, each under the split one and open, as the read takes them.</param>
/// <param name="Stays">Tickets a person kept back, each under the split one, as the read takes them.</param>
/// <param name="QuestionId">An open question the new ticket waits for, on the split ticket or one below it; null where <paramref name="Question"/> asks a new one or none is wanted.</param>
/// <param name="Question">A new question to ask, in a sentence, or null.</param>
/// <param name="Title">What the new ticket is called, or null for the title the plan offered.</param>
/// <param name="Stamp">The plan's <see cref="SplitPlanDto.Stamp"/> the person saw; a write whose plan now differs is refused.</param>
/// <param name="NotWaiting">Tickets elsewhere that should not wait on the new ticket, though they waited on what moved.</param>
/// <param name="Whole">The plan said nothing would stay, so the split ticket itself carries on as the new one and nothing is made.</param>
/// <param name="LookAgainOn">A day to look at the parked ticket again, as a bare date like 2026-09-12; null or blank for none. A key sends none: the day is a person's note.</param>
/// <param name="Cut">Cut the ticket asked about, which has nothing under it, in two, in place of treating it as blocked; null for an ordinary split.</param>
public sealed record SplitRequest(
    string[]? Blocked,
    string[]? Stays,
    long? QuestionId,
    string? Question,
    string? Title,
    string Stamp,
    string[]? NotWaiting,
    bool Whole,
    string? LookAgainOn = null,
    SplitCutRequest? Cut = null);

/// <summary>
/// How one ticket with nothing under it is cut in two. Every part is nullable so that a missing one is a refusal
/// with a sentence and not a failed bind.
/// </summary>
/// <param name="Stays">What the original keeps.</param>
/// <param name="Moves">What the new half takes, with the title it is given.</param>
/// <param name="StandsAlone">One sentence of at most 300 characters saying why what stays is worth landing on its own.</param>
/// <param name="LeftOnBranch">Code already written that stays on the original's branch, or null.</param>
/// <param name="NeedsOnlyWhatStays">Tickets waiting on the cut one that need only the half that stays.</param>
public sealed record SplitCutRequest(
    SplitHalfRequest? Stays,
    SplitHalfRequest? Moves,
    string? StandsAlone,
    string? LeftOnBranch,
    string[]? NeedsOnlyWhatStays);

/// <summary>One side of a cut.</summary>
/// <param name="Title">The side's title; null on the side that stays keeps it as it is. The side that moves must have one.</param>
/// <param name="Specification">The Specification the side is given, in full.</param>
/// <param name="Criteria">The numbers of the acceptance criteria placed on this side, as the plan numbered them.</param>
public sealed record SplitHalfRequest(string? Title, string? Specification, int[]? Criteria);

/// <summary>
/// What a split did.
/// </summary>
/// <param name="Key">The ticket that was split.</param>
/// <param name="NewKey">The ticket the work moved to. With <paramref name="Whole"/> it is <paramref name="Key"/>.</param>
/// <param name="Title">What the new ticket is called.</param>
/// <param name="Moved">The keys of the tickets that moved whole, in board order. Empty with <paramref name="Whole"/>.</param>
/// <param name="Second">The tickets cut in two, each with the second half's key.</param>
/// <param name="QuestionId">The question the new ticket waits for, or null.</param>
/// <param name="Whole">Nothing was made: the split ticket itself is the parked one.</param>
/// <param name="Half">The key of the new half of a cut ticket; null for a split that was not a cut. <paramref name="Moved"/> stays the tickets that moved whole.</param>
public sealed record SplitResultDto(
    string Key,
    string NewKey,
    string Title,
    IReadOnlyList<string> Moved,
    IReadOnlyList<SplitSecondDto> Second,
    long? QuestionId,
    bool Whole,
    string? Half = null);

/// <summary>A story cut in two: the one that stays, and the second half made for what moved.</summary>
public sealed record SplitSecondDto(string Key, string NewKey);
