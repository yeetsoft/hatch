using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The rules of a saved view alone: the query it stores, its name, and the opening choice's shape.</summary>
public class ReadinessViewQueryTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("?", "")]
    [InlineData("filter=&used=&search=%20&order=&desc=", "")]
    [InlineData("desc=true&order=Level&search=mail&used=Users&filter=Climbing&filter=at-rest", "filter=at-rest&filter=climbing&used=Users&search=mail&order=level&desc=true")]
    [InlineData("?filter=climbing&filter=CLIMBING", "filter=climbing")]
    [InlineData("desc=false&order=name", "order=name")]
    [InlineData("DESC=True", "desc=true")]
    [InlineData("search=%20a+b%26c%20&used=Daily%20users", "used=Daily%20users&search=a%20b%26c")]
    [InlineData("used=Users&filter=much-used-at-rest", "filter=much-used-at-rest&used=Users")]
    public void AGoodQuery_ComesBackNormalised(string? query, string expected)
    {
        var (normalised, refusal) = ReadinessViewQuery.Normalise(query);

        Assert.Null(refusal);
        Assert.Equal(expected, normalised);
        Assert.Equal((expected, null), ReadinessViewQuery.Normalise(normalised));
    }

    [Theory]
    [InlineData("filter=stuck", "filter 'stuck' is not one of: ")]
    [InlineData("filter=much-used-at-rest", "filter much-used-at-rest needs used")]
    [InlineData("order=age", "order 'age' is not one of: ")]
    [InlineData("offset=50", "a view cannot hold 'offset'")]
    [InlineData("projectId=1", "a view cannot hold 'projectId'")]
    [InlineData("search=a&search=b", "a view holds one search, not 2")]
    [InlineData("desc=yes", "desc 'yes' is not one of: true, false")]
    [InlineData("search=a%00b", "a view's query holds no line breaks or control characters")]
    public void ABadQuery_IsRefusedWithASentence(string query, string start)
    {
        var (_, refusal) = ReadinessViewQuery.Normalise(query);

        Assert.StartsWith(start, refusal);
    }

    [Fact]
    public void AQueryPastTheMost_IsRefused()
    {
        var (_, refusal) = ReadinessViewQuery.Normalise("search=" + new string('a', ReadinessViewQuery.MostQuery));

        Assert.Equal("a view's query is at most 2000 characters", refusal);
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("", false)]
    [InlineData("two\nlines", false)]
    public void AName_IsOneToSixtyCharactersWithNoControlCharacter(string name, bool good)
    {
        Assert.Equal(good, ReadinessViewQuery.NameRefusal(name) is null);
        Assert.Null(ReadinessViewQuery.NameRefusal(new string('a', 60)));
        Assert.NotNull(ReadinessViewQuery.NameRefusal(new string('a', 61)));
    }

    [Theory]
    [InlineData("built:climbing", true)]
    [InlineData("built:waits-on-you", true)]
    [InlineData("saved:7b0c2f7e-3c4a-4a55-9d1e-2f6a8f6f2b10", true)]
    [InlineData("built:", false)]
    [InlineData("built:Climbing", false)]
    [InlineData("built:climbing\n", false)]
    [InlineData("saved:12", false)]
    [InlineData("bogus", false)]
    [InlineData("", false)]
    public void TheOpeningChoice_IsASavedIdOrABuiltSlug(string open, bool good) =>
        Assert.Equal(good, ReadinessViewQuery.OpensRefusal(open) is null);
}
