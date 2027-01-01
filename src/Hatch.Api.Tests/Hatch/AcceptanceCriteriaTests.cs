using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>Reading a brief's acceptance criteria out of its text.</summary>
public class AcceptanceCriteriaTests
{
    [Theory]
    [InlineData("## Acceptance")]
    [InlineData("## Acceptance criteria")]
    [InlineData("## Acceptance criterion")]
    [InlineData("## Done when")]
    [InlineData("## Done means")]
    [InlineData("## What done means")]
    [InlineData("## What done looks like")]
    [InlineData("# ACCEPTANCE CRITERIA")]
    [InlineData("###### acceptance criteria")]
    [InlineData("## Acceptance criteria ##")]
    [InlineData("## Done when:")]
    [InlineData("## Acceptance criteria (all of them)")]
    [InlineData("## **Acceptance criteria**")]
    [InlineData("**Acceptance criteria**")]
    [InlineData("**Acceptance criteria:**")]
    [InlineData("__Done when__:")]
    public void EachHeading_Counts(string heading) =>
        Assert.Equal(["one", "two"], Read($"{heading}\n\n- one\n- two\n").Criteria);

    [Theory]
    [InlineData("## Acceptances")]
    [InlineData("## Done whenever")]
    [InlineData("## Plan")]
    [InlineData("Acceptance criteria")]
    [InlineData("**Done when:** it works.")]
    [InlineData("**Plan** and **Acceptance**")]
    [InlineData("####### Acceptance")]
    public void AnythingElse_IsNotTheSection(string line)
    {
        var read = Read($"{line}\n\n- one\n- two\n");

        Assert.Empty(read.Criteria);
        Assert.Empty(read.AlsoSaid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A description with no section.\n\n- one\n- two")]
    public void NoSection_HoldsNothing(string text) => Assert.Empty(Read(text).Criteria);

    [Fact]
    public void OnlyTheFirstSectionIsRead() =>
        Assert.Equal(["one"], Read("## Acceptance\n- one\n\n## Done when\n- two\n").Criteria);

    [Fact]
    public void NumbersAndEveryBullet_AreItems_AndTheMarkerIsDropped() =>
        Assert.Equal(
            ["a", "b", "c", "d", "e"],
            Read("## Acceptance\n1. a\n2) b\n- c\n* d\n+ e\n").Criteria);

    [Fact]
    public void WordsAreKeptAsWritten() =>
        Assert.Equal(["`hatch split` says **what** moves", "[ ] ticked"],
            Read("## Acceptance\n- `hatch split` says **what** moves\n- [ ] ticked\n").Criteria);

    [Fact]
    public void WithNoList_EachParagraphIsOne()
    {
        var read = Read("## Acceptance\n\nThe first\nwraps.\n\nThe second.\n\n\nThe third.\n");

        Assert.Equal(["The first\nwraps.", "The second.", "The third."], read.Criteria);
        Assert.Empty(read.AlsoSaid);
    }

    [Fact]
    public void WhatIsNestedUnderAnItem_IsPartOfIt()
    {
        var read = Read(
            "## Acceptance\n1. one\n   - nested\n     deeper\n   more\n2. two\nlazy\n\n   after a blank\n\n- three\n\n  text set in\n");

        Assert.Equal(
            ["one\n- nested\n  deeper\nmore", "two\nlazy\n\nafter a blank", "three\n\ntext set in"],
            read.Criteria);
        Assert.Empty(read.AlsoSaid);
    }

    [Fact]
    public void AMarkerLeftOfTheItemsText_IsAnItemOfItsOwn() =>
        Assert.Equal(["one", "two"], Read("## Acceptance\n1. one\n  - two\n").Criteria);

    [Fact]
    public void ACodeBlockUnderAnItem_IsItsOwn_AndAListInItIsNotRead() =>
        Assert.Equal(
            ["run:\n```\n- not one\n# nor a heading\n```", "two"],
            Read("## Acceptance\n- run:\n  ```\n  - not one\n  # nor a heading\n  ```\n- two\n").Criteria);

    [Fact]
    public void ACodeBlockOpenedOnTheMarkersLine_HoldsItsWords() =>
        Assert.Equal(
            ["```\nx\n```", "two"],
            Read("## Acceptance\n- ```\n  x\n  ```\n- two\n").Criteria);

    [Fact]
    public void ACodeBlockUnderNoItem_JoinsTheBlockBefore_AndItsListIsNotRead()
    {
        var read = Read("## Acceptance\n\nLike this:\n\n```\n- not one\n- nor this\n```\n\nAnd so.");

        Assert.Equal(["Like this:\n\n```\n- not one\n- nor this\n```", "And so."], read.Criteria);
    }

    [Fact]
    public void ACodeBlockWithNothingBeforeIt_IsDropped() =>
        Assert.Equal(["one"], Read("## Acceptance\n```\n- not one\n```\n- one\n").Criteria);

    [Fact]
    public void AHeadingInACodeBlock_IsNotTheSection() =>
        Assert.Empty(Read("```\n## Acceptance\n- one\n```\n").Criteria);

    [Fact]
    public void BesideAList_TheParagraphsAreAlsoSaid()
    {
        var read = Read("## Acceptance\n\nAll on a laptop.\n\n- one\n- two\n\nNothing else changes.\n");

        Assert.Equal(["one", "two"], read.Criteria);
        Assert.Equal(["All on a laptop.", "Nothing else changes."], read.AlsoSaid);
    }

    [Fact]
    public void ARuleLine_OnlySeparates() =>
        Assert.Equal(["a", "b", "c"], Read("**Acceptance**\na\n***\nb\n*****\n- - -\nc\n").Criteria);

    [Fact]
    public void AHashSection_EndsAtTheSameLevelOrHigher_AndSkipsWhatIsInside()
    {
        var read = Read("## Acceptance\n- one\n### Also\n**Then**\n- two\n## Plan\n- three\n");

        Assert.Equal(["one", "two"], read.Criteria);
        Assert.Empty(read.AlsoSaid);
        Assert.Equal(["one"], Read("### Acceptance\n- one\n# Plan\n- two\n").Criteria);
    }

    [Theory]
    [InlineData("## Plan")]
    [InlineData("**Plan**")]
    public void ABoldSection_EndsAtTheNextHeadingOrBoldLine(string next) =>
        Assert.Equal(["one"], Read($"**Acceptance**\n- one\n{next}\n- two\n").Criteria);

    [Fact]
    public void ABoldLineSetInUnderAnItem_IsPartOfIt() =>
        Assert.Equal(["one\n**Note**", "two"], Read("**Acceptance**\n- one\n  **Note**\n- two\n").Criteria);

    [Fact]
    public void OneCriterion_IsReadAsOne() => Assert.Equal(["only"], Read("## Acceptance\n- only\n-\n").Criteria);

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void OtherLineEndings_ReadTheSame(string ending) =>
        Assert.Equal(["one\nwraps", "two"], Read(string.Join(ending, "## Acceptance", "", "- one", "  wraps", "- two")).Criteria);

    [Theory]
    [InlineData("# Acceptance", "## Split off")]
    [InlineData("## Acceptance", "## Split off")]
    [InlineData("## Acceptance", "### Split off")]
    [InlineData("### Acceptance", "## Split off")]
    [InlineData("### Acceptance", "# Split off")]
    [InlineData("**Acceptance criteria**", "## Split off")]
    [InlineData("## Acceptance", "## split off:")]
    public void ASplitOffHeading_EndsTheCriteria_AtAnyLevel(string heading, string splitOff) =>
        Assert.Equal(
            ["one", "two"],
            Read($"{heading}\n\n- one\n- two\n\n{splitOff}\n\n- **3** three\n\n- **4** four\n").Criteria);

    [Fact]
    public void CriteriaQuotedUnderSplitOff_AreNeverReadBack_EvenWithTheirOwnHeading()
    {
        var text = "Intro.\n\n## Split off\n\n2026-12-31: which?\n\nCriteria that moved:\n- **4** four\n  ## Acceptance criteria\n  - nested\n\n## Acceptance criteria\n\n- one\n- two\n";

        Assert.Equal(["one", "two"], Read(text).Criteria);
        Assert.Empty(Read("## Split off\n\n- **4** four\n  ## Acceptance criteria\n  - nested\n").Criteria);
    }

    private static AcceptanceCriteria.Result Read(string text) => AcceptanceCriteria.Read(text);
}
