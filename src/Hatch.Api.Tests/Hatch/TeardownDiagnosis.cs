using System.Text;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a stalled teardown leaves to be read: which side of the hosted
/// services the host's stop is on, the scheduler's own view of itself, and
/// what Postgres says each session on the Hatch and the Quartz databases is
/// doing. A row-lock wait on <c>qrtz_locks</c> or <c>qrtz_scheduler_state</c>
/// would show here as a Quartz session whose <c>wait_event_type</c> is
/// <c>Lock</c>, with the pid that blocks it; a release of the chat listener's
/// advisory lock that never came back, as a Hatch session still on
/// <c>pg_advisory_unlock</c>. Every read is bounded and the reads run side by
/// side, since the diagnosis as a whole has five seconds; nothing here throws,
/// since it is only ever the second thing wrong.
/// </summary>
internal static class TeardownDiagnosis
{
    private static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(3);

    public static async Task<string> DescribeAsync(IScheduler? scheduler, IHostApplicationLifetime? lifetime, string hatch, string quartz)
    {
        var schedulerLine = SchedulerAsync(scheduler);
        var hatchSessions = SessionsAsync("Hatch", hatch);
        var quartzSessions = SessionsAsync("Quartz", quartz);

        var text = new StringBuilder();
        text.AppendLine(Host(lifetime));
        text.AppendLine(await schedulerLine);
        text.AppendLine(await hatchSessions);
        text.Append(await quartzSessions);
        return text.ToString();
    }

    /// <summary>
    /// Which side of the hosted services the stop is on. <c>Host.StopAsync</c>
    /// signals <c>ApplicationStopped</c> once every hosted service's
    /// <c>StopAsync</c> has returned to it, so a stall with it unsignalled is
    /// inside one of them, and a stall with it signalled is in what comes
    /// after: the host lifetime's own stop, or the dispose.
    /// </summary>
    private static string Host(IHostApplicationLifetime? lifetime)
    {
        if (lifetime is null) return "Host: not reached (the host never started, so there is no lifetime to ask).";

        var stopping = lifetime.ApplicationStopping.IsCancellationRequested;
        var stopped = lifetime.ApplicationStopped.IsCancellationRequested;
        var reading = stopped ? "a Host.StopAsync has run its hosted services to the end"
            : stopping ? "no Host.StopAsync has got its hosted services to the end"
            : "the stop was never signalled";
        return $"Host: ApplicationStopping={stopping}, ApplicationStopped={stopped} - {reading}.";
    }

    private static async Task<string> SchedulerAsync(IScheduler? scheduler)
    {
        if (scheduler is null) return "Scheduler: not reached (the host never got as far as handing one out).";

        try
        {
            var state = $"Scheduler: IsStarted={scheduler.IsStarted}, IsShutdown={scheduler.IsShutdown}, InStandbyMode={scheduler.InStandbyMode}.";

            using var cts = new CancellationTokenSource(ReadBudget);
            var read = scheduler.GetCurrentlyExecutingJobs(cts.Token);
            if (await Task.WhenAny(read, Task.Delay(ReadBudget)) != read)
            {
                _ = read.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return $"{state} Executing jobs: not read - the call did not return in {ReadBudget.TotalSeconds:0}s.";
            }

            var jobs = (await read).Select(j => $"{j.JobDetail.Key} (running {(DateTimeOffset.UtcNow - j.FireTimeUtc).TotalSeconds:0.0}s)").ToList();
            return $"{state} Executing jobs: {(jobs.Count == 0 ? "none" : string.Join(", ", jobs))}.";
        }
        catch (Exception ex)
        {
            return $"Scheduler: not read - {ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>Every session on the database <paramref name="connectionString"/> names, as <c>pg_stat_activity</c> sees it, under <paramref name="database"/>'s name.</summary>
    private static async Task<string> SessionsAsync(string database, string connectionString)
    {
        try
        {
            // A connection of its own, outside the pool: the pool is the thing that may be stuck.
            var builder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Pooling = false,
                Timeout = (int)ReadBudget.TotalSeconds,
                CommandTimeout = (int)ReadBudget.TotalSeconds,
            };
            await using var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();

            await using var command = new NpgsqlCommand(
                """
                SELECT pid, state, wait_event_type, wait_event, pg_blocking_pids(pid), now() - query_start, left(query, 200)
                FROM pg_stat_activity
                WHERE datname = current_database() AND pid <> pg_backend_pid()
                ORDER BY query_start
                """, connection);
            await using var reader = await command.ExecuteReaderAsync();

            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                string Text(int i) => reader.IsDBNull(i) ? "-" : Convert.ToString(reader.GetValue(i)) ?? "-";
                var blockedBy = reader.IsDBNull(4) ? "" : string.Join(",", reader.GetFieldValue<int[]>(4));
                var age = reader.IsDBNull(5) ? "-" : $"{reader.GetTimeSpan(5).TotalSeconds:0.0}s";
                rows.Add($"  pid {Text(0)} state={Text(1)} wait={Text(2)}/{Text(3)} blockedBy=[{blockedBy}] age={age} query={Text(6).ReplaceLineEndings(" ")}");
            }

            return rows.Count == 0
                ? $"{database} database sessions: none."
                : $"{database} database sessions ({rows.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, rows)}";
        }
        catch (Exception ex)
        {
            return $"{database} database sessions: not read - {ex.GetType().Name}: {ex.Message}";
        }
    }
}
