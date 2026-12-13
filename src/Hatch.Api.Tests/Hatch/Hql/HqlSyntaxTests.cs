using Hatch.Api.Modules.Hatch.Hql;

namespace Hatch.Api.Tests.Hatch.Hql;

/// <summary>
/// What a query's text is read as. No database: the parser knows no field
/// names, so these are about shape, operators, quoting, the sentences for text
/// that cannot be read, and the limits.
/// </summary>
public class HqlSyntaxTests
{
    private static HqlNode Tree(string text)
    {
        var parsed = HqlSyntax.Parse(text);
        Assert.Null(parsed.Refusal);
        return Assert.IsAssignableFrom<HqlNode>(parsed.Tree);
    }

    private static HqlClause Clause(string text) => Assert.IsType<HqlClause>(Tree(text));

    private static string Refused(string text)
    {
        var parsed = HqlSyntax.Parse(text);
        Assert.Null(parsed.Tree);
        return Assert.IsType<HqlRefusal>(parsed.Refusal).Sentence;
    }

    /// <summary>A tree as one line, fully bracketed, so a shape compares as a string.</summary>
    private static string Show(HqlNode node) => node switch
    {
        HqlClause c => c.Op is HqlOp.In or HqlOp.NotIn
            ? $"{c.Field} {HqlOps.Write(c.Op)} ({string.Join(", ", c.Values.Select(v => v.Text))})"
            : $"{c.Field} {HqlOps.Write(c.Op)} {string.Join(", ", c.Values.Select(v => v.Text))}".TrimEnd(),
        HqlAnd a => $"({Show(a.Left)} and {Show(a.Right)})",
        HqlOr o => $"({Show(o.Left)} or {Show(o.Right)})",
        HqlNot n => $"not {Show(n.Operand)}",
        _ => "?",
    };

    // ---- Shape ----

    [Fact]
    public void AClause_IsAFieldAnOperatorAndAValue()
    {
        var clause = Clause("type = epic");

        Assert.Equal("type", clause.Field);
        Assert.Equal(HqlOp.Eq, clause.Op);
        Assert.Equal(["epic"], clause.Values.Select(v => v.Text));
        Assert.Equal(1, clause.Column);
        Assert.Equal(6, clause.OpColumn);
        Assert.Equal(8, clause.Values[0].Column);
    }

    [Fact]
    public void And_JoinsClauses()
    {
        Assert.Equal("(type = epic and project = AER)", Show(Tree("type = epic and project = AER")));
    }

    [Fact]
    public void Not_BindsTighterThanAnd_AndAndTighterThanOr()
    {
        // type = bug or type = task and project = AER  reads  bug or (task and AER)
        Assert.Equal(
            "(type = bug or (type = task and project = AER))",
            Show(Tree("type = bug or type = task and project = AER")));

        // not a and b  reads  (not a) and b
        Assert.Equal("(not type = bug and project = AER)", Show(Tree("not type = bug and project = AER")));

        // a and b or c  reads  (a and b) or c
        Assert.Equal("((a = 1 and b = 2) or c = 3)", Show(Tree("a = 1 and b = 2 or c = 3")));
    }

    [Fact]
    public void Brackets_OverridePrecedence()
    {
        Assert.Equal(
            "((type = bug or type = task) and project = AER)",
            Show(Tree("(type = bug or type = task) and project = AER")));

        Assert.Equal("not (a = 1 or b = 2)", Show(Tree("not (a = 1 or b = 2)")));
    }

    [Fact]
    public void AChainOfTheSameJoin_ReadsLeftToRight()
    {
        Assert.Equal("((a = 1 and b = 2) and c = 3)", Show(Tree("a = 1 and b = 2 and c = 3")));
    }

    [Fact]
    public void NotsStack()
    {
        Assert.Equal("not not a = 1", Show(Tree("not not a = 1")));
    }

    // ---- Operators ----

    [Theory]
    [InlineData("a = x", "Eq")]
    [InlineData("a != x", "Ne")]
    [InlineData("a < x", "Lt")]
    [InlineData("a <= x", "Le")]
    [InlineData("a > x", "Gt")]
    [InlineData("a >= x", "Ge")]
    [InlineData("a ~ x", "Like")]
    [InlineData("a !~ x", "NotLike")]
    [InlineData("a=x", "Eq")]
    [InlineData("a!=x", "Ne")]
    [InlineData("a<=x", "Le")]
    [InlineData("a!~x", "NotLike")]
    public void ASymbolOperator_TakesOneValue(string text, string op)
    {
        var clause = Clause(text);

        Assert.Equal(Enum.Parse<HqlOp>(op), clause.Op);
        Assert.Equal(["x"], clause.Values.Select(v => v.Text));
    }

    [Theory]
    [InlineData("a in (x, y, z)", "In")]
    [InlineData("a not in (x, y, z)", "NotIn")]
    [InlineData("a in (x,y,z)", "In")]
    [InlineData("a NOT IN ( x , y , z )", "NotIn")]
    public void AListOperator_TakesAList(string text, string op)
    {
        var clause = Clause(text);

        Assert.Equal(Enum.Parse<HqlOp>(op), clause.Op);
        Assert.Equal(["x", "y", "z"], clause.Values.Select(v => v.Text));
    }

    [Fact]
    public void AListOfOne_IsAList()
    {
        Assert.Equal(["x"], Clause("a in (x)").Values.Select(v => v.Text));
    }

    [Theory]
    [InlineData("a is empty", "IsEmpty")]
    [InlineData("a is not empty", "IsNotEmpty")]
    [InlineData("a IS NOT EMPTY", "IsNotEmpty")]
    public void TheEmptyOperators_TakeNoValue(string text, string op)
    {
        var clause = Clause(text);

        Assert.Equal(Enum.Parse<HqlOp>(op), clause.Op);
        Assert.Empty(clause.Values);
    }

    [Fact]
    public void TheOperatorsHaveAWrittenForm_ForASentenceToName()
    {
        Assert.Equal(
            ["=", "!=", "<", "<=", ">", ">=", "~", "!~", "in", "not in", "is empty", "is not empty"],
            Enum.GetValues<HqlOp>().Select(HqlOps.Write));
    }

    // ---- Case, and values ----

    [Fact]
    public void KeywordsAreReadInAnyCase_AndAFieldKeepsTheCaseItWasTypedIn()
    {
        Assert.Equal(
            "((Type = epic and not project in (AER)) or x is empty)",
            Show(Tree("Type = epic AND NOT project In (AER) Or x Is Empty")));
    }

    [Theory]
    [InlineData("a = \"To Do\"", "To Do")]
    [InlineData("a = 'To Do'", "To Do")]
    [InlineData("a = AER-12", "AER-12")]
    [InlineData("a = 2026-09-12T03:00:00+00:00", "2026-09-12T03:00:00+00:00")]
    [InlineData("a = snake_case.name", "snake_case.name")]
    [InlineData("a = \"\"", "")]
    [InlineData("a = \"it's\"", "it's")]
    [InlineData("a = 'say \"hi\"'", "say \"hi\"")]
    public void AValueIsABareWordOrAQuotedOne(string text, string value)
    {
        Assert.Equal([value], Clause(text).Values.Select(v => v.Text));
    }

    [Fact]
    public void ABackslash_EscapesTheQuote()
    {
        Assert.Equal(["a\"b"], Clause("a = \"a\\\"b\"").Values.Select(v => v.Text));
        Assert.Equal(["a'b"], Clause("a = 'a\\'b'").Values.Select(v => v.Text));
    }

    [Fact]
    public void AKeyword_InQuotes_IsAValue()
    {
        Assert.Equal(["in", "empty", "AND"], Clause("a in (\"in\", 'empty', \"AND\")").Values.Select(v => v.Text));
    }

    [Fact]
    public void ABareWordThatOnlyStartsWithAKeyword_IsAWord()
    {
        Assert.Equal(["android", "order", "nothing"], Clause("a in (android, order, nothing)").Values.Select(v => v.Text));
    }

    [Fact]
    public void ALetterOfAnyAlphabet_IsABareWord()
    {
        Assert.Equal(["Готово"], Clause("a = Готово").Values.Select(v => v.Text));
    }

    [Fact]
    public void ValuesKnowTheirColumns()
    {
        var clause = Clause("a in (x, \"y z\", w)");

        Assert.Equal([7, 10, 17], clause.Values.Select(v => v.Column));
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("type =", "column 7: a value is missing after =")]
    [InlineData("type = ", "column 8: a value is missing after =")]
    [InlineData("type != ", "column 9: a value is missing after !=")]
    [InlineData("type = and project = AER", "column 8: and is a keyword - put it in quotes to use it as a value")]
    [InlineData("type = in", "column 8: in is a keyword - put it in quotes to use it as a value")]
    [InlineData("type in ()", "column 10: a list needs at least one value")]
    [InlineData("type in (a,)", "column 12: a value is missing after , - not )")]
    [InlineData("type in (a, and)", "column 13: and is a keyword - put it in quotes to use it as a value")]
    public void AMissingValue_SaysSoAndWhere(string text, string sentence)
    {
        Assert.Equal(sentence, Refused(text));
    }

    [Fact]
    public void AnEmptyList_IsRefused() =>
        Assert.StartsWith("column 10: ", Refused("type in ()"));

    [Fact]
    public void AMissingOperator_NamesTheWordItFollows()
    {
        var sentence = Refused("drill garage");

        Assert.StartsWith("column 7: an operator is missing after drill", sentence);
        Assert.Contains("is not empty", sentence);
    }

    [Theory]
    [InlineData("drill")]
    [InlineData("drill )")]
    public void AFieldWithNoOperator_IsRefusedAtTheWordAfterIt(string text) =>
        Assert.Contains("an operator is missing after drill", Refused(text));

    [Fact]
    public void AnUnterminatedQuote_IsRefusedWhereItOpened()
    {
        Assert.Equal("column 8: the \" opened here is never closed", Refused("type = \"epic"));
        Assert.Equal("column 8: the ' opened here is never closed", Refused("type = 'epic"));
        Assert.Equal("column 8: the \" opened here is never closed", Refused("type = \"epic\\\""));
    }

    [Theory]
    [InlineData("(type = epic", "column 13: a bracket is opened and never closed")]
    [InlineData("((type = epic)", "column 15: a bracket is opened and never closed")]
    [InlineData("type = epic)", "column 12: this closing bracket has no opening bracket")]
    [InlineData("(type = epic))", "column 14: this closing bracket has no opening bracket")]
    [InlineData("type in (a, b", "column 14: a bracket is opened and never closed")]
    public void AnUnbalancedBracket_IsRefused(string text, string sentence)
    {
        Assert.Equal(sentence, Refused(text));
    }

    [Theory]
    [InlineData("type = epic project = AER", "column 13: expected and, or, order by or the end of the query - not project")]
    [InlineData("type = epic type", "column 13: expected and, or, order by or the end of the query - not type")]
    public void ATwoClausesWithNoJoin_AreRefused(string text, string sentence)
    {
        Assert.Equal(sentence, Refused(text));
    }

    [Theory]
    [InlineData("type = epic and", "column 16: a field is missing at the end of the query")]
    [InlineData("type = epic or", "column 15: a field is missing at the end of the query")]
    [InlineData("not", "column 4: a field is missing at the end of the query")]
    [InlineData("and type = epic", "column 1: a field is expected here - not and")]
    [InlineData("type = epic and and", "column 17: a field is expected here - not and")]
    [InlineData("= epic", "column 1: a field is expected here - not =")]
    public void AJoinWithNothingAfterIt_IsRefused(string text, string sentence)
    {
        Assert.Equal(sentence, Refused(text));
    }

    [Fact]
    public void AnEmptyBracket_IsRefused() =>
        Assert.StartsWith("column 2: ", Refused("()"));

    [Fact]
    public void NotIn_NeedsItsIn() =>
        Assert.StartsWith("column 10: ", Refused("type not epic"));

    [Fact]
    public void IsNot_NeedsItsEmpty() =>
        Assert.StartsWith("column ", Refused("type is not"));

    [Theory]
    [InlineData("type @ epic", "column 6: \"@\" is not part of a query")]
    [InlineData("type ! epic", "column 6: ! is written != or !~")]
    [InlineData("type == epic", "column 7: a value is missing after = - not =")]
    public void ACharacterTheLanguageDoesNotHave_IsRefusedWhereItStands(string text, string sentence)
    {
        Assert.Equal(sentence, Refused(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingAtAll_IsRefusedByTheParser(string text) =>
        Assert.Equal("column 1: a query is missing", Refused(text));

    // ---- Limits ----

    [Fact]
    public void AQueryOfTheLongestLength_IsRead()
    {
        var text = "a = " + new string('x', HqlSyntax.MaxLength - 4);

        Assert.Equal(HqlSyntax.MaxLength, text.Length);
        Assert.Equal(HqlSyntax.MaxLength - 4, Clause(text).Values[0].Text.Length);
    }

    [Fact]
    public void AQueryOneCharacterTooLong_NamesTheLimit()
    {
        var text = "a = " + new string('x', HqlSyntax.MaxLength - 3);

        Assert.Equal($"column {HqlSyntax.MaxLength + 1}: a query is at most 1000 characters - this one has 1001", Refused(text));
    }

    [Fact]
    public void FiftyClauses_AreRead_AndFiftyOneAreRefusedAtTheFirstPastTheLimit()
    {
        var fifty = string.Join(" or ", Enumerable.Range(0, 50).Select(n => $"a = {n}"));
        Assert.NotNull(HqlSyntax.Parse(fifty).Tree);

        var clauses = new List<HqlClause>();
        HqlSyntax.Collect(HqlSyntax.Parse(fifty).Tree!, clauses);
        Assert.Equal(50, clauses.Count);

        var fiftyOne = fifty + " or a = 50";
        Assert.Equal($"column {fifty.Length + 5}: a query has at most 50 clauses", Refused(fiftyOne));
    }

    [Fact]
    public void AListOfAHundredValues_IsRead_AndOneMoreIsRefused()
    {
        var hundred = string.Join(", ", Enumerable.Range(0, 100));
        Assert.Equal(100, Clause($"a in ({hundred})").Values.Count);

        var sentence = Refused($"a in ({hundred}, 100)");
        Assert.Equal($"column {"a in (".Length + hundred.Length + 3}: a list holds at most 100 values", sentence);
    }

    [Fact]
    public void ThreeHundredNestedBrackets_NeitherThrowNorOverflow_AndAreRefusedWithTheLimit()
    {
        var text = new string('(', 400) + "a = 1" + new string(')', 400);

        var sentence = Refused(text);

        Assert.Equal("column 33: a query nests brackets and nots at most 32 deep", sentence);
    }

    [Fact]
    public void BracketsToTheLimit_AreRead()
    {
        var text = new string('(', 32) + "a = 1" + new string(')', 32);

        Assert.IsType<HqlClause>(Tree(text));
    }

    [Fact]
    public void AHundredNots_AreRefusedWithTheLimit()
    {
        var text = string.Concat(Enumerable.Repeat("not ", 100)) + "a = 1";

        Assert.StartsWith("column 129: a query nests brackets and nots at most 32 deep", Refused(text));
    }

    [Fact]
    public void ManyNots_ThatDoNotNest_AreRead()
    {
        var text = string.Join(" and ", Enumerable.Range(0, 40).Select(n => $"not a = {n}"));

        Assert.NotNull(HqlSyntax.Parse(text).Tree);
    }

    [Fact]
    public void TheLongestQueryOfNestedBrackets_Terminates()
    {
        // Under the length limit, and as deep as it can be made: it must come
        // back as a refusal, not as a stack overflow that takes the process.
        var text = string.Concat(Enumerable.Repeat("(not ", 150)) + "a = 1" + new string(')', 150);
        Assert.True(text.Length <= HqlSyntax.MaxLength);

        Assert.StartsWith("column ", Refused(text));
    }

    // ---- Order by ----

    private static IReadOnlyList<HqlOrder> Order(string text)
    {
        var parsed = HqlSyntax.Parse(text);
        Assert.Null(parsed.Refusal);
        return parsed.Order;
    }

    [Fact]
    public void OrderByAlone_IsAQueryWithNoTree()
    {
        var parsed = HqlSyntax.Parse("order by created");

        Assert.Null(parsed.Refusal);
        Assert.Null(parsed.Tree);
        Assert.Equal(["created"], parsed.Order.Select(o => o.Field));
    }

    [Fact]
    public void OrderBy_FollowsATree()
    {
        var parsed = HqlSyntax.Parse("type = epic order by created");

        Assert.Null(parsed.Refusal);
        Assert.NotNull(parsed.Tree);
        Assert.Equal(["created"], parsed.Order.Select(o => o.Field));
    }

    [Fact]
    public void NoOrderBy_IsAnEmptyOrder() =>
        Assert.Empty(Order("type = epic"));

    [Theory]
    [InlineData("order by created", false)]
    [InlineData("order by created asc", false)]
    [InlineData("order by created ASC", false)]
    [InlineData("order by created desc", true)]
    [InlineData("order by created DESC", true)]
    public void ADirection_IsAscUnlessWrittenDesc(string text, bool descending)
    {
        var order = Order(text);

        Assert.Equal(descending, Assert.Single(order).Descending);
    }

    [Fact]
    public void UpToThreeFields_AreReadInOrder_EachWithItsOwnDirection()
    {
        var order = Order("order by key, created desc, status");

        Assert.Equal(["key", "created", "status"], order.Select(o => o.Field));
        Assert.Equal([false, true, false], order.Select(o => o.Descending));
    }

    [Theory]
    [InlineData("OrDeR bY created")]
    [InlineData("order BY created")]
    [InlineData("ORDER BY created")]
    public void OrderByIsReadInAnyCase(string text) =>
        Assert.Equal(["created"], Order(text).Select(o => o.Field));

    [Fact]
    public void OrderAndBy_OnTheirOwn_StayWords()
    {
        Assert.Equal(["order"], Clause("title ~ order").Values.Select(v => v.Text));
        Assert.Equal("order", Clause("order = x").Field);
        Assert.Equal(["x"], Clause("order = x").Values.Select(v => v.Text));
        Assert.Equal(["by"], Clause("a in (by)").Values.Select(v => v.Text));
    }

    [Theory]
    [InlineData("order by", "column 9: order by is missing a field")]
    [InlineData("order by created,", "column 18: order by is missing a field")]
    [InlineData("order created", "column 7: to sort, write order by")]
    [InlineData("order by created sideways", "column 18: sideways is not a direction - write asc or desc")]
    [InlineData("order by created desc asc", "column 23: order by comes last - expected a comma or the end of the query, not asc")]
    [InlineData("order by created and type = bug", "column 18: order by comes last - expected a comma or the end of the query, not and")]
    [InlineData("order by key, created, due, status", "column 29: order by takes at most 3 fields")]
    [InlineData("a = order by", "column 5: order by is a keyword - put it in quotes to use it as a value")]
    public void AMalformedOrderBy_IsRefusedAndWhere(string text, string sentence)
    {
        Assert.Equal(sentence, Refused(text));
    }
}
