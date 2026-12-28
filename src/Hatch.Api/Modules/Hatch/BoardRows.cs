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

    /// <summary>
    /// The playbooks of a board and the board-wide ones: a list has none of its own the dispatcher would offer.
    /// </summary>
    public static IQueryable<EfHatchPlaybook> BoardsOnly(this IQueryable<EfHatchPlaybook> rows) =>
        rows.Where(p => p.ProjectId == null || p.Project!.Kind == Board);

    /// <summary>The projects that are boards.</summary>
    public static IQueryable<EfHatchProject> BoardsOnly(this IQueryable<EfHatchProject> rows) =>
        rows.Where(p => p.Kind == Board);

    /// <summary>The workspace bindings to a board.</summary>
    public static IQueryable<EfHatchChatWorkspaceProject> BoardsOnly(this IQueryable<EfHatchChatWorkspaceProject> rows) =>
        rows.Where(w => w.Project!.Kind == Board);

    /// <summary>
    /// The goose findings of a board. A finding with no project is the install's
    /// own and stays.
    /// </summary>
    public static IQueryable<EfHatchGooseFinding> BoardsOnly(this IQueryable<EfHatchGooseFinding> rows) =>
        rows.Where(f => f.ProjectId == null || f.Project!.Kind == Board);

    /// <summary>
    /// The rooms' chosen projects that are boards. The row has no navigation to
    /// its project, so the context is asked; the context's own filters are
    /// already off for a read that opted out, and the subquery follows them.
    /// </summary>
    public static IQueryable<EfHatchChatRoomProject> BoardsOnly(this IQueryable<EfHatchChatRoomProject> rows, HatchContext db) =>
        rows.Where(r => db.Projects.Any(p => p.Id == r.ProjectId && p.Kind == Board));

    /// <summary>
    /// The queued messages of a board. A message with no project is the install's
    /// own and stays. The row has no navigation to its project, so the context
    /// is asked.
    /// </summary>
    public static IQueryable<EfHatchChatMessage> BoardsOnly(this IQueryable<EfHatchChatMessage> rows, HatchContext db) =>
        rows.Where(m => m.ProjectId == null || db.Projects.Any(p => p.Id == m.ProjectId && p.Kind == Board));
}
