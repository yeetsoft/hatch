using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rules every site shares about an issue's stopgap mark - see
/// <see cref="EfHatchIssue.Stopgap"/>. A stopgap is a plan that only buys time.
/// One with no cause issue linked is not carried through the express hop: a
/// person approves the plan first. A person's own move of the ticket is
/// untouched, and moving it does not clear the mark. With a cause linked, or
/// the mark cleared, express carries the issue exactly as it would any other.
/// </summary>
public static class Stopgap
{
    /// <summary>The sentence a judge gives for an issue express would carry but for this, so every reader says it the same way.</summary>
    public const string Sentence = "a stopgap with no cause issue - a person approves the plan";

    /// <summary>Whether the issue is marked a stopgap and has no cause issue linked.</summary>
    public static bool Holds(EfHatchIssue issue) => !string.IsNullOrEmpty(issue.Stopgap) && issue.StopgapCauseId is null;
}
