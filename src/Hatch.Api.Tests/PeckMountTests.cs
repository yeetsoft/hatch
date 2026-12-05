using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using System.Net;
using QuartzLogProvider = Quartz.Logging.LogProvider;

namespace Hatch.Api.Tests;

/// <summary>
/// HA-3013's two cases <see cref="RootMountTests"/> cannot make: a Hatch built
/// without Peck answers 404 under <c>/peck/</c> rather than the board, and with
/// the wall up Peck's page is a person's - a signed-out browser is sent to sign
/// in and back, and a key gets a 404.
///
/// <para>HA-3104's too: what Peck's service worker leans on - how its script is
/// served, and which refusals say they are Hatch's own.</para>
///
/// <para>No npm build needed: each case writes placeholder bundles into a web
/// root of its own.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckMountTests
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string BoardIndex = "the board's index.html";
    private const string PeckIndex = "Peck's index.html";
    private const string PeckWorker = "// Peck's worker";

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ABuildWithoutPeckAnswers404UnderPeck_AndStillServesTheBoard()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var webRoot = WriteWebRoot(withPeck: false);
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);

        // Quartz keeps its logging provider in a static bound to whichever host
        // built a scheduler first; see MinimalStartupTests.
        QuartzLogProvider.SetCurrentLogProvider(null);
        var factory = new MinimalFactory(hatch, quartz, logs, webRoot);
        try
        {
            using var client = await deadline.BoundAsync("starting the host", () => Task.Run(() => factory.CreateClient()));

            foreach (var path in new[] { "/peck/", "/peck", "/peck/lists/FERN", "/peck/assets/x.js", "/apps/peck/lists/FERN" })
            {
                using var response = await deadline.BoundAsync($"reading {path}", () => client.GetAsync(path));
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path} answered {(int)response.StatusCode}");
                // The same answer a Hatch with Peck turned off gives - see PeckSwitchTests.
                Assert.True(response.Headers.CacheControl?.NoStore == true, $"{path} is not no-store");
                Assert.Equal("", await response.Content.ReadAsStringAsync());
            }

            using var board = await deadline.BoundAsync("reading /", () => client.GetAsync("/"));
            Assert.Equal(HttpStatusCode.OK, board.StatusCode);
            Assert.Equal(BoardIndex, await board.Content.ReadAsStringAsync());

            // These reads are over in less time than the jobs' first firings take, and a host
            // stopped mid-firing fails its own teardown.
            await deadline.BoundAsync("letting the jobs' first firings finish", () => FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>()));
        }
        finally
        {
            await factory.DisposeAsync();
            QuartzLogProvider.SetCurrentLogProvider(null);
            await MinimalDatabases.DropAsync(hatch, quartz);
            Delete(webRoot);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithTheWallUp_PeckIsAPersons()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var webRoot = WriteWebRoot(withPeck: true);
        try
        {
            await using var host = await WalledHost.StartAsync(deadline, logs, webRoot);

            var nobody = await host.AsNobodyAsync();
            using var navigation = new HttpRequestMessage(HttpMethod.Get, "/peck/lists/FERN");
            navigation.Headers.Add("Sec-Fetch-Mode", "navigate");
            using var refused = await deadline.BoundAsync("navigating signed out", () => nobody.SendAsync(navigation));
            Assert.Equal(HttpStatusCode.Found, refused.StatusCode);
            Assert.Equal("/auth/?r=%2Fpeck%2Flists%2FFERN", refused.Headers.Location?.OriginalString);

            var user = await host.AsPersonAsync(host.All);
            using var page = await deadline.BoundAsync("reading Peck as a User", () => user.GetAsync("/peck/lists/FERN"));
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal(PeckIndex, await page.Content.ReadAsStringAsync());

            var key = await host.AsKeyAsync(await host.MintKeyAsync("peck-mount", host.Some));
            using var asKey = await deadline.BoundAsync("reading Peck with a key", () => key.GetAsync("/peck/"));
            Assert.Equal(HttpStatusCode.NotFound, asKey.StatusCode);
            Assert.True(asKey.Headers.Contains(HatchRevisionMiddleware.HeaderName), "the key's 404 does not say it is Hatch's");

            // The browser has to see a new worker as soon as there is one, and the
            // worker's reach is the directory it is served from and nothing wider.
            using var worker = await deadline.BoundAsync("reading Peck's worker", () => user.GetAsync("/peck/sw.js"));
            Assert.Equal(HttpStatusCode.OK, worker.StatusCode);
            Assert.Equal(PeckWorker, await worker.Content.ReadAsStringAsync());
            Assert.True(worker.Headers.CacheControl?.NoCache == true, "the worker is not no-cache");
            Assert.False(worker.Headers.Contains("Service-Worker-Allowed"));
            Assert.Contains("javascript", worker.Content.Headers.ContentType?.MediaType);

            // Somebody no longer let in is redirected when they load a page and told
            // it is not there on any other read, which is what the worker asks.
            var pending = await host.AsPersonAsync(await host.AddPersonAsync("peck pending", PersonRole.Pending));
            using var read = await deadline.BoundAsync("reading Peck as a Pending person", () => pending.GetAsync("/peck/index.html"));
            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            Assert.True(read.Headers.Contains(HatchRevisionMiddleware.HeaderName), "the Pending person's 404 does not say it is Hatch's");

            // The client says cors on every request; this one is a page load instead.
            pending.DefaultRequestHeaders.Remove("Sec-Fetch-Mode");
            using var loading = new HttpRequestMessage(HttpMethod.Get, "/peck/lists/FERN");
            loading.Headers.Add("Sec-Fetch-Mode", "navigate");
            using var sentAway = await deadline.BoundAsync("loading Peck as a Pending person", () => pending.SendAsync(loading));
            Assert.Equal(HttpStatusCode.Found, sentAway.StatusCode);
            Assert.Equal("/auth/", sentAway.Headers.Location?.OriginalString);
        }
        finally
        {
            Delete(webRoot);
        }
    }

    /// <summary>A web root of this case's own, holding the board and, when asked, Peck.</summary>
    private static string WriteWebRoot(bool withPeck)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hatch-peck-mount-{Guid.NewGuid():N}");
        Write(Path.Combine(root, "apps", "hatch"), BoardIndex);
        if (withPeck)
        {
            Write(Path.Combine(root, "apps", "peck"), PeckIndex);
            File.WriteAllText(Path.Combine(root, "apps", "peck", "sw.js"), PeckWorker);
        }

        return root;

        static void Write(string directory, string index)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "index.html"), index);
        }
    }

    private static void Delete(string directory)
    {
        try { Directory.Delete(directory, recursive: true); } catch { /* best effort */ }
    }
}
