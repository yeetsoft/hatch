namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a report schedule says about time: how often, which weekday, what time
/// of day on the clock, and in which zone.
/// </summary>
/// <param name="Every">Weeks between posts: 1, 2 or 4. Not checked here; the controller refuses anything else.</param>
public readonly record struct ReportScheduleSpec(int Every, DayOfWeek Weekday, TimeOnly At, TimeZoneInfo Zone);

/// <summary>The stretch of time one report covers, from the instant it starts to the instant it posts.</summary>
public readonly record struct ReportCovers(DateTimeOffset From, DateTimeOffset To);

/// <summary>
/// The arithmetic of when a report posts and what it covers. Pure: handed a
/// schedule and the instants, it reads no clock, no database and no setting, so
/// every case in its tests is worked by hand.
/// </summary>
/// <remarks>
/// <para>A post is placed on the clock of the schedule's zone, never at a fixed
/// offset from UTC. A 09:00 post is at 09:00 before and after the clocks
/// change, which is a different instant on each side.</para>
///
/// <para>One rule turns a date and a time of day into an instant
/// (<see cref="Resolve"/>): the first instant whose clock reads that time or
/// later. For an ordinary time that is the time. For a time the clocks skipped,
/// it is the moment they land. For a time that comes twice, it is the first
/// time.</para>
///
/// <para>Every instant that leaves here is in UTC, so a caller can store it
/// as it is.</para>
/// </remarks>
public static class ReportScheduleClock
{
    /// <summary>The longest gap a zone's clocks are taken to skip, in minutes. A day is more than any zone has ever skipped in one step.</summary>
    private const int LongestGapMinutes = 24 * 60;

    /// <summary>
    /// The first post: the next time the weekday and the time of day come round
    /// in the zone, strictly after <paramref name="now"/>. The same for 1, 2 and
    /// 4 weeks; only the posts after the first are further apart.
    /// </summary>
    public static DateTimeOffset NextPost(ReportScheduleSpec schedule, DateTimeOffset now)
    {
        var today = LocalDate(schedule.Zone, now);

        // A week holds one such weekday, and today's may already have passed,
        // so eight days always reach one that has not.
        for (var day = 0; day <= 7; day++)
        {
            var date = today.AddDays(day);
            if (date.DayOfWeek != schedule.Weekday) continue;

            var at = Resolve(schedule.Zone, date, schedule.At);
            if (at > now) return at;
        }

        throw new InvalidOperationException("no post found in the next eight days");
    }

    /// <summary>
    /// The post after the one at <paramref name="postAt"/>: the same time on the
    /// clock, <c>Every</c> weeks on, counted on the calendar in the zone and not
    /// in elapsed hours.
    /// </summary>
    public static DateTimeOffset Following(ReportScheduleSpec schedule, DateTimeOffset postAt) =>
        Resolve(schedule.Zone, LocalDate(schedule.Zone, postAt).AddDays(7 * schedule.Every), schedule.At);

    /// <summary>
    /// What the post at <paramref name="nextPostAt"/> covers. It ends when it
    /// posts. It starts when the room's last scheduled post was composed, and
    /// with none, at the midnight in the zone that begins the day 6, 13 or 27
    /// days before the post's own day.
    /// </summary>
    public static ReportCovers Covers(ReportScheduleSpec schedule, DateTimeOffset nextPostAt, DateTimeOffset? lastComposed)
    {
        if (lastComposed is { } last) return new ReportCovers(last.ToUniversalTime(), nextPostAt.ToUniversalTime());

        var firstDay = LocalDate(schedule.Zone, nextPostAt).AddDays(-(7 * schedule.Every - 1));

        return new ReportCovers(Resolve(schedule.Zone, firstDay, TimeOnly.MinValue), nextPostAt.ToUniversalTime());
    }

    /// <summary>
    /// The first UTC instant whose clock in <paramref name="zone"/> reads
    /// <paramref name="time"/> on <paramref name="date"/> or later.
    /// </summary>
    public static DateTimeOffset Resolve(TimeZoneInfo zone, DateOnly date, TimeOnly time)
    {
        var wanted = date.ToDateTime(time, DateTimeKind.Unspecified);

        // The clocks skipped it: it is the first reading that exists after it.
        // Stepping up a minute at a time, not searching, since local time is
        // not monotonic where the clocks go back.
        var local = wanted;
        for (var step = 0; zone.IsInvalidTime(local) && step < LongestGapMinutes; step++) local = local.AddMinutes(1);

        // Twice on the clock: the first time is the one with the larger offset.
        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    internal static DateOnly LocalDate(TimeZoneInfo zone, DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
}
