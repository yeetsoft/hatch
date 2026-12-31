using System.Diagnostics;
using System.Net;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Criteria 1 and 2, against the real host rather than against
/// <see cref="DatabaseConnections"/> alone: a request that cannot get a
/// pooled connection within the wait is answered 503, and Postgres never
/// shows more connections than the cap under that application name.
///
/// <para>Boots the real host, the same way <see cref="MinimalStartupTests"/>
/// does.</para>
/// </summary>
public class PoolExhaustionTests
{
    private const int PoolSize = 3;

    [SkippableFact(Timeout = 60_000)]
    public async Task A_full_pool_answers_503_within_the_wait_and_postgres_shows_no_more_than_the_cap()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var applicationName = $"ha-2802-{Guid.NewGuid():N}";
        var (hatchBase, quartz) = await MinimalDatabases.CreateMigratedAsync();
        var hatch = new NpgsqlConnectionStringBuilder(hatchBase) { ApplicationName = applicationName }.ConnectionString;

        var logs = new CapturedLogs();
        // Without the chat listener: it holds one pooled connection for as long as
        // it runs, so with a pool of three the test could only ever hold two. At
        // the default pool size one held slot is not a thing a request notices.
        var factory = new MinimalFactory(hatch, quartz, logs, settings: new Dictionary<string, string>
        {
            ["Database:HatchPoolSize"] = PoolSize.ToString(),
            ["Database:PoolWaitSeconds"] = "1",
        }, services: services =>
        {
            foreach (var listener in services
                .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(ChatListenService)).ToList())
                services.Remove(listener);
        });

        var held = new List<AppDbContext>();
        try
        {
            using var client = await Task.Run(() => factory.CreateClient());

            // Criterion 1, read off the built host rather than off configuration alone.
            var connections = factory.Services.GetRequiredService<DatabaseConnections>();
            Assert.Equal(PoolSize, new NpgsqlConnectionStringBuilder(connections.Hatch!).MaxPoolSize);

            // The host's own jobs use this pool too - ReflectionCadence, Backup,
            // Goose and ChatSend all fire within moments of startup
            // (MinimalStartupTests' own remarks) - so a connection this grabs can
            // transiently fail against a job rather than against the cap. It
            // keeps trying until it holds every one of the pool's own slots
            // itself, which is the only state a further attempt is guaranteed to
            // find the pool full.
            var factoryDb = factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (held.Count < PoolSize && DateTimeOffset.UtcNow < deadline)
            {
                var db = factoryDb.CreateDbContext();
                try
                {
                    await db.Database.OpenConnectionAsync();
                    held.Add(db);
                }
                // EF wraps the pool's own exception in its own InvalidOperationException
                // before it reaches here - the same chain PoolExhaustedMiddleware walks.
                catch (Exception e) when (PoolExhaustedMiddleware.IsPoolExhausted(e))
                {
                    db.Dispose();
                    await Task.Delay(50);
                }
            }
            Assert.Equal(PoolSize, held.Count);

            // Every slot is this test's own now, so the next attempt - anywhere,
            // including through the controller below - has nowhere to go.
            var extra = factoryDb.CreateDbContext();
            try
            {
                await Assert.ThrowsAnyAsync<Exception>(() => extra.Database.OpenConnectionAsync());
            }
            finally
            {
                extra.Dispose();
            }

            var response = await client.GetAsync("/api/issues");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

            // HA-3216: the 503 is counted, and the pressure read shows the pool in
            // use at its size. Read off the services rather than over the route:
            // the wall's key lookup would find the pool full too.
            Assert.Equal(1, factory.Services.GetRequiredService<PoolExhaustedCount>().Value);
            var pool = factory.Services.GetRequiredService<ProcessPressure>().Read().Hatch!;
            Assert.Equal(PoolSize, pool.Size);
            Assert.Equal(PoolSize, pool.InUse);

            Assert.True(
                await ActiveCountAsync(hatchBase, applicationName) <= PoolSize,
                "pg_stat_activity shows more connections than the cap while the pool is held");
        }
        finally
        {
            foreach (var db in held) await db.DisposeAsync();
            // After the held slots are given back, so the jobs' firings are not waiting on them.
            await FirstFirings.SettleAsync(factory.Services);
            await factory.DisposeAsync();

            Assert.True(
                await ActiveCountAsync(hatchBase, applicationName) <= PoolSize,
                "pg_stat_activity shows more connections than the cap once the pool is released");

            await MinimalDatabases.DropAsync(hatchBase, quartz);
        }
    }

    /// <summary>
    /// HA-3792: a request that has to wait for a pooled connection reads the
    /// wait in <c>connectionWaitMs</c>. The pool is held full, the request is
    /// sent and left waiting, and the slots are given back after a second - well
    /// inside the wait, so the request is answered and not refused.
    /// </summary>
    [SkippableFact(Timeout = 60_000)]
    public async Task A_request_that_waits_for_a_connection_reads_the_wait_in_the_request_table()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();

        // Without the chat listener, as above: it holds a slot of its own.
        var factory = new MinimalFactory(hatch, quartz, new CapturedLogs(), settings: new Dictionary<string, string>
        {
            ["Database:HatchPoolSize"] = PoolSize.ToString(),
            ["Database:PoolWaitSeconds"] = "5",
        }, services: services =>
        {
            foreach (var listener in services
                .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(ChatListenService)).ToList())
                services.Remove(listener);
        });

        var held = new List<AppDbContext>();
        AppDbContext? standIn = null;
        Task? standInOpen = null;
        try
        {
            using var client = await Task.Run(() => factory.CreateClient());

            // The host's own jobs use this pool too, so keep trying until every slot is held.
            var factoryDb = factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (held.Count < PoolSize && DateTimeOffset.UtcNow < deadline)
            {
                var db = factoryDb.CreateDbContext();
                try
                {
                    await db.Database.OpenConnectionAsync();
                    held.Add(db);
                }
                catch (Exception e) when (PoolExhaustedMiddleware.IsPoolExhausted(e))
                {
                    db.Dispose();
                    await Task.Delay(50);
                }
            }
            Assert.Equal(PoolSize, held.Count);

            // A caller ahead of the request, as a job's open would be: outside any
            // tally, and waiting for the same slots. Started and not awaited; when
            // the held contexts are given back it takes one of them.
            var timer = factory.Services.GetRequiredService<ConnectionTimer>();
            standIn = factoryDb.CreateDbContext();
            standInOpen = standIn.Database.OpenConnectionAsync();
            await PollAsync(() => timer.Waiting >= 1, "the stand-in counted as waiting for a connection");

            var waiting = client.GetAsync("/api/issues");

            // The request's own open, counted under its route. The count of every
            // caller would be satisfied by the stand-in, before the request waits.
            await PollAsync(() => timer.WaitingFor("api/issues") >= 1, "the request counted as waiting for a connection");
            var watch = Stopwatch.StartNew();

            // The pressure line and the diagnostics answer carry the count of callers held.
            var pressure = factory.Services.GetRequiredService<ProcessPressure>();
            Assert.True(pressure.Read().Hatch!.Waiting >= 2, "the pressure read did not count both callers");

            await Task.Delay(1000);
            watch.Stop();
            foreach (var db in held) await db.DisposeAsync();
            held.Clear();

            // The stand-in is first in line, so it takes a slot as they come back.
            // It lets go at once: with a pool of three, a slot it kept would be one
            // the request and the host's jobs fight over for the rest of the wait.
            await standInOpen;
            await standIn.DisposeAsync();
            standIn = null;

            using var response = await waiting;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await PollAsync(() => pressure.Read().Hatch!.Waiting == 0, "the waiting count back at 0");

            // Read off the services rather than over the route: while the pool
            // was full, the wall's key lookup would have found it full too.
            var row = Assert.Single(
                factory.Services.GetRequiredService<RequestTable>().Snapshot(), r => r.Route == "api/issues" && r.Method == "GET");
            // The request was waiting before the watch started and until after it
            // stopped, so its wait is at least what the watch read, on any machine.
            // Floored to two places: the table rounds, and never below this.
            var heldMs = Math.Floor(watch.Elapsed.TotalMilliseconds * 100) / 100;
            Assert.True(row.ConnectionWaitMs >= heldMs, $"connectionWaitMs was {row.ConnectionWaitMs}, under the {heldMs} ms the request was seen waiting");
            Assert.True(row.DbMs <= row.TotalMs, $"dbMs {row.DbMs} was over totalMs {row.TotalMs}");
        }
        finally
        {
            foreach (var db in held) await db.DisposeAsync();
            if (standInOpen is not null)
            {
                try { await standInOpen; }
                catch (Exception) { /* the case's own assertions have the say */ }
            }
            if (standIn is not null) await standIn.DisposeAsync();
            await FirstFirings.SettleAsync(factory.Services);
            await factory.DisposeAsync();
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    /// <summary>Waits up to five seconds for <paramref name="condition"/>, and fails with what it was waiting for.</summary>
    private static async Task PollAsync(Func<bool> condition, string what)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, $"never saw {what}");
            await Task.Delay(25);
        }
    }

    private static async Task<long> ActiveCountAsync(string connectionString, string applicationName)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE application_name = @a AND pid <> pg_backend_pid()", connection);
        command.Parameters.AddWithValue("a", applicationName);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
