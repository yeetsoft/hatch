using System.Globalization;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// When a flow report posts, worked by hand. Every expected instant was reckoned on paper from the zone's
/// offset on that day, and is written in UTC. Berlin is +1 in winter and +2 in summer, its clocks going
/// forward at 02:00 on the last Sunday of March and back at 03:00 on the last Sunday of October; New York is
/// -5 and -4, changing on the second Sunday of March and the first of November.
/// </summary>
public class FlowScheduleClockTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

    private static FlowScheduleSpec Spec(int everyHours, int hour, int minute, TimeZoneInfo zone) => new(everyHours, new TimeOnly(hour, minute), zone);

    [Fact]
    public void TheDefaults_GiveSixSlotsADay_AndOnlyTheNineOClockIsDaily()
    {
        var spec = Spec(4, 9, 0, TimeZoneInfo.Utc);
        var slots = new List<FlowSlot>();
        var after = At("2026-12-02T00:00:00Z");
        for (var i = 0; i < 6; i++)
        {
            var slot = FlowScheduleClock.Following(spec, after);
            slots.Add(slot);
            after = slot.At;
        }

        Assert.Equal(
            ["2026-12-02T01:00:00Z", "2026-12-02T05:00:00Z", "2026-12-02T09:00:00Z", "2026-12-02T13:00:00Z", "2026-12-02T17:00:00Z", "2026-12-02T21:00:00Z"],
            slots.Select(s => s.At.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
        Assert.Equal([false, false, true, false, false, false], slots.Select(s => s.Daily));
        Assert.All(slots, s => Assert.Equal(TimeSpan.Zero, s.At.Offset));
    }

    [Fact]
    public void ASlot_WrapsPastMidnight_ToTheNextDaysEarlyHours()
    {
        // 21:00 is the last slot of the day; the one after it is 01:00 the next day.
        var next = FlowScheduleClock.Following(Spec(4, 9, 0, TimeZoneInfo.Utc), At("2026-12-02T21:00:00Z"));

        Assert.Equal(At("2026-12-03T01:00:00Z"), next.At);
        Assert.False(next.Daily);
    }

    [Fact]
    public void Following_IsStrictlyAfter_SoAnInstantOnASlotGivesTheNextOne()
    {
        var spec = Spec(4, 9, 0, TimeZoneInfo.Utc);

        Assert.Equal(At("2026-12-02T13:00:00Z"), FlowScheduleClock.Following(spec, At("2026-12-02T09:00:00Z")).At);
        Assert.Equal(At("2026-12-02T09:00:00Z"), FlowScheduleClock.Following(spec, At("2026-12-02T08:59:59Z")).At);
    }

    [Fact]
    public void AnOrdinaryDay_InBerlin_IsOnTheClock_NotInUtc()
    {
        // Winter, +1: 09:00 is 08:00Z.
        var daily = FlowScheduleClock.Following(Spec(4, 9, 0, Berlin), At("2026-12-02T05:00:00Z"));
        Assert.Equal(At("2026-12-02T08:00:00Z"), daily.At);
        Assert.True(daily.Daily);

        // Summer, +2: 09:00 is 07:00Z.
        var summer = FlowScheduleClock.Following(Spec(4, 9, 0, Berlin), At("2026-07-01T05:00:00Z"));
        Assert.Equal(At("2026-07-01T07:00:00Z"), summer.At);
        Assert.True(summer.Daily);
    }

    // Berlin, Sun 2027-03-28: 02:00 does not exist, the clocks go from 02:00 to 03:00 (01:00Z). The 02:00 and
    // 03:00 slots are one post at 01:00Z. 01:00 is 00:00Z and 04:00 is 02:00Z.
    [Fact]
    public void BerlinForward_TheSkippedHourAndTheOneAfterIt_AreOnePost()
    {
        var spec = Spec(1, 9, 0, Berlin);

        var first = FlowScheduleClock.Following(spec, At("2027-03-28T00:00:00Z"));
        Assert.Equal(At("2027-03-28T01:00:00Z"), first.At);
        Assert.Equal(At("2027-03-28T02:00:00Z"), FlowScheduleClock.Following(spec, first.At).At);
    }

    // Berlin, Sun 2026-10-25: 02:00 comes twice, at 00:00Z and again at 01:00Z, and posts at 00:00Z only.
    // The next slot is 03:00, which is 02:00Z.
    [Fact]
    public void BerlinBack_TheHourThatComesTwice_PostsOnce_AtTheFirst()
    {
        var spec = Spec(1, 9, 0, Berlin);

        var before = FlowScheduleClock.Following(spec, At("2026-10-24T22:30:00Z"));
        Assert.Equal(At("2026-10-24T23:00:00Z"), before.At);

        var twice = FlowScheduleClock.Following(spec, before.At);
        Assert.Equal(At("2026-10-25T00:00:00Z"), twice.At);
        Assert.Equal(At("2026-10-25T02:00:00Z"), FlowScheduleClock.Following(spec, twice.At).At);
    }

    // New York, Sun 2027-03-14: 02:00 EST is skipped and the clocks land on 03:00 EDT, 07:00Z. 01:00 is 06:00Z.
    [Fact]
    public void NewYorkForward_TheSkippedHour_PostsOnceWhereTheClocksLand()
    {
        var spec = Spec(1, 9, 0, NewYork);

        var one = FlowScheduleClock.Following(spec, At("2027-03-14T05:30:00Z"));
        Assert.Equal(At("2027-03-14T06:00:00Z"), one.At);

        var landed = FlowScheduleClock.Following(spec, one.At);
        Assert.Equal(At("2027-03-14T07:00:00Z"), landed.At);
        Assert.Equal(At("2027-03-14T08:00:00Z"), FlowScheduleClock.Following(spec, landed.At).At);
    }

    // New York, Sun 2026-11-01: 01:00 comes twice, 05:00Z and 06:00Z, and posts at 05:00Z only. 02:00 EST is 07:00Z.
    [Fact]
    public void NewYorkBack_TheHourThatComesTwice_PostsOnce_AtTheFirst()
    {
        var spec = Spec(1, 9, 0, NewYork);

        var midnight = FlowScheduleClock.Following(spec, At("2026-11-01T03:30:00Z"));
        Assert.Equal(At("2026-11-01T04:00:00Z"), midnight.At);

        var twice = FlowScheduleClock.Following(spec, midnight.At);
        Assert.Equal(At("2026-11-01T05:00:00Z"), twice.At);
        Assert.Equal(At("2026-11-01T07:00:00Z"), FlowScheduleClock.Following(spec, twice.At).At);
    }

    [Fact]
    public void ADailyPost_OnASkippedTime_FallsWhereTheClocksLand_AndIsStillDaily()
    {
        // 02:30 does not exist in Berlin on 2027-03-28; the daily post is at 03:00 CEST, 01:00Z.
        var slot = FlowScheduleClock.Following(Spec(24, 2, 30, Berlin), At("2027-03-27T12:00:00Z"));

        Assert.Equal(At("2027-03-28T01:00:00Z"), slot.At);
        Assert.True(slot.Daily);
    }

    [Fact]
    public void WhereTheDailyAndAnotherSlotShareAnInstant_ItIsDaily()
    {
        // Every hour from 02:00 in Berlin on 2027-03-28: the daily 02:00 and the 03:00 slot are both 01:00Z.
        var slot = FlowScheduleClock.Following(Spec(1, 2, 0, Berlin), At("2027-03-28T00:00:00Z"));

        Assert.Equal(At("2027-03-28T01:00:00Z"), slot.At);
        Assert.True(slot.Daily);
    }

    [Fact]
    public void SlotOf_IsTheSlotAtThatInstant_AndNullBetweenSlots()
    {
        var spec = Spec(4, 9, 0, TimeZoneInfo.Utc);

        Assert.Equal(new FlowSlot(At("2026-12-02T09:00:00Z"), true), FlowScheduleClock.SlotOf(spec, At("2026-12-02T09:00:00Z")));
        Assert.Equal(new FlowSlot(At("2026-12-02T13:00:00Z"), false), FlowScheduleClock.SlotOf(spec, At("2026-12-02T13:00:00Z")));
        Assert.Null(FlowScheduleClock.SlotOf(spec, At("2026-12-02T10:00:00Z")));
        Assert.Null(FlowScheduleClock.SlotOf(spec, At("2026-12-02T09:00:01Z")));
        Assert.Null(FlowScheduleClock.SlotOf(spec, At("2026-12-02T08:59:59Z")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(24)]
    public void EveryPeriod_GivesADayOfSlots_ExactlyOneOfThemDaily(int everyHours)
    {
        var spec = Spec(everyHours, 9, 0, Berlin);
        var after = At("2026-12-02T00:00:00Z").AddTicks(-1);
        var slots = new List<FlowSlot>();
        while (true)
        {
            var slot = FlowScheduleClock.Following(spec, after);
            if (slot.At >= At("2026-12-03T00:00:00Z")) break;
            slots.Add(slot);
            after = slot.At;
        }

        // An ordinary winter day in Berlin holds 24 / everyHours slots, a day of the UTC clock being a day of the zone's.
        Assert.Equal(24 / everyHours, slots.Count);
        Assert.Equal(1, slots.Count(s => s.Daily));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromHours(everyHours), slots.Count - 1), slots.Zip(slots.Skip(1), (x, y) => y.At - x.At));
    }
}
