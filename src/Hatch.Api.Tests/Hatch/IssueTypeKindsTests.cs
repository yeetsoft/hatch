using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The one predicate that says which issue types run children the way an
/// epic does: <see cref="IssueTypeKinds.RunsChildren"/>.
/// </summary>
public class IssueTypeKindsTests
{
    [Theory]
    [InlineData("ambition", true)]
    [InlineData("epic", true)]
    [InlineData("reflection", true)]
    [InlineData("brainstorm", false)]
    [InlineData("screening", false)]
    [InlineData("shaping", false)]
    [InlineData("work", false)]
    [InlineData("story", false)]
    [InlineData("task", false)]
    [InlineData("bug", false)]
    [InlineData("nonsense", false)]
    public void RunsChildren_MatchesAmbitionEpicAndReflectionOnly(string type, bool expected)
    {
        Assert.Equal(expected, IssueTypeKinds.RunsChildren(type));
    }
}
