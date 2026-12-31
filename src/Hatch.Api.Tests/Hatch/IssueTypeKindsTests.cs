using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The two questions that say how an issue's children are run:
/// <see cref="IssueTypeKinds.RunsChildren"/> and <see cref="IssueTypeKinds.RunsAs"/>.
/// </summary>
public class IssueTypeKindsTests
{
    [Theory]
    [InlineData("ambition", false, true)]
    [InlineData("ambition", true, true)]
    [InlineData("epic", false, true)]
    [InlineData("epic", true, true)]
    [InlineData("reflection", false, true)]
    [InlineData("reflection", true, true)]
    [InlineData("brainstorm", false, false)]
    [InlineData("brainstorm", true, false)]
    [InlineData("screening", false, false)]
    [InlineData("screening", true, false)]
    [InlineData("shaping", false, false)]
    [InlineData("shaping", true, false)]
    [InlineData("work", false, false)]
    [InlineData("work", true, true)]
    [InlineData("story", false, false)]
    [InlineData("story", true, false)]
    [InlineData("task", false, false)]
    [InlineData("task", true, false)]
    [InlineData("bug", false, false)]
    [InlineData("bug", true, false)]
    [InlineData("nonsense", false, false)]
    [InlineData("nonsense", true, false)]
    public void RunsChildren_IsAmbitionEpicReflectionAndWorkWithChildren(string type, bool hasChildren, bool expected)
    {
        Assert.Equal(expected, IssueTypeKinds.RunsChildren(type, hasChildren));
    }

    [Theory]
    [InlineData("ambition", false, "ambition")]
    [InlineData("ambition", true, "ambition")]
    [InlineData("epic", false, "epic")]
    [InlineData("epic", true, "epic")]
    [InlineData("reflection", false, "reflection")]
    [InlineData("reflection", true, "reflection")]
    [InlineData("brainstorm", false, "brainstorm")]
    [InlineData("brainstorm", true, "brainstorm")]
    [InlineData("screening", false, "screening")]
    [InlineData("screening", true, "screening")]
    [InlineData("shaping", false, "shaping")]
    [InlineData("shaping", true, "shaping")]
    [InlineData("work", false, "story")]
    [InlineData("work", true, "epic")]
    [InlineData("story", false, "story")]
    [InlineData("story", true, "story")]
    [InlineData("task", false, "task")]
    [InlineData("task", true, "task")]
    [InlineData("bug", false, "bug")]
    [InlineData("bug", true, "bug")]
    public void RunsAs_ReadsWorkByItsShape_AndEveryOtherTypeAsItself(string type, bool hasChildren, string expected)
    {
        Assert.Equal(expected, IssueTypeKinds.RunsAs(type, hasChildren));
    }

    /// <summary>The database list names every type that can run children, and no other.</summary>
    [Fact]
    public void RunsChildrenTypes_AreTheTypesThatRunAParentsChildren()
    {
        Assert.Equal(
            EfHatchIssue.Types.Where(t => IssueTypeKinds.RunsChildren(t, hasChildren: true)).Order(),
            IssueTypeKinds.RunsChildrenTypes.Order());
    }
}
