using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary><see cref="FeedVerdict.Judge"/> and <see cref="FeedVerdict.Describe"/>: the rule, with no database.</summary>
public class FeedVerdictTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static FeedSetting Setting(int? floor = 6, int batch = 10, int limit = 1) => new("HA", floor, batch, limit);

    private static FeedVerdict Judge(
        FeedSetting? setting = null, int count = 2, FeedBrainstorm? open = null,
        FeedBrainstorm[]? filed = null, bool row = true, int pitches = 0) =>
        FeedVerdict.Judge(setting ?? Setting(), count, pitches, open, filed ?? [], row, Now);

    [Fact]
    public void NoFloor_IsOff()
    {
        var verdict = Judge(Setting(floor: null));
        Assert.Equal(FeedVerdictKind.Off, verdict.Kind);
        Assert.Equal("HA: the feed is off.", verdict.Sentence);
    }

    [Fact]
    public void OffComesBeforeEverythingElse()
    {
        var verdict = Judge(Setting(floor: null), count: 0, open: new("HA-1", Now), row: false);
        Assert.Equal(FeedVerdictKind.Off, verdict.Kind);
    }

    [Fact]
    public void TheCount_CarriesThroughEveryKind()
    {
        Assert.Equal(6, Judge(count: 6).Count);
        Assert.Equal(2, Judge(count: 2, open: new("HA-1", Now)).Count);
        Assert.Equal(2, Judge(count: 2, row: false).Count);
        Assert.Equal(2, Judge(count: 2).Count);
        Assert.Equal(2, Judge(count: 2, filed: [new("HA-1", Now.AddHours(-1))]).Count);
    }

    [Fact]
    public void AtTheFloor_FilesNothing()
    {
        var verdict = Judge(count: 6);
        Assert.Equal(FeedVerdictKind.AtFloor, verdict.Kind);
        Assert.Equal("HA: 6 ideas waiting against a floor of 6.", verdict.Sentence);
    }

    [Fact]
    public void AboveTheFloor_SaysTheCount()
    {
        var verdict = Judge(count: 8);
        Assert.Equal(FeedVerdictKind.AtFloor, verdict.Kind);
        Assert.Equal("HA: 8 ideas waiting against a floor of 6.", verdict.Sentence);
    }

    [Fact]
    public void AtTheFloorComesBeforeAnOpenBrainstorm()
    {
        Assert.Equal(FeedVerdictKind.AtFloor, Judge(count: 6, open: new("HA-9", Now)).Kind);
    }

    [Fact]
    public void OneIdea_IsSingular()
    {
        var verdict = Judge(count: 1);
        Assert.StartsWith("HA: 1 idea waiting against a floor of 6.", verdict.Sentence);
        Assert.DoesNotContain("1 ideas", verdict.Sentence);
    }

    [Fact]
    public void Pitches_AreSaidToWaitOnThePitchesPage()
    {
        var verdict = Judge(count: 5, pitches: 3);
        Assert.Equal(FeedVerdictKind.Due, verdict.Kind);
        Assert.Equal(3, verdict.Pitches);
        Assert.Equal(
            "HA: 5 ideas waiting against a floor of 6, 3 of them on the Pitches page. A brainstorm for 10 ideas is due.",
            verdict.Sentence);
    }

    [Fact]
    public void OnePitch_IsStillCountedAsAnIdeaAndSaysItWaitsThere()
    {
        Assert.Equal(
            "HA: 1 idea waiting against a floor of 6, 1 of them on the Pitches page. A brainstorm for 10 ideas is due.",
            Judge(count: 1, pitches: 1).Sentence);
    }

    [Fact]
    public void NoPitches_SaysNothingOfThePitchesPage()
    {
        var verdict = Judge(count: 5, pitches: 0);
        Assert.DoesNotContain("Pitches page", verdict.Sentence);
        Assert.Equal(0, verdict.Pitches);
    }

    [Fact]
    public void ThePitchesClause_ComesBeforeWhateverTheKindAdds()
    {
        Assert.Equal(
            "HA: 6 ideas waiting against a floor of 6, 6 of them on the Pitches page.",
            Judge(count: 6, pitches: 6).Sentence);
        Assert.Equal(
            "HA: 2 ideas waiting against a floor of 6, 2 of them on the Pitches page. HA-3600 is brainstorming.",
            Judge(count: 2, pitches: 2, open: new("HA-3600", Now)).Sentence);
    }

    [Fact]
    public void AnOpenBrainstorm_NamesItself()
    {
        var verdict = Judge(open: new("HA-3600", Now.AddHours(-1)));
        Assert.Equal(FeedVerdictKind.Open, verdict.Kind);
        Assert.Equal("HA: 2 ideas waiting against a floor of 6. HA-3600 is brainstorming.", verdict.Sentence);
        Assert.Equal("HA-3600", verdict.OpenKey);
    }

    [Fact]
    public void OpenComesBeforeTheLimitAndTheRow()
    {
        var verdict = Judge(open: new("HA-3600", Now), filed: [new("HA-3600", Now.AddHours(-1))], row: false);
        Assert.Equal(FeedVerdictKind.Open, verdict.Kind);
    }

    [Fact]
    public void TheLimitFiled_SaysWhenTheNextMay()
    {
        var filedAt = new DateTimeOffset(2026, 12, 17, 14, 5, 0, TimeSpan.Zero);
        var verdict = Judge(filed: [new("HA-1", filedAt)]);
        Assert.Equal(FeedVerdictKind.LimitReached, verdict.Kind);
        Assert.Equal(filedAt.AddHours(24), verdict.NextMayFileAt);
        Assert.Equal(
            "HA: 2 ideas waiting against a floor of 6. The day's limit is filed; the next may file after 2026-12-18 14:05 UTC.",
            verdict.Sentence);
    }

    [Fact]
    public void ALimitOfTwo_WaitsForTheOlderOfTheTwoToAgeOut()
    {
        var older = Now.AddHours(-20);
        var newer = Now.AddHours(-2);
        var verdict = Judge(Setting(limit: 2), filed: [new("HA-2", newer), new("HA-1", older)]);
        Assert.Equal(FeedVerdictKind.LimitReached, verdict.Kind);
        Assert.Equal(older.AddHours(24), verdict.NextMayFileAt);
    }

    [Fact]
    public void ALimitOfTwo_WithOneFiled_IsStillDue()
    {
        Assert.Equal(FeedVerdictKind.Due, Judge(Setting(limit: 2), filed: [new("HA-1", Now.AddHours(-2))]).Kind);
    }

    [Fact]
    public void LoweringTheLimitBelowWhatIsFiled_WaitsUntilTheCountFallsBelowIt()
    {
        var a = Now.AddHours(-20);
        var b = Now.AddHours(-10);
        var c = Now.AddHours(-2);
        var verdict = Judge(Setting(limit: 2), filed: [new("HA-1", a), new("HA-2", b), new("HA-3", c)]);
        Assert.Equal(b.AddHours(24), verdict.NextMayFileAt);
    }

    [Fact]
    public void ABrainstormExactlyADayOld_NoLongerCounts()
    {
        Assert.Equal(FeedVerdictKind.Due, Judge(filed: [new("HA-1", Now.AddHours(-24))]).Kind);
    }

    [Fact]
    public void WithNoRow_NothingIsFiled()
    {
        var verdict = Judge(row: false);
        Assert.Equal(FeedVerdictKind.NoRow, verdict.Kind);
        Assert.Equal("HA: 2 ideas waiting against a floor of 6. No playbook row would run a brainstorm.", verdict.Sentence);
    }

    [Fact]
    public void TheLimitComesBeforeTheMissingRow()
    {
        Assert.Equal(FeedVerdictKind.LimitReached, Judge(filed: [new("HA-1", Now.AddHours(-1))], row: false).Kind);
    }

    [Fact]
    public void Due_AsksForTheBatch_WhereTheGapIsSmaller()
    {
        var verdict = Judge(count: 2);
        Assert.Equal(FeedVerdictKind.Due, verdict.Kind);
        Assert.Equal(10, verdict.Asked);
        Assert.Equal("HA: 2 ideas waiting against a floor of 6. A brainstorm for 10 ideas is due.", verdict.Sentence);
    }

    [Fact]
    public void Due_AsksForTheGap_WhereItIsLarger()
    {
        var verdict = Judge(Setting(floor: 30, batch: 10), count: 5);
        Assert.Equal(25, verdict.Asked);
        Assert.EndsWith("A brainstorm for 25 ideas is due.", verdict.Sentence);
    }

    [Fact]
    public void Describe_TitlesTheBrainstormAndQuotesTheBrief()
    {
        var (title, specification) = FeedVerdict.Describe(10, Now, "Make it faster.\n\nDo not touch auth.");
        Assert.Equal("Brainstorm: 10 ideas on 2026-12-18", title);
        Assert.Contains("> Make it faster.\n>\n> Do not touch auth.", specification);
        Assert.EndsWith("Ask for 10 ideas.", specification);
    }

    [Fact]
    public void Describe_WithABlankBrief_SaysNoneIsSet()
    {
        var (_, specification) = FeedVerdict.Describe(4, Now, "  ");
        Assert.Contains("No brief is set", specification);
        Assert.DoesNotContain("> ", specification);
        Assert.EndsWith("Ask for 4 ideas.", specification);
    }
}
