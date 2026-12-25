using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The title and Specification of what a climb files.</summary>
public class ClimbSpecificationTests
{
    private static LadderDto Ladder(int level, LadderLevelDto own) =>
        new(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto> { [level.ToString()] = own });

    private static readonly LadderDto Bare = new(new Dictionary<string, string>(), new Dictionary<string, LadderLevelDto>());

    [Fact]
    public void TheTitle_IsTheAreaAndTheLaddersName_ElseTheNumber()
    {
        Assert.Equal("Alerts to Proved", ClimbSpecification.Title("Alerts", 2, Ladder(2, new(Name: "Proved"))));
        Assert.Equal("Alerts to TRL 3", ClimbSpecification.Title("Alerts", 3, Bare));
    }

    [Fact]
    public void ThePitchTheAreaWasMadeFrom_GoesLast()
    {
        var text = ClimbSpecification.Specification(
            "Alerts", null, 2, 6, Bare, [new(2, "Routing", "An alert reaches its owner.")], pitch: "Say who is told.");

        Assert.EndsWith(
            "- TRL 2: Routing: An alert reaches its owner.\n\nThe pitch this area was made from:\n\nSay who is told.\n", text);
        Assert.DoesNotContain("The pitch", ClimbSpecification.Specification("Alerts", null, 2, 6, Bare, []));
    }

    [Fact]
    public void ATitleTooLong_IsCutToWhatAnIssueHolds()
    {
        var title = ClimbSpecification.Title("Alerts", 2, Ladder(2, new(Name: new string('x', 400))));

        Assert.Equal(EfHatchIssue.MaxTitleLength, title.Length);
    }

    [Fact]
    public void TheSpecification_NamesTheAreaLevelAndGoal_ThenSummaryMeaningBriefAndCapabilities()
    {
        var ladder = Ladder(2, new(Name: "Proved", Meaning: "It is written down.", Brief: "Start with a note."));

        var text = ClimbSpecification.Specification(
            "Alerts", "Who is told what.", 2, 6, ladder,
            [new(2, "Routing", "An alert reaches its owner."), new(1, "Need", "The need is written.")]);

        Assert.Equal(
            "Bring Alerts to TRL 2 (Proved), on the way to its goal of TRL 6 (Shown in a relevant setting).\n"
            + "\nThe area: Who is told what.\n"
            + "\nWhat the level means: It is written down.\n"
            + "\nStart with a note.\n"
            + "\nCapabilities this serves:\n"
            + "- TRL 1: Need: The need is written.\n"
            + "- TRL 2: Routing: An alert reaches its owner.\n",
            text);
    }

    [Fact]
    public void WithNoSummaryBriefOrCapability_TheyAreLeftOut_AndTheMeaningIsTheHouses()
    {
        var text = ClimbSpecification.Specification("Alerts", "  ", 3, 4, Bare, []);

        Assert.Equal(
            "Bring Alerts to TRL 3 (Proof of concept), on the way to its goal of TRL 4 (Works in the lab).\n"
            + $"\nWhat the level means: {ReadinessScale.Levels[3].Meaning}\n",
            text);
    }

    [Fact]
    public void AnAmbitions_GivesTheGapAndWhatHasWorkBehindIt_InPlaceOfTheList()
    {
        var ladder = Ladder(2, new(Name: "Proved", Meaning: "It is written down.", Brief: "Start with a note."));

        var text = ClimbSpecification.Specification(
            "Alerts", "Who is told what.", 2, 6, ladder, [new(2, "Routing", "An alert reaches its owner.")],
            [new(2, "Routing", null), new(1, "Need", "served by AER-4"), new(2, "Digest", "driven by AER-2")]);

        Assert.Equal(
            "Bring Alerts to TRL 2 (Proved), on the way to its goal of TRL 6 (Shown in a relevant setting).\n"
            + "\nThe area: Who is told what.\n"
            + "\nWhat the level means: It is written down.\n"
            + "\nStart with a note.\n"
            + "\nThe gap, by level:\n"
            + "- TRL 1: Need (served by AER-4)\n"
            + "- TRL 2: Routing\n"
            + "- TRL 2: Digest (driven by AER-2)\n"
            + "\nThis ambition takes on 1 of the 3: the ones with nothing behind them. The rest stay where they are:\n"
            + "- Need: served by AER-4\n"
            + "- Digest: driven by AER-2\n",
            text);
    }
}
