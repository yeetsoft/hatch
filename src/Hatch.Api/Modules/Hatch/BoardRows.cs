using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Narrows a read that has switched the query filters off to the rows of a
/// board, so a list's issue is never offered by the dispatcher or counted by a
/// tally that reads past a caller's scope.
/// </summary>
/// <remarks>
/// <c>IgnoreQueryFilters()</c> also switches the filters off for navigations,
/// so the project's kind is read directly through the row's own navigation.
/// The comparison is <c>== Board</c>, never <c>!= List</c>, the same as the rule
/// in <see cref="HatchContext"/>: a navigation that reads null passes
/// <c>!=</c>.
///
/// A read that keeps the filters on does not need this: the filter already
/// hides a list from every caller whose scope does not name it.
/// </remarks>
public static class BoardRows
{
    private const string Board = ProjectKinds.Board;

    /// <summary>The issues of a board.</summary>
    public static IQueryable<EfHatchIssue> BoardsOnly(this IQueryable<EfHatchIssue> rows) =>
        rows.Where(i => i.Project!.Kind == Board);

    /// <summary>The repository bindings of a board.</summary>
    public static IQueryable<EfHatchProjectRepository> BoardsOnly(this IQueryable<EfHatchProjectRepository> rows) =>
        rows.Where(r => r.Project!.Kind == Board);

    /// <summary>The comments on a board's issues.</summary>
    public static IQueryable<EfHatchComment> BoardsOnly(this IQueryable<EfHatchComment> rows) =>
        rows.Where(c => c.Issue!.Project!.Kind == Board);

    /// <summary>The events of a board's issues.</summary>
    public static IQueryable<EfHatchIssueEvent> BoardsOnly(this IQueryable<EfHatchIssueEvent> rows) =>
        rows.Where(e => e.Issue!.Project!.Kind == Board);

    /// <summary>The work log rows of a board's issues.</summary>
    public static IQueryable<EfHatchWorkLogEntry> BoardsOnly(this IQueryable<EfHatchWorkLogEntry> rows) =>
        rows.Where(w => w.Issue!.Project!.Kind == Board);

    /// <summary>The runner omissions on a board's issues.</summary>
    public static IQueryable<EfHatchIssueRunnerOmission> BoardsOnly(this IQueryable<EfHatchIssueRunnerOmission> rows) =>
        rows.Where(o => o.Issue!.Project!.Kind == Board);

    /// <summary>The capability links of a board's issues.</summary>
    public static IQueryable<EfHatchCapabilityLink> BoardsOnly(this IQueryable<EfHatchCapabilityLink> rows) =>
        rows.Where(l => l.Issue!.Project!.Kind == Board);

    /// <summary>
    /// The dependency edges between two board issues: a list's issue is neither
    /// blocked nor a blocker.
    /// </summary>
    public static IQueryable<EfHatchIssueDependency> BoardsOnly(this IQueryable<EfHatchIssueDependency> rows) =>
        rows.Where(d => d.Issue!.Project!.Kind == Board && d.DependsOn!.Project!.Kind == Board);
}
