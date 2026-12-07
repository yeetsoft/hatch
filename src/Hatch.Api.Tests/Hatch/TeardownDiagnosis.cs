using System.Text;
using Npgsql;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What a stalled teardown leaves to be read: the scheduler's own view of
/// itself and what Postgres says each of the Quartz database's sessions is
/// doing. A row-lock wait on <c>qrtz_locks</c> or <c>qrtz_scheduler_state</c>
/// would show here as a session whose <c>wait_event_type</c> is <c>Lock</c>,
/// with the pid that blocks it. Every read is bounded and nothing here
/// throws: it is only ever the second thing wrong.
/// </summary>
internal static class TeardownDiagnosis
{
    private static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(3);

    public static async Task<string> DescribeAsync(IScheduler? scheduler, string quartz)
    {
        var text = new StringBuilder();
        text.AppendLine(await SchedulerAsync(scheduler));
        text.Append(await SessionsAsync(quartz));
        return text.ToString();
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

    private static async Task<string> SessionsAsync(string quartz)
    {
        try
        {
            // A connection of its own, outside the pool: the pool is the thing that may be stuck.
            var builder = new NpgsqlConnectionStringBuilder(quartz)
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
                ? "Quartz database sessions: none."
                : $"Quartz database sessions ({rows.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, rows)}";
        }
        catch (Exception ex)
        {
            return $"Quartz database sessions: not read - {ex.GetType().Name}: {ex.Message}";
        }
    }
}
