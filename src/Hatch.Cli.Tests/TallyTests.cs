using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>What a night stops for, and what it does not.</summary>
public sealed class TallyTests
{
    private static IncrementReport Report(
        string key = "AER-1", int exit = 0, decimal? cost = 1m, long? totalTokens = null, bool moved = true, bool lost = false,
        DateTimeOffset? usageLimitResetAt = null, bool letGo = false, bool preempted = false, int filed = 0,
        bool skipped = false, bool clamped = false, long? clampedAtTokens = null, int? clampedAtRequests = null,
        bool hardLimited = false, long? hardLimitedAtTokens = null, int? hardLimitedAtRequests = null,
        bool quietStopped = false, bool runTimeStopped = false, bool recused = false, string? recusedReason = null,
        bool unservable = false, bool unstarted = false, bool spawned = true, string keptLast = "",
        bool authFailed = false, string? authFailedLine = null) =>
        new()
        {
            Key = key,
            From = "In Progress",
            To = "In Review",
            Ended = moved ? "In Review" : "In Progress",
            Moved = moved,
            Stalled = !moved && filed == 0,
            LetGo = letGo,
            Recused = recused,
            RecusedReason = recusedReason,
            ExitCode = exit,
            Cost = cost,
            TotalTokens = totalTokens,
            LostLease = lost,
            UsageLimitResetAt = usageLimitResetAt,
            Preempted = preempted,
            PreemptedKey = preempted ? "AER-9" : null,
            PreemptedTitle = preempted ? "Trunk is down" : null,
            Filed = filed > 0 ? Enumerable.Range(1, filed).Select(n => $"AER-{10 + n}").ToList() : [],
            Skipped = skipped,
            ClampedAtTokens = clamped ? clampedAtTokens ?? 500_000L : null,
            ClampedAtRequests = clamped ? clampedAtRequests : null,
            HardLimitedAtTokens = hardLimited ? hardLimitedAtTokens ?? 7_500_000L : null,
            HardLimitedAtRequests = hardLimited ? hardLimitedAtRequests : null,
            QuietStopped = quietStopped,
            RunTimeStopped = runTimeStopped,
            Unservable = unservable,
            UnservableModel = unservable ? "fable" : null,
            Unstarted = unstarted,
            Started = authFailed || !unstarted,
            Spawned = authFailed || spawned,
            KeptLast = keptLast,
            AuthFailed = authFailed,
            AuthFailedLine = authFailed ? authFailedLine ?? "OAuth session expired and could not be refreshed" : null,
            ReleaseOutcome = authFailed ? ClaimOutcomes.Unstarted : unservable ? ClaimOutcomes.Unservable : unstarted ? ClaimOutcomes.Unstarted : null,
        };

    [Fact]
    public void A_tally_with_no_carried_state_is_fresh_and_one_carrying_state_is_not()
    {
        var clock = TimeProvider.System;

        Assert.True(new Tally(clock).Fresh);
        Assert.False(new Tally(clock, new NightState()).Fresh);
    }

    [Fact]
    public void Three_failures_in_a_row_end_the_night_and_name_them()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1));
        tally.Record(Report("AER-2", exit: 2));
        Assert.False(tally.ShouldStop());

        tally.Record(Report("AER-3", exit: 1));
        Assert.True(tally.ShouldStop());
        Assert.Contains("AER-3 (exit 1)", tally.StopWhy!, StringComparison.Ordinal);
    }

    [Fact]
    public void One_that_worked_clears_the_streak()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report(exit: 1));
        tally.Record(Report(exit: 1));
        tally.Record(Report(exit: 0));
        tally.Record(Report(exit: 1));

        Assert.False(tally.ShouldStop());
    }

    /// <summary>A split is work, though the ticket did not move.</summary>
    [Fact]
    public void A_split_that_moved_nothing_is_listed_as_moved_and_not_as_stalled()
    {
        var tally = new Tally(TimeProvider.System);
        var split = Report(moved: false);
        split.Stalled = false;
        split.Splits = [new SplitMade("AER-40", 2)];

        var say = new Transcript();
        tally.Record(split);
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("moved    AER-1  split, 2 set aside in AER-40", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-1", StringComparison.Ordinal));
    }

    [Fact]
    public void A_lost_lease_is_not_one_of_the_three()
    {
        var tally = new Tally(TimeProvider.System);

        // A session stopped because its lease went exits badly, and it must not
        // be counted as a broken increment: it is the loop working correctly on
        // a busy board, and three of them in a row would end a night for a
        // reason that is not a fault.
        tally.Record(Report("AER-1", exit: 143, lost: true, moved: false));
        tally.Record(Report("AER-2", exit: 143, lost: true, moved: false));
        tally.Record(Report("AER-3", exit: 143, lost: true, moved: false));
        tally.Record(Report("AER-4", exit: 143, lost: true, moved: false));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);

        // It still happened, and it still cost something.
        Assert.Equal(4, tally.Runs);
        Assert.Equal(4m, tally.Spent);
    }

    /// <summary>
    /// HA-133: a skip is the same story as a lost lease - the loop working
    /// correctly on an operator's own say-so, not a verdict on the increment,
    /// so it must neither arm nor clear the three-strikes streak.
    /// </summary>
    [Fact]
    public void Three_skips_in_a_row_do_not_stop_the_night()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 143, skipped: true, moved: false));
        tally.Record(Report("AER-2", exit: 143, skipped: true, moved: false));
        tally.Record(Report("AER-3", exit: 143, skipped: true, moved: false));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
        Assert.Equal(3, tally.Runs);
    }

    /// <summary>A skip neither sets nor clears the fail streak, the same assertion the lost-lease test above makes.</summary>
    [Fact]
    public void A_skip_neither_sets_nor_clears_the_failure_streak()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1));
        Assert.Equal(1, tally.Fails);

        tally.Record(Report("AER-2", exit: 143, skipped: true, moved: false));
        Assert.Equal(1, tally.Fails);
    }

    /// <summary>
    /// Unlike a lost lease, a preemption or a usage limit, a skip is not its
    /// own morning - it goes through the ordinary bucketing and lands on the
    /// stalled list, reading "skipped from the keyboard".
    /// </summary>
    [Fact]
    public void A_skipped_ticket_lands_on_the_stalled_list()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 143, skipped: true, moved: false));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("stalled  AER-1  skipped from the keyboard", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-169: the board ordering a ticket put down for an emergency is not a
    /// broken increment either - three of these in a row, each exiting non-zero
    /// because the session was killed, must not arm the three-strikes stop.
    /// </summary>
    [Fact]
    public void Three_preemptions_in_a_row_do_not_stop_the_night()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 143, moved: false, preempted: true));
        tally.Record(Report("AER-2", exit: 143, moved: false, preempted: true));
        tally.Record(Report("AER-3", exit: 143, moved: false, preempted: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
        Assert.Equal(3, tally.Runs);
    }

    [Fact]
    public void A_usage_limit_is_not_one_of_the_three_either()
    {
        var tally = new Tally(TimeProvider.System);
        var resetAt = DateTimeOffset.Parse("2026-09-28T23:40:00+00:00");

        tally.Record(Report("AER-1", exit: 1, moved: false, usageLimitResetAt: resetAt));
        tally.Record(Report("AER-2", exit: 1, moved: false, usageLimitResetAt: resetAt));
        tally.Record(Report("AER-3", exit: 1, moved: false, usageLimitResetAt: resetAt));
        tally.Record(Report("AER-4", exit: 1, moved: false, usageLimitResetAt: resetAt));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
        Assert.Equal(resetAt, tally.ExhaustedUntil);
    }

    [Fact]
    public void An_unservable_model_is_not_one_of_the_three_either()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1, moved: false, unservable: true));
        tally.Record(Report("AER-2", exit: 1, moved: false, unservable: true));
        tally.Record(Report("AER-3", exit: 1, moved: false, unservable: true));
        tally.Record(Report("AER-4", exit: 1, moved: false, unservable: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
        Assert.Null(tally.ExhaustedUntil);
        Assert.Contains(tally.ToState().Interrupted, l => l.Contains("unservable  AER-1", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unstarted_run_neither_resets_nor_advances_the_failure_streak()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1, moved: false));
        tally.Record(Report("AER-2", exit: 0, moved: false, unstarted: true));

        // A reset would show as 0, an advance as 2.
        Assert.Equal(1, tally.Fails);
    }

    [Fact]
    public void Three_unstarted_runs_in_a_row_never_end_the_night_and_the_tally_lists_them_apart()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 0, moved: false, unstarted: true));
        tally.Record(Report("AER-2", exit: 0, moved: false, unstarted: true));
        tally.Record(Report("AER-3", exit: 0, moved: false, unstarted: true));
        tally.Record(Report("AER-4", exit: 0, moved: false, unstarted: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
        Assert.Null(tally.ExhaustedUntil);

        var interrupted = tally.ToState().Interrupted;
        Assert.Equal(4, interrupted.Count(l => l.Contains("unstarted  AER-", StringComparison.Ordinal)));
        Assert.Contains(interrupted, l => l.Contains("unstarted  AER-1  the agent never started", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-1107: the probe's own <c>resets_at</c> carries no zone of its own
    /// - usually <c>Z</c> - so <see cref="Tally.CorrectExhausted"/> converts it
    /// into the runner's own local zone as it replaces the carried instant,
    /// the same instant but read in the zone the wait prints in.
    /// </summary>
    [Fact]
    public void A_corrected_reset_instant_is_converted_into_the_runners_own_local_zone()
    {
        var clock = new FrozenClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(-4)));
        var tally = new Tally(clock);
        var carried = DateTimeOffset.Parse("2026-09-28T22:00:00Z");
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: carried));

        var probed = DateTimeOffset.Parse("2026-09-28T23:40:00Z");
        tally.CorrectExhausted([new UsageWindow("session", "Session", 1.0, probed)]);

        Assert.Equal(probed, tally.ExhaustedUntil);
        Assert.Equal(TimeSpan.FromHours(-4), tally.ExhaustedUntil!.Value.Offset);
        Assert.True(tally.ExhaustedKnown);
    }

    [Fact]
    public void An_increment_that_worked_clears_a_usage_limit_the_night_carried()
    {
        var tally = new Tally(TimeProvider.System);
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));
        Assert.NotNull(tally.ExhaustedUntil);

        tally.Record(Report("AER-2", moved: true));
        Assert.Null(tally.ExhaustedUntil);
    }

    /// <summary>HA-1457: an increment that changes ExhaustedUntil logs it, naming the report's own key.</summary>
    [Fact]
    public void Record_logs_when_it_changes_ExhaustedUntil()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);
        var resetAt = DateTimeOffset.UtcNow;

        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: resetAt));

        Assert.Contains(logged, l => l.Contains("Tally.Record", StringComparison.Ordinal) && l.Contains("AER-1", StringComparison.Ordinal));
    }

    /// <summary>HA-1457: an increment that worked, with nothing already exhausted, leaves nothing to say.</summary>
    [Fact]
    public void Record_does_not_log_when_ExhaustedUntil_is_unchanged()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);

        tally.Record(Report("AER-1", moved: true));

        Assert.DoesNotContain(logged, l => l.Contains("Tally.Record", StringComparison.Ordinal));
    }

    /// <summary>HA-1457: every branch of CorrectExhausted names itself on the way through.</summary>
    [Fact]
    public void CorrectExhausted_logs_the_branch_that_clears_it()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));

        tally.CorrectExhausted([new UsageWindow("session", "Session", 0.5, DateTimeOffset.UtcNow)]);

        Assert.Null(tally.ExhaustedUntil);
        Assert.Contains(logged, l => l.Contains("Tally.CorrectExhausted", StringComparison.Ordinal) && l.Contains("clearing", StringComparison.Ordinal));
    }

    [Fact]
    public void CorrectExhausted_logs_the_branch_that_corrects_it()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);
        var carried = DateTimeOffset.Parse("2026-09-28T22:00:00Z");
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: carried));

        var probed = DateTimeOffset.Parse("2026-09-28T23:40:00Z");
        tally.CorrectExhausted([new UsageWindow("session", "Session", 1.0, probed)]);

        Assert.Contains(logged, l => l.Contains("Tally.CorrectExhausted", StringComparison.Ordinal) && l.Contains("correcting", StringComparison.Ordinal));
    }

    [Fact]
    public void CorrectExhausted_logs_once_when_the_sessions_own_window_carries_no_reset_time()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));

        tally.CorrectExhausted([new UsageWindow("session", "Session", 1.0, null)]);

        Assert.Contains(logged, l => l.Contains("Tally.CorrectExhausted", StringComparison.Ordinal) && l.Contains("no reset time", StringComparison.Ordinal));
    }

    private static UsageLimit.Recognised WeeklyHit(DateTimeOffset resetAt) =>
        new(resetAt, ResetKnown: true, "weekly");

    /// <summary>HA-3195: a weekly limit is judged by the weekly window - a session window with room does not end it.</summary>
    [Fact]
    public void A_weekly_wait_is_not_ended_by_a_session_window_with_room()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Exhaust(WeeklyHit(start.AddDays(2)), start);

        tally.CorrectExhausted([
            new UsageWindow("session", "Session", 0.2, start.AddHours(3)),
            new UsageWindow("weekly", "Weekly", 1.0, start.AddDays(2)),
        ]);

        Assert.NotNull(tally.ExhaustedUntil);
        Assert.False(tally.UsageCheckPending);
    }

    [Fact]
    public void A_weekly_wait_is_ended_by_a_weekly_window_with_room()
    {
        var start = DateTimeOffset.UtcNow;
        // A wait the probe or a carried state set, not one a session reported (HA-3368).
        var tally = new Tally(new FrozenClock(start), new NightState
        {
            ExhaustedUntil = start.AddDays(2), ExhaustedWindow = "weekly", ExhaustedAt = start,
        });

        tally.CorrectExhausted([
            new UsageWindow("session", "Session", 1.0, start.AddHours(3)),
            new UsageWindow("weekly", "Weekly", 0.5, start.AddDays(2)),
        ]);

        Assert.Null(tally.ExhaustedUntil);
        Assert.True(tally.UsageCheckPending);
    }

    /// <summary>HA-3368: a reset the account reported is not ended early by a probe reading room.</summary>
    [Fact]
    public void A_reported_wait_is_not_ended_by_a_window_with_room()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: start.AddHours(3)));

        tally.CorrectExhausted([new UsageWindow("session", "Session", 0.2, start.AddHours(3))]);

        Assert.Equal(start.AddHours(3), tally.ExhaustedUntil);
        Assert.False(tally.UsageCheckPending);
    }

    [Fact]
    public void A_wait_a_refused_check_reported_is_not_ended_by_a_window_with_room()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Exhaust(new UsageLimit.Recognised(start.AddHours(3), ResetKnown: true, "session"), start);

        tally.CorrectExhausted([new UsageWindow("session", "Session", 0.2, start.AddHours(3))]);

        Assert.NotNull(tally.ExhaustedUntil);
    }

    [Fact]
    public void A_reported_wait_is_moved_later_by_a_probe_and_never_earlier()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: start.AddHours(3)));

        tally.CorrectExhausted([new UsageWindow("session", "Session", 1.0, start.AddHours(1))]);
        Assert.Equal(start.AddHours(3), tally.ExhaustedUntil);

        tally.CorrectExhausted([new UsageWindow("session", "Session", 1.0, start.AddHours(4))]);
        Assert.Equal(start.AddHours(4), tally.ExhaustedUntil);
    }

    [Fact]
    public void A_reported_wait_is_carried_across_a_restart()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: start.AddHours(3)));

        var restarted = new Tally(new FrozenClock(start), tally.ToState());
        restarted.CorrectExhausted([new UsageWindow("session", "Session", 0.2, start.AddHours(3))]);

        Assert.NotNull(restarted.ExhaustedUntil);
    }

    [Fact]
    public void A_wait_with_no_named_window_is_read_against_the_session_window()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start), new NightState { ExhaustedUntil = start.AddHours(1), ExhaustedAt = start });

        tally.CorrectExhausted([
            new UsageWindow("session", "Session", 0.2, start.AddHours(3)),
            new UsageWindow("weekly", "Weekly", 1.0, start.AddDays(2)),
        ]);

        Assert.Null(tally.ExhaustedUntil);
    }

    [Fact]
    public void A_corrected_weekly_reset_replaces_the_instant()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Exhaust(WeeklyHit(start.AddDays(2)), start);
        var probed = start.AddDays(3);

        tally.CorrectExhausted([
            new UsageWindow("session", "Session", 0.2, start.AddHours(3)),
            new UsageWindow("weekly", "Weekly", 1.0, probed),
        ]);

        Assert.Equal(probed, tally.ExhaustedUntil);
    }

    [Fact]
    public void A_probe_with_no_window_the_wait_names_touches_nothing_and_logs_once()
    {
        var logged = new List<string>();
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start), log: logged.Add);
        tally.Exhaust(WeeklyHit(start.AddDays(2)), start);

        tally.CorrectExhausted([new UsageWindow("session", "Session", 0.2, start.AddHours(3))]);

        Assert.NotNull(tally.ExhaustedUntil);
        Assert.Single(logged, l => l.Contains("Tally.CorrectExhausted", StringComparison.Ordinal));
    }

    /// <summary>HA-3195: clearing a wait that was set leaves a check owed; clearing nothing owes nothing.</summary>
    [Fact]
    public void Clearing_a_wait_owes_a_usage_check_and_clearing_nothing_does_not()
    {
        var tally = new Tally(TimeProvider.System);
        tally.ClearExhausted();
        Assert.False(tally.UsageCheckPending);

        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));
        tally.ClearExhausted();
        Assert.True(tally.UsageCheckPending);

        tally.UsageCheckDone();
        Assert.False(tally.UsageCheckPending);
    }

    [Fact]
    public void Exhaust_sets_the_four_fields_the_check_refusal_named()
    {
        var now = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(now));
        var reset = now.AddDays(3);

        tally.Exhaust(new UsageLimit.Recognised(reset, ResetKnown: false, "weekly"), now);

        Assert.Equal(reset, tally.ExhaustedUntil);
        Assert.False(tally.ExhaustedKnown);
        Assert.Equal(now, tally.ExhaustedAt);
        Assert.Equal("weekly", tally.ExhaustedWindow);
    }

    [Fact]
    public void An_increment_that_ran_clears_a_usage_check_that_was_owed()
    {
        var tally = new Tally(TimeProvider.System);
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));
        tally.ClearExhausted();
        Assert.True(tally.UsageCheckPending);

        tally.Record(Report("AER-2", moved: true));

        Assert.False(tally.UsageCheckPending);
    }

    /// <summary>HA-1457: the backstop logs when it actually fires, naming itself rather than ClearExhausted.</summary>
    [Fact]
    public void ClampExhausted_logs_when_it_clears_a_stale_wait()
    {
        var logged = new List<string>();
        var start = DateTimeOffset.UtcNow;
        var clock = new FrozenClock(start);
        var tally = new Tally(clock, log: logged.Add);
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: start.AddMinutes(1)));

        tally.ClampExhausted(start + UsageLimit.WindowLengths["session"] + TimeSpan.FromMinutes(1));

        Assert.Null(tally.ExhaustedUntil);
        Assert.Contains(logged, l => l.Contains("Tally.ClampExhausted", StringComparison.Ordinal));
        Assert.Contains(logged, l => l.Contains("Tally.ClearExhausted", StringComparison.Ordinal));
    }

    /// <summary>HA-1457: a direct ClearExhausted call names itself when it actually clears something.</summary>
    [Fact]
    public void ClearExhausted_logs_when_it_clears_a_non_null_wait()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);
        tally.Record(Report("AER-1", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));
        logged.Clear();

        tally.ClearExhausted();

        Assert.Contains(logged, l => l.Contains("Tally.ClearExhausted", StringComparison.Ordinal));
    }

    [Fact]
    public void ClearExhausted_says_nothing_when_there_was_nothing_to_clear()
    {
        var logged = new List<string>();
        var tally = new Tally(TimeProvider.System, log: logged.Add);

        tally.ClearExhausted();

        Assert.Empty(logged);
    }

    /// <summary>HA-3196: a full session window with a reset still ahead starts the wait before any check or claim.</summary>
    [Fact]
    public void A_full_session_window_with_a_future_reset_starts_the_wait()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        var reset = start.AddHours(3);

        tally.ExhaustIfFull([new UsageWindow("session", "Session", 1.0, reset)], start);

        Assert.Equal(reset, tally.ExhaustedUntil);
        Assert.Equal(start, tally.ExhaustedAt);
        Assert.Equal("session", tally.ExhaustedWindow);
    }

    [Fact]
    public void A_full_weekly_window_with_a_future_reset_starts_the_wait()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        var reset = start.AddDays(2);

        tally.ExhaustIfFull([new UsageWindow("weekly", "Weekly", 1.0, reset)], start);

        Assert.Equal(reset, tally.ExhaustedUntil);
        Assert.Equal(start, tally.ExhaustedAt);
        Assert.Equal("weekly", tally.ExhaustedWindow);
    }

    [Fact]
    public void Both_windows_full_at_once_prefers_the_weekly_one()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        var sessionReset = start.AddHours(3);
        var weeklyReset = start.AddDays(2);

        tally.ExhaustIfFull([
            new UsageWindow("session", "Session", 1.0, sessionReset),
            new UsageWindow("weekly", "Weekly", 1.0, weeklyReset),
        ], start);

        Assert.Equal(weeklyReset, tally.ExhaustedUntil);
        Assert.Equal("weekly", tally.ExhaustedWindow);
    }

    [Fact]
    public void A_full_window_with_no_reset_time_starts_no_wait()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));

        tally.ExhaustIfFull([new UsageWindow("session", "Session", 1.0, null)], start);

        Assert.Null(tally.ExhaustedUntil);
    }

    [Fact]
    public void A_full_window_whose_reset_has_already_passed_starts_no_wait()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));

        tally.ExhaustIfFull([new UsageWindow("session", "Session", 1.0, start.AddMinutes(-1))], start);

        Assert.Null(tally.ExhaustedUntil);
    }

    [Fact]
    public void A_full_weeklyModel_window_starts_no_wait()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));

        tally.ExhaustIfFull([new UsageWindow("weeklyModel", "Weekly (fable)", 1.0, start.AddDays(2))], start);

        Assert.Null(tally.ExhaustedUntil);
    }

    [Fact]
    public void ExhaustIfFull_leaves_a_running_wait_exactly_as_it_was()
    {
        var start = DateTimeOffset.UtcNow;
        var tally = new Tally(new FrozenClock(start));
        tally.Exhaust(WeeklyHit(start.AddDays(2)), start);
        var before = (tally.ExhaustedUntil, tally.ExhaustedKnown, tally.ExhaustedAt, tally.ExhaustedWindow);

        tally.ExhaustIfFull([new UsageWindow("session", "Session", 1.0, start.AddHours(1))], start.AddMinutes(5));

        Assert.Equal(before, (tally.ExhaustedUntil, tally.ExhaustedKnown, tally.ExhaustedAt, tally.ExhaustedWindow));
    }

    [Fact]
    public void A_keyboard_asking_to_stop_ends_the_night_and_names_the_keyboard()
    {
        var controls = new Controls(keysOn: true);
        controls.Press('s');
        var tally = new Tally(TimeProvider.System) { Controls = controls };

        Assert.True(tally.ShouldStop());
        Assert.Contains("keyboard", tally.StopWhy!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fresh_keyboard_that_has_pressed_nothing_does_not_stop_the_night()
    {
        var tally = new Tally(TimeProvider.System) { Controls = new Controls(keysOn: true) };

        Assert.False(tally.ShouldStop());
    }

    [Fact]
    public void Max_runs_and_max_spend_are_both_read_before_the_next_increment()
    {
        var runs = new Tally(TimeProvider.System) { MaxRuns = 2, Controls = new Controls(keysOn: true) };
        runs.Record(Report());
        Assert.False(runs.ShouldStop());
        runs.Record(Report());
        Assert.True(runs.ShouldStop());
        Assert.Contains("--max-runs 2", runs.StopWhy!, StringComparison.Ordinal);

        var spend = new Tally(TimeProvider.System) { MaxSpend = 3m };
        spend.Record(Report(cost: 2m));
        Assert.False(spend.ShouldStop());
        spend.Record(Report(cost: 1.5m));
        Assert.True(spend.ShouldStop());
        Assert.Contains("$3.50", spend.StopWhy!, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unpriced_increment_is_counted_but_never_against_max_spend()
    {
        var tally = new Tally(TimeProvider.System) { MaxSpend = 3m };

        tally.Record(Report(cost: 2m));
        tally.Record(Report(cost: null, totalTokens: 90_000));

        Assert.Equal(2m, tally.Spent);
        Assert.Equal(1, tally.Unpriced);
        Assert.False(tally.ShouldStop());
    }

    [Fact]
    public void An_increment_with_neither_tokens_nor_cost_is_not_reported_and_not_unpriced()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report(cost: null, totalTokens: null));

        Assert.Equal(0, tally.Unpriced);
    }

    [Fact]
    public void The_tally_says_once_that_unpriced_increments_are_outside_the_dollars_and_the_cap()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System) { MaxSpend = 3m };
        for (var i = 0; i < 3; i++) tally.Record(Report(cost: null, totalTokens: 1_000));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        var line = Assert.Single(say.Said, l => l.Contains("reported no price", StringComparison.Ordinal));
        Assert.Contains("3 increment(s) reported no price", line, StringComparison.Ordinal);
        Assert.Contains("--max-spend counts only priced increments", line, StringComparison.Ordinal);
        Assert.Contains(say.Said, l => l.Contains("3 unpriced", StringComparison.Ordinal) && l.Contains("$0", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_max_spend_the_unpriced_line_does_not_mention_one()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);
        tally.Record(Report(cost: null, totalTokens: 1_000));
        tally.Print(say);

        var line = Assert.Single(say.Said, l => l.Contains("reported no price", StringComparison.Ordinal));
        Assert.DoesNotContain("--max-spend", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_night_with_nothing_unpriced_says_nothing_of_it()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System) { MaxSpend = 3m };
        tally.Record(Report(cost: 1m, totalTokens: 1_000));
        tally.Print(say);

        Assert.DoesNotContain(say.Said, l => l.Contains("unpriced", StringComparison.Ordinal) || l.Contains("reported no price", StringComparison.Ordinal));
    }

    [Fact]
    public void A_narrowed_model_is_carried_in_the_state_a_restart_hands_over()
    {
        var narrowing = new ModelNarrowing();
        var now = DateTimeOffset.UtcNow;
        narrowing.Narrow("opus", now.AddHours(1), now);

        var state = new Tally(TimeProvider.System) { Narrowing = narrowing }.ToState();

        Assert.Equal([new NarrowedModel("opus", now.AddHours(1))], state.Narrowed);
    }

    [Fact]
    public void A_tally_with_no_narrowing_carries_none()
    {
        Assert.Empty(new Tally(TimeProvider.System).ToState().Narrowed);
    }

    [Fact]
    public void The_unpriced_count_survives_a_restart()
    {
        var first = new Tally(TimeProvider.System);
        first.Record(Report(cost: null, totalTokens: 1_000));
        first.Record(Report(cost: null, totalTokens: 2_000));

        var second = new Tally(TimeProvider.System, first.ToState());

        Assert.Equal(2, second.Unpriced);
        Assert.Contains("2 unpriced", second.SoFar(), StringComparison.Ordinal);
    }

    [Fact]
    public void Reported_tokens_reaching_the_cap_exactly_stop_it()
    {
        var tally = new Tally(TimeProvider.System) { MaxTokens = 2_000_000 };

        tally.Record(Report(totalTokens: 1_999_999));
        Assert.False(tally.ShouldStop());

        tally.Record(Report(totalTokens: 1));
        Assert.True(tally.ShouldStop());
        Assert.Equal("--max-tokens 2M reached at 2M", tally.StopWhy);
    }

    [Fact]
    public void Reported_tokens_passing_the_cap_stop_it_and_say_where()
    {
        var tally = new Tally(TimeProvider.System) { MaxTokens = 2_000_000 };

        tally.Record(Report(totalTokens: 2_100_000));

        Assert.True(tally.ShouldStop());
        Assert.Equal("--max-tokens 2M reached at 2.1M", tally.StopWhy);
    }

    [Fact]
    public void An_increment_with_no_token_count_adds_nothing_and_is_counted_unreported()
    {
        var tally = new Tally(TimeProvider.System) { MaxTokens = 100 };

        tally.Record(Report(totalTokens: 60));
        tally.Record(Report(totalTokens: null));

        Assert.Equal(60, tally.Tokens);
        Assert.Equal(1, tally.Unreported);
        Assert.False(tally.ShouldStop());
    }

    [Fact]
    public void Without_a_max_tokens_nothing_stops_it_however_many_it_reports()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report(totalTokens: 900_000_000));

        Assert.False(tally.ShouldStop());
    }

    [Fact]
    public void A_usage_limited_increments_tokens_still_count()
    {
        var tally = new Tally(TimeProvider.System) { MaxTokens = 1_000 };

        tally.Record(Report(totalTokens: 1_500, usageLimitResetAt: DateTimeOffset.UtcNow.AddHours(1)));

        Assert.Equal(1_500, tally.Tokens);
        Assert.True(tally.ShouldStop());
    }

    [Fact]
    public void The_tally_prints_its_tokens_and_says_once_that_unreported_increments_are_outside_them_and_the_cap()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System) { MaxTokens = 5_000_000 };
        tally.Record(Report(totalTokens: 1_200_000));
        tally.Record(Report(totalTokens: null));
        tally.Record(Report(totalTokens: null));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("3 increment(s) in", StringComparison.Ordinal) && l.Contains("1.2M tokens, 2 unreported", StringComparison.Ordinal));
        var line = Assert.Single(say.Said, l => l.Contains("reported no token count", StringComparison.Ordinal));
        Assert.Contains("2 increment(s) reported no token count and are not in the tokens above", line, StringComparison.Ordinal);
        Assert.Contains("; --max-tokens counts only reported increments", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_max_tokens_the_unreported_line_does_not_mention_one()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);
        tally.Record(Report(totalTokens: null));
        tally.Print(say);

        var line = Assert.Single(say.Said, l => l.Contains("reported no token count", StringComparison.Ordinal));
        Assert.DoesNotContain("--max-tokens", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_night_that_reported_every_count_prints_the_tokens_and_no_unreported_line()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System) { MaxTokens = 5_000_000 };
        tally.Record(Report(totalTokens: 1_000));
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("1k tokens", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("unreported", StringComparison.Ordinal) || l.Contains("reported no token count", StringComparison.Ordinal));
    }

    [Fact]
    public void The_tokens_and_the_unreported_count_are_in_the_carried_forward_line()
    {
        var first = new Tally(TimeProvider.System);
        first.Record(Report(totalTokens: 2_100_000));
        first.Record(Report(totalTokens: null));

        var second = new Tally(TimeProvider.System, first.ToState());

        Assert.Contains("2.1M tokens, 1 unreported", second.SoFar(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_hour_that_has_come_ends_it()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero));
        var tally = new Tally(clock)
        {
            Until = "06:00",
            UntilAt = new DateTimeOffset(2026, 9, 8, 6, 0, 0, TimeSpan.Zero),
        };

        Assert.False(tally.ShouldStop());

        clock.Advance(TimeSpan.FromHours(4));
        Assert.True(tally.ShouldStop());
        Assert.Contains("--until 06:00", tally.StopWhy!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_stop_file_that_appears_is_noticed()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-stop-");
        try
        {
            var stop = Path.Combine(dir.FullName, "stop");
            var tally = new Tally(TimeProvider.System) { StopFile = stop };

            Assert.False(tally.ShouldStop());
            File.WriteAllText(stop, "");
            Assert.True(tally.ShouldStop());
            Assert.Contains(stop, tally.StopWhy!, StringComparison.Ordinal);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_stop_file_in_the_sets_directory_is_noticed_and_only_there()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            var inSet = new Tally(TimeProvider.System) { SetDir = dir.FullName };
            var alone = new Tally(TimeProvider.System);

            Assert.False(inSet.ShouldStop());
            File.WriteAllText(Path.Combine(dir.FullName, "stop"), "");

            Assert.True(inSet.ShouldStop());
            Assert.Equal("this runner's set was told to stop", inSet.StopWhy);
            Assert.False(alone.ShouldStop());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static (Tally First, Tally Second, DirectoryInfo Dir) Pair(int? maxRuns = null, decimal? maxSpend = null, long? maxTokens = null, long? maxTokensPerHour = null, TimeProvider? clock = null)
    {
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        clock ??= TimeProvider.System;
        return (
            new Tally(clock) { SetDir = dir.FullName, MaxRuns = maxRuns, MaxSpend = maxSpend, MaxTokens = maxTokens, MaxTokensPerHour = maxTokensPerHour },
            new Tally(clock) { SetDir = dir.FullName, Slot = 2, MaxRuns = maxRuns, MaxSpend = maxSpend, MaxTokens = maxTokens, MaxTokensPerHour = maxTokensPerHour },
            dir);
    }

    [Fact]
    public void Two_members_sharing_a_run_cap_each_stop_at_the_combined_count()
    {
        var (first, second, dir) = Pair(maxRuns: 3);
        try
        {
            first.Record(Report());
            first.Record(Report());
            Assert.False(first.ShouldStop());
            Assert.False(second.ShouldStop());

            second.Record(Report());

            Assert.True(first.ShouldStop());
            Assert.True(second.ShouldStop());
            Assert.Equal("--max-runs 3 reached across the set at 3", first.StopWhy);
            Assert.Contains("across the set", second.StopWhy, StringComparison.Ordinal);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Two_members_sharing_a_budget_each_stop_at_the_combined_spend()
    {
        var (first, second, dir) = Pair(maxSpend: 5m);
        try
        {
            first.Record(Report(cost: 2m));
            second.Record(Report(cost: 2m));
            Assert.False(first.ShouldStop());
            Assert.False(second.ShouldStop());

            first.Record(Report(cost: 2m));

            Assert.True(first.ShouldStop());
            Assert.True(second.ShouldStop());
            Assert.Equal("--max-spend 5 reached across the set at $6.00", second.StopWhy);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Two_members_sharing_a_token_cap_each_stop_at_the_combined_total()
    {
        var (first, second, dir) = Pair(maxTokens: 1_000_000);
        try
        {
            first.Record(Report(totalTokens: 600_000));
            Assert.False(first.ShouldStop());
            Assert.False(second.ShouldStop());

            second.Record(Report(totalTokens: 600_000));

            Assert.True(first.ShouldStop());
            Assert.True(second.ShouldStop());
            Assert.Equal("--max-tokens 1M reached across the set at 1.2M", first.StopWhy);
            Assert.Equal("--max-tokens 1M reached across the set at 1.2M", second.StopWhy);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Two_members_one_token_short_of_the_cap_neither_stops()
    {
        var (first, second, dir) = Pair(maxTokens: 1_000_000);
        try
        {
            first.Record(Report(totalTokens: 500_000));
            second.Record(Report(totalTokens: 499_999));

            Assert.False(first.ShouldStop());
            Assert.False(second.ShouldStop());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_member_seeded_from_carried_state_writes_its_tokens_to_the_ledger()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            var carried = new Tally(TimeProvider.System);
            carried.Record(Report(totalTokens: 400_000));

            var restarted = new Tally(TimeProvider.System, carried.ToState()) { SetDir = dir.FullName, Slot = 2, MaxTokens = 1_000_000 };
            restarted.Record(Report(totalTokens: 100_000));

            Assert.Equal(500_000L, RunnerSet.ReadLedgerTotal(dir.FullName, 1).Tokens);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Two_members_over_the_hourly_cap_together_are_both_throttled_until_the_same_instant()
    {
        var clock = new FakeTimeProvider(T0);
        var (first, second, dir) = Pair(maxTokensPerHour: 200_000, clock: clock);
        try
        {
            first.Record(Report(totalTokens: 120_000));
            second.Record(Report(totalTokens: 120_000));
            var now = clock.GetUtcNow();

            Assert.NotNull(first.ThrottledUntil(now));
            Assert.Equal(first.ThrottledUntil(now), second.ThrottledUntil(now));
            Assert.Equal(T0 + TimeSpan.FromMinutes(60), first.ThrottledUntil(now));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Two_members_under_the_hourly_cap_together_are_neither_throttled()
    {
        var clock = new FakeTimeProvider(T0);
        var (first, second, dir) = Pair(maxTokensPerHour: 200_000, clock: clock);
        try
        {
            first.Record(Report(totalTokens: 80_000));
            second.Record(Report(totalTokens: 80_000));
            var now = clock.GetUtcNow();

            Assert.Null(first.ThrottledUntil(now));
            Assert.Null(second.ThrottledUntil(now));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_siblings_entry_ages_out_of_the_set_window_on_the_hour()
    {
        var clock = new FakeTimeProvider(T0);
        var (first, second, dir) = Pair(maxTokensPerHour: 200_000, clock: clock);
        try
        {
            first.Record(Report(totalTokens: 120_000));
            clock.Advance(TimeSpan.FromMinutes(10));
            second.Record(Report(totalTokens: 120_000));
            var end = T0 + TimeSpan.FromMinutes(60);

            Assert.Equal(end, first.ThrottledUntil(clock.GetUtcNow()));
            Assert.Equal(end, second.ThrottledUntil(clock.GetUtcNow()));

            clock.SetUtcNow(end - TimeSpan.FromSeconds(1));
            Assert.NotNull(first.ThrottledUntil(clock.GetUtcNow()));
            Assert.NotNull(second.ThrottledUntil(clock.GetUtcNow()));

            clock.SetUtcNow(end);
            Assert.Null(first.ThrottledUntil(clock.GetUtcNow()));
            Assert.Null(second.ThrottledUntil(clock.GetUtcNow()));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_restarted_member_still_sees_its_siblings_hour_and_puts_its_own_back_in_the_ledger()
    {
        var clock = new FakeTimeProvider(T0);
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            var sibling = new Tally(clock) { SetDir = dir.FullName, Slot = 1 };
            sibling.Record(Report(totalTokens: 120_000));

            var carried = new Tally(clock);
            carried.Record(Report(totalTokens: 120_000));
            var restarted = new Tally(clock, carried.ToState()) { SetDir = dir.FullName, Slot = 2, MaxTokensPerHour = 200_000 };

            Assert.NotNull(restarted.ThrottledUntil(clock.GetUtcNow()));

            // What RunAsync does at start-up, before the member has recorded anything.
            RunnerSet.WriteLedger(dir.FullName, 2, restarted.Runs, restarted.Spent, restarted.Tokens, restarted.Window);
            Assert.Equal(
                new TokenEntry[] { new TokenEntry(T0, 120_000) },
                RunnerSet.ReadLedgerWindow(dir.FullName, 1));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_peak_hour_in_a_set_is_the_combined_hour_the_recording_member_saw()
    {
        var clock = new FakeTimeProvider(T0);
        var (first, second, dir) = Pair(clock: clock);
        try
        {
            first.Record(Report(totalTokens: 120_000));
            clock.Advance(TimeSpan.FromMinutes(5));
            second.Record(Report(totalTokens: 120_000));

            Assert.Equal(240_000, second.PeakHour);

            // The first member has not recorded since the second joined its hour.
            Assert.Equal(120_000, first.PeakHour);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_malformed_or_missing_ledger_never_throttles_a_member()
    {
        var clock = new FakeTimeProvider(T0);
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "ledger.1"), "garbage");
            File.WriteAllText(Path.Combine(dir.FullName, "ledger.3"), "1 1 1 x:y");
            var tally = new Tally(clock) { SetDir = dir.FullName, Slot = 2, MaxTokensPerHour = 1 };

            Assert.Null(tally.ThrottledUntil(clock.GetUtcNow()));

            dir.Delete(recursive: true);
            Assert.Null(tally.ThrottledUntil(clock.GetUtcNow()));
        }
        finally
        {
            if (dir.Exists) dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_lone_runner_keeps_its_own_bounds_and_their_words()
    {
        var tally = new Tally(TimeProvider.System) { MaxRuns = 3 };
        tally.Record(Report());
        tally.Record(Report());
        tally.Record(Report());

        Assert.True(tally.ShouldStop());
        Assert.Equal("--max-runs 3 reached", tally.StopWhy);
    }

    [Fact]
    public void A_garbage_ledger_is_ignored_and_a_members_own_file_may_be_absent()
    {
        var dir = Directory.CreateTempSubdirectory("hatch-set-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "ledger.9"), "garbage");
            var tally = new Tally(TimeProvider.System) { SetDir = dir.FullName, MaxRuns = 1, MaxSpend = 1m };

            Assert.False(tally.ShouldStop());
            Assert.False(File.Exists(Path.Combine(dir.FullName, "ledger.1")));

            tally.Record(Report());

            Assert.True(File.Exists(Path.Combine(dir.FullName, "ledger.1")));
            Assert.True(tally.ShouldStop());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Somebody_who_says_until_six_at_eleven_at_night_means_the_morning()
    {
        var lateEvening = new DateTimeOffset(2026, 9, 7, 23, 0, 0, TimeSpan.Zero);
        var morning = GoToWorkCommand.AtClock("06:00", lateEvening);

        Assert.NotNull(morning);
        Assert.Equal(new DateTimeOffset(2026, 9, 8, 6, 0, 0, TimeSpan.Zero), morning);

        // And one that has not gone by yet is today's.
        Assert.Equal(
            new DateTimeOffset(2026, 9, 8, 6, 0, 0, TimeSpan.Zero),
            GoToWorkCommand.AtClock("06:00", new DateTimeOffset(2026, 9, 8, 2, 0, 0, TimeSpan.Zero)));

        Assert.Null(GoToWorkCommand.AtClock("half past six", lateEvening));
    }

    [Fact]
    public void The_tally_is_three_lists_because_a_usage_limit_is_a_third_morning()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", moved: true));
        tally.Record(Report("AER-2", moved: false));
        tally.Record(Report("AER-3", moved: false, usageLimitResetAt: DateTimeOffset.UtcNow));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("3 increment(s)", StringComparison.Ordinal));
        Assert.Contains(say.Said, l => l.Contains("moved    AER-1", StringComparison.Ordinal));
        Assert.Contains(say.Said, l => l.Contains("stalled  AER-2", StringComparison.Ordinal));
        Assert.Contains(say.Said, l => l.Contains("usage    AER-3", StringComparison.Ordinal));
    }

    /// <summary>HA-127: a ticket that filed work under it lands on the moved list, not the stalled one.</summary>
    [Fact]
    public void A_filed_ticket_lands_on_the_moved_list_and_reads_like_any_other_exit_zero_run()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1));
        tally.Record(Report("AER-2", exit: 1));
        tally.Record(Report("AER-3", exit: 0, moved: false, filed: 2));
        tally.Record(Report("AER-4", exit: 1));
        tally.Print(say);

        // Like any other exit-0 run, it clears the fail streak.
        Assert.False(tally.ShouldStop());
        Assert.Contains(say.Said, l => l.Contains("moved    AER-3  filed 2 under it", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-3", StringComparison.Ordinal));
    }

    /// <summary>HA-169: a sixth list, and not the stalled one.</summary>
    [Fact]
    public void A_preempted_ticket_is_its_own_list_and_not_the_stalled_one()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 143, moved: false, preempted: true));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("preempt  AER-1", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-1", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-118: a ticket let go of quietly - the first increment in a row to
    /// leave it where it found it - is neither moved nor stalled: it is its
    /// own morning, so the next pass knows it is free rather than flagged.
    /// </summary>
    [Fact]
    public void A_let_go_ticket_is_its_own_list_and_not_the_stalled_one()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", moved: false, letGo: true));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("let go   AER-1", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-1", StringComparison.Ordinal));
    }

    /// <summary>HA-1782: a recused increment is filed with the let-go ones - nothing needs doing about it - and never as stalled.</summary>
    [Fact]
    public void A_recused_ticket_is_in_the_let_go_list_and_not_the_stalled_one()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", moved: false, recused: true, recusedReason: "needs a GPU"));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("recused  AER-1", StringComparison.Ordinal));
        Assert.Contains(say.Said, l => l.Contains("recused itself (needs a GPU)", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-1", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("let go   AER-1", StringComparison.Ordinal));
    }

    /// <summary>HA-1782: a recusing session exits zero, so three in a row do not arm the three-strikes stop.</summary>
    [Fact]
    public void Three_recused_tickets_in_a_row_do_not_end_the_night()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 0, moved: false, recused: true));
        tally.Record(Report("AER-2", exit: 0, moved: false, recused: true));
        tally.Record(Report("AER-3", exit: 0, moved: false, recused: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
    }

    /// <summary>A session that exited zero without moving its ticket still does not count toward three failures in a row.</summary>
    [Fact]
    public void A_let_go_ticket_that_exited_zero_does_not_count_toward_the_failure_streak()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 0, moved: false, letGo: true));
        tally.Record(Report("AER-2", exit: 0, moved: false, letGo: true));
        tally.Record(Report("AER-3", exit: 0, moved: false, letGo: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
    }

    /// <summary>A non-zero exit still counts toward the streak, whether or not the ticket was let go.</summary>
    [Fact]
    public void A_let_go_ticket_that_exited_non_zero_still_counts_toward_the_failure_streak()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1, moved: false, letGo: true));
        tally.Record(Report("AER-2", exit: 1, moved: false, letGo: true));
        tally.Record(Report("AER-3", exit: 1, moved: false, letGo: true));

        Assert.True(tally.ShouldStop());
        Assert.Equal(3, tally.Fails);
    }

    /// <summary>HA-224: a clamp that fired on a ticket left where it found it, with tasks filed under it, is its own list - not stalled.</summary>
    [Fact]
    public void A_clamped_and_filed_but_unmoved_ticket_lands_on_the_clamped_list_and_not_the_stalled_one()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", moved: false, filed: 2, clamped: true, clampedAtTokens: 820_000));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("clamped  AER-1", StringComparison.Ordinal) && l.Contains("clamped at", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-1", StringComparison.Ordinal));
    }

    /// <summary>HA-224: a clamp firing on a ticket that still moved is reported as an ordinary move - the clamp is incidental.</summary>
    [Fact]
    public void A_clamped_ticket_that_moved_lands_on_the_moved_list_like_any_other_move()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", moved: true, clamped: true, clampedAtTokens: 820_000));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("moved    AER-1", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("clamped  AER-1", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-337: a hard limit is reported *clamped*, never a stall and never one
    /// of the three failures that end a night - even though the killed CLI
    /// process exits non-zero, the one thing this task's own brief warns is
    /// the trap.
    /// </summary>
    [Fact]
    public void A_hard_limited_report_lands_on_the_clamped_list_and_not_stalled_or_failed()
    {
        var say = new Transcript();
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1, moved: false, hardLimited: true));
        tally.StopWhy = "--once, and the pass is done";
        tally.Print(say);

        Assert.Contains(say.Said, l => l.Contains("clamped  AER-1", StringComparison.Ordinal));
        Assert.DoesNotContain(say.Said, l => l.Contains("stalled  AER-1", StringComparison.Ordinal));
        Assert.Equal(0, tally.Fails);
        Assert.False(tally.ShouldStop());
    }

    /// <summary>A hard limit does not arm the three-strikes stop, exactly like a lost lease or a skip.</summary>
    [Fact]
    public void Three_hard_limits_in_a_row_do_not_end_the_night()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 1, moved: false, hardLimited: true));
        tally.Record(Report("AER-2", exit: 1, moved: false, hardLimited: true));
        tally.Record(Report("AER-3", exit: 1, moved: false, hardLimited: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
    }

    /// <summary>
    /// HA-1637: a quiet stop does not arm the three-strikes stop either, the
    /// same reasoning a lost lease and a hard limit both get - the runner
    /// stopped the session on purpose, and this says nothing about whether the
    /// last increment actually worked.
    /// </summary>
    [Fact]
    public void Three_quiet_stops_in_a_row_do_not_end_the_night()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 143, moved: false, quietStopped: true));
        tally.Record(Report("AER-2", exit: 143, moved: false, quietStopped: true));
        tally.Record(Report("AER-3", exit: 143, moved: false, quietStopped: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
    }

    /// <summary>
    /// HA-2143: a run-time stop does not arm the three-strikes stop either,
    /// for the same reason a quiet stop does not - the runner stopped the
    /// session on purpose, at the playbook's own cap.
    /// </summary>
    [Fact]
    public void Three_run_time_stops_in_a_row_do_not_end_the_night()
    {
        var tally = new Tally(TimeProvider.System);

        tally.Record(Report("AER-1", exit: 143, moved: false, runTimeStopped: true));
        tally.Record(Report("AER-2", exit: 143, moved: false, runTimeStopped: true));
        tally.Record(Report("AER-3", exit: 143, moved: false, runTimeStopped: true));

        Assert.False(tally.ShouldStop());
        Assert.Equal(0, tally.Fails);
    }

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static (FakeTimeProvider Clock, Tally Tally) Hourly(long? cap)
    {
        var clock = new FakeTimeProvider(T0);
        return (clock, new Tally(clock) { MaxTokensPerHour = cap });
    }

    [Fact]
    public void An_empty_window_has_no_total_and_no_throttle()
    {
        var (clock, tally) = Hourly(100);

        Assert.Equal(0, tally.WindowTotal(clock.GetUtcNow()));
        Assert.Null(tally.ThrottledUntil(clock.GetUtcNow()));
    }

    [Fact]
    public void Under_the_hourly_cap_is_not_throttled_and_at_it_exactly_is()
    {
        var (clock, tally) = Hourly(100);

        tally.Record(Report(totalTokens: 99));
        Assert.Null(tally.ThrottledUntil(clock.GetUtcNow()));

        clock.Advance(TimeSpan.FromMinutes(1));
        tally.Record(Report(totalTokens: 1));
        Assert.NotNull(tally.ThrottledUntil(clock.GetUtcNow()));
    }

    [Fact]
    public void No_cap_means_no_throttle_however_much_the_window_holds()
    {
        var (clock, tally) = Hourly(null);
        tally.Record(Report(totalTokens: 10_000_000));

        Assert.Null(tally.ThrottledUntil(clock.GetUtcNow()));
        Assert.Equal(10_000_000, tally.WindowTotal(clock.GetUtcNow()));
    }

    [Fact]
    public void The_wait_ends_when_enough_of_the_oldest_entries_age_out_not_an_hour_after_the_last()
    {
        var (clock, tally) = Hourly(100);
        tally.Record(Report(totalTokens: 60));
        clock.Advance(TimeSpan.FromMinutes(10));
        tally.Record(Report(totalTokens: 30));
        clock.Advance(TimeSpan.FromMinutes(10));
        tally.Record(Report(totalTokens: 30));
        var now = clock.GetUtcNow();

        // 120 now; without the first it is 60, under the cap.
        Assert.Equal(T0 + TimeSpan.FromMinutes(60), tally.ThrottledUntil(now));

        // Past the first: 60 left, under the cap, so no wait at all.
        clock.Advance(TimeSpan.FromMinutes(41));
        Assert.Null(tally.ThrottledUntil(clock.GetUtcNow()));
    }

    [Fact]
    public void The_wait_is_the_first_entrys_hour_when_it_alone_clears_the_cap_and_the_seconds_when_it_takes_two()
    {
        var (clock, tally) = Hourly(100);
        tally.Record(Report(totalTokens: 30));
        clock.Advance(TimeSpan.FromMinutes(10));
        tally.Record(Report(totalTokens: 30));
        clock.Advance(TimeSpan.FromMinutes(10));
        tally.Record(Report(totalTokens: 60));

        // 120 now; removing only the first leaves 90, under the cap: its hour.
        Assert.Equal(T0 + TimeSpan.FromMinutes(60), tally.ThrottledUntil(clock.GetUtcNow()));

        var (clock2, tally2) = Hourly(70);
        tally2.Record(Report(totalTokens: 30));
        clock2.Advance(TimeSpan.FromMinutes(10));
        tally2.Record(Report(totalTokens: 30));
        clock2.Advance(TimeSpan.FromMinutes(10));
        tally2.Record(Report(totalTokens: 60));

        // 120; minus 30 is 90, minus 30 more is 60 < 70: the second's hour.
        Assert.Equal(T0 + TimeSpan.FromMinutes(70), tally2.ThrottledUntil(clock2.GetUtcNow()));

        // The first has aged out; the answer moves to the second's hour and then to none.
        clock2.Advance(TimeSpan.FromMinutes(41));
        Assert.Equal(T0 + TimeSpan.FromMinutes(70), tally2.ThrottledUntil(clock2.GetUtcNow()));
        clock2.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(tally2.ThrottledUntil(clock2.GetUtcNow()));
    }

    [Fact]
    public void One_entry_larger_than_the_cap_waits_out_its_own_hour()
    {
        var (clock, tally) = Hourly(100);
        tally.Record(Report(totalTokens: 500));

        var until = tally.ThrottledUntil(clock.GetUtcNow());

        Assert.Equal(T0 + TimeSpan.FromMinutes(60), until);
        Assert.Equal(0, tally.WindowTotal(until!.Value));
    }

    [Fact]
    public void An_entry_exactly_sixty_minutes_old_does_not_count()
    {
        var (_, tally) = Hourly(100);
        tally.Record(Report(totalTokens: 80));

        Assert.Equal(80, tally.WindowTotal(T0 + TimeSpan.FromMinutes(59.99)));
        Assert.Equal(0, tally.WindowTotal(T0 + TimeSpan.FromMinutes(60)));
    }

    [Fact]
    public void A_usage_limited_reports_tokens_count_and_one_with_no_count_adds_no_entry()
    {
        var (clock, tally) = Hourly(100);
        tally.Record(Report(totalTokens: 70, usageLimitResetAt: T0 + TimeSpan.FromHours(3)));
        tally.Record(Report(totalTokens: null));

        Assert.Equal(70, tally.WindowTotal(clock.GetUtcNow()));
        Assert.Single(tally.ToState().Window);
    }

    [Fact]
    public void Throttled_until_is_pure()
    {
        var (clock, tally) = Hourly(10);
        tally.Record(Report(totalTokens: 50));
        var before = (tally.Runs, tally.Fails, tally.Tokens, tally.Unreported, tally.ToState().Window.Count);

        _ = tally.ThrottledUntil(clock.GetUtcNow());

        Assert.Equal(before, (tally.Runs, tally.Fails, tally.Tokens, tally.Unreported, tally.ToState().Window.Count));
    }

    [Fact]
    public void The_window_is_kept_without_a_cap_and_the_peak_is_the_largest_total_at_any_record()
    {
        var (clock, tally) = Hourly(null);
        tally.Record(Report(totalTokens: 400));
        clock.Advance(TimeSpan.FromMinutes(30));
        tally.Record(Report(totalTokens: 300));
        Assert.Equal(700, tally.PeakHour);

        // The first leaves the window; the peak does not fall.
        clock.Advance(TimeSpan.FromMinutes(40));
        tally.Record(Report(totalTokens: 50));
        Assert.Equal(350, tally.WindowTotal(clock.GetUtcNow()));
        Assert.Equal(700, tally.PeakHour);
    }

    [Fact]
    public void The_tally_prints_the_peak_hour_and_says_nothing_when_no_tokens_were_reported()
    {
        var say = new Transcript();
        var (_, tally) = Hourly(null);
        tally.Record(Report(totalTokens: 1_200_000));
        tally.Print(say);
        Assert.Contains("hatch: peak hour 1.2M tokens", say.Said);

        var quiet = new Transcript();
        var (_, none) = Hourly(null);
        none.Record(Report(totalTokens: null));
        none.Print(quiet);
        Assert.DoesNotContain(quiet.Said, l => l.Contains("peak hour", StringComparison.Ordinal));
    }

    // ---- HA-2289: two unstarted runs in a row pause the runner ----

    private static (FakeTimeProvider Clock, Tally Tally) Down()
    {
        var clock = new FakeTimeProvider(T0);
        return (clock, new Tally(clock));
    }

    [Fact]
    public void Two_unstarted_runs_in_a_row_pause_the_runner_five_minutes_out_with_what_the_cli_said()
    {
        var (clock, tally) = Down();

        tally.Record(Report(unstarted: true, keptLast: "boom"));
        Assert.Null(tally.AgentDownUntil);

        tally.Record(Report(unstarted: true, keptLast: "boom"));

        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(5), tally.AgentDownUntil);
        Assert.Equal(Tally.NotStarting, tally.AgentDownKind);
        Assert.Equal("boom", tally.AgentDownLine);
        Assert.Equal(2, tally.UnstartedStreak);
        Assert.Equal(2, tally.UnstartedRuns);
    }

    [Fact]
    public void A_started_run_between_two_unstarted_ones_leaves_no_pause()
    {
        var (_, tally) = Down();

        tally.Record(Report(unstarted: true));
        tally.Record(Report());
        tally.Record(Report(unstarted: true));

        Assert.Null(tally.AgentDownUntil);
        Assert.Equal(1, tally.UnstartedStreak);
        Assert.Equal(2, tally.UnstartedRuns);
    }

    [Fact]
    public void A_failed_run_that_started_ends_the_streak_and_still_counts_toward_three_failures()
    {
        var (_, tally) = Down();

        tally.Record(Report(unstarted: true));
        tally.Record(Report(exit: 1, moved: false));
        tally.Record(Report(unstarted: true));

        Assert.Null(tally.AgentDownUntil);
        Assert.Equal(1, tally.Fails);
    }

    [Fact]
    public void A_report_that_never_spawned_changes_neither_the_streak_nor_the_pause()
    {
        var (_, tally) = Down();

        tally.Record(Report(unstarted: true));
        tally.Record(Report(spawned: false));
        tally.Record(Report(unstarted: true));

        Assert.NotNull(tally.AgentDownUntil);
        Assert.Equal(2, tally.UnstartedStreak);
    }

    [Fact]
    public void Failed_checks_lengthen_the_wait_to_fifteen_then_sixty_and_it_stays_there()
    {
        var (clock, tally) = Down();
        tally.Record(Report(unstarted: true));
        tally.Record(Report(unstarted: true));

        var waits = new List<TimeSpan>();
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(5));
            tally.AgentStillDown(clock.GetUtcNow(), "still down");
            waits.Add(tally.AgentDownUntil!.Value - clock.GetUtcNow());
        }

        Assert.Equal([TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(60)], waits);
        Assert.Equal("still down", tally.AgentDownLine);
    }

    [Fact]
    public void A_passing_check_clears_the_pause_but_the_next_unstarted_run_takes_the_next_rung()
    {
        var (clock, tally) = Down();
        tally.Record(Report(unstarted: true));
        tally.Record(Report(unstarted: true));

        clock.Advance(TimeSpan.FromMinutes(5));
        tally.AgentUp(clock.GetUtcNow());

        Assert.Null(tally.AgentDownUntil);
        Assert.Null(tally.AgentDownKind);
        Assert.Null(tally.AgentDownLine);

        // The agent passed the check and then failed a real run: not back to five.
        tally.Record(Report(unstarted: true));
        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(15), tally.AgentDownUntil);
    }

    [Fact]
    public void A_run_that_started_after_a_pause_returns_the_ladder_to_its_first_rung()
    {
        var (clock, tally) = Down();
        tally.Record(Report(unstarted: true));
        tally.Record(Report(unstarted: true));
        clock.Advance(TimeSpan.FromMinutes(5));
        tally.AgentUp(clock.GetUtcNow());

        tally.Record(Report());
        tally.Record(Report(unstarted: true));
        tally.Record(Report(unstarted: true));

        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(5), tally.AgentDownUntil);
    }


    // ---- HA-2427: a failed pull is not tried again for an hour ----

    [Fact]
    public void A_failed_pull_is_blocked_for_an_hour_then_free_and_a_success_forgets_it()
    {
        var (clock, tally) = Down();

        tally.PullFailed("a:1b", "no such model", clock.GetUtcNow());

        Assert.True(tally.PullBlocked("a:1b", clock.GetUtcNow()));
        Assert.False(tally.PullBlocked("b:1b", clock.GetUtcNow()));
        Assert.Contains("pulling a:1b failed: no such model - trying again after ", tally.PullNote(clock.GetUtcNow()), StringComparison.Ordinal);

        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.True(tally.PullBlocked("a:1b", clock.GetUtcNow()));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.False(tally.PullBlocked("a:1b", clock.GetUtcNow()));
        Assert.Equal("", tally.PullNote(clock.GetUtcNow()));

        tally.PullFailed("a:1b", "again", clock.GetUtcNow());
        tally.PullDone("a:1b");
        Assert.False(tally.PullBlocked("a:1b", clock.GetUtcNow()));
    }

    [Fact]
    public void A_failed_pull_survives_a_restart()
    {
        var (clock, tally) = Down();
        tally.PullFailed("a:1b", "no such model", clock.GetUtcNow());

        var carried = new Tally(clock, tally.ToState());

        Assert.True(carried.PullBlocked("a:1b", clock.GetUtcNow()));
        Assert.Equal(tally.PullNote(clock.GetUtcNow()), carried.PullNote(clock.GetUtcNow()));
    }
    [Fact]
    public void A_pause_survives_a_restart_to_the_same_instant_on_the_same_rung()
    {
        var (clock, tally) = Down();
        tally.Record(Report(unstarted: true, keptLast: "boom"));
        tally.Record(Report(unstarted: true, keptLast: "boom"));
        clock.Advance(TimeSpan.FromMinutes(5));
        tally.AgentStillDown(clock.GetUtcNow(), "still down");
        var until = tally.AgentDownUntil;

        var carried = new Tally(clock, tally.ToState());

        Assert.Equal(until, carried.AgentDownUntil);
        Assert.Equal(Tally.NotStarting, carried.AgentDownKind);
        Assert.Equal("still down", carried.AgentDownLine);
        Assert.Equal(tally.AgentDownStep, carried.AgentDownStep);
        Assert.Equal(2, carried.UnstartedStreak);
        Assert.Equal(2, carried.UnstartedRuns);
        Assert.Equal(tally.AgentDownSince, carried.AgentDownSince);

        // And the rung is the same one: the next failed check is sixty.
        carried.AgentStillDown(clock.GetUtcNow(), "again");
        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(60), carried.AgentDownUntil);
    }

    [Fact]
    public void The_tally_says_how_many_runs_never_started_and_how_long_the_runner_was_paused_for_it()
    {
        var (clock, tally) = Down();
        tally.Record(Report(unstarted: true));
        tally.Record(Report(unstarted: true));
        clock.Advance(TimeSpan.FromMinutes(5));
        tally.AgentUp(clock.GetUtcNow());

        var closed = new Transcript();
        tally.Print(closed);
        Assert.Contains("hatch: 2 run(s) never started their agent; paused 5m00s for it", closed.Said);

        // A pause still open when the night ends counts too.
        tally.Record(Report(unstarted: true));
        clock.Advance(TimeSpan.FromMinutes(10));
        var open = new Transcript();
        tally.Print(open);
        Assert.Contains("hatch: 3 run(s) never started their agent; paused 15m00s for it", open.Said);

        var none = new Transcript();
        Down().Tally.Print(none);
        Assert.DoesNotContain(none.Said, l => l.Contains("never started their agent", StringComparison.Ordinal));
    }

    [Fact]
    public void A_check_joins_the_spend_and_is_not_a_run()
    {
        var (_, tally) = Down();

        tally.SpendOnCheck(new AgentCheck.Verdict(true, "", 0.02m, 500));

        Assert.Equal(0, tally.Runs);
        Assert.Equal(0.02m, tally.Spent);
        Assert.Equal(500, tally.Tokens);
    }

    // ---- HA-2290: a signed-out agent pauses the runner at once ----

    [Fact]
    public void One_signed_out_run_pauses_the_runner_five_minutes_out_with_the_sentence_and_no_unstarted_streak()
    {
        var (clock, tally) = Down();

        tally.Record(Report(authFailed: true, authFailedLine: "OAuth session expired and could not be refreshed"));

        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(5), tally.AgentDownUntil);
        Assert.Equal(Tally.SignedOut, tally.AgentDownKind);
        Assert.Equal("OAuth session expired and could not be refreshed", tally.AgentDownLine);
        Assert.Equal(0, tally.UnstartedStreak);
        Assert.Equal(0, tally.UnstartedRuns);
    }

    [Fact]
    public void A_signed_out_run_does_not_change_the_failure_streak()
    {
        var (_, tally) = Down();

        tally.Record(Report(authFailed: true));

        Assert.Equal(0, tally.Fails);
    }

    [Fact]
    public void A_later_started_run_clears_a_signed_out_pause()
    {
        var (clock, tally) = Down();
        tally.Record(Report(authFailed: true));
        clock.Advance(TimeSpan.FromMinutes(1));

        tally.Record(Report());

        Assert.Null(tally.AgentDownUntil);
        Assert.Null(tally.AgentDownKind);
        Assert.Null(tally.AgentDownLine);
    }

    [Fact]
    public void A_signed_out_pause_is_listed_apart_from_unstarted_and_survives_a_restart_with_its_kind()
    {
        var (_, tally) = Down();

        tally.Record(Report(authFailed: true, authFailedLine: "Not logged in"));

        Assert.Contains(tally.ToState().Interrupted, l => l.Contains("signed-out  AER-1", StringComparison.Ordinal));

        var carried = new Tally(TimeProvider.System, tally.ToState());
        Assert.Equal(Tally.SignedOut, carried.AgentDownKind);
        Assert.Equal("Not logged in", carried.AgentDownLine);
    }

    [Fact]
    public void A_failed_health_check_recognised_as_signed_out_lengthens_the_wait_to_fifteen_and_keeps_the_kind()
    {
        var (clock, tally) = Down();
        tally.Record(Report(authFailed: true));

        clock.Advance(TimeSpan.FromMinutes(5));
        tally.AgentStillDown(clock.GetUtcNow(), "still signed out", Tally.SignedOut);

        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(15), tally.AgentDownUntil);
        Assert.Equal(Tally.SignedOut, tally.AgentDownKind);
        Assert.Equal("still signed out", tally.AgentDownLine);
    }

    [Fact]
    public void A_ticket_refused_for_signing_is_listed_and_counts_as_no_run_and_no_failure()
    {
        var tally = new Tally(TimeProvider.System);
        var refused = new IncrementReport
        {
            Key = "AER-1", From = "In Review", To = "In Review", Ended = "In Review", CannotSign = true, Stalled = true,
            ReleaseOutcome = ClaimOutcomes.Dropped,
        };

        // Many more than the three that end a night.
        for (var n = 0; n < 5; n++) tally.Refused(refused);

        Assert.Equal(0, tally.Runs);
        Assert.Equal(0, tally.Fails);
        Assert.Equal(0m, tally.Spent);
        Assert.False(tally.ShouldStop());
        Assert.Contains("this runner cannot sign commits", refused.Outcome, StringComparison.Ordinal);
    }
}
