using Quartz;

namespace Hatch.Api.Tests;

/// <summary>
/// Waits out the first firings of the four jobs a host starts with, so a test
/// that boots the real host can stop it with nothing in flight.
/// </summary>
internal static class FirstFirings
{
    /// <summary>
    /// Everything ReflectionCadence, Feed, Climbs, Screening, Shaping, Backup, Goose, ChatSend, ChatReport, ChatReadiness, ServingBuildsPrune,
    /// ChatFiledReplySync and
    /// ChatConversationRelay, QuestionSettle, AwayQuestion and AwayReturn are registered under - the jobs, and so the triggers, this group is left holding.
    /// </summary>
    internal const string JobGroup = "Hatch.Api";

    /// <summary>
    /// ReflectionCadence's, Feed's, Climbs', Screening's, Shaping's, Backup's, the goose's, ChatSend's, ChatReport's, ChatReadiness's, ServingBuildsPrune's,
    /// ChatFiledReplySync's and
    /// ChatConversationRelay's, QuestionSettle's, AwayQuestion's and AwayReturn's triggers start now, so their first firings land inside the few hundred milliseconds
    /// between /health/ready answering and this host being disposed. Disposed
    /// mid-firing, Quartz fails to build the job from a service provider that
    /// is already gone and says so at Error - the test's own teardown, not a
    /// fault in startup. So the host is not stopped until all these firings
    /// have run their course; the next is five seconds away for ChatSend, two for ChatConversationRelay, thirty
    /// for ChatFiledReplySync, and a minute, fifteen minutes and a day away for the rest. Backup
    /// with no path set is a no-op, but it is still a firing to be caught
    /// mid-construction. Bounded at ten seconds and then let go, so a firing that
    /// never comes is not this case's failure to report. The bound reaches the
    /// scheduler's own calls as a token: <c>GetTrigger</c> and
    /// <c>GetCurrentlyExecutingJobs</c> read the Quartz store in Postgres, and a
    /// query that sticks must not outlast it.
    ///
    /// <para>"Fired" and "executing" are not the same instant: Quartz records
    /// the previous fire time first, then builds the job, and only lists it
    /// among the currently executing jobs once it is running. A single sample
    /// of "fired and nothing executing" can land in that gap - and did, in CI,
    /// with the host disposed underneath the job's construction. So it takes
    /// several samples in a row, spanning far longer than the gap, before the
    /// firing counts as over.</para>
    ///
    /// <para>Once the first firings are over the scheduler is put on standby, so
    /// no trigger can begin a further firing while the host stops: ChatSend
    /// repeats every five seconds, and a firing begun as the logger factory is
    /// disposed is the error this prevents. A firing already begun is still
    /// waited for by the idle samples below, which is why standby comes first.</para>
    /// </summary>
    internal static Task SettleAsync(IScheduler scheduler) => SettleAsync(scheduler, TimeSpan.FromSeconds(10));

    /// <param name="scheduler">The scheduler whose jobs' first firings are waited out.</param>
    /// <param name="cap">How long to wait before letting go: ten seconds for every caller but the test of the cap itself.</param>
    internal static async Task SettleAsync(IScheduler scheduler, TimeSpan cap)
    {
        const int IdleSamples = 10;

        var triggers = new[]
        {
            new TriggerKey("ReflectionCadence_Trigger", JobGroup),
            new TriggerKey("Feed_Trigger", JobGroup),
            new TriggerKey("Climbs_Trigger", JobGroup),
            new TriggerKey("Screening_Trigger", JobGroup),
            new TriggerKey("Shaping_Trigger", JobGroup),
            new TriggerKey("Backup_Trigger", JobGroup),
            new TriggerKey("Goose_Trigger", JobGroup),
            new TriggerKey("Part_Trigger", JobGroup),
            new TriggerKey("ChatSend_Trigger", JobGroup),
            new TriggerKey("ChatReport_Trigger", JobGroup),
            new TriggerKey("ChatReadiness_Trigger", JobGroup),
            new TriggerKey("ServingBuildsPrune_Trigger", JobGroup),
            new TriggerKey("ChatFiledReplySync_Trigger", JobGroup),
            new TriggerKey("ChatConversationRelay_Trigger", JobGroup),
            new TriggerKey("QuestionSettle_Trigger", JobGroup),
            new TriggerKey("AwayQuestion_Trigger", JobGroup),
            new TriggerKey("AwayReturn_Trigger", JobGroup),
        };
        using var capped = new CancellationTokenSource(cap);
        var token = capped.Token;
        var idle = 0;
        var standby = false;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var fired = true;
                foreach (var trigger in triggers)
                {
                    fired &= (await scheduler.GetTrigger(trigger, token))?.GetPreviousFireTimeUtc() is not null;
                }

                // Standby once every first firing has begun, and then count idle
                // samples as before: a firing that began a moment before standby
                // is still caught by the executing-jobs check.
                if (fired && !standby)
                {
                    await scheduler.Standby(token);
                    standby = true;
                }

                idle = fired && (await scheduler.GetCurrentlyExecutingJobs(token)).Count == 0 ? idle + 1 : 0;
                if (idle >= IdleSamples) return;
                await Task.Delay(50, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The cap, reached inside a call to the store: let go, as a trigger that never fires is let go.
        }

        // Let go after the bound, but still stop new firings: a firing that never
        // came is not this case's failure to report, and one that does come late is
        // no reason for the host to stop under it. A short budget of its own - the
        // cap above is already spent, and a store that would not answer it in ten
        // seconds is not about to answer a second wait of the same length - and
        // letting go is still letting go if this one also runs out.
        if (!standby)
        {
            try
            {
                using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await scheduler.Standby(closing.Token);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}
