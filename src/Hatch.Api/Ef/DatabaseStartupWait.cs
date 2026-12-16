using System.Net.Sockets;
using Npgsql;
using Quartz;

namespace Hatch.Api.Ef;

/// <summary>
/// Waits for both databases to accept a connection before anything opens the
/// Quartz store (HA-3397). Docker brings a stopped stack back with no regard
/// for <c>depends_on</c>, so the API can reach Postgres while it is still
/// starting (<c>57P03</c>); Quartz then fails its schema validation with that
/// error buried inside, and one refusal ended the process.
///
/// <para>Only what passes on its own is retried, and only for a bounded time.
/// Anything else - a wrong password, a database that does not exist - is
/// thrown at once, and so is the last transient error once the bound is
/// reached: a process that gives up lets the container's restart policy act,
/// where one that waits forever does not.</para>
///
/// <para>Neither the connection strings nor anything built from them is
/// logged; a database is named <c>hatch</c> or <c>quartz</c>.</para>
/// </summary>
public static class DatabaseStartupWait
{
    public static readonly TimeSpan DefaultBound = TimeSpan.FromSeconds(120);

    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// True for the failures that pass on their own: Postgres saying it is
    /// starting up (<c>57P03</c>, which also covers crash recovery), and a
    /// connection that was refused, reset, timed out, or could not find the
    /// host yet. <see cref="PostgresException"/> is an
    /// <see cref="NpgsqlException"/>, so it is decided first and by its state
    /// alone: a wrong password (<c>28P01</c>) or a missing database
    /// (<c>3D000</c>) never passes.
    /// </summary>
    public static bool IsTransient(Exception exception)
    {
        if (exception is PostgresException pg)
            return pg.SqlState == PostgresErrorCodes.CannotConnectNow;

        if (exception is not NpgsqlException) return false;

        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
            if (inner is SocketException or IOException or TimeoutException)
                return true;

        return false;
    }

    /// <summary>
    /// True for a failure that means "the database is not usable": what the wait
    /// gives up with (<see cref="TimeoutException"/>, or the
    /// <see cref="NpgsqlException"/> of a failure that does not pass), and what
    /// Quartz throws when its store will not open or validate
    /// (<see cref="SchedulerException"/>). Startup exits the process only for
    /// these. Anything else - an options check that stops the host, say - is not
    /// a database problem and is left to propagate as it always did, so a host
    /// started inside a test fails that test and does not end the test process.
    /// </summary>
    public static bool IsDatabaseFailure(Exception exception) =>
        exception is TimeoutException or NpgsqlException or SchedulerException
        && exception.GetBaseException() is not Microsoft.Extensions.Options.OptionsValidationException;

    /// <summary>
    /// Opens each non-blank string in turn, retrying transient failures at one
    /// second doubling to five until <paramref name="bound"/> has passed since
    /// the call began. <paramref name="open"/> defaults to opening and
    /// disposing a pooled <see cref="NpgsqlConnection"/> on the string as
    /// given, so no second pool appears.
    /// </summary>
    public static async Task WaitAsync(
        DatabaseConnections connections,
        ILogger log,
        TimeSpan bound,
        CancellationToken ct,
        TimeProvider? time = null,
        Func<string, CancellationToken, Task>? open = null)
    {
        time ??= TimeProvider.System;
        open ??= OpenAsync;
        var started = time.GetTimestamp();

        foreach (var (name, connectionString) in new[] { ("hatch", connections.Hatch), ("quartz", connections.Quartz) })
        {
            if (string.IsNullOrWhiteSpace(connectionString)) continue;

            var delay = FirstDelay;
            var waiting = false;
            while (true)
            {
                try
                {
                    await open(connectionString, ct);
                    break;
                }
                catch (Exception e) when (IsTransient(e) && !ct.IsCancellationRequested)
                {
                    var elapsed = time.GetElapsedTime(started);
                    if (elapsed + delay > bound)
                        throw new TimeoutException(
                            $"The {name} database did not accept connections within {elapsed.TotalSeconds:0} seconds: {e.GetBaseException().Message}", e);

                    if (!waiting)
                    {
                        waiting = true;
                        log.LogInformation(
                            "Waiting for the {Database} database to accept connections (up to {Bound} seconds): {Reason}",
                            name, (int)bound.TotalSeconds, e.GetBaseException().Message);
                    }

                    await Task.Delay(delay, time, ct);
                    delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
                }
            }

            if (waiting)
                log.LogInformation(
                    "The {Database} database is accepting connections after {Seconds} seconds.",
                    name, (int)time.GetElapsedTime(started).TotalSeconds);
        }
    }

    private static async Task OpenAsync(string connectionString, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
    }
}
