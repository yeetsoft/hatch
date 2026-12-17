using System.Net;
using Hatch.Api.Common;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A copy of the API that is told to stop says so on /health/ready, keeps
/// answering /health/live, and finishes the requests it already holds
/// (HA-3512). The check alone first; then the same on a real listener, since
/// the in-memory test server does not drain.
/// </summary>
public class StopsCleanlyTests
{
    /// <summary>
    /// The case itself takes a few seconds; the rest is the scratch database
    /// template, built once per test process (tens of seconds on a slow
    /// machine, and shared with whichever class asks first). Under the two
    /// minutes of inactivity that aborts a run (<c>API_TEST_CLAMP</c>).
    /// </summary>
    private const int CaseBudgetSeconds = 90;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    [Fact]
    public async Task TheCheck_IsHealthyUntilStoppingBegins_ThenUnhealthy()
    {
        var lifetime = new FakeLifetime();
        var check = new ShuttingDownHealthCheck(lifetime);

        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);

        lifetime.StopApplication();

        var stopping = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, stopping.Status);
        Assert.Equal("Stopping", stopping.Description);
    }

    [Fact]
    public void TheShutdownTimeout_OutlastsTheLongestOrdinaryRequest()
    {
        Assert.True(ApiShutdown.Timeout > BackupController.RunCap);
        Assert.True(ApiShutdown.Timeout > TimeSpan.FromSeconds(ReportPrinter.DefaultPrintSeconds));
    }

    /// <summary>
    /// Three requests are held inside the host - one that would answer ready,
    /// one live, one a plain 200 - then the host is told to stop. The two
    /// probes, answered by the real routes after stopping began, say 503 and
    /// 200; the plain one completes with its own answer.
    /// </summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Stopping_AnswersReady503_Live200_AndFinishesARequestInFlight()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = 0;

        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);
        var factory = new MinimalFactory(hatch, quartz, logs, services: s =>
            s.AddSingleton<IStartupFilter>(new HoldFilter(gate.Task, () => Interlocked.Increment(ref held))));
        factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));

        try
        {
            await deadline.BoundAsync("starting the host", () => Task.Run(factory.StartServer));
            var address = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);

            // Before stopping, not after: the scheduler is gone once the host is.
            await deadline.BoundAsync("letting the jobs' first firings finish", () => FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>()));

            var ready = client.GetAsync("/hold/health/ready");
            var live = client.GetAsync("/hold/health/live");
            var work = client.GetAsync("/hold/done");

            await deadline.BoundAsync("holding three requests", async () =>
            {
                while (Volatile.Read(ref held) < 3) await Task.Delay(20);
            });

            var stopping = factory.Services.GetRequiredService<IHostApplicationLifetime>();
            stopping.StopApplication();
            await deadline.BoundAsync("stopping beginning", async () =>
            {
                while (!stopping.ApplicationStopping.IsCancellationRequested) await Task.Delay(20);
            });

            gate.SetResult();

            var answers = await deadline.BoundAsync("the held requests finishing", () => Task.WhenAll(ready, live, work));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, answers[0].StatusCode);
            Assert.Equal(HttpStatusCode.OK, answers[1].StatusCode);
            Assert.Equal(HttpStatusCode.OK, answers[2].StatusCode);
            Assert.Equal("finished", await answers[2].Content.ReadAsStringAsync());
        }
        finally
        {
            gate.TrySetResult();
            await deadline.BoundAsync("stopping the host", () => factory.DisposeAsync().AsTask());
            await deadline.BoundAsync("dropping the scratch databases", () => MinimalDatabases.DropAsync(hatch, quartz));
        }
    }

    /// <summary>
    /// Ahead of everything else in the pipeline: <c>/hold/{path}</c> waits for
    /// the gate, then carries on as a request for <c>/{path}</c> - so the real
    /// health routes answer it - and <c>/hold/done</c> answers for itself.
    /// </summary>
    private sealed class HoldFilter(Task gate, Func<int> held) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, carryOn) =>
            {
                if (!context.Request.Path.StartsWithSegments("/hold", out var rest))
                {
                    await carryOn();
                    return;
                }

                held();
                await gate;

                if (rest == "/done")
                {
                    await context.Response.WriteAsync("finished");
                    return;
                }

                context.Request.Path = rest;
                await carryOn();
            });
            next(app);
        };
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => stopping.Token;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => stopping.Cancel();
    }
}
