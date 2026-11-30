using System.Globalization;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// When a report posts, and what it covers, worked by hand. Every expected
/// instant below was reckoned on paper from the zone's offset on that day, and is
/// written in UTC. Berlin is +1 in winter and +2 in summer, its clocks going
/// forward at 02:00 on the last Sunday of March and back at 03:00 on the last
/// Sunday of October; New York is -5 and -4, changing on the second Sunday of
/// March and the first of November; Auckland is +13 in December.
/// </summary>
public class ReportScheduleClockTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly TimeZoneInfo Auckland = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Auckland");

    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

    private static ReportScheduleSpec Spec(int every, DayOfWeek day, int hour, int minute, TimeZoneInfo zone) =>
        new(every, day, new TimeOnly(hour, minute), zone);

    [Fact]
    public void BothZones_AreFoundByName_OnThisHost()
    {
        Assert.Equal(TimeSpan.FromHours(1), TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin").GetUtcOffset(At("2026-12-04T00:00:00Z")));
        Assert.Equal(TimeSpan.FromHours(-5), TimeZoneInfo.FindSystemTimeZoneById("America/New_York").GetUtcOffset(At("2026-12-04T00:00:00Z")));
        Assert.Throws<TimeZoneNotFoundException>(() => TimeZoneInfo.FindSystemTimeZoneById("Mars/Olympus_Mons"));
    }

    // Wed 2026-12-02 12:00Z. The next Friday 09:00 in Berlin is Fri 12-04, at +1: 08:00Z.
    // Only the first post is the next such weekday for every cadence; 2 and 4 weeks only space the ones after.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void TheFirstPost_IsTheNextSuchWeekday_WhateverTheCadence(int every)
    {
        var next = ReportScheduleClock.NextPost(Spec(every, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-02T12:00:00Z"));

        Assert.Equal(At("2026-12-04T08:00:00Z"), next);
    }

    // Thu 2026-12-03 12:00Z is the day before; the post is the next day, Fri 12-04 09:00 = 08:00Z.
    [Fact]
    public void SavedTheDayBefore_PostsTheNextDay()
    {
        var next = ReportScheduleClock.NextPost(Spec(2, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-03T12:00:00Z"));

        Assert.Equal(At("2026-12-04T08:00:00Z"), next);
    }

    // Fri 2026-12-04 09:00 Berlin = 08:00Z. An hour after it (09:00Z) the day's post has gone, so the next is
    // Fri 12-11 09:00 = 08:00Z - a week on, for every cadence, since the first post is only the next such weekday.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void SavedAnHourAfterTheTimeOnTheWeekday_PostsAWeekOn(int every)
    {
        var next = ReportScheduleClock.NextPost(Spec(every, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-04T09:00:00Z"));

        Assert.Equal(At("2026-12-11T08:00:00Z"), next);
    }

    [Fact]
    public void SavedAnHourBeforeTheTimeOnTheWeekday_PostsThatDay()
    {
        var next = ReportScheduleClock.NextPost(Spec(1, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-04T07:00:00Z"));

        Assert.Equal(At("2026-12-04T08:00:00Z"), next);
    }

    [Fact]
    public void SavedAtTheInstant_PostsAWeekOn_NotNow()
    {
        var next = ReportScheduleClock.NextPost(Spec(1, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-04T08:00:00Z"));

        Assert.Equal(At("2026-12-11T08:00:00Z"), next);
    }

    // Fri 2026-12-04 08:00Z, weekly: Fri 12-11 09:00 = 08:00Z. Two weeks: Fri 12-18 = 08:00Z. Four: Fri 2027-01-01 = 08:00Z.
    [Theory]
    [InlineData(1, "2026-12-11T08:00:00Z")]
    [InlineData(2, "2026-12-18T08:00:00Z")]
    [InlineData(4, "2027-01-01T08:00:00Z")]
    public void EachLaterPost_IsSoManyWeeksAfterTheOneBefore(int every, string expected)
    {
        var following = ReportScheduleClock.Following(Spec(every, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-04T08:00:00Z"));

        Assert.Equal(At(expected), following);
    }

    // Berlin goes forward on Sun 2027-03-28. Fri 2027-03-26 09:00 CET = 08:00Z; Fri 2027-04-02 09:00 CEST = 07:00Z.
    // The clock reads 09:00 on both days; the instant is an hour earlier after the change.
    [Fact]
    public void AWeekTheClocksGoForward_KeepsNineOClock_AnHourEarlierInUtc()
    {
        var spec = Spec(1, DayOfWeek.Friday, 9, 0, Berlin);

        Assert.Equal(At("2027-03-26T08:00:00Z"), ReportScheduleClock.NextPost(spec, At("2027-03-22T12:00:00Z")));
        Assert.Equal(At("2027-04-02T07:00:00Z"), ReportScheduleClock.Following(spec, At("2027-03-26T08:00:00Z")));
        Assert.Equal(At("2027-04-02T07:00:00Z"), ReportScheduleClock.NextPost(spec, At("2027-03-27T12:00:00Z")));
    }

    // Two weeks: Fri 2027-03-19 09:00 CET = 08:00Z -> Fri 2027-04-02 09:00 CEST = 07:00Z.
    // Four weeks: Fri 2027-03-12 08:00Z -> Fri 2027-04-09 07:00Z.
    [Theory]
    [InlineData(2, "2027-03-19T08:00:00Z", "2027-04-02T07:00:00Z")]
    [InlineData(4, "2027-03-12T08:00:00Z", "2027-04-09T07:00:00Z")]
    public void TwoAndFourWeeksOn_CrossTheClockChangeToo(int every, string from, string expected)
    {
        var following = ReportScheduleClock.Following(Spec(every, DayOfWeek.Friday, 9, 0, Berlin), At(from));

        Assert.Equal(At(expected), following);
    }

    // Berlin goes back at 03:00 CEST on Sun 2026-10-25. Fri 2026-10-23 09:00 CEST = 07:00Z; Fri 2026-10-30 09:00 CET = 08:00Z.
    [Fact]
    public void AWeekTheClocksGoBack_KeepsNineOClock_AnHourLaterInUtc()
    {
        var spec = Spec(1, DayOfWeek.Friday, 9, 0, Berlin);

        Assert.Equal(At("2026-10-23T07:00:00Z"), ReportScheduleClock.NextPost(spec, At("2026-10-19T12:00:00Z")));
        Assert.Equal(At("2026-10-30T08:00:00Z"), ReportScheduleClock.Following(spec, At("2026-10-23T07:00:00Z")));
    }

    // The clocks in Berlin skip 02:00-03:00 on Sun 2027-03-28 (01:00Z). 02:30 does not exist that day: the post is at
    // the first instant after it, 03:00 CEST = 01:00Z. The Sunday after has 02:30 CEST = 00:30Z (Apr 4, +2).
    [Fact]
    public void ATimeThatDoesNotExist_PostsAtTheFirstInstantAfterIt()
    {
        var spec = Spec(1, DayOfWeek.Sunday, 2, 30, Berlin);

        var first = ReportScheduleClock.NextPost(spec, At("2027-03-27T12:00:00Z"));

        Assert.Equal(At("2027-03-28T01:00:00Z"), first);
        Assert.Equal(At("2027-04-04T00:30:00Z"), ReportScheduleClock.Following(spec, first));
    }

    // 02:30 is not the only one: the first reading after the gap is whatever is the first instant after it, here 03:00.
    // A New York gap, Sun 2027-03-14: 02:00 EST -> 03:00 EDT at 07:00Z. 02:30 posts at 03:00 EDT = 07:00Z.
    [Fact]
    public void ANewYorkGap_PostsWhereTheClocksLand()
    {
        var next = ReportScheduleClock.NextPost(Spec(1, DayOfWeek.Sunday, 2, 30, NewYork), At("2027-03-13T12:00:00Z"));

        Assert.Equal(At("2027-03-14T07:00:00Z"), next);
    }

    // Berlin goes back at 03:00 CEST (01:00Z) on Sun 2026-10-25, so 02:30 comes twice: 02:30 CEST = 00:30Z, then
    // 02:30 CET = 01:30Z. The post is at the first. The Sunday after has one 02:30, CET: Nov 1 = 01:30Z.
    [Fact]
    public void ATimeThatComesTwice_PostsAtTheFirst()
    {
        var spec = Spec(1, DayOfWeek.Sunday, 2, 30, Berlin);

        var first = ReportScheduleClock.NextPost(spec, At("2026-10-24T12:00:00Z"));

        Assert.Equal(At("2026-10-25T00:30:00Z"), first);
        Assert.Equal(At("2026-11-01T01:30:00Z"), ReportScheduleClock.Following(spec, first));
    }

    // Saved at 00:45Z (02:45 CEST), after the first 02:30 and before the second: the day's post has gone.
    // The next is Sun 2026-11-01 02:30 CET = 01:30Z.
    [Fact]
    public void BetweenTheTwoTimes_TheDaysPostHasGone()
    {
        var next = ReportScheduleClock.NextPost(Spec(1, DayOfWeek.Sunday, 2, 30, Berlin), At("2026-10-25T00:45:00Z"));

        Assert.Equal(At("2026-11-01T01:30:00Z"), next);
    }

    // New York goes back at 02:00 EDT (06:00Z) on Sun 2026-11-01, so 01:30 comes twice: 01:30 EDT = 05:30Z first.
    [Fact]
    public void ANewYorkTimeThatComesTwice_PostsAtTheFirst()
    {
        var next = ReportScheduleClock.NextPost(Spec(1, DayOfWeek.Sunday, 1, 30, NewYork), At("2026-10-31T12:00:00Z"));

        Assert.Equal(At("2026-11-01T05:30:00Z"), next);
    }

    // New York goes forward on Sun 2027-03-14. Fri 2027-03-12 17:00 EST = 22:00Z; Fri 2027-03-19 17:00 EDT = 21:00Z.
    [Fact]
    public void ANewYorkWeekTheClocksGoForward_MovesTheInstantAnHourEarlier()
    {
        var spec = Spec(1, DayOfWeek.Friday, 17, 0, NewYork);

        Assert.Equal(At("2027-03-12T22:00:00Z"), ReportScheduleClock.NextPost(spec, At("2027-03-08T12:00:00Z")));
        Assert.Equal(At("2027-03-19T21:00:00Z"), ReportScheduleClock.Following(spec, At("2027-03-12T22:00:00Z")));
    }

    // Auckland is +13 in December: Friday 09:00 on 2026-12-04 is Thu 2026-12-03 20:00Z. UTC says Thursday; the zone
    // says Friday. Wed 12-02 12:00Z is already Thu 01:00 there, so the next Friday is 12-04.
    [Fact]
    public void AZoneWhoseFridayMorningIsUtcsThursday_PostsOnItsOwnFriday()
    {
        var spec = Spec(1, DayOfWeek.Friday, 9, 0, Auckland);

        Assert.Equal(At("2026-12-03T20:00:00Z"), ReportScheduleClock.NextPost(spec, At("2026-12-02T12:00:00Z")));

        // 15:00Z Thursday is 04:00 Friday in Auckland: today's post is still to come.
        Assert.Equal(At("2026-12-03T20:00:00Z"), ReportScheduleClock.NextPost(spec, At("2026-12-03T15:00:00Z")));

        // 21:00Z Thursday is 10:00 Friday in Auckland: it has gone, so the next Friday, 12-11 09:00 = 12-10 20:00Z.
        Assert.Equal(At("2026-12-10T20:00:00Z"), ReportScheduleClock.NextPost(spec, At("2026-12-03T21:00:00Z")));
    }

    // The post at Fri 2026-12-04 08:00Z, Berlin (+1). Its day is Fri 12-04. The period starts at midnight beginning the
    // day 6, 13 or 27 days before: Sat 11-28, Sat 11-21, Sat 11-07, each 00:00 CET = 23:00Z the day before.
    [Theory]
    [InlineData(1, "2026-11-27T23:00:00Z")]
    [InlineData(2, "2026-11-20T23:00:00Z")]
    [InlineData(4, "2026-11-06T23:00:00Z")]
    public void WithNoLastPost_ItCoversFromMidnightOfTheFirstDayOfThePeriod(int every, string from)
    {
        var post = At("2026-12-04T08:00:00Z");

        var covers = ReportScheduleClock.Covers(Spec(every, DayOfWeek.Friday, 9, 0, Berlin), post, lastComposed: null);

        Assert.Equal(At(from), covers.From);
        Assert.Equal(post, covers.To);
    }

    // The post at Fri 2027-04-02 07:00Z (CEST). Six days before is Sat 03-27, still CET: 00:00 = 03-26 23:00Z.
    // Twenty-seven days before is Sat 03-06, CET: 03-05 23:00Z. Midnight is read in the zone, not at today's offset.
    [Theory]
    [InlineData(1, "2027-03-26T23:00:00Z")]
    [InlineData(4, "2027-03-05T23:00:00Z")]
    public void TheMidnight_IsReadInTheZone_AcrossAClockChange(int every, string from)
    {
        var covers = ReportScheduleClock.Covers(Spec(every, DayOfWeek.Friday, 9, 0, Berlin), At("2027-04-02T07:00:00Z"), lastComposed: null);

        Assert.Equal(At(from), covers.From);
    }

    // Auckland, post Thu 2026-12-03 20:00Z = Fri 12-04 09:00 NZDT. Six days before the Friday is Sat 11-28; 00:00 NZDT = 11-27 11:00Z.
    [Fact]
    public void TheMidnight_BeginsTheZonesDay_NotUtcs()
    {
        var covers = ReportScheduleClock.Covers(Spec(1, DayOfWeek.Friday, 9, 0, Auckland), At("2026-12-03T20:00:00Z"), lastComposed: null);

        Assert.Equal(At("2026-11-27T11:00:00Z"), covers.From);
    }

    [Fact]
    public void WithALastPost_ItCoversFromWhenThatWasComposed()
    {
        var covers = ReportScheduleClock.Covers(
            Spec(1, DayOfWeek.Friday, 9, 0, Berlin), At("2026-12-04T08:00:00Z"), At("2026-11-27T08:00:30Z"));

        Assert.Equal(At("2026-11-27T08:00:30Z"), covers.From);
        Assert.Equal(At("2026-12-04T08:00:00Z"), covers.To);
    }

    [Fact]
    public void TheAnswersAreInUtc_SoTheyStoreAsTheyAre()
    {
        var spec = Spec(1, DayOfWeek.Friday, 9, 0, Auckland);
        var next = ReportScheduleClock.NextPost(spec, At("2026-12-02T12:00:00Z"));
        var covers = ReportScheduleClock.Covers(spec, next, null);

        Assert.Equal(TimeSpan.Zero, next.Offset);
        Assert.Equal(TimeSpan.Zero, ReportScheduleClock.Following(spec, next).Offset);
        Assert.Equal(TimeSpan.Zero, covers.From.Offset);
        Assert.Equal(TimeSpan.Zero, covers.To.Offset);
    }
}
