namespace Hatch.Cli;

/// <summary>
/// Which text of an issue is the brief a session works from: its Specification
/// where it has one, its description where it has none. The prompt, the brief's
/// length and the date the brief was last set all read it here. The board holds
/// the same rule over its own entity in <c>IssueBrief</c>; the two are written
/// once on each side of the wire.
/// </summary>
public static class Briefs
{
    /// <summary>Whether <paramref name="issue"/> has a Specification - one counts where it is non-empty.</summary>
    public static bool HasSpecification(IssueDto issue) => issue.Specification.Length > 0;

    /// <summary>The text the prompt hands over as the brief.</summary>
    public static string Text(IssueDto issue) => HasSpecification(issue) ? issue.Specification : issue.Description;

    /// <summary>The length of <see cref="Text"/>, in UTF-16 units.</summary>
    public static int Length(IssueDto issue) => Text(issue).Length;
}
