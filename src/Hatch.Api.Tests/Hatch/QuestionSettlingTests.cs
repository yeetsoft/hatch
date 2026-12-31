using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The rule for settling a waiting question, one refusal at a time. No database and no clock: the rule takes
/// the facts and the time.
/// </summary>
public class QuestionSettlingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly string Recommended = Questions.WriteOptions(
        [new QuestionOptionDto("per-node", Recommended: true), new QuestionOptionDto("global")])!;

    /// <summary>The recommendation is a chore, and one option goes on without it.</summary>
    private static readonly string Fallback = Questions.WriteOptions(
        [new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true), new QuestionOptionDto("skip", GoesOn: true)])!;

    private static readonly QuestionSettling.Clock Clock = new(EasyMinutes: 60, HardMinutes: 1440, Level: QuestionLevels.BuildName);

    /// <summary>A question that settles at <see cref="Now"/>, with one thing changed per case.</summary>
    private static QuestionSettling.Facts Facts(
        string? level = null, string? undo = QuestionUndo.Easy, string? options = null, TimeSpan? age = null,
        bool answered = false, DateTimeOffset? settledAt = null, bool terminal = false, bool deferred = false,
        bool dangerous = false, DateTimeOffset? personLevelAt = null) =>
        new(level, undo, options ?? Recommended, Now - (age ?? TimeSpan.FromMinutes(61)), answered, settledAt, terminal, deferred, dangerous, PersonLevelAt: personLevelAt);

    [Fact]
    public void ClockFor_UsesTheAwayWaitsOnlyWhileOwnersAreAway_AndOnlyWhereSet()
    {
        var level = QuestionLevels.BuildName;
        var hard = QuestionLevels.MergeName;

        QuestionSettling.Clock For(int? easy, int? slow, int? awayEasy, int? awayHard, bool away) =>
            QuestionSettling.ClockFor(easy, slow, awayEasy, awayHard, level, hard, away);

        Assert.Equal(new QuestionSettling.Clock(1440, 2880, level, hard), For(1440, 2880, 60, 120, away: false));
        Assert.Equal(new QuestionSettling.Clock(60, 120, level, hard), For(1440, 2880, 60, 120, away: true));
        Assert.Equal(new QuestionSettling.Clock(60, 2880, level, hard), For(1440, 2880, 60, null, away: true));
        Assert.Equal(new QuestionSettling.Clock(1440, 2880, level, hard), For(1440, 2880, null, null, away: true));
        Assert.Equal(new QuestionSettling.Clock(60, null, level, hard), For(null, null, 60, null, away: true));
    }

    [Theory]
    [InlineData(QuestionUndo.Easy, QuestionLevels.MergeName)]
    [InlineData(QuestionUndo.Hard, QuestionLevels.BuildName)]
    public void EachGradeSettlesToItsOwnLevel(string undo, string expected)
    {
        var clock = Clock with { Level = QuestionLevels.MergeName, HardLevel = QuestionLevels.BuildName };

        var settling = QuestionSettling.Decide(Facts(undo: undo, age: TimeSpan.FromDays(2)), clock, Now);

        Assert.Equal(expected, settling!.Level);
    }

    [Theory]
    [InlineData(QuestionUndo.Easy)]
    [InlineData(QuestionUndo.Hard)]
    public void WithNoHardLevel_BothGradesSettleToTheOne(string undo)
    {
        var clock = Clock with { Level = QuestionLevels.MergeName, HardLevel = null };

        var settling = QuestionSettling.Decide(Facts(undo: undo, age: TimeSpan.FromDays(2)), clock, Now);

        Assert.Equal(QuestionLevels.MergeName, settling!.Level);
    }

    [Fact]
    public void AllOwnersAway_NeedsAnOwner_AndEveryOwnersTimeAfterNow()
    {
        DateTimeOffset? Later = Now.AddDays(1);

        Assert.True(QuestionSettling.AllOwnersAway([Later], Now));
        Assert.True(QuestionSettling.AllOwnersAway([Later, Now.AddMinutes(1)], Now));
        Assert.False(QuestionSettling.AllOwnersAway([Later, null], Now));
        Assert.False(QuestionSettling.AllOwnersAway([], Now));
        Assert.False(QuestionSettling.AllOwnersAway([Now.AddMinutes(-1)], Now));
        Assert.False(QuestionSettling.AllOwnersAway([Now], Now));
        Assert.False(QuestionSettling.AllOwnersAway([null], Now));
    }

    [Fact]
    public void AParkedQuestion_IsNotSettled_HoweverLongItHasWaited()
    {
        Assert.Null(QuestionSettling.Decide(Facts(age: TimeSpan.FromDays(90)) with { Parked = true }, Clock, Now));
    }

    [Fact]
    public void TheTimeParked_IsNotPartOfTheWait()
    {
        // Asked 61 minutes ago: one minute parked leaves exactly the wait, and two leaves it short.
        Assert.NotNull(QuestionSettling.Decide(Facts() with { Paused = TimeSpan.FromMinutes(1) }, Clock, Now));
        Assert.Null(QuestionSettling.Decide(Facts() with { Paused = TimeSpan.FromMinutes(2) }, Clock, Now));
    }

    [Fact]
    public void AQuestionAPersonHasSetALevelOn_IsNeverSettled_AndOneNobodyTouchedStillIs()
    {
        Assert.Null(QuestionSettling.Decide(Facts(personLevelAt: Now.AddHours(-1)), Clock, Now));
        Assert.NotNull(QuestionSettling.Decide(Facts(), Clock, Now));
    }

    [Fact]
    public void AnEasyQuestion_SettlesToTheClocksLevel_AfterTheEasyWait()
    {
        var settling = QuestionSettling.Decide(Facts(), Clock, Now);

        Assert.Equal(new QuestionSettling.Settling(QuestionUndo.Easy, 60, QuestionLevels.BuildName, "per-node", NeededPerson: false), settling);
    }

    [Fact]
    public void AHardQuestion_WaitsTheHardWait_AndSettlesToTheMergeLevelWhenTheClockSaysMerge()
    {
        var clock = Clock with { Level = QuestionLevels.MergeName };

        Assert.Null(QuestionSettling.Decide(Facts(undo: QuestionUndo.Hard, age: TimeSpan.FromMinutes(1439)), clock, Now));
        Assert.Equal(
            new QuestionSettling.Settling(QuestionUndo.Hard, 1440, QuestionLevels.MergeName, "per-node", NeededPerson: false),
            QuestionSettling.Decide(Facts(undo: QuestionUndo.Hard, age: TimeSpan.FromMinutes(1441)), clock, Now));
    }

    [Fact]
    public void FiftyNineMinutesWaits_AndSixtyOneSettles_AndExactlyTheWaitSettles()
    {
        Assert.Null(QuestionSettling.Decide(Facts(age: TimeSpan.FromMinutes(59)), Clock, Now));
        Assert.NotNull(QuestionSettling.Decide(Facts(age: TimeSpan.FromMinutes(60)), Clock, Now));
        Assert.NotNull(QuestionSettling.Decide(Facts(age: TimeSpan.FromMinutes(61)), Clock, Now));
    }

    [Fact]
    public void AGradeWithNoWait_NeverSettles()
    {
        var hardOnly = Clock with { EasyMinutes = null };
        var easyOnly = Clock with { HardMinutes = null };

        Assert.Null(QuestionSettling.Decide(Facts(age: TimeSpan.FromDays(90)), hardOnly, Now));
        Assert.Null(QuestionSettling.Decide(Facts(undo: QuestionUndo.Hard, age: TimeSpan.FromDays(90)), easyOnly, Now));
        Assert.NotNull(QuestionSettling.Decide(Facts(undo: QuestionUndo.Hard, age: TimeSpan.FromDays(90)), hardOnly, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("risky")]
    public void AQuestionWithNoGrade_NeverSettles(string? undo)
    {
        Assert.Null(QuestionSettling.Decide(Facts(undo: undo, age: TimeSpan.FromDays(90)), Clock, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(QuestionLevels.HoldName)]
    public void ANullOrHoldLevel_Settles(string? level)
    {
        Assert.NotNull(QuestionSettling.Decide(Facts(level: level), Clock, Now));
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public void APersonSetLevel_IsLeftAlone(string level)
    {
        Assert.Null(QuestionSettling.Decide(Facts(level: level, age: TimeSpan.FromDays(90)), Clock, Now));
    }

    [Fact]
    public void AnAnsweredQuestion_IsLeftAlone()
    {
        Assert.Null(QuestionSettling.Decide(Facts(answered: true), Clock, Now));
    }

    [Fact]
    public void AQuestionAlreadySettled_IsNotSettledAgain()
    {
        Assert.Null(QuestionSettling.Decide(Facts(settledAt: Now.AddMinutes(-1)), Clock, Now));
    }

    [Fact]
    public void ATicketInATerminalOrDeferredColumn_IsLeftAlone()
    {
        Assert.Null(QuestionSettling.Decide(Facts(terminal: true), Clock, Now));
        Assert.Null(QuestionSettling.Decide(Facts(deferred: true), Clock, Now));
    }

    [Fact]
    public void DangerousWork_IsLeftAlone()
    {
        Assert.Null(QuestionSettling.Decide(Facts(dangerous: true), Clock, Now));
    }

    [Fact]
    public void AQuestionWithNoOptions_OrNoRecommendation_IsLeftAlone()
    {
        var unrecommended = Questions.WriteOptions([new QuestionOptionDto("a"), new QuestionOptionDto("b")]);

        Assert.Null(QuestionSettling.Decide(Facts(options: "[]"), Clock, Now));
        Assert.Null(QuestionSettling.Decide(Facts(options: "not json"), Clock, Now));
        Assert.Null(QuestionSettling.Decide(Facts(options: unrecommended), Clock, Now));
        Assert.Null(QuestionSettling.Decide(Facts() with { Options = null }, Clock, Now));
    }

    [Fact]
    public void ARecommendationThatNeedsAPerson_SettlesOnTheFallback_AtSixtyOneMinutesAndNotAtFiftyNine()
    {
        Assert.Null(QuestionSettling.Decide(Facts(options: Fallback, age: TimeSpan.FromMinutes(59)), Clock, Now));
        Assert.Equal(
            new QuestionSettling.Settling(QuestionUndo.Easy, 60, QuestionLevels.BuildName, "skip", NeededPerson: true),
            QuestionSettling.Decide(Facts(options: Fallback), Clock, Now));
    }

    [Fact]
    public void ARecommendationThatNeedsAPerson_WithNoFallback_IsLeftAlone()
    {
        var none = Questions.WriteOptions(
            [new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true), new QuestionOptionDto("another way")]);
        var fallbackNeedsAPerson = Questions.WriteOptions(
            [new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true), new QuestionOptionDto("ask them", GoesOn: true, NeedsPerson: true)]);

        Assert.Null(QuestionSettling.Decide(Facts(options: none, age: TimeSpan.FromDays(90)), Clock, Now));
        Assert.Null(QuestionSettling.Decide(Facts(options: fallbackNeedsAPerson, age: TimeSpan.FromDays(90)), Clock, Now));
    }

    [Fact]
    public void DangerousWork_IsLeftAlone_WithAFallbackToo()
    {
        Assert.Null(QuestionSettling.Decide(Facts(options: Fallback, dangerous: true), Clock, Now));
    }

    [Fact]
    public void AFallback_IsNotTaken_WhereTheRecommendationNeedsNobody()
    {
        var options = Questions.WriteOptions(
            [new QuestionOptionDto("alone", Recommended: true), new QuestionOptionDto("skip", GoesOn: true)]);

        Assert.Equal("alone", QuestionSettling.Decide(Facts(options: options), Clock, Now)!.Option);
    }

    [Fact]
    public void AClockWithNoLevel_OrAnUnknownOne_SettlesNothing()
    {
        Assert.Null(QuestionSettling.Decide(Facts(), Clock with { Level = null }, Now));
        Assert.Null(QuestionSettling.Decide(Facts(), Clock with { Level = QuestionLevels.HoldName }, Now));
    }
}
