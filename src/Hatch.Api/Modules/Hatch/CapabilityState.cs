namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The state one capability is in: the word that colours its dot. Worked out on each read
/// and stored nowhere.
/// </summary>
/// <remarks>
/// Four words, hyphenated, where <see cref="CapabilityStage"/> has five, written with
/// underscores, for how far along the work is. The four counts on <c>GET /api/ambitions</c>
/// and the entries on <c>GET /api/ambitions/progress</c> both take their word from
/// <c>AmbitionsController.Standing</c>, so a dot and the bar cannot disagree.
/// </remarks>
public static class CapabilityState
{
    /// <summary>Its newest verdict holds.</summary>
    public const string Delivered = "delivered";

    /// <summary>An open epic serves it, and every one of them waits on a person.</summary>
    public const string Waiting = "waiting";

    /// <summary>An open epic serves it, and at least one of them does not wait on a person.</summary>
    public const string InProgress = "in-progress";

    /// <summary>It does not hold, and no open epic serves it.</summary>
    public const string NotStarted = "not-started";
}
