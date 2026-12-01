using System.Linq.Expressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Which text of an issue is the brief a session works from: its
/// <see cref="EfHatchIssue.Specification"/> where it has one, its
/// <see cref="EfHatchIssue.Description"/> where it has none. Every place that
/// measures the brief - the gate that blocks one over its playbook's limit,
/// the send-back beside it, the length the send-back event records, and the
/// scan that counts it in the database - reads it here, so they cannot come to
/// disagree. The CLI holds the same rule over its own DTO in
/// <c>Hatch.Cli.Briefs</c>.
/// </summary>
internal static class IssueBrief
{
    /// <summary>The brief's text, as an expression a query can translate.</summary>
    internal static readonly Expression<Func<EfHatchIssue, string>> TextOf =
        i => i.Specification.Length > 0 ? i.Specification : i.Description;

    /// <summary>The brief's length, as an expression a query can translate.</summary>
    internal static readonly Expression<Func<EfHatchIssue, int>> LengthOf =
        i => i.Specification.Length > 0 ? i.Specification.Length : i.Description.Length;

    private static readonly Func<EfHatchIssue, string> CompiledText = TextOf.Compile();
    private static readonly Func<EfHatchIssue, int> CompiledLength = LengthOf.Compile();

    /// <summary>The text of <paramref name="issue"/>'s brief.</summary>
    internal static string Text(EfHatchIssue issue) => CompiledText(issue);

    /// <summary>The length of <paramref name="issue"/>'s brief, in UTF-16 units as the folds count it.</summary>
    internal static int Length(EfHatchIssue issue) => CompiledLength(issue);
}
