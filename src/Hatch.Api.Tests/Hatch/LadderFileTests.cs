using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="LadderFile.Parse"/> and <see cref="LadderFile.Write"/> against
/// the shape HA-3960's plan pins: the HA-3861 example, line-numbered refusals,
/// defaults left out of the text, and that two spellings of one ladder write
/// the same characters.
/// </summary>
public class LadderFileTests
{
    /// <summary>The ladder shown in HA-3861's Specification, "What done looks like", copied verbatim.</summary>
    private const string Example =
        "stages:\n" +
        "  concept: Ideas\n" +
        "levels:\n" +
        "  3:\n" +
        "    name: Shipped\n" +
        "    meaning: A minimal working page, live at its own address.\n" +
        "    files: epic\n" +
        "    preApproved: true\n" +
        "    brief: |\n" +
        "      What a page needs before it ships ...\n" +
        "    capabilities:\n" +
        "      - name: Loads at its address\n" +
        "        statement: The page loads at its own address and draws without errors.\n" +
        "        howToTell: The address answers 200 and the browser console is clean.\n" +
        "  4:\n" +
        "    name: Featured\n" +
        "    files: epic\n" +
        "    design: true\n" +
        "    preApproved: true\n" +
        "  5:\n" +
        "    files: ambition\n";

    [Fact]
    public void Parse_TheHA3861Example_WritesBackToTheSameText()
    {
        var (ladder, problem) = LadderFile.Parse(Example);

        Assert.Null(problem);
        Assert.NotNull(ladder);
        Assert.Equal(Example, LadderFile.Write(ladder));
    }

    [Fact]
    public void Parse_TheHA3861Example_ReadsEveryField()
    {
        var (ladder, _) = LadderFile.Parse(Example);

        Assert.Equal("Ideas", ladder!.Stages[LadderStages.Concept]);

        var three = ladder.Levels["3"];
        Assert.Equal("Shipped", three.Name);
        Assert.Equal("A minimal working page, live at its own address.", three.Meaning);
        Assert.Equal(LadderFiles.Epic, three.Files);
        Assert.True(three.PreApproved);
        Assert.Null(three.Design);
        Assert.Equal("What a page needs before it ships ...\n", three.Brief); // the literal block's own trailing newline; LadderDto.Normalise trims it
        var capability = Assert.Single(three.Capabilities!);
        Assert.Equal("Loads at its address", capability.Name);
        Assert.Equal("The page loads at its own address and draws without errors.", capability.Statement);
        Assert.Equal("The address answers 200 and the browser console is clean.", capability.HowToTell);

        var four = ladder.Levels["4"];
        Assert.Equal("Featured", four.Name);
        Assert.True(four.Design);
        Assert.True(four.PreApproved);

        var five = ladder.Levels["5"];
        Assert.Equal(LadderFiles.Ambition, five.Files);
        Assert.Null(five.Name);
    }

    [Fact]
    public void Parse_EmptyText_IsAnEmptyLadder()
    {
        var (ladder, problem) = LadderFile.Parse("");

        Assert.Null(problem);
        Assert.NotNull(ladder);
        Assert.True(LadderDto.IsEmpty(ladder));
    }

    [Fact]
    public void Parse_NotYaml_NamesTheLine()
    {
        var (ladder, problem) = LadderFile.Parse("levels:\n  3: [this, is, a, sequence");

        Assert.Null(ladder);
        Assert.Contains("is not valid YAML", problem);
        Assert.Contains("(line", problem);
    }

    [Fact]
    public void Parse_ARootThatIsAList_IsRefused()
    {
        var (ladder, problem) = LadderFile.Parse("- one\n- two\n");

        Assert.Null(ladder);
        Assert.Equal("a ladder is a mapping of \"stages\" and \"levels\" (line 1)", problem);
    }

    [Fact]
    public void Parse_AnUnknownRootKey_NamesIt()
    {
        var (ladder, problem) = LadderFile.Parse("names:\n  x: y\n");

        Assert.Null(ladder);
        Assert.Equal("\"names\" is not a ladder field (line 1)", problem);
    }

    [Fact]
    public void Parse_AnUnknownStage_NamesIt()
    {
        var (ladder, problem) = LadderFile.Parse("stages:\n  shipped: Shipped\n");

        Assert.Null(ladder);
        Assert.Equal("\"shipped\" is not a stage (line 2)", problem);
    }

    [Fact]
    public void Parse_AStagesValueThatIsNotAScalar_IsRefused()
    {
        var (ladder, problem) = LadderFile.Parse("stages:\n  concept:\n    - a\n    - b\n");

        Assert.Null(ladder);
        Assert.StartsWith("the stage concept is a line of text", problem);
    }

    [Fact]
    public void Parse_AnUnknownLevelField_NamesIt()
    {
        var (ladder, problem) = LadderFile.Parse("levels:\n  3:\n    nickname: x\n");

        Assert.Null(ladder);
        Assert.StartsWith("\"nickname\" is not a field of a level", problem);
    }

    [Fact]
    public void Parse_ALevelThatIsNotAMapping_IsRefused()
    {
        var (ladder, problem) = LadderFile.Parse("levels:\n  3: shipped\n");

        Assert.Null(ladder);
        Assert.StartsWith("level 3 is a mapping of fields", problem);
    }

    [Fact]
    public void Parse_ADesignThatIsNotABoolean_IsRefused()
    {
        var (ladder, problem) = LadderFile.Parse("levels:\n  4:\n    design: sometimes\n");

        Assert.Null(ladder);
        Assert.StartsWith("level 4's design is true or false", problem);
    }

    [Fact]
    public void Parse_ACapabilityWithNoStatementField_ReadsAnEmptyOne()
    {
        var (ladder, problem) = LadderFile.Parse("levels:\n  3:\n    capabilities:\n      - name: x\n");

        Assert.Null(problem);
        Assert.Equal("", ladder!.Levels["3"].Capabilities![0].Statement);
    }

    [Fact]
    public void Parse_AnUnknownCapabilityField_NamesIt()
    {
        var (ladder, problem) = LadderFile.Parse("levels:\n  3:\n    capabilities:\n      - note: x\n");

        Assert.Null(ladder);
        Assert.StartsWith("\"note\" is not a capability field", problem);
    }

    [Fact]
    public void Write_ADefaultOfEveryKind_IsLeftOut()
    {
        var ladder = new LadderDto(
            new Dictionary<string, string>(),
            new Dictionary<string, LadderLevelDto>
            {
                ["3"] = new(Files: LadderFiles.None, Design: false, PreApproved: false),
            });

        Assert.Equal("", LadderFile.Write(ladder));
    }

    [Fact]
    public void Write_TwoSpellingsOfOneLadder_WriteTheSameText()
    {
        var withBlanks = new LadderDto(
            new Dictionary<string, string> { ["concept"] = "  Ideas  ", ["prototype"] = "" },
            new Dictionary<string, LadderLevelDto>
            {
                ["3"] = new(Name: "  Shipped  ", Files: "epic"),
                ["4"] = new(),
            });

        var trimmed = new LadderDto(
            new Dictionary<string, string> { ["concept"] = "Ideas" },
            new Dictionary<string, LadderLevelDto> { ["3"] = new(Name: "Shipped", Files: "epic") });

        Assert.Equal(LadderFile.Write(trimmed), LadderFile.Write(withBlanks));
    }

    [Fact]
    public void ParseWriteParse_TheExample_IsIdempotent()
    {
        var (first, _) = LadderFile.Parse(Example);
        var text = LadderFile.Write(first!);
        var (second, problem) = LadderFile.Parse(text);

        Assert.Null(problem);
        Assert.Equal(LadderDto.Normalise(first!), LadderDto.Normalise(second!));
    }
}
