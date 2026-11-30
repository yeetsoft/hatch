using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The arithmetic behind <c>GET /api/ambitions/progress</c> (HA-2864), pure: events in,
/// figures out. Every case is worked by hand, and the figures are written in the test.
/// Days are counted from <see cref="Origin"/>, so <c>Day(30)</c> is 1 December 2026.
/// </summary>
public class AmbitionProgressTests
{
    private static readonly DateTimeOffset Origin = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Day(double n) => Origin.AddDays(n);

    /// <summary>Events in the order they are written, each with the next id.</summary>
    private sealed class History
    {
        private long next;

        public List<ProgressEvent> Events { get; } = [];

        public History Added(long capability, double day) => Write(EfHatchIssueEvent.CapabilityAdded, day, $$"""{"id":{{capability}},"position":1}""");

        public History Removed(long capability, double day) => Write(EfHatchIssueEvent.CapabilityRemoved, day, $$"""{"id":{{capability}},"position":1}""");

        public History Holds(long capability, double day) => Judged(capability, EfHatchCapabilityVerdict.Holds, day);

        public History DoesNotHold(long capability, double day) => Judged(capability, EfHatchCapabilityVerdict.DoesNotHold, day);

        public History CannotTell(long capability, double day) => Judged(capability, EfHatchCapabilityVerdict.CannotTell, day);

        public History Judged(long capability, string verdict, double day) =>
            Write(EfHatchIssueEvent.CapabilityJudged, day, $$"""{"id":{{capability}},"position":1,"verdict":"{{verdict}}"}""");

        public History Write(string kind, double day, string? payload)
        {
            Events.Add(new ProgressEvent(++next, kind, Day(day), payload));
            return this;
        }

        /// <summary>Capabilities 1 to <paramref name="count"/>, all added on day 0.</summary>
        public static History OfScope(int count)
        {
            var h = new History();
            for (var id = 1; id <= count; id++) h.Added(id, 0);
            return h;
        }

        public AmbitionNowDto At(double day, DateTimeOffset? startedAt) => AmbitionProgress.At(Events, startedAt, Day(day));
    }

    private static void AssertInstant(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.True(Math.Abs((expected - actual).TotalSeconds) < 1, $"expected {expected:O}, got {actual:O}");

    // ---- Delivered ----

    [Fact]
    public void ARunBrokenByDoesNotHold_AndRestarted_BeginsAtTheRestart()
    {
        // One capability. Holds on day 2, stops holding on day 5, holds again on day 8 and 9.
        // The unbroken run that stands began on day 8, not day 2.
        var h = History.OfScope(1).Holds(1, 2).DoesNotHold(1, 5).Holds(1, 8).Holds(1, 9);

        // Read on day 28 the window is days 7 to 28: a run begun on day 8 is in it, so one
        // delivery in 21 days. Had the run begun on day 2 it would be out, and the pace 0.
        var now = h.At(28, startedAt: Day(0));

        Assert.Equal((1, 1, 0), (now.Scope, now.Delivered, now.Remaining));
        Assert.Equal(1 / 21.0, now.PaceRecent, 9);
        // 1 delivered over the 28 days since the start.
        Assert.Equal(1 / 28.0, now.PaceSinceStart!.Value, 9);
        Assert.Equal((null, AmbitionProgress.Complete, null), (now.Likely, now.Reason, now.Needs));
    }

    [Fact]
    public void ACannotTell_EndsARun_AsDoesNotHoldDoes()
    {
        // Holds on day 2, cannot tell on day 4, holds on day 20. Read on day 30 the window is
        // days 9 to 30 and the run began on day 20, so it is recent.
        var h = History.OfScope(1).Holds(1, 2).CannotTell(1, 4).Holds(1, 20);

        Assert.Equal(1 / 21.0, h.At(30, startedAt: null).PaceRecent, 9);
    }

    [Fact]
    public void AVerdictAfterTheInstant_IsNotRead()
    {
        // Holds on day 3, then stops holding on day 29. Read on day 28 it holds; read on day 30 it does not.
        var h = History.OfScope(1).Holds(1, 3).DoesNotHold(1, 29);

        Assert.Equal(1, h.At(28, null).Delivered);
        Assert.Equal(0, h.At(30, null).Delivered);
    }

    [Fact]
    public void AnEventAtTheInstant_IsRead()
    {
        var h = History.OfScope(1).Holds(1, 10);

        Assert.Equal(1, h.At(10, null).Delivered);
        Assert.Equal(0, h.At(9.999, null).Delivered);
    }

    [Fact]
    public void TwoEventsAtOneInstant_AreReadInTheOrderTheyWereWritten()
    {
        // Same instant: holds, then does not hold. The later id wins, so it does not hold.
        var h = History.OfScope(1).Holds(1, 5).DoesNotHold(1, 5);

        Assert.Equal(0, h.At(10, null).Delivered);
    }

    // ---- Scope ----

    [Fact]
    public void ACapabilityRemovedAfterItHeld_LeavesTheScopeAndTheDelivered()
    {
        // Two capabilities, both holding from day 1. Number 2 is removed on day 3.
        var h = History.OfScope(2).Holds(1, 1).Holds(2, 1).Removed(2, 3);

        var before = h.At(2, null);
        Assert.Equal((2, 2, 0), (before.Scope, before.Delivered, before.Remaining));

        var after = h.At(10, null);
        Assert.Equal((1, 1, 0), (after.Scope, after.Delivered, after.Remaining));
        Assert.Equal(AmbitionProgress.Complete, after.Reason);
    }

    [Fact]
    public void ACapabilityAddedAfterTheInstant_IsNotInScope()
    {
        var h = History.OfScope(1).Added(2, 20);

        Assert.Equal(1, h.At(10, null).Scope);
        Assert.Equal(2, h.At(20, null).Scope);
    }

    [Fact]
    public void AnEventWithAPayloadThatWillNotParse_IsIgnored()
    {
        var h = History.OfScope(1).Write(EfHatchIssueEvent.CapabilityJudged, 2, "not json").Write(EfHatchIssueEvent.CapabilityAdded, 2, null)
            .Write(EfHatchIssueEvent.CapabilityJudged, 3, """{"verdict":"holds"}""");

        var now = h.At(10, null);

        Assert.Equal((1, 0), (now.Scope, now.Delivered));
    }

    [Fact]
    public void AnEventOfAnotherKind_IsIgnored()
    {
        var h = History.OfScope(1).Write(EfHatchIssueEvent.CapabilityEdited, 1, """{"id":1,"verdict":"holds"}""");

        Assert.Equal(0, h.At(10, null).Delivered);
    }

    // ---- In this order ----

    [Fact]
    public void NoCapabilityInScope_IsTooEarly_NeedingThree()
    {
        var now = new History().At(10, Day(0));

        Assert.Equal((0, 0, 0), (now.Scope, now.Delivered, now.Remaining));
        Assert.Equal((null, AmbitionProgress.TooEarly, 3), (now.Likely, now.Reason, now.Needs));
    }

    [Fact]
    public void EveryCapabilityDelivered_IsComplete_EvenWhenFewerThanThree()
    {
        // Two of two. Complete is asked before too early.
        var h = History.OfScope(2).Holds(1, 1).Holds(2, 2);

        var now = h.At(10, Day(0));

        Assert.Equal((null, AmbitionProgress.Complete, null), (now.Likely, now.Reason, now.Needs));
    }

    [Fact]
    public void TwoDeliveredOfThree_IsTooEarly_NeedingOne()
    {
        var h = History.OfScope(3).Holds(1, 1).Holds(2, 2);

        var now = h.At(10, Day(0));

        Assert.Equal((3, 2, 1), (now.Scope, now.Delivered, now.Remaining));
        Assert.Equal((null, AmbitionProgress.TooEarly, 1), (now.Likely, now.Reason, now.Needs));
    }

    [Fact]
    public void OneDeliveredOfFive_IsTooEarly_NeedingTwo()
    {
        var now = History.OfScope(5).Holds(1, 1).At(10, Day(0));

        Assert.Equal((null, AmbitionProgress.TooEarly, 2), (now.Likely, now.Reason, now.Needs));
    }

    [Fact]
    public void ThreeDeliveredButNoPace_ThatIsOldAndStartedNowhere_IsNoPace()
    {
        // Three delivered of six, all before the window, and no start: no since-start pace and
        // a recent pace of 0. Nothing to rest a range on.
        var h = History.OfScope(6).Holds(1, 1).Holds(2, 2).Holds(3, 3);

        var now = h.At(30, startedAt: null);

        Assert.Null(now.PaceSinceStart);
        Assert.Equal(0, now.PaceRecent);
        Assert.Equal((null, AmbitionProgress.NoPace, null), (now.Likely, now.Reason, now.Needs));
    }

    // ---- The range ----

    [Fact]
    public void WithNoStart_TheRangeRestsOnTheRecentPaceAlone()
    {
        // Six capabilities, three delivered on days 20, 22 and 25, read on day 30. Three remain.
        // Recent pace: 3 in 21 days, 1/7 a day. Three more take 21 days: day 51, both ends.
        var h = History.OfScope(6).Holds(1, 20).Holds(2, 22).Holds(3, 25);

        var now = h.At(30, startedAt: null);

        Assert.Null(now.PaceSinceStart);
        Assert.Equal(3 / 21.0, now.PaceRecent, 9);
        Assert.NotNull(now.Likely);
        Assert.Equal(AmbitionProgress.Recent, now.Likely.Basis);
        AssertInstant(Day(51), now.Likely.From);
        AssertInstant(Day(51), now.Likely.To);
        Assert.Null(now.Reason);
    }

    [Fact]
    public void WithNothingDeliveredInTheLast21Days_TheRangeRestsOnTheSinceStartPaceAlone()
    {
        // Six capabilities, started day 0, three delivered on days 1, 2 and 3. Read on day 30 the
        // window is days 9 to 30 and holds none of those runs: recent pace 0. Since start:
        // 3 in 30 days, 0.1 a day. Three remain: 30 days, day 60, both ends.
        var h = History.OfScope(6).Holds(1, 1).Holds(2, 2).Holds(3, 3);

        var now = h.At(30, startedAt: Day(0));

        Assert.Equal(0.1, now.PaceSinceStart!.Value, 9);
        Assert.Equal(0, now.PaceRecent);
        Assert.NotNull(now.Likely);
        Assert.Equal(AmbitionProgress.SinceStart, now.Likely.Basis);
        AssertInstant(Day(60), now.Likely.From);
        AssertInstant(Day(60), now.Likely.To);
    }

    [Fact]
    public void WithBothPaces_TheSinceStartPaceGivingTheEarlierFinish_IsTheFrom()
    {
        // Nine capabilities, started day 0, read on day 30. Days 2, 4 and 6 are before the window;
        // days 25, 26 and 27 are in it. Six delivered, three remain.
        //   Since start: 6 in 30 days, 0.2 a day: 3 / 0.2 = 15 days, day 45.
        //   Recent:      3 in 21 days, 1/7 a day: 3 / (1/7) = 21 days, day 51.
        var h = History.OfScope(9).Holds(1, 2).Holds(2, 4).Holds(3, 6).Holds(4, 25).Holds(5, 26).Holds(6, 27);

        var now = h.At(30, startedAt: Day(0));

        Assert.Equal(0.2, now.PaceSinceStart!.Value, 9);
        Assert.Equal(3 / 21.0, now.PaceRecent, 9);
        Assert.NotNull(now.Likely);
        Assert.Equal(AmbitionProgress.Both, now.Likely.Basis);
        AssertInstant(Day(45), now.Likely.From);
        AssertInstant(Day(51), now.Likely.To);
    }

    [Fact]
    public void WithBothPaces_TheRecentPaceGivingTheEarlierFinish_IsTheFrom()
    {
        // Nine capabilities, started day 0, three delivered on days 22, 23 and 24, read on day 30.
        // Six remain.
        //   Since start: 3 in 30 days, 0.1 a day: 6 / 0.1 = 60 days, day 90.
        //   Recent:      3 in 21 days, 1/7 a day: 6 / (1/7) = 42 days, day 72.
        var h = History.OfScope(9).Holds(1, 22).Holds(2, 23).Holds(3, 24);

        var now = h.At(30, startedAt: Day(0));

        Assert.Equal(AmbitionProgress.Both, now.Likely!.Basis);
        AssertInstant(Day(72), now.Likely.From);
        AssertInstant(Day(90), now.Likely.To);
    }

    // ---- The runs ----

    [Fact]
    public void Runs_AreTheDeliveredCapabilities_EachFromTheStartOfItsRun()
    {
        // 1 holds from day 2 and is judged to hold again. 2 holds, breaks and holds from day 8.
        // 3 holds and stops. 4 holds and is removed. 5 is never judged. 6 holds after the instant.
        var h = History.OfScope(6).Holds(1, 2).Holds(2, 3).Holds(3, 3).Holds(4, 3).DoesNotHold(2, 5)
            .DoesNotHold(3, 6).Removed(4, 7).Holds(2, 8).Holds(1, 9).Holds(6, 11);

        var runs = AmbitionProgress.Runs(h.Events, Day(10)).OrderBy(r => r.CapabilityId);

        Assert.Equal([(1L, Day(2)), (2L, Day(8))], runs);
    }

    // ---- The scope steps ----

    private static (DateTimeOffset At, int Scope)[] Steps(History h, double day) =>
        AmbitionProgress.ScopeSteps(h.Events, Day(day)).Select(s => (s.At, s.Scope)).ToArray();

    [Fact]
    public void ScopeSteps_HaveOneStepPerChange_OldestFirst_UpToTheInstant()
    {
        var h = new History().Added(1, 0).Added(2, 3).Removed(1, 5).Added(3, 12);

        Assert.Equal([(Day(0), 1), (Day(3), 2), (Day(5), 1)], Steps(h, 10));
    }

    [Fact]
    public void ScopeSteps_AreEmpty_WhereNothingWasEverInScope()
    {
        Assert.Empty(Steps(new History(), 10));
    }

    [Fact]
    public void ScopeSteps_ComeBackToZero_WhereTheLastCapabilityIsRemoved()
    {
        var h = new History().Added(1, 0).Removed(1, 2);

        Assert.Equal([(Day(0), 1), (Day(2), 0)], Steps(h, 10));
    }

    [Fact]
    public void ASecondAdd_AndARemovalOfAnAbsentId_MakeNoStep()
    {
        var h = new History().Added(1, 0).Added(1, 2).Removed(7, 3).Holds(1, 4);

        Assert.Equal([(Day(0), 1)], Steps(h, 10));
    }

    [Fact]
    public void EventsAtOneInstant_MakeOneStep_WithTheCountTheyLeave()
    {
        var h = new History().Added(1, 0).Added(2, 0).Added(3, 0).Removed(3, 4).Added(4, 4).Added(5, 4);

        Assert.Equal([(Day(0), 3), (Day(4), 4)], Steps(h, 10));
    }

    [Fact]
    public void AnInstantThatLeavesTheCountAsItWas_MakesNoStep()
    {
        var h = new History().Added(1, 0).Removed(1, 4).Added(2, 4);

        Assert.Equal([(Day(0), 1)], Steps(h, 10));
    }

    // ---- The reader's day ----

    [Theory]
    [InlineData(0, 6)]
    [InlineData(59, 6)]
    [InlineData(60, 7)]
    [InlineData(-1380, 6)]
    [InlineData(-1381, 5)]
    public void DayOf_IsTheDayInTheReadersOffset(int offsetMinutes, int day)
    {
        var at = new DateTimeOffset(2026, 11, 6, 23, 0, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 11, day), AmbitionProgress.DayOf(at, offsetMinutes));
    }

    // ---- Edges ----

    [Fact]
    public void AStartUnderADayAgo_ReadsAsOneDay()
    {
        // Three delivered, started six hours before the instant: the days read as one, so 3 a day.
        var h = History.OfScope(5).Holds(1, 29.9).Holds(2, 29.9).Holds(3, 29.9);

        var now = h.At(30, startedAt: Day(30).AddHours(-6));

        Assert.Equal(3.0, now.PaceSinceStart!.Value, 9);
    }

    [Fact]
    public void AStartInTheFuture_ReadsAsOneDay()
    {
        var h = History.OfScope(5).Holds(1, 1).Holds(2, 1).Holds(3, 1);

        Assert.Equal(3.0, h.At(30, startedAt: Day(35)).PaceSinceStart!.Value, 9);
    }

    [Fact]
    public void ARunBeginningExactly21DaysBack_CountsAsRecent()
    {
        // Read on day 30; day 9 is exactly 21 days back.
        var h = History.OfScope(2).Holds(1, 9);

        Assert.Equal(1 / 21.0, h.At(30, null).PaceRecent, 9);
    }

    [Fact]
    public void ARunBeginningJustBefore21DaysBack_DoesNotCount()
    {
        var h = History.OfScope(2).Holds(1, 8.999);

        Assert.Equal(0, h.At(30, null).PaceRecent);
    }

    [Fact]
    public void AFinishPastTheLastInstant_HoldsAtTheLastInstant()
    {
        // Thirty-three capabilities, three delivered a day after the start. The start is year 1:
        // 739,000 days of pace 3 / 739,000, and thirty remain, so about 7.4 million days - past
        // year 9999. The finish is held at the last instant there is.
        var h = History.OfScope(33).Holds(1, 1).Holds(2, 1).Holds(3, 1);

        var now = h.At(30, startedAt: DateTimeOffset.MinValue.AddDays(1));

        Assert.Equal(DateTimeOffset.MaxValue, now.Likely!.From);
        Assert.Equal(DateTimeOffset.MaxValue, now.Likely.To);
    }

    // ---- How far the range moved ----

    private static (AmbitionNowDto AtStart, AmbitionNowDto Now, AmbitionMovedDto? Moved, IReadOnlyList<AmbitionScopeChangeDto> Because) Period(
        History h, double from, double to)
    {
        var atStart = h.At(from, null);
        var now = h.At(to, null);
        return (atStart, now, AmbitionProgress.Moved(atStart, now), AmbitionProgress.Because(h.Events, Day(from), Day(to), 0));
    }

    private static AmbitionNowDto Reading(double middleDay, double spreadDays = 0) =>
        new(1, 0, 1, null, 0, new AmbitionLikelyDto(Day(middleDay - spreadDays), Day(middleDay + spreadDays), AmbitionProgress.Both), null, null);

    [Fact]
    public void AMiddleThatMovedTwoDays_IsSteady()
    {
        // Scope 6, three hold on days 20, 22 and 25. Read on day 30 and day 32, three delivered
        // and three left both times, at 3 / 21 a day: 21 days on. Finish day 51, then day 53.
        var h = History.OfScope(6).Holds(1, 20).Holds(2, 22).Holds(3, 25);

        var (atStart, now, moved, because) = Period(h, 30, 32);

        AssertInstant(Day(51), atStart.Likely!.From);
        AssertInstant(Day(53), now.Likely!.From);
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Steady, 2), moved);
        Assert.Empty(because);
    }

    [Fact]
    public void TwoCapabilitiesAdded_MoveTheFinishLater_AndBecauseNamesTheDay()
    {
        // The same history, and scope 7 and 8 added on day 31, which is 2 December. At day 32
        // scope is 8 and five are left: 5 / (3 / 21) = 35 days, so day 67 against day 51.
        var h = History.OfScope(6).Holds(1, 20).Holds(2, 22).Holds(3, 25).Added(7, 31).Added(8, 31);

        var (_, now, moved, because) = Period(h, 30, 32);

        AssertInstant(Day(67), now.Likely!.From);
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Later, 16), moved);
        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 2), 2, 0)], because);
    }

    [Fact]
    public void ThreeDeliveredInThePeriod_MoveTheFinishSooner()
    {
        // Scope 10. At day 30 three are delivered: seven left at 3 / 21 a day, so 49 days, day 79.
        // Three more hold on days 33, 35 and 37. At day 40 all six are in the window, so 6 / 21 a day
        // with four left: 14 days, day 54. 25 days sooner.
        var h = History.OfScope(10).Holds(1, 20).Holds(2, 22).Holds(3, 25).Holds(4, 33).Holds(5, 35).Holds(6, 37);

        var (atStart, now, moved, because) = Period(h, 30, 40);

        AssertInstant(Day(79), atStart.Likely!.From);
        AssertInstant(Day(54), now.Likely!.From);
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Sooner, -25), moved);
        Assert.Empty(because);
    }

    [Fact]
    public void FewerThanThreeDeliveredAtFrom_MakesThisTheFirstForecast()
    {
        // Scope 6. At day 30 only two are delivered, so there is no range. By day 35 three are
        // in the window: 3 left at 3 / 21 a day, day 56.
        var h = History.OfScope(6).Holds(1, 28).Holds(2, 29).Holds(3, 32);

        var (atStart, now, moved, _) = Period(h, 30, 35);

        Assert.Null(atStart.Likely);
        AssertInstant(Day(56), now.Likely!.From);
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.First, 0), moved);
    }

    [Fact]
    public void ACompleteAmbition_HasNoMove()
    {
        var h = History.OfScope(2).Holds(1, 5).Holds(2, 6);

        var (_, now, moved, _) = Period(h, 30, 35);

        Assert.Equal(AmbitionProgress.Complete, now.Reason);
        Assert.Null(moved);
    }

    [Fact]
    public void AnAmbitionStillTooEarly_HasNoMove()
    {
        var h = History.OfScope(6).Holds(1, 20);

        var (_, now, moved, _) = Period(h, 30, 35);

        Assert.Equal(AmbitionProgress.TooEarly, now.Reason);
        Assert.Null(moved);
    }

    [Fact]
    public void ThreeDaysExactly_IsSteady_AndPastThemIsNot()
    {
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Steady, 3), AmbitionProgress.Moved(Reading(50), Reading(53)));
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Steady, -3), AmbitionProgress.Moved(Reading(53), Reading(50)));
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Later, 3), AmbitionProgress.Moved(Reading(50), Reading(53.4)));
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Sooner, -3), AmbitionProgress.Moved(Reading(53.4), Reading(50)));
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Later, 4), AmbitionProgress.Moved(Reading(50), Reading(53.5)));
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Sooner, -4), AmbitionProgress.Moved(Reading(53.5), Reading(50)));
    }

    [Fact]
    public void TheMiddleOfARange_IsHalfwayBetweenItsEnds()
    {
        // 40 +/- 10 and 60 +/- 1 have middles 40 and 60, however wide they are.
        Assert.Equal(new AmbitionMovedDto(AmbitionProgress.Later, 20), AmbitionProgress.Moved(Reading(40, 10), Reading(60, 1)));
    }

    [Fact]
    public void Because_CountsAnAddAndARemoveOnOneDay_AndAnotherDay_OldestFirst()
    {
        // Written out of order of day to show the sort is by day, not by arrival.
        var h = new History()
            .Added(1, 33.5)
            .Added(2, 31.2)
            .Removed(2, 31.6)
            .Added(3, 31.8);

        var because = AmbitionProgress.Because(h.Events, Day(30), Day(40), 0);

        Assert.Equal(
            [new AmbitionScopeChangeDto(new DateOnly(2026, 12, 2), 2, 1), new AmbitionScopeChangeDto(new DateOnly(2026, 12, 4), 1, 0)],
            because);
    }

    [Fact]
    public void Because_LeavesOutFrom_TakesTo_AndIgnoresJudgments()
    {
        var h = new History()
            .Added(1, 30)
            .Added(2, 35)
            .Holds(2, 32)
            .DoesNotHold(2, 33)
            .Added(3, 35.001);

        var because = AmbitionProgress.Because(h.Events, Day(30), Day(35), 0);

        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 6), 1, 0)], because);
    }

    [Fact]
    public void Because_IgnoresAnEventWhosePayloadWillNotParse()
    {
        var h = new History().Write(EfHatchIssueEvent.CapabilityAdded, 31, "not json").Added(1, 31);

        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 2), 1, 0)], AmbitionProgress.Because(h.Events, Day(30), Day(40), 0));
    }

    [Fact]
    public void Because_DatesADayInTheReadersOffset()
    {
        // 23:00 UTC on 1 December is 01:00 on 2 December two hours east, and still 1 December at UTC.
        var h = new History().Write(EfHatchIssueEvent.CapabilityAdded, 30 + 23 / 24.0, """{"id":1}""");

        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 2), 1, 0)], AmbitionProgress.Because(h.Events, Day(29), Day(40), 120));
        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 1), 1, 0)], AmbitionProgress.Because(h.Events, Day(29), Day(40), 0));
        Assert.Equal([new AmbitionScopeChangeDto(new DateOnly(2026, 12, 1), 1, 0)], AmbitionProgress.Because(h.Events, Day(29), Day(40), -120));
    }
}
