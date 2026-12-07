using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QuartzLogProvider = Quartz.Logging.LogProvider;

namespace Hatch.Api.Tests;

/// <summary>
/// A route that exists only for Peck, for as long as Peck has none of its own:
/// what <see cref="RequirePeckAttribute"/> does is asked of a real route on a
/// real host. Only a host that adds this assembly as an application part serves
/// it.
/// </summary>
[ApiController]
[Route("api/test/peck-probe")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PeckProbeController : ControllerBase
{
    [HttpGet]
    [RequirePeck]
    public string Get() => "peck probe";
}

/// <summary>
/// HA-3018: Peck turned off and on again, with the wall off and with it up.
/// While it is off every address under <c>/peck/</c> is not found, a route that
/// wears <see cref="RequirePeckAttribute"/> refuses, and the refusals that came
/// before it still come first.
///
/// <para>No npm build needed: each case writes placeholder bundles into a web
/// root of its own.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckSwitchTests
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string BoardIndex = "the board's index.html";
    private const string Sentence = "turning Peck on or off is an admin's to do";
    private const string Refused = "Peck is off; an admin can turn it on in Settings";
    private const string Probe = "/api/test/peck-probe";

    /// <summary>Peck's files as the case writes them, each at the address that serves it.</summary>
    private static readonly (string Address, string File, string Body)[] PeckFiles =
    [
        ("/peck/", "index.html", "Peck's index.html"),
        ("/peck/manifest.webmanifest", "manifest.webmanifest", "Peck's manifest"),
        ("/peck/icon.svg", "icon.svg", "Peck's icon"),
        ("/peck/assets/app-ABC123.js", "assets/app-ABC123.js", "Peck's script"),
    ];

    /// <summary>Every address under <c>/peck/</c> a case reads, with what it answers while Peck is on.</summary>
    private static readonly (string Address, string Body)[] Addresses =
    [
        .. PeckFiles.Select(f => (f.Address, f.Body)),
        ("/peck/lists/FERN", "Peck's index.html"),
        ("/peck", "Peck's index.html"),
    ];

    private static void AddProbe(IServiceCollection services) =>
        services.AddControllers().AddApplicationPart(typeof(PeckProbeController).Assembly);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithTheWallOff_PeckGoesAndComesBack()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var webRoot = WriteWebRoot();
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);

        // Quartz keeps its logging provider in a static bound to whichever host
        // built a scheduler first; see MinimalStartupTests.
        QuartzLogProvider.SetCurrentLogProvider(null);
        var factory = new MinimalFactory(hatch, quartz, logs, webRoot, services: AddProbe);
        try
        {
            using var client = await deadline.BoundAsync("starting the host", () => Task.Run(() => factory.CreateClient()));

            // Nobody has chosen.
            Assert.True(await EnabledAsync(deadline, client));
            await AssertServedAsync(deadline, client);
            await AssertProbeAsync(deadline, client, on: true);

            await SwitchAsync(deadline, client, on: false);

            foreach (var (address, _) in Addresses) await AssertNotFoundAsync(deadline, client, address);
            // The rewriter's redirect matches case, and where the file system does not the
            // /apps mount would still find these.
            await AssertNotFoundAsync(deadline, client, "/apps/PECK/assets/app-ABC123.js");
            await AssertNotFoundAsync(deadline, client, "/PECK/");
            await AssertNotFoundAsync(deadline, client, "/apps//peck/assets/app-ABC123.js");

            // Spellings only some file systems read as Peck's directory. Wherever they are
            // read that way they are refused, and nowhere do they serve a file of Peck's.
            foreach (var address in new[]
            {
                "/apps/%5Cpeck/assets/app-ABC123.js",
                "/apps/peck./assets/app-ABC123.js",
                "/apps/chrome%5C..%5Cpeck/assets/app-ABC123.js",
            })
            {
                using var response = await deadline.BoundAsync($"reading {address}", () => client.GetAsync(address));
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{address} answered {(int)response.StatusCode}");
            }

            using (var board = await deadline.BoundAsync("reading /", () => client.GetAsync("/")))
            {
                Assert.Equal(HttpStatusCode.OK, board.StatusCode);
                Assert.Equal(BoardIndex, await board.Content.ReadAsStringAsync());
            }

            Assert.False(await EnabledAsync(deadline, client));
            await AssertProbeAsync(deadline, client, on: false);

            await SwitchAsync(deadline, client, on: true);

            Assert.True(await EnabledAsync(deadline, client));
            await AssertServedAsync(deadline, client);
            await AssertProbeAsync(deadline, client, on: true);
        }
        finally
        {
            // A host stopped mid-firing fails its own teardown, and would do it over the
            // top of whatever assertion brought the case here.
            await FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>());
            await factory.DisposeAsync();
            QuartzLogProvider.SetCurrentLogProvider(null);
            await MinimalDatabases.DropAsync(hatch, quartz);
            Delete(webRoot);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task WithTheWallUp_TheSwitchIsAnAdmins_AndTheWallStillAnswersFirst()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var webRoot = WriteWebRoot();
        try
        {
            await using var host = await WalledHost.StartAsync(deadline, logs, webRoot, AddProbe);

            var admin = await host.AsPersonAsync(host.Some);
            var user = await host.AsPersonAsync(host.All);
            var key = await host.AsKeyAsync(await host.MintKeyAsync("peck-switch", host.Some));
            var nobody = await host.AsNobodyAsync();

            foreach (var client in new[] { user, key })
            {
                Assert.True(await EnabledAsync(deadline, client));
                await AssertProbeAsync(deadline, client, on: true);
            }

            // Refused, and nothing is written: Peck stays on.
            using (var byUser = await deadline.BoundAsync("switching off as a User", () => user.PutAsJsonAsync("/api/settings", new { peckEnabled = false })))
            {
                Assert.Equal(HttpStatusCode.Forbidden, byUser.StatusCode);
                Assert.Equal(Sentence, await byUser.Content.ReadAsStringAsync());
            }

            using (var byKey = await deadline.BoundAsync("switching off with a key", () => key.PutAsJsonAsync("/api/settings", new { peckEnabled = false })))
            {
                Assert.Equal(HttpStatusCode.Forbidden, byKey.StatusCode);
                Assert.Contains(RoleDecision.KeyNotAccepted, await byKey.Content.ReadAsStringAsync());
            }

            Assert.True(await EnabledAsync(deadline, user));

            await SwitchAsync(deadline, admin, on: false);

            using (var navigation = new HttpRequestMessage(HttpMethod.Get, "/peck/lists/FERN"))
            {
                navigation.Headers.Add("Sec-Fetch-Mode", "navigate");
                using var sent = await deadline.BoundAsync("navigating signed out", () => nobody.SendAsync(navigation));
                Assert.Equal(HttpStatusCode.Found, sent.StatusCode);
                Assert.Equal("/auth/?r=%2Fpeck%2Flists%2FFERN", sent.Headers.Location?.OriginalString);
            }

            using (var fetch = new HttpRequestMessage(HttpMethod.Get, "/peck/assets/app-ABC123.js"))
            {
                fetch.Headers.Add("Sec-Fetch-Mode", "cors");
                using var sent = await deadline.BoundAsync("fetching signed out", () => nobody.SendAsync(fetch));
                Assert.Equal(HttpStatusCode.Unauthorized, sent.StatusCode);
            }

            foreach (var client in new[] { admin, user, key })
            {
                using var page = await deadline.BoundAsync("reading Peck while off", () => client.GetAsync("/peck/"));
                Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
            }

            foreach (var client in new[] { user, key })
            {
                Assert.False(await EnabledAsync(deadline, client));
                await AssertProbeAsync(deadline, client, on: false);
            }

            foreach (var path in new[] { "/api/peck", Probe })
            {
                using var response = await deadline.BoundAsync($"reading {path} signed out", () => nobody.GetAsync(path));
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }

            await SwitchAsync(deadline, admin, on: true);

            using var back = await deadline.BoundAsync("reading Peck once it is back", () => user.GetAsync("/peck/"));
            Assert.Equal(HttpStatusCode.OK, back.StatusCode);
            await AssertProbeAsync(deadline, key, on: true);
        }
        finally
        {
            Delete(webRoot);
        }
    }

    private static async Task SwitchAsync(Deadline deadline, HttpClient client, bool on)
    {
        using var response = await deadline.BoundAsync(
            $"turning Peck {(on ? "on" : "off")}", () => client.PutAsJsonAsync("/api/settings", new { peckEnabled = on }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"the switch answered {(int)response.StatusCode} {body}");
        Assert.Equal(on, JsonDocument.Parse(body).RootElement.GetProperty("peckEnabled").GetBoolean());
    }

    private static async Task<bool> EnabledAsync(Deadline deadline, HttpClient client)
    {
        using var response = await deadline.BoundAsync("asking whether Peck is on", () => client.GetAsync("/api/peck"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("enabled").GetBoolean();
    }

    private static async Task AssertProbeAsync(Deadline deadline, HttpClient client, bool on)
    {
        using var response = await deadline.BoundAsync("reading the probe", () => client.GetAsync(Probe));
        var body = await response.Content.ReadAsStringAsync();

        if (on)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("peck probe", body);
            return;
        }

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(Refused, JsonDocument.Parse(body).RootElement.GetProperty("error").GetString());
    }

    private static async Task AssertServedAsync(Deadline deadline, HttpClient client)
    {
        foreach (var (address, body) in Addresses)
        {
            using var response = await deadline.BoundAsync($"reading {address}", () => client.GetAsync(address));
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{address} answered {(int)response.StatusCode}");
            Assert.Equal(body, await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task AssertNotFoundAsync(Deadline deadline, HttpClient client, string address)
    {
        using var response = await deadline.BoundAsync($"reading {address}", () => client.GetAsync(address));
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{address} answered {(int)response.StatusCode}");
        Assert.True(response.Headers.CacheControl?.NoStore == true, $"{address} is not no-store");
        // Peck's worker takes only Hatch's own 404 as reason to remove itself.
        Assert.True(response.Headers.Contains(HatchRevisionMiddleware.HeaderName), $"{address} does not say it is Hatch's");
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }

    /// <summary>A web root of this case's own, holding the board and Peck.</summary>
    private static string WriteWebRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hatch-peck-switch-{Guid.NewGuid():N}");
        Write(Path.Combine(root, "apps", "hatch", "index.html"), BoardIndex);
        // A directory beside Peck's, for an address that walks from one into the other.
        Write(Path.Combine(root, "apps", "chrome", "topbar.js"), "the bar");
        foreach (var (_, file, body) in PeckFiles) Write(Path.Combine(root, "apps", "peck", file), body);

        return root;

        static void Write(string path, string body)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, body);
        }
    }

    private static void Delete(string directory)
    {
        try { Directory.Delete(directory, recursive: true); } catch { /* best effort */ }
    }
}
