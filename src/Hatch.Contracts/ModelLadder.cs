namespace Hatch.Contracts;

/// <summary>
/// Where the model, or the effort, a move runs on came from - see
/// <see cref="WorkModelChoiceDto"/>.
/// </summary>
public static class ModelSources
{
    /// <summary>A person's override on the issue.</summary>
    public const string Override = "override";

    /// <summary>The project's trunk-bug choice, for the issue that fixes a failing trunk.</summary>
    public const string Trunk = "trunk";

    /// <summary>The playbook row's local model.</summary>
    public const string Local = "local";

    /// <summary>The issue's planning or coding pick, lower than the row.</summary>
    public const string Pick = "pick";

    /// <summary>The playbook row as written.</summary>
    public const string Row = "row";

    /// <summary>
    /// The runner's <c>--model</c> or <c>--effort</c> flag. No dispatch names it:
    /// only a work-log row carries it.
    /// </summary>
    public const string Flag = "flag";
}

/// <summary>Which of an issue's two picks a move reads.</summary>
public static class PickSides
{
    /// <summary>A move out of a column left of implementation.</summary>
    public const string Planning = "planning";

    /// <summary>A move out of the implementation column, or one right of it.</summary>
    public const string Coding = "coding";
}

/// <summary>
/// The model tiers and effort levels in the order they climb, so one pick can
/// be compared with another. A pick is a tier, not a pinned id.
/// </summary>
/// <remarks>
/// <see cref="Efforts"/> is a second copy of the playbook's own list, because
/// that list lives in Hatch.Api and this project cannot reach it. A test pins
/// the two equal.
/// </remarks>
public static class ModelLadder
{
    /// <summary>The tiers, lowest first.</summary>
    public static readonly string[] Tiers = ["haiku", "sonnet", "opus", "fable"];

    /// <summary>The tiers a person may pick for an issue. The top one is not offered.</summary>
    public static readonly string[] Picks = ["haiku", "sonnet", "opus"];

    /// <summary>The efforts, lowest first.</summary>
    public static readonly string[] Efforts = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>
    /// The tier index of <paramref name="model"/> (0 is lowest), or null for null,
    /// blank or an id naming no tier. An alias is its own tier; a pinned id is
    /// the first tier word its name contains, so <c>claude-opus-5</c> is opus.
    /// </summary>
    public static int? TierOf(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;

        var name = model.Trim().ToLowerInvariant();
        var exact = Array.IndexOf(Tiers, name);
        if (exact >= 0) return exact;

        int? best = null;
        var bestAt = int.MaxValue;
        for (var i = 0; i < Tiers.Length; i++)
        {
            var at = name.IndexOf(Tiers[i], StringComparison.Ordinal);
            if (at >= 0 && at < bestAt)
            {
                best = i;
                bestAt = at;
            }
        }

        return best;
    }

    /// <summary>The rank of <paramref name="effort"/> (0 is lowest), or null for null, blank or an unknown word.</summary>
    public static int? EffortRank(string? effort)
    {
        if (string.IsNullOrWhiteSpace(effort)) return null;
        var rank = Array.IndexOf(Efforts, effort.Trim().ToLowerInvariant());
        return rank < 0 ? null : rank;
    }

    /// <summary>The higher of two models by tier. A model with no tier loses to one with a tier; two without give <paramref name="a"/>.</summary>
    public static string? Higher(string? a, string? b)
    {
        var ta = TierOf(a);
        var tb = TierOf(b);
        if (ta is null) return tb is null ? a : b;
        if (tb is null) return a;
        return tb > ta ? b : a;
    }

    /// <summary>The higher of two efforts. An unknown effort loses to a known one; two unknowns give <paramref name="a"/>.</summary>
    public static string? HigherEffort(string? a, string? b)
    {
        var ra = EffortRank(a);
        var rb = EffortRank(b);
        if (ra is null) return rb is null ? a : b;
        if (rb is null) return a;
        return rb > ra ? b : a;
    }
}
