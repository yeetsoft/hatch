namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The stage one capability has reached: the word each entry of an ambition's
/// progress carries. Worked out on each read and stored nowhere.
/// </summary>
/// <remarks>
/// Pure, like <see cref="AmbitionStage"/>: everything it reads is handed to it, so
/// it makes no database call. No column is found by its name. Where a column
/// stands is <see cref="Columns"/>'s - the same rules the queue reads - so this
/// word and the queue cannot disagree about how far along an epic is.
/// </remarks>
public static class CapabilityStage
{
    /// <summary>Its newest verdict holds, whatever its epics say.</summary>
    public const string Delivered = "delivered";

    /// <summary>No open epic serves it.</summary>
    public const string NotStarted = "not_started";

    /// <summary>An open epic serves it, and none has reached the implementation column.</summary>
    public const string Planned = "planned";

    /// <summary>An open epic serving it stands in the implementation column or right of it.</summary>
    public const string Building = "building";

    /// <summary>An open epic serving it stands in the review column or right of it.</summary>
    public const string InReview = "in_review";

    /// <summary>The first stage that is true of a capability.</summary>
    /// <param name="statuses">Every column, in board order.</param>
    /// <param name="holds">Whether the capability's newest verdict holds.</param>
    /// <param name="servingStatusIds">The column each epic serving it stands in. One that is terminal or deferred does not count: that epic is not open.</param>
    public static string Of(List<EfHatchStatus> statuses, bool holds, IReadOnlyCollection<int> servingStatusIds)
    {
        if (holds) return Delivered;

        var closed = statuses.Where(s => s.IsTerminal || s.IsDeferred).Select(s => s.Id).ToHashSet();
        var open = servingStatusIds.Where(id => !closed.Contains(id)).ToList();
        if (open.Count == 0) return NotStarted;

        // The furthest-along epic decides where two serve one capability.
        var review = Columns.AtOrPastReviewIds(statuses);
        if (open.Any(review.Contains)) return InReview;

        var implementation = Columns.AtOrPastImplementationIds(statuses);
        return open.Any(implementation.Contains) ? Building : Planned;
    }
}
