using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="QuestionSettling.Forecast"/>: when and on what a question will settle, or why it never
/// will. No database and no clock: the rule takes the facts and answers at once, with no <c>now</c>.
/// </summary>
public class QuestionForecastTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly string Recommended = Questions.WriteOptions(
        [new QuestionOptionDto("per-node", Recommended: true), new QuestionOptionDto("global")])!;

    private static readonly QuestionSettling.Clock Clock = new(EasyMinutes: 60, HardMinutes: 1440, Level: QuestionLevels.BuildName);

    private static QuestionSettling.Facts Facts(
        string? level = null, string? undo = QuestionUndo.Easy, string? options = null,
        bool answered = false, DateTimeOffset? settledAt = null, bool terminal = false, bool deferred = false,
        bool dangerous = false, bool clockStopped = false, DateTimeOffset? personLevelAt = null) =>
        new(level, undo, options ?? Recommended, CreatedAt, answered, settledAt, terminal, deferred, dangerous, clockStopped, personLevelAt);

    // ---- Null: nothing left to forecast ----

    [Fact]
    public void AnAnsweredQuestion_ForecastsNothing() =>
        Assert.Null(QuestionSettling.Forecast(Facts(answered: true), Clock));

    [Fact]
    public void AQuestionAlreadySettled_ForecastsNothing() =>
        Assert.Null(QuestionSettling.Forecast(Facts(settledAt: CreatedAt.AddHours(1)), Clock));

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public void APersonSetLevel_ForecastsNothing(string level) =>
        Assert.Null(QuestionSettling.Forecast(Facts(level: level), Clock));

    [Fact]
    public void ATicketInATerminalOrDeferredColumn_ForecastsNothing()
    {
        Assert.Null(QuestionSettling.Forecast(Facts(terminal: true), Clock));
        Assert.Null(QuestionSettling.Forecast(Facts(deferred: true), Clock));
    }

    // ---- Settling: an At, a grade, a wait, a level, an option ----

    [Fact]
    public void AnEasyQuestion_ForecastsAtTheCreatedTimePlusTheEasyWait()
    {
        var forecast = QuestionSettling.Forecast(Facts(), Clock);

        Assert.NotNull(forecast);
        Assert.Null(forecast.Why);
        Assert.Equal(CreatedAt.AddMinutes(60), forecast.At);
        Assert.Equal(QuestionUndo.Easy, forecast.Grade);
        Assert.Equal(60, forecast.WaitMinutes);
        Assert.Equal(QuestionLevels.BuildName, forecast.Level);
        Assert.Equal("per-node", forecast.Option);
        Assert.False(forecast.NeedsPerson);
    }

    [Fact]
    public void AHardQuestion_ForecastsAtTheCreatedTimePlusTheHardWait_OnTheMergeClock()
    {
        var clock = Clock with { Level = QuestionLevels.MergeName };

        var forecast = QuestionSettling.Forecast(Facts(undo: QuestionUndo.Hard), clock);

        Assert.NotNull(forecast);
        Assert.Null(forecast.Why);
        Assert.Equal(CreatedAt.AddMinutes(1440), forecast.At);
        Assert.Equal(QuestionUndo.Hard, forecast.Grade);
        Assert.Equal(1440, forecast.WaitMinutes);
        Assert.Equal(QuestionLevels.MergeName, forecast.Level);
    }

    // ---- Parked ----

    [Fact]
    public void AParkedQuestion_SaysParked_AndNamesNoTime()
    {
        var forecast = QuestionSettling.Forecast(Facts() with { Parked = true }, Clock);

        Assert.NotNull(forecast);
        Assert.Equal(QuestionSettling.WhyCodes.Parked, forecast.Why);
        Assert.Null(forecast.At);
        Assert.Equal("The clock is stopped because the ticket is parked.", QuestionSettling.Sentence(forecast.Why!));
    }

    [Fact]
    public void TheTimeParked_MovesTheTimeOn()
    {
        var forecast = QuestionSettling.Forecast(Facts() with { Paused = TimeSpan.FromHours(3) }, Clock);

        Assert.Equal(CreatedAt.AddMinutes(60).AddHours(3), forecast!.At);
    }

    [Fact]
    public void EveryOtherReason_WinsOverParked()
    {
        string? Why(QuestionSettling.Facts facts, QuestionSettling.Clock? clock = null) =>
            QuestionSettling.Forecast(facts with { Parked = true }, clock ?? Clock)!.Why;

        Assert.Equal(QuestionSettling.WhyCodes.Stopped, Why(Facts(clockStopped: true)));
        Assert.Equal(QuestionSettling.WhyCodes.LevelSet, Why(Facts(personLevelAt: CreatedAt)));
        Assert.Equal(QuestionSettling.WhyCodes.NoWait, Why(Facts(), Clock with { Level = null }));
        Assert.Equal(QuestionSettling.WhyCodes.NoWait, Why(Facts(), Clock with { EasyMinutes = null }));
        Assert.Equal(QuestionSettling.WhyCodes.Dangerous, Why(Facts(dangerous: true)));
        Assert.Equal(QuestionSettling.WhyCodes.NoGrade, Why(Facts(undo: null)));
    }

    // ---- Marked to be split ----

    [Fact]
    public void AQuestionASplitNames_SaysSplit_NamesNoTime_AndNeverSettles()
    {
        var forecast = QuestionSettling.Forecast(Facts() with { Splitting = true }, Clock);

        Assert.NotNull(forecast);
        Assert.Equal(QuestionSettling.WhyCodes.Split, forecast.Why);
        Assert.Null(forecast.At);
        Assert.Equal("The clock is stopped because the ticket is waiting to be split.", QuestionSettling.Sentence(forecast.Why!));
        Assert.Null(QuestionSettling.Decide(Facts() with { Splitting = true }, Clock, CreatedAt.AddDays(90)));
    }

    [Fact]
    public void Parked_WinsOverSplit()
    {
        Assert.Equal(
            QuestionSettling.WhyCodes.Parked,
            QuestionSettling.Forecast(Facts() with { Parked = true, Splitting = true }, Clock)!.Why);
    }

    // ---- Why, first match wins ----

    [Fact]
    public void ALevelAPersonSet_ReadsLevelSet_AndNeverSettles()
    {
        var forecast = QuestionSettling.Forecast(Facts(personLevelAt: CreatedAt.AddMinutes(5)), Clock);

        Assert.NotNull(forecast);
        Assert.Null(forecast.At);
        Assert.Equal(QuestionSettling.WhyCodes.LevelSet, forecast.Why);
        Assert.Equal("A person set its level, so it waits for you.", QuestionSettling.Sentence(forecast.Why!));
        Assert.Null(QuestionSettling.Decide(Facts(personLevelAt: CreatedAt.AddMinutes(5)), Clock, CreatedAt.AddDays(2)));
    }

    [Fact]
    public void AStoppedClock_ReadsStopped_EvenWhenEverythingElseWouldSettle()
    {
        var forecast = QuestionSettling.Forecast(Facts(clockStopped: true), Clock);

        Assert.NotNull(forecast);
        Assert.Equal(QuestionSettling.WhyCodes.Stopped, forecast.Why);
        Assert.Null(forecast.At);
        Assert.Equal("The clock is stopped. It waits for you.", QuestionSettling.Sentence(forecast.Why));
    }

    [Theory]
    [InlineData(QuestionUndo.Easy, 60, QuestionLevels.MergeName)]
    [InlineData(QuestionUndo.Hard, 1440, QuestionLevels.BuildName)]
    public void TheForecastLevel_FollowsTheGrade(string undo, int wait, string level)
    {
        var clock = Clock with { Level = QuestionLevels.MergeName, HardLevel = QuestionLevels.BuildName };

        var forecast = QuestionSettling.Forecast(Facts(undo: undo), clock);

        Assert.Equal(wait, forecast!.WaitMinutes);
        Assert.Equal(level, forecast.Level);
    }

    [Fact]
    public void AQuestionWithNoGrade_UnderTwoLevels_StillReadsNoGrade()
    {
        var clock = Clock with { HardLevel = QuestionLevels.MergeName };

        var forecast = QuestionSettling.Forecast(Facts(undo: null), clock);

        Assert.Equal(QuestionSettling.WhyCodes.NoGrade, forecast!.Why);
    }

    [Fact]
    public void AProjectWithNoClockLevel_ReadsNoWait()
    {
        var forecast = QuestionSettling.Forecast(Facts(), Clock with { Level = null });

        Assert.Equal(QuestionSettling.WhyCodes.NoWait, forecast!.Why);
        Assert.Null(forecast.Level);
        Assert.Equal("No wait is set, so it waits for you.", QuestionSettling.Sentence(forecast.Why));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    [InlineData("not json")]
    public void NoRecommendation_ReadsNoRecommendation(string? options)
    {
        var forecast = QuestionSettling.Forecast(Facts() with { Options = options }, Clock);

        Assert.Equal(QuestionSettling.WhyCodes.NoRecommendation, forecast!.Why);
        Assert.Null(forecast.Option);
        Assert.False(forecast.NeedsPerson);
        Assert.Equal("Nothing is recommended, so it waits for you.", QuestionSettling.Sentence(forecast.Why));
    }

    [Fact]
    public void OptionsWithNoneRecommended_ReadsNoRecommendation()
    {
        var unrecommended = Questions.WriteOptions([new QuestionOptionDto("a"), new QuestionOptionDto("b")]);

        var forecast = QuestionSettling.Forecast(Facts(options: unrecommended), Clock);

        Assert.Equal(QuestionSettling.WhyCodes.NoRecommendation, forecast!.Why);
    }

    [Fact]
    public void ARecommendationThatNeedsAPerson_ReadsNeedsPerson_AndCarriesTheFlag()
    {
        var needsPerson = Questions.WriteOptions([new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true)]);

        var forecast = QuestionSettling.Forecast(Facts(options: needsPerson), Clock);

        Assert.Equal(QuestionSettling.WhyCodes.NeedsPerson, forecast!.Why);
        Assert.True(forecast.NeedsPerson);
        Assert.Null(forecast.Option);
        Assert.Equal("The recommendation needs a person, so it waits for you.", QuestionSettling.Sentence(forecast.Why));
    }

    [Fact]
    public void ARecommendationThatNeedsAPerson_WithAFallback_ForecastsTheFallback()
    {
        var withFallback = Questions.WriteOptions(
            [new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true), new QuestionOptionDto("skip", GoesOn: true)]);

        var forecast = QuestionSettling.Forecast(Facts(options: withFallback), Clock);

        Assert.Null(forecast!.Why);
        Assert.Equal(CreatedAt.AddMinutes(60), forecast.At);
        Assert.Equal("skip", forecast.Option);
        Assert.True(forecast.NeedsPerson);
    }

    [Fact]
    public void DangerousWork_ReadsDangerous()
    {
        var forecast = QuestionSettling.Forecast(Facts(dangerous: true), Clock);

        Assert.Equal(QuestionSettling.WhyCodes.Dangerous, forecast!.Why);
        Assert.Equal("The ticket is flagged dangerous, so it waits for you.", QuestionSettling.Sentence(forecast.Why));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("risky")]
    public void AQuestionWithNoGrade_ReadsNoGrade(string? undo)
    {
        var forecast = QuestionSettling.Forecast(Facts(undo: undo), Clock);

        Assert.Equal(QuestionSettling.WhyCodes.NoGrade, forecast!.Why);
        Assert.Null(forecast.Grade);
        Assert.Null(forecast.WaitMinutes);
        Assert.Equal("Nobody said how hard it is to undo, so it waits for you.", QuestionSettling.Sentence(forecast.Why!));
    }

    [Fact]
    public void AGradeWithNoWaitSetForIt_ReadsNoWait()
    {
        var hardOnly = Clock with { EasyMinutes = null };

        var forecast = QuestionSettling.Forecast(Facts(), hardOnly);

        Assert.Equal(QuestionSettling.WhyCodes.NoWait, forecast!.Why);
        Assert.Equal(QuestionUndo.Easy, forecast.Grade);
        Assert.Null(forecast.WaitMinutes);
    }

    // ---- Precedence ----

    [Fact]
    public void Stopped_OutranksEveryOtherReason()
    {
        var needsPerson = Questions.WriteOptions([new QuestionOptionDto("by hand", Recommended: true, NeedsPerson: true)]);

        var forecast = QuestionSettling.Forecast(
            Facts(options: needsPerson, dangerous: true, undo: null, clockStopped: true), Clock with { Level = null });

        Assert.Equal(QuestionSettling.WhyCodes.Stopped, forecast!.Why);
    }

    [Fact]
    public void Dangerous_OutranksNoGrade()
    {
        var forecast = QuestionSettling.Forecast(Facts(undo: null, dangerous: true), Clock);

        Assert.Equal(QuestionSettling.WhyCodes.Dangerous, forecast!.Why);
    }
}
