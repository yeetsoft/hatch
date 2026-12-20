namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What a flow schedule says about time: how many hours between posts, the clock time of the daily post,
/// and the zone whose clock those times read on.
/// </summary>
/// <param name="EveryHours">Hours between posts: 1, 2, 3, 4, 6, 8, 12 or 24, so they divide the day. Not checked here; the controller refuses anything else.</param>
/// <param name="StartsAt">The time of day of the daily post, on the zone's clock. The other posts fall every <c>EveryHours</c> from it, round the clock.</param>
public readonly record struct FlowScheduleSpec(int EveryHours, TimeOnly StartsAt, TimeZoneInfo Zone);

/// <summary>One post: the instant it falls at, in UTC, and whether it is the daily one.</summary>
public readonly record struct FlowSlot(DateTimeOffset At, bool Daily);

/// <summary>
/// The arithmetic of when a flow report posts. Pure, as <see cref="ReportScheduleClock"/> is: handed a
/// schedule and an instant, it reads no clock and no database.
/// </summary>
/// <remarks>
/// <para>The slots of a day are the clock times <c>StartsAt + k * EveryHours</c> for k from 0 to
/// <c>24 / EveryHours - 1</c>, wrapping past midnight, read on the zone's clock; only k = 0 is the daily post.
/// Each is turned into an instant by <see cref="ReportScheduleClock.Resolve"/>, so a time the clocks skip
/// posts when they land, and a time that comes twice posts the first time.</para>
///
/// <para>Two clock times can land on one instant, where the clocks skip an hour. That is one post, and
/// it is the daily one if either was. Every instant that leaves here is in UTC.</para>
/// </remarks>
public static class FlowScheduleClock
{
    /// <summary>The first slot strictly after <paramref name="after"/>.</summary>
    public static FlowSlot Following(FlowScheduleSpec spec, DateTimeOffset after)
    {
        var today = ReportScheduleClock.LocalDate(spec.Zone, after);
        var perDay = 24 / spec.EveryHours;
        var found = new SortedDictionary<DateTimeOffset, bool>();

        // Look a day back and two ahead: a slot read on one date can fall on another where the
        // zone's offset changes, and the first slot after the instant is among them.
        for (var day = -1; day <= 2; day++)
        {
            var date = today.AddDays(day);
            for (var k = 0; k < perDay; k++)
            {
                var at = ReportScheduleClock.Resolve(spec.Zone, date, spec.StartsAt.AddHours(k * spec.EveryHours));
                if (at <= after) continue;

                found[at] = found.GetValueOrDefault(at) || k == 0;
            }
        }

        var first = found.First();
        return new FlowSlot(first.Key, first.Value);
    }

    /// <summary>The slot that falls exactly at <paramref name="at"/>, or null where none does.</summary>
    public static FlowSlot? SlotOf(FlowScheduleSpec spec, DateTimeOffset at)
    {
        var slot = Following(spec, at.AddTicks(-1));
        return slot.At == at ? slot : null;
    }
}
