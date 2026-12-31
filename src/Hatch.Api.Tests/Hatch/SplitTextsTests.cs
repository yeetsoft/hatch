using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The two texts a split writes, each on its own.</summary>
public class SplitTextsTests
{
    private static readonly DateTimeOffset On = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AFirstSplit_AddsTheSection_WithDateQuestionNewKeyAndMovedKeys()
    {
        var text = SplitTexts.OriginalSection("Summary.\n\n## Plan\n\nDo it.", On, "Which half goes first?", "HA-50", ["HA-11", "HA-12"]);

        Assert.StartsWith("Summary.\n\n## Plan\n\nDo it.\n\n## Split off\n\n", text);
        Assert.Contains("2026-12-31", text);
        Assert.Contains("Which half goes first?", text);
        Assert.Contains("HA-50", text);
        Assert.Contains("No longer part of this ticket:\n- HA-11\n- HA-12", text);
        Assert.Equal(1, Count(text, "## Split off"));
    }

    [Fact]
    public void ASecondSplit_AddsABlockToTheOneSection_NewestLast()
    {
        var first = SplitTexts.OriginalSection("Summary.", On, "First?", "HA-50", ["HA-11"]);
        var second = SplitTexts.OriginalSection(first, On.AddDays(2), "Second?", "HA-60", ["HA-12"]);

        Assert.Equal(1, Count(second, "## Split off"));
        Assert.True(second.IndexOf("First?", StringComparison.Ordinal) < second.IndexOf("Second?", StringComparison.Ordinal));
        Assert.Contains("2027-01-02", second);
        Assert.EndsWith("- HA-12\n", second);
    }

    [Fact]
    public void ASecondSplit_KeepsAHeadingThatFollowsTheSection_AfterTheNewBlock()
    {
        var first = SplitTexts.OriginalSection("Summary.", On, "First?", "HA-50", ["HA-11"]) + "\n## Notes\n\nKept.\n";
        var second = SplitTexts.OriginalSection(first, On, "Second?", "HA-60", ["HA-12"]);

        Assert.Equal(1, Count(second, "## Split off"));
        Assert.True(second.IndexOf("Second?", StringComparison.Ordinal) < second.IndexOf("## Notes", StringComparison.Ordinal));
        Assert.EndsWith("Kept.\n", second);
    }

    [Fact]
    public void AnEmptySpecification_GetsJustTheSection()
    {
        var text = SplitTexts.OriginalSection("", On, "Q?", "HA-50", ["HA-11"]);

        Assert.StartsWith("## Split off\n\n", text);
    }

    [Fact]
    public void TheNewEpic_OpensWithWhatItWaitsForAndItsTickets_ThenTheOriginalsText()
    {
        var text = SplitTexts.NewEpic("Waits for the answer on HA-9.", [("HA-11", "First"), ("HA-12", "Second")], "HA-4", "Original summary.\n\n## Plan\n\nDo it.");

        Assert.StartsWith("Waits for the answer on HA-9.\n\n", text);
        Assert.Contains("- HA-11 First\n- HA-12 Second", text);
        Assert.Contains("## From HA-4\n\nOriginal summary.\n\n## Plan\n\nDo it.\n", text);
        Assert.True(text.IndexOf("HA-12", StringComparison.Ordinal) < text.IndexOf("## From HA-4", StringComparison.Ordinal));
        Assert.DoesNotContain("The rest is in", text);
    }

    [Fact]
    public void ALongOriginal_IsCutAtALine_AndEndsWithARelativeLink()
    {
        var original = string.Join("\n", Enumerable.Range(0, 3000).Select(i => $"line {i:D5} of the original"));
        Assert.True(original.Length > SplitTexts.MaxCarriedLength);

        var text = SplitTexts.NewEpic("Waits.", [], "HA-4", original);

        Assert.EndsWith("The rest is in [HA-4](/issues/HA-4).\n", text);
        Assert.DoesNotContain("line 02999", text);
        var carried = text[(text.IndexOf("## From HA-4\n\n", StringComparison.Ordinal) + 14)..text.IndexOf("\n\nThe rest is in", StringComparison.Ordinal)];
        Assert.True(carried.Length <= SplitTexts.MaxCarriedLength);
        Assert.StartsWith("line 00000", carried);
        // Cut at a line: the last carried line is whole.
        Assert.EndsWith("of the original", carried);
    }

    [Fact]
    public void ASpecificationNearTheLimit_StaysUnderIt_AfterTheSectionIsAdded()
    {
        var near = new string('a', EfHatchIssue.MaxSpecificationLength - 100);
        var text = SplitTexts.OriginalSection(near, On, "Q?", "HA-50", ["HA-11"]);
        var epic = SplitTexts.NewEpic("Waits.", [("HA-11", "T")], "HA-4", near);

        Assert.True(epic.Length < EfHatchIssue.MaxSpecificationLength);
        // The section is short; the caller refuses an original this close to the limit.
        Assert.True(text.Length - near.Length < 400);
    }

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
            n++;
        return n;
    }
}
