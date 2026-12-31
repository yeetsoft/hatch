namespace Hatch.Cli.Tests;

public class TypeWordsTests
{
    [Theory]
    [InlineData("story,bug", "stories, bugs, and work tickets")]
    [InlineData("epic", "epics and work tickets with children")]
    [InlineData("story", "stories and work tickets")]
    [InlineData("story,bug,task", "stories, bugs, tasks, and work tickets")]
    [InlineData("bug,task", "bugs and tasks")]
    public void ASlice_NamesTheWorkTicketsItCounts(string types, string words) =>
        Assert.Equal(words, TypeWords.Slice(types.Split(',')));

    [Fact]
    public void Plural_NamesNoWorkTickets() =>
        Assert.Equal("stories and bugs", TypeWords.Plural(["story", "bug"]));

    [Fact]
    public void ASliceOfNothing_ReadsAsIssues() => Assert.Equal("issues", TypeWords.Slice([]));
}
