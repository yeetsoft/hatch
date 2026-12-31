using System.Net;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Two apps in one process, as the tests boot them: a caller held for a
/// connection in one is not counted by the other. Over the real hosts, so it is
/// the registrations that are checked and not the timer alone.
/// </summary>
public class PoolExhaustionTwoAppsTests
{
    private const int PoolSize = 3;

    [SkippableFact(Timeout = 120_000)]
    public async Task A_caller_waiting_in_one_app_is_not_counted_by_another()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        // A's wait is long, so its request is still waiting while B is read.
        await using var a = await App.StartAsync(poolWaitSeconds: 30);
        await using var b = await App.StartAsync(poolWaitSeconds: 5);

        var held = new List<AppDbContext>();
        try
        {
            using var client = await Task.Run(() => a.Factory.CreateClient());
            using var other = await Task.Run(() => b.Factory.CreateClient());

            // A startup job can hold one slot while it waits for a second. With A's long
            // wait, one that did so against the slots held here would outlast the loop
            // below, so A's first firings are over, and no more begin, before any is held.
            await FirstFirings.SettleAsync(a.Factory.Services.GetRequiredService<IScheduler>());

            // The host's background services use this pool too, so keep trying until every slot is held.
            var factoryDb = a.Factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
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

            var waiting = client.GetAsync("/api/issues");

            var pressureA = a.Factory.Services.GetRequiredService<ProcessPressure>();
            var pressureB = b.Factory.Services.GetRequiredService<ProcessPressure>();
            await PollAsync(() => pressureA.Read().Hatch!.Waiting >= 1, "a caller counted as waiting in the first app");

            // Polled, since the second app's own jobs may be inside an open for an instant.
            await PollAsync(() => pressureB.Read().Hatch!.Waiting == 0, "the second app's waiting count at 0");
            Assert.True(pressureA.Read().Hatch!.Waiting >= 1, "the first app stopped counting its caller");

            foreach (var db in held) await db.DisposeAsync();
            held.Clear();

            using var response = await waiting;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            // Before the apps are disposed, so their jobs' firings are not waiting on the slots.
            foreach (var db in held) await db.DisposeAsync();
        }
    }

    /// <summary>One host on databases of its own, settled, disposed and dropped together.</summary>
    private sealed class App(MinimalFactory factory, string hatch, string quartz) : IAsyncDisposable
    {
        public MinimalFactory Factory => factory;

        public static async Task<App> StartAsync(int poolWaitSeconds)
        {
            var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();

            // Without the chat listener: it holds a slot of its own for as long as it runs.
            return new App(new MinimalFactory(hatch, quartz, new CapturedLogs(), settings: new Dictionary<string, string>
            {
                ["Database:HatchPoolSize"] = PoolSize.ToString(),
                ["Database:PoolWaitSeconds"] = poolWaitSeconds.ToString(),
            }, services: services =>
            {
                foreach (var listener in services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(ChatListenService)).ToList())
                    services.Remove(listener);
            }), hatch, quartz);
        }

        public async ValueTask DisposeAsync()
        {
            await FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>());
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
}
