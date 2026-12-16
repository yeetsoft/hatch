namespace Hatch.Cli.Tests;

/// <summary>
/// Reading a usage limit out of the one sentence a session leaves behind - the
/// reported line, and the variations on it the story asks for.
/// </summary>
public sealed class UsageLimitTests
{
    private static readonly DateTimeOffset EndedAt = DateTimeOffset.Parse("2026-09-28T22:00:00+00:00");

    [Fact]
    public void The_reported_sentence_gives_the_instant_it_names()
    {
        var hit = UsageLimit.Recognise("You've hit your session limit · resets 7:40pm (America/New_York)", EndedAt);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.Equal(DateTimeOffset.Parse("2026-09-28T23:40:00+00:00"), hit.Value.ResetAt);
        Assert.Equal("session", hit.Value.Window);
    }

    [Fact]
    public void An_hour_with_no_minutes_is_read_too()
    {
        var hit = UsageLimit.Recognise("You've hit your session limit · resets 7pm (America/New_York)", EndedAt);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.Equal(DateTimeOffset.Parse("2026-09-28T23:00:00+00:00"), hit.Value.ResetAt);
    }

    [Fact]
    public void A_weekly_limit_names_a_date_and_it_is_taken_as_given()
    {
        var hit = UsageLimit.Recognise("You've hit your weekly limit · resets Oct 5 at 7:40pm (America/New_York)", EndedAt);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.Equal(DateTimeOffset.Parse("2026-10-05T23:40:00+00:00"), hit.Value.ResetAt);
        Assert.Equal("weekly", hit.Value.Window);
    }

    [Fact]
    public void An_unknown_zone_still_gives_an_instant_by_falling_back_to_the_runners_zone()
    {
        // A fixed runner zone, not TimeZoneInfo.Local: on a runner whose own
        // zone is UTC, 7:40pm is 21h40m after EndedAt - past the session's own
        // window plus slack - which would read as a reset already passed
        // rather than exercising the fallback this test is about.
        var runner = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var hit = UsageLimit.Recognise("You've hit your session limit · resets 7:40pm (Mars/Colony)", EndedAt, runner);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.False(hit.Value.Passed);
        Assert.Equal(DateTimeOffset.Parse("2026-09-28T23:40:00+00:00"), hit.Value.ResetAt);
    }

    [Fact]
    public void An_hour_already_past_today_is_a_reset_that_just_passed_and_gets_a_short_retry()
    {
        // 22:00 UTC is 18:00 in New York on this date - 5:00pm is an hour behind, and
        // tomorrow's would be 23h out, further than a session's own window.
        var hit = UsageLimit.Recognise("You've hit your session limit · resets 5:00pm (America/New_York)", EndedAt);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.True(hit.Value.Passed);
        Assert.Equal(DateTimeOffset.Parse("2026-09-28T22:05:00+00:00"), hit.Value.ResetAt);
        Assert.Equal(TimeSpan.FromHours(-4), hit.Value.ResetAt.Offset);
    }

    private const string SevenForty = "You've hit your session limit · resets 7:40pm (America/New_York)";

    [Fact]
    public void The_minute_after_the_named_reset_is_a_short_retry_in_the_named_zones_offset()
    {
        // The reported night: the wait cleared at 7:40pm, the account's reset trailed it, and the
        // refusal came back at 7:41pm with the same sentence.
        var ended = DateTimeOffset.Parse("2026-09-28T23:41:00+00:00");

        var hit = UsageLimit.Recognise(SevenForty, ended);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.True(hit.Value.Passed);
        Assert.Equal(ended + TimeSpan.FromMinutes(5), hit.Value.ResetAt);
        Assert.Equal(TimeSpan.FromHours(-4), hit.Value.ResetAt.Offset);
        Assert.Equal("session", hit.Value.Window);
    }

    [Theory]
    [InlineData("2026-09-28T22:40:00+00:00")] // 6:40pm: an hour ahead
    [InlineData("2026-09-28T18:45:00+00:00")] // 2:45pm: 4h55m ahead
    public void A_reset_inside_the_window_gives_the_instant_it_names_and_is_not_passed(string endedAt)
    {
        var hit = UsageLimit.Recognise(SevenForty, DateTimeOffset.Parse(endedAt));

        Assert.NotNull(hit);
        Assert.False(hit!.Value.Passed);
        Assert.Equal(DateTimeOffset.Parse("2026-09-28T23:40:00+00:00"), hit.Value.ResetAt);
        Assert.Equal(TimeSpan.FromHours(-4), hit.Value.ResetAt.Offset);
    }

    [Theory]
    [InlineData("2026-09-28T17:41:00+00:00", false)] // 5h59m away: inside the window plus an hour
    [InlineData("2026-09-28T17:40:00+00:00", false)] // exactly 6h away: not further than it
    [InlineData("2026-09-28T17:39:00+00:00", true)]  // 6h01m away: the named reset has passed
    public void The_window_plus_an_hour_of_slack_is_where_a_reset_stops_being_the_next_one(string endedAt, bool passed)
    {
        var ended = DateTimeOffset.Parse(endedAt);

        var hit = UsageLimit.Recognise(SevenForty, ended);

        Assert.NotNull(hit);
        Assert.Equal(passed, hit!.Value.Passed);
        Assert.Equal(
            passed ? ended + TimeSpan.FromMinutes(5) : DateTimeOffset.Parse("2026-09-28T23:40:00+00:00"),
            hit.Value.ResetAt);
        Assert.Equal(TimeSpan.FromHours(-4), hit.Value.ResetAt.Offset);
    }

    [Fact]
    public void A_dated_weekly_sentence_is_never_read_as_passed()
    {
        var hit = UsageLimit.Recognise(
            "You've hit your weekly limit · resets Oct 5 at 7:40pm (America/New_York)", EndedAt);

        Assert.NotNull(hit);
        Assert.False(hit!.Value.Passed);
        Assert.Equal(DateTimeOffset.Parse("2026-10-05T23:40:00+00:00"), hit.Value.ResetAt);
    }

    [Fact]
    public void A_limit_whose_time_cannot_be_read_is_still_recognised_but_unknown()
    {
        var hit = UsageLimit.Recognise("You've hit your session limit · resets soon, we promise", EndedAt);

        Assert.NotNull(hit);
        Assert.False(hit!.Value.ResetKnown);
        Assert.Equal(EndedAt + UsageLimit.UnknownWindow, hit.Value.ResetAt);
    }

    [Fact]
    public void A_weekly_limit_that_crosses_the_new_year_resolves_forward_and_not_a_year_back()
    {
        var endedLateDecember = DateTimeOffset.Parse("2026-12-30T22:00:00+00:00");

        var hit = UsageLimit.Recognise(
            "You've hit your weekly limit · resets Jan 3 at 7:40pm (America/New_York)", endedLateDecember);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.True(hit.Value.ResetAt > endedLateDecember, "the reset must be after the session ended, not a year before it");
        Assert.Equal(DateTimeOffset.Parse("2027-01-04T00:40:00+00:00"), hit.Value.ResetAt);
    }

    [Fact]
    public void An_ordinary_error_is_not_a_limit()
    {
        Assert.Null(UsageLimit.Recognise("the build failed on main", EndedAt));
    }

    [Theory]
    [InlineData("You've hit your session limit · resets 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-09-28T23:40:00+00:00", true)]
    [InlineData("You've hit your session limit · resets 7pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-09-28T23:00:00+00:00", true)]
    [InlineData("You've hit your weekly limit · resets Oct 5 at 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-10-05T23:40:00+00:00", true)]
    [InlineData("You've hit your weekly limit · resets Oct 5, 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-10-05T23:40:00+00:00", true)]
    [InlineData("You've hit your Opus limit · resets 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-09-28T23:40:00+00:00", true)]
    [InlineData("You've hit your Sonnet limit · resets Oct 5, 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-10-05T23:40:00+00:00", true)]
    [InlineData("You've hit your Fable limit · resets 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-09-28T23:40:00+00:00", true)]
    [InlineData("You've hit your session limit · resets 7:40pm (America/New_York) · progress saved", null, "2026-09-28T22:00:00+00:00", "2026-09-28T23:40:00+00:00", true)]
    [InlineData("You're out of usage credits · resets 7:40pm (America/New_York)", null, "2026-09-28T22:00:00+00:00", "2026-09-28T23:40:00+00:00", true)]
    [InlineData("You've hit your session limit · resets 7:40pm", "America/New_York", "2026-09-28T22:00:00+00:00", "2026-09-28T23:40:00+00:00", true)]
    [InlineData("You've hit your session limit · resets 5:00pm", "America/New_York", "2026-09-28T22:00:00+00:00", "2026-09-28T22:05:00+00:00", true)]
    [InlineData("You've hit your weekly limit · resets Jan 3, 2027 at 7:40pm (America/New_York)", null, "2026-12-30T22:00:00+00:00", "2027-01-04T00:40:00+00:00", true)]
    [InlineData("You've hit your weekly limit · resets Jan 3, 2027, 7:40pm (America/New_York)", null, "2026-12-30T22:00:00+00:00", "2027-01-04T00:40:00+00:00", true)]
    [InlineData("You've hit your session limit · resets 7:40pm (Mars/Colony)", "America/Los_Angeles", "2026-09-28T22:00:00+00:00", "2026-09-29T02:40:00+00:00", true)]
    [InlineData("You've hit your session limit · resets soon, we promise", null, "2026-09-28T22:00:00+00:00", null, false)]
    [InlineData("the build failed on main", null, "2026-09-28T22:00:00+00:00", null, null)]
    public void Every_sentence_shape_the_CLI_prints_resolves_to_the_instant_it_names(
        string said, string? runnerZone, string endedAt, string? expectedResetAt, bool? expectedResetKnown)
    {
        var ended = DateTimeOffset.Parse(endedAt);
        var zone = runnerZone is null ? null : TimeZoneInfo.FindSystemTimeZoneById(runnerZone);

        var hit = UsageLimit.Recognise(said, ended, zone);

        if (expectedResetKnown is null)
        {
            Assert.Null(hit);
            return;
        }

        Assert.NotNull(hit);
        Assert.Equal(expectedResetKnown, hit!.Value.ResetKnown);
        Assert.Equal(
            expectedResetAt is null ? ended + UsageLimit.UnknownWindow : DateTimeOffset.Parse(expectedResetAt),
            hit.Value.ResetAt);
    }

    [Fact]
    public void Nothing_said_is_not_a_limit()
    {
        Assert.Null(UsageLimit.Recognise(null, EndedAt));
        Assert.Null(UsageLimit.Recognise("", EndedAt));
    }

    [Fact]
    public void A_known_zones_offset_is_printed_as_given_even_when_it_is_UTC()
    {
        var at = DateTimeOffset.Parse("2026-09-28T23:40:00+00:00");

        Assert.Equal("11:40pm", UsageLimit.Clock(at, known: true));
    }

    [Fact]
    public void A_known_zones_offset_is_printed_as_given()
    {
        var at = DateTimeOffset.Parse("2026-09-28T19:40:00-04:00");

        Assert.Equal("7:40pm", UsageLimit.Clock(at, known: true));
    }

    [Fact]
    public void The_backstop_reads_in_the_runners_own_local_zone_not_the_UTC_it_carries()
    {
        var at = DateTimeOffset.Parse("2026-09-28T23:00:00+00:00");
        var local = new FrozenClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(-5)));

        Assert.Equal("6:00pm", UsageLimit.Clock(at, known: false, local));
    }

    [Fact]
    public void The_backstop_sentence_names_the_local_hour_not_the_UTC_one_end_to_end()
    {
        var hit = UsageLimit.Recognise("You've hit your session limit · resets soon, we promise", EndedAt);
        var local = new FrozenClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(-5)));

        Assert.NotNull(hit);
        Assert.False(hit!.Value.ResetKnown);
        Assert.Equal("6:00pm", UsageLimit.Clock(hit.Value.ResetAt, hit.Value.ResetKnown, local));
    }

    [Fact]
    public void Codex_reads_the_clock_form_through_Recognise()
    {
        var hit = UsageLimit.RecogniseCodex("You've hit your session limit · resets 7:40pm (America/New_York)", EndedAt);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.Equal(DateTimeOffset.Parse("2026-09-28T23:40:00+00:00"), hit.Value.ResetAt);
        Assert.Equal("session", hit.Value.Window);
    }

    [Theory]
    [InlineData("You've hit your usage limit. Try again in 4 days")]
    [InlineData("rate limit exceeded")]
    [InlineData("usage_limit_reached")]
    [InlineData("rate_limit_exceeded")]
    public void Codex_limit_reports_with_no_clock_rest_the_backstop_hour(string said)
    {
        var hit = UsageLimit.RecogniseCodex(said, EndedAt);

        Assert.NotNull(hit);
        Assert.False(hit!.Value.ResetKnown);
        Assert.Equal(EndedAt + UsageLimit.UnknownWindow, hit.Value.ResetAt);
        Assert.Equal("session", hit.Value.Window);
    }

    [Fact]
    public void Codex_weekly_limit_is_the_weekly_window()
    {
        var hit = UsageLimit.RecogniseCodex("weekly usage limit reached", EndedAt);

        Assert.NotNull(hit);
        Assert.False(hit!.Value.ResetKnown);
        Assert.Equal("weekly", hit.Value.Window);
    }

    [Theory]
    [InlineData("stream disconnected")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Codex_ordinary_errors_and_nothing_said_are_not_a_limit(string? said)
    {
        Assert.Null(UsageLimit.RecogniseCodex(said, EndedAt));
    }

    [Theory]
    [InlineData("You’ve reached your free Grok Build usage limit for now. Get SuperGrok for much higher limits, or try again later: https://example.invalid")]
    [InlineData("Grok Build usage limit reached")]
    [InlineData("You hit your free usage limit.")]
    public void Grok_limit_reports_rest_the_backstop_hour(string said)
    {
        var hit = UsageLimit.RecogniseGrok(said, EndedAt);

        Assert.NotNull(hit);
        Assert.False(hit!.Value.ResetKnown);
        Assert.Equal(EndedAt + UsageLimit.UnknownWindow, hit.Value.ResetAt);
        Assert.Equal("session", hit.Value.Window);
    }

    [Theory]
    [InlineData("API error (status 429 Too Many Requests): rate limit exceeded")]
    [InlineData("stream disconnected")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Grok_throttling_ordinary_errors_and_nothing_said_are_not_a_limit(string? said)
    {
        Assert.Null(UsageLimit.RecogniseGrok(said, EndedAt));
    }

    // ---- HA-3368: a clock time is the next occurrence in the runner's zone ----

    [Fact]
    public void A_clock_time_with_no_zone_is_its_next_occurrence_in_the_runners_zone()
    {
        var endedAt = DateTimeOffset.Parse("2026-12-14T20:16:00+00:00");

        var hit = UsageLimit.Recognise("You've hit your session limit · resets 2:00am", endedAt, TimeZoneInfo.Utc);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.False(hit.Value.Passed);
        Assert.Equal(DateTimeOffset.Parse("2026-12-15T02:00:00+00:00"), hit.Value.ResetAt);
    }

    [Fact]
    public void Whatever_hour_a_session_ends_in_the_reset_it_names_is_after_it_ended()
    {
        for (var hour = 1; hour <= 12; hour++)
        {
            foreach (var meridiem in new[] { "am", "pm" })
            {
                foreach (var minute in new[] { 0, 45 })
                {
                    var said = $"You've hit your session limit · resets {hour}:{minute:00}{meridiem}";
                    for (var endedHour = 0; endedHour < 24; endedHour++)
                    {
                        var endedAt = new DateTimeOffset(2026, 12, 14, endedHour, 16, 0, TimeSpan.Zero);
                        var hit = UsageLimit.Recognise(said, endedAt, TimeZoneInfo.Utc);

                        Assert.NotNull(hit);
                        Assert.True(hit!.Value.ResetAt > endedAt, $"{said} read at {endedAt:O} gave {hit.Value.ResetAt:O}");
                    }
                }
            }
        }
    }

    [Fact]
    public void A_time_already_past_today_in_a_named_zone_is_tomorrow()
    {
        // 9:16pm in New York on the 14th; 1:00am of the 14th has gone, so it is the 15th's.
        var endedAt = DateTimeOffset.Parse("2026-12-15T02:16:00+00:00");

        var hit = UsageLimit.Recognise("You've hit your session limit · resets 1:00am (America/New_York)", endedAt);

        Assert.NotNull(hit);
        Assert.False(hit!.Value.Passed);
        Assert.Equal(DateTimeOffset.Parse("2026-12-15T06:00:00+00:00"), hit.Value.ResetAt);
    }

    [Fact]
    public void A_time_the_clocks_skip_on_a_spring_forward_day_gives_a_valid_instant()
    {
        // 2:00am does not exist in New York on 2027-03-14: the clocks go from 2:00 to 3:00.
        var endedAt = DateTimeOffset.Parse("2027-03-14T03:30:00+00:00");

        var hit = UsageLimit.Recognise("You've hit your session limit · resets 2:00am (America/New_York)", endedAt);

        Assert.NotNull(hit);
        Assert.True(hit!.Value.ResetKnown);
        Assert.True(hit.Value.ResetAt > endedAt);
        Assert.Equal(DateTimeOffset.Parse("2027-03-14T07:00:00+00:00"), hit.Value.ResetAt);
    }
}
