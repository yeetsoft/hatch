using Hatch.Api.Modules.Hatch.Hql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// How a search with no mode reads <c>q</c>: as a query when it is one, and as
/// words when it is not. No database: this is the whole decision, and the
/// route only acts on it.
/// </summary>
public class HqlAutoTests
{
    private static string Fields => HqlFields.Names;

    [Theory]
    [InlineData("drill garage")]
    [InlineData("AER-12")]
    [InlineData("what is the merge train")]
    [InlineData("fix the gasket")]
    [InlineData("typein")]
    [InlineData("= = =")]
    public void Words_ReadAsWords_WithNoHint(string q)
    {
        var read = HqlAuto.Decide(q);

        Assert.Null(read.Tree);
        Assert.Null(read.Hint);
    }

    [Theory]
    [InlineData("type = epic")]
    [InlineData("TYPE = Epic AND project = aer")]
    [InlineData("type=epic")]
    [InlineData("TYPE in (epic, bug)")]
    [InlineData("not parent is empty")]
    [InlineData("contribution is not empty")]
    [InlineData("question is not empty")]
    [InlineData("  status != done  ")]
    public void AQueryOfFields_ReadsAsAQuery_WithNoHint(string q)
    {
        var read = HqlAuto.Decide(q);

        Assert.NotNull(read.Tree);
        Assert.Null(read.Hint);
    }

    [Theory]
    [InlineData("order by due", false)]
    [InlineData("type = bug order by created asc", true)]
    public void AnOrderBy_ReadsAsAQuery_WithOrNoTree(string q, bool hasTree)
    {
        var read = HqlAuto.Decide(q);

        Assert.NotNull(read.Query);
        Assert.Equal(hasTree, read.Tree is not null);
        Assert.NotEmpty(read.Query!.Order);
        Assert.Null(read.Hint);
    }

    [Theory]
    [InlineData("order by colour")]
    [InlineData("order by the book")]
    [InlineData("order by")]
    public void AnOrderByThatIsPlainWords_ReadsAsWords(string q) => Assert.Null(HqlAuto.Decide(q).Query);

    [Fact]
    public void ABadValue_IsStillAQuery_SoTheRouteCanRefuseIt()
    {
        // The value is the route's to check, against the database: it was meant as HQL.
        Assert.NotNull(HqlAuto.Decide("type = epik").Tree);
        Assert.NotNull(HqlAuto.Decide("status = nowhere").Tree);
    }

    [Fact]
    public void ABadOperatorOfAField_IsStillAQuery_SoTheRouteCanRefuseIt() =>
        Assert.NotNull(HqlAuto.Decide("type < epic").Tree);

    [Theory]
    [InlineData("type = epic and")]
    [InlineData("key = x or")]
    [InlineData("type = \"epic")]
    [InlineData("type = epic)")]
    [InlineData("type in ()")]
    [InlineData("type =")]
    public void AQueryThatDoesNotParse_ReadsAsWords_WithTheParsersSentenceAsHint(string q)
    {
        var read = HqlAuto.Decide(q);

        Assert.Null(read.Tree);
        Assert.Equal(HqlSyntax.Parse(q).Refusal!.Sentence, read.Hint);
    }

    [Fact]
    public void AMissingClauseAfterAnd_IsHintedWithWhatTheParserSays() =>
        Assert.Equal("column 16: a field is missing at the end of the query", HqlAuto.Decide("type = epic and").Hint);

    [Theory]
    [InlineData("typ = epic", "typ", 1)]
    [InlineData("e = mc2", "e", 1)]
    [InlineData("colour != red", "colour", 1)]
    [InlineData("type = epic or colour = red", "colour", 16)]
    public void ANameThatIsNotAField_ReadsAsWords_WithTheShapeAsHint(string q, string name, int column)
    {
        var read = HqlAuto.Decide(q);

        Assert.Null(read.Tree);
        Assert.Equal($"column {column}: {name} is not a field - the fields are {Fields}", read.Hint);
    }

    [Fact]
    public void AWordOpeningAParenthesis_HasNoHint_ForItDoesNotOpenLikeAQuery()
    {
        var read = HqlAuto.Decide("(type = epic");

        Assert.Null(read.Tree);
        Assert.Null(read.Hint);
    }

    [Fact]
    public void AnUnknownFieldBeforeABadOperator_IsHintedAtTheField()
    {
        var read = HqlAuto.Decide("typ = epic and status ~ done");

        Assert.Null(read.Tree);
        Assert.StartsWith("column 1: typ is not a field", read.Hint);
    }

    [Fact]
    public void ALongQuery_IsWords_NotRefused()
    {
        var plain = HqlAuto.Decide(new string('a', 1001));
        Assert.Null(plain.Tree);
        Assert.Null(plain.Hint);

        var words = HqlAuto.Decide(string.Join(' ', Enumerable.Repeat("garage", 200)));
        Assert.Null(words.Tree);
        Assert.Null(words.Hint);
    }

    [Fact]
    public void ALongQueryThatOpensLikeOne_IsWords_WithTheTooLongSentenceAsHint()
    {
        var q = "type = " + new string('a', 1001);

        var read = HqlAuto.Decide(q);

        Assert.Null(read.Tree);
        Assert.Equal($"column 1001: a query is at most 1000 characters - this one has {q.Length}", read.Hint);
        Assert.Equal(HqlSyntax.Parse(q).Refusal!.Sentence, read.Hint);
    }

    [Theory]
    [InlineData("type = epic", true)]
    [InlineData("type=epic", true)]
    [InlineData("  type   !=   epic", true)]
    [InlineData("e = mc2", true)]
    [InlineData("AER-12 >= 3", true)]
    [InlineData("title ~ garage", true)]
    [InlineData("a !~ b", true)]
    [InlineData("a <= b", true)]
    [InlineData("type = \"epic", true)]
    [InlineData("type in (epic)", true)]
    [InlineData("TYPE IN (epic)", true)]
    [InlineData("type  not   in (epic)", true)]
    [InlineData("parent is empty", true)]
    [InlineData("parent IS NOT EMPTY", true)]
    [InlineData("status in(todo)", true)]
    [InlineData("drill garage", false)]
    [InlineData("AER-12", false)]
    [InlineData("= = =", false)]
    [InlineData("", false)]
    [InlineData("column in the wall", true)]
    [InlineData("colour in (red)", false)]
    [InlineData("typein (epic)", false)]
    [InlineData("type inside", false)]
    [InlineData("type is emptyish", false)]
    [InlineData("type is not", false)]
    [InlineData("type not epic", false)]
    [InlineData("(type = epic", false)]
    public void OpensLikeHql_IsAWordThenASymbol_OrAFieldThenAWordOperator(string q, bool opens) =>
        Assert.Equal(opens, HqlAuto.OpensLikeHql(q));

    [Fact]
    public void ColumnInTheWall_OpensLikeAQuery_ButIsWordsWithTheParsersSentence()
    {
        // "column" is a field and "in" an operator, so it opens like a query; it
        // does not parse as one, and the hint says why.
        var read = HqlAuto.Decide("column in the wall");

        Assert.Null(read.Tree);
        Assert.Equal(HqlSyntax.Parse("column in the wall").Refusal!.Sentence, read.Hint);
    }
}
