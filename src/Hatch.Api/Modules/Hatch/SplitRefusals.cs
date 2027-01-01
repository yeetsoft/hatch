namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The sentences that say why a ticket cannot be split or cut, in one place. <see cref="SplitPlans"/> refuses a
/// split with them and <see cref="IssueSplitRequestController"/> refuses a mark to split with them, so the two
/// cannot come to word the same refusal differently.
/// </summary>
/// <remarks>
/// <paramref name="verb"/> is the thing that cannot be done: <c>split</c> or <c>cut</c>.
/// </remarks>
internal static class SplitRefusals
{
    public static string SetAside(string key, string verb) => $"{key} is set aside, so there is nothing to {verb}.";

    public static string Finished(string key, string verb) => $"{key} is finished, so there is nothing to {verb}.";

    public static string Parked(string key, string verb) => $"{key} is parked, so it cannot be {Past(verb)}.";

    public static string Protected(string key, string column, string verb) =>
        $"{key} is in \"{column}\", a protected column, so it cannot be {Past(verb)}.";

    public static string HasChildren(string key) => $"{key} has tickets under it, so there is no one ticket to cut.";

    public static string HasChildrenToMark(string key) =>
        $"{key} has tickets under it, so it cannot be marked to be split.";

    private static string Past(string verb) => verb == "cut" ? "cut" : "split";
}
