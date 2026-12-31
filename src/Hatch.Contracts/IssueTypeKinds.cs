namespace Hatch.Contracts;

/// <summary>
/// Which issues run children the way an epic does - dispatch, WIP and
/// attention rules all key off this, not off "epic" by name. A <c>work</c>
/// ticket is run by its shape: an epic with children, a story with none.
/// </summary>
public static class IssueTypeKinds
{
    /// <summary>
    /// Every type that can run children, for a database query, which cannot
    /// translate <see cref="RunsChildren"/>. <c>work</c> is one though it runs
    /// them only when it has some: both readers look up a ticket's parent
    /// (<c>PriorityTree.Epic</c> over parent ids, and <c>Wip.EpicsAsync</c>), so
    /// a row they find has a child.
    /// </summary>
    public static readonly IReadOnlyList<string> RunsChildrenTypes = ["ambition", "epic", "reflection", "work"];

    /// <summary>Whether this issue runs children: by its type, and for <c>work</c> by whether it has any.</summary>
    public static bool RunsChildren(string type, bool hasChildren) =>
        type is "ambition" or "epic" or "reflection" || (type == "work" && hasChildren);

    /// <summary>The type this issue is moved as: <c>work</c> is an <c>epic</c> with children and a <c>story</c> with none.</summary>
    public static string RunsAs(string type, bool hasChildren) =>
        type != "work" ? type : hasChildren ? "epic" : "story";
}
