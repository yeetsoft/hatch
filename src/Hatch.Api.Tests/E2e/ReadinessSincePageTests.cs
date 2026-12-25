using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3618's acceptance, rendered: the Readiness page says which areas rose or
/// fell since the reader last looked, or since a day they choose. Run at the
/// desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in
/// WebKit, each light and then dark.
///
/// <para>One project whose areas' levels are filed over plain HTTP, with their
/// level history then written straight to the database, since no route dates a
/// change in the past: Alerts rose three days ago, Billing fell two days ago,
/// Menus rose twenty days ago, and Search has stood still. Each look is saved as
/// a PNG beside the case's other artifacts, because a green assert is not a
/// look.</para>
/// </summary>
public class ReadinessSincePageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Press = ".hatch-readiness-since";
    private const string Note = ".hatch-readiness-since-note";

    /// <summary>Each row with a level as <c>name:what its since cell says</c>, the cell's parts in order.</summary>
    private const string RowsScript = """
        () => [...document.querySelectorAll('.hatch-readiness-row')].map((r) => {
          const cell = r.querySelector('.hatch-readiness-row__since');
          const name = r.querySelector('.hatch-readiness-row__title').childNodes[0].textContent;
          if (!cell) return name + ':';
          const move = cell.querySelector('.hatch-visually-hidden');
          return name + ':' + (move ? move.textContent.replace(/ on .*/, '') : '-');
        }).join('|')
        """;

    /// <summary>The <c>since</c> of every readiness read the page has made, and how many visits it has recorded.</summary>
    private const string RequestsScript = """
        () => {
          const urls = performance.getEntriesByType('resource').map((e) => new URL(e.name));
          return {
            sinces: urls.filter((u) => u.pathname === '/api/readiness').map((u) => u.searchParams.get('since')),
            visits: urls.filter((u) => u.pathname === '/api/me/visits/readiness').length,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WhatMoved_IsSaidAndChosen_AtTheDesktopProfile() => RunAsync("ReadinessSinceDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WhatMoved_IsSaidAndChosen_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessSincePhone", "phone", DeviceProfile.IPhone14Pro);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WhatMoved_OpensAtAGivenDate_AtTheDesktopProfile() => RunAtADateAsync("ReadinessSinceDateDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task WhatMoved_OpensAtAGivenDate_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAtADateAsync("ReadinessSinceDatePhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the areas and their history", () => SeedAsync(baseUrl, harness.Services));

            // A first visit: the last seven days, said beside the press, and recorded once.
            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await WaitForRowsAsync(harness, deadline, "Alerts:rose from 4|Billing:fell from 7|Menus:-|Search:-|Stations:|Sensors:-");
            await harness.WaitForVisibleAsync(deadline, $"{Note}:text-is(\"This is your first visit, so this covers the last seven days.\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-lead:has-text(\"1 moved up and 1 fell since\")");
            await harness.WaitForFunctionAsync(deadline, "waiting for the visit", $"() => ({RequestsScript})().visits === 1");
            var weekHead = await TextOfAsync(harness, deadline, Press);
            Assert.Equal("Since you last looked", weekHead);
            if (!phone)
            {
                Assert.StartsWith("Since ", await TextOfAsync(harness, deadline, ".hatch-readiness-heads__since"));
                var inks = await harness.EvaluateAsync<JsonElement>(deadline, "reading the inks", """
                    () => ({
                      up: getComputedStyle(document.querySelector('.hatch-readiness-row__since--up')).color,
                      down: getComputedStyle(document.querySelector('.hatch-readiness-row__since--down')).color,
                    })
                    """);
                Assert.NotEqual(inks.GetProperty("up").GetString(), inks.GetProperty("down").GetString());
            }
            await AssertNoSidewaysScrollAsync(harness, deadline);
            if (phone) await AssertSameTopAsync(harness, deadline, Press, ".hatch-readiness-add");
            await Look(harness, deadline, $"readiness-since-first-{profileName}");

            // A second read in the mount sends the instant the first one ran from, and records nothing.
            await harness.EvaluateAsync<bool>(deadline, "returning to the tab", "() => { window.dispatchEvent(new Event('focus')); return true; }");
            await harness.WaitForFunctionAsync(deadline, "waiting for the second read", $"() => ({RequestsScript})().sinces.length >= 2");
            var requests = await harness.EvaluateAsync<JsonElement>(deadline, "reading the requests", RequestsScript);
            var sinces = requests.GetProperty("sinces").EnumerateArray().Select(s => s.GetString()).ToList();
            Assert.Null(sinces[0]);
            Assert.NotNull(sinces[1]);
            await harness.WaitForVisibleAsync(deadline, Note);
            Assert.Equal(1, requests.GetProperty("visits").GetInt32());

            // The control, open.
            await harness.ClickAsync(deadline, Press);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-since-date input");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the menu to settle",
                "() => getComputedStyle(document.querySelector('.hatch-readiness-page .hatch-menu__panel')).opacity === '1'");
            await AssertInsideTheWindowAsync(harness, deadline, ".hatch-readiness-page .hatch-menu__surface");
            if (phone) await AssertTallAsync(harness, deadline, $"{Press}, .hatch-readiness-since-item, .hatch-readiness-since-date input", 5);
            await Look(harness, deadline, $"readiness-since-open-{profileName}");

            // The last 30 days redraws the head and every row.
            await harness.ClickAsync(deadline, ".hatch-readiness-since-item:text-is(\"The last 30 days\")");
            await WaitForRowsAsync(harness, deadline, "Alerts:rose from 4|Billing:fell from 7|Menus:rose from 2|Search:-|Stations:|Sensors:-");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-lead:has-text(\"2 moved up and 1 fell since\")");
            await harness.WaitForHiddenAsync(deadline, Note);
            Assert.NotEqual(weekHead, await TextOfAsync(harness, deadline, Press));
            if (!phone)
            {
                Assert.Equal(
                    await TextOfAsync(harness, deadline, ".hatch-readiness-heads__since"),
                    await TextOfAsync(harness, deadline, Press));
            }

            // Today, chosen as a date: nothing has moved since its midnight but what the seed moved before it.
            await harness.ClickAsync(deadline, Press);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-since-date input");
            await harness.EvaluateOnAsync<bool>(deadline, "choosing a date", ".hatch-readiness-since-date input", """
                (el) => {
                  const day = new Date();
                  const today = new Date(day.getTime() - day.getTimezoneOffset() * 60000).toISOString().slice(0, 10);
                  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(el, today);
                  el.dispatchEvent(new Event('input', { bubbles: true }));
                  return true;
                }
                """);
            await WaitForRowsAsync(harness, deadline, "Alerts:-|Billing:-|Menus:-|Search:-|Stations:|Sensors:-");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the lead line to drop what moved",
                "() => !/moved up|fell/.test(document.querySelector('.hatch-readiness-lead').textContent)");

            // The last 7 days, from the menu the date box left open, and none of the three choices recorded a second visit.
            await harness.ClickAsync(deadline, ".hatch-readiness-since-item:text-is(\"The last 7 days\")");
            await WaitForRowsAsync(harness, deadline, "Alerts:rose from 4|Billing:fell from 7|Menus:-|Search:-|Stations:|Sensors:-");
            requests = await harness.EvaluateAsync<JsonElement>(deadline, "reading the requests", RequestsScript);
            Assert.Equal(1, requests.GetProperty("visits").GetInt32());

            // An open area's History says each change of level.
            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Alerts\")");
            await harness.ClickAsync(deadline, ".hatch-readiness-detail__show-all");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events li:text-matches(\"^Level rose from 4 to 5 · \\\\d+ \\\\w+\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events li:text-matches(\"^Level started at 0 · \\\\d+ \\\\w+\")");
            await harness.ClickAsync(deadline, ".hatch-readiness-row__title:text-is(\"Billing\")");
            await harness.ClickAsync(deadline, ".hatch-readiness-detail__show-all");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-detail__events li:text-matches(\"^Level fell from 7 to 6 · \\\\d+ \\\\w+\")");
            await Look(harness, deadline, $"readiness-since-history-{profileName}");

            if (phone)
            {
                await AssertTallAsync(harness, deadline, ".hatch-readiness-row__since:not(.hatch-readiness-row__since--none)", 2);
                var shown = await harness.EvaluateAsync<int>(
                    deadline, "counting the lines drawn under a bar",
                    "() => [...document.querySelectorAll('.hatch-readiness-row__since')].filter((e) => e.offsetParent !== null).length");
                Assert.Equal(2, shown);
            }

            // Coming back is a visit like any other: it reads from the one just recorded, with no first-visit note.
            await harness.GoToAsync(deadline, "/readiness?view=report");
            await WaitForRowsAsync(harness, deadline, "Alerts:-|Billing:-|Menus:-|Search:-|Stations:|Sensors:-");
            Assert.False(await harness.IsVisibleAsync(deadline, Note));

            await AssertNoSidewaysScrollAsync(harness, deadline);
            harness.AssertNoPageErrors();
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }
    /// <summary>
    /// HA-3833's acceptance, rendered: a link that carries <c>since</c> opens the page reading from that instant, an
    /// address that carries something else reads as with none, and choosing another takes <c>since</c> out of the address.
    /// </summary>
    private async Task RunAtADateAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var phone = profile is not null;
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing the areas and their history", () => SeedAsync(baseUrl, harness.Services));

            // A value that is not an instant is ignored, and says nothing: the page reads as a first visit.
            await harness.OpenAsync(deadline, baseUrl, "/readiness?since=nonsense");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await WaitForRowsAsync(harness, deadline, "Alerts:rose from 4|Billing:fell from 7|Menus:-|Search:-|Stations:|Sensors:-");
            await harness.WaitForVisibleAsync(deadline, $"{Note}:text-is(\"This is your first visit, so this covers the last seven days.\")");
            Assert.Equal("Since you last looked", await TextOfAsync(harness, deadline, Press));
            var ignored = await harness.EvaluateAsync<JsonElement>(deadline, "reading the requests", RequestsScript);
            Assert.Null(ignored.GetProperty("sinces")[0].GetString());

            // A link that names an instant ten days back, with its colon and zone written as a link writes them.
            var instant = DateTimeOffset.UtcNow.AddDays(-10).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
            await harness.GoToAsync(deadline, "/readiness?since=" + Uri.EscapeDataString(instant));
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await WaitForRowsAsync(harness, deadline, "Alerts:rose from 4|Billing:fell from 7|Menus:-|Search:-|Stations:|Sensors:-");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the press to name the day", $"() => document.querySelector('{Press}').textContent.trim() !== 'Since you last looked'");
            Assert.False(await harness.IsVisibleAsync(deadline, Note));

            var day = await harness.EvaluateAsync<string>(deadline, "saying the day as the page does", """
                (at) => {
                  const d = new Date(at);
                  const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
                  const word = d.getDate() + ' ' + months[d.getMonth()];
                  return d.getFullYear() === new Date().getFullYear() ? word : word + ' ' + d.getFullYear();
                }
                """, instant);
            var press = await TextOfAsync(harness, deadline, Press);
            Assert.StartsWith("Since ", press);
            Assert.Equal($"Since {day}", press);
            if (!phone)
            {
                Assert.Equal(press, await TextOfAsync(harness, deadline, ".hatch-readiness-heads__since"));
            }

            // The read was asked with the instant as written, and the visit is still recorded.
            await harness.WaitForFunctionAsync(deadline, "waiting for the visit", $"() => ({RequestsScript})().visits === 1");
            var requests = await harness.EvaluateAsync<JsonElement>(deadline, "reading the requests", RequestsScript);
            Assert.Equal(instant, requests.GetProperty("sinces")[0].GetString());
            Assert.Contains("since=", await harness.EvaluateAsync<string>(deadline, "reading the address", "() => location.search"));

            await AssertNoSidewaysScrollAsync(harness, deadline);
            await Look(harness, deadline, $"readiness-since-date-{profileName}");

            // Choosing another takes since out of the address, and the read follows the choice.
            await harness.ClickAsync(deadline, Press);
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-since-date input");
            await harness.ClickAsync(deadline, ".hatch-readiness-since-item:text-is(\"The last 30 days\")");
            await WaitForRowsAsync(harness, deadline, "Alerts:rose from 4|Billing:fell from 7|Menus:rose from 2|Search:-|Stations:|Sensors:-");
            await harness.WaitForFunctionAsync(deadline, "waiting for since to leave the address", "() => !location.search.includes('since')");
            Assert.DoesNotContain("since", await harness.EvaluateAsync<string>(deadline, "reading the address", "() => location.search"));
            Assert.NotEqual($"Since {day}", await TextOfAsync(harness, deadline, Press));

            await AssertNoSidewaysScrollAsync(harness, deadline);
            harness.AssertNoPageErrors();
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }


    /// <summary>The page as it stands, light and then dark, and light again.</summary>
    private async Task Look(E2eHarness harness, Deadline deadline, string label)
    {
        foreach (var (scheme, word) in new[] { (ColorScheme.Dark, "dark"), (ColorScheme.Light, "light") })
        {
            await deadline.BoundAsync($"{word} scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            // A press fades from one theme's colours to the other's, and a shot taken mid-way shows neither.
            await harness.WaitForFunctionAsync(
                deadline, $"waiting for the {word} colours to settle",
                "() => document.getAnimations().every((a) => a.playState !== 'running')");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{word}")}");
        }
    }

    private static Task WaitForRowsAsync(E2eHarness harness, Deadline deadline, string expected) =>
        harness.WaitForFunctionAsync(
            deadline, $"waiting for the rows to read {expected}",
            $"(want) => ({RowsScript})() === want", expected);

    private static Task<string> TextOfAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.textContent.trim()");

    private static async Task AssertNoSidewaysScrollAsync(E2eHarness harness, Deadline deadline)
    {
        var fits = await harness.EvaluateAsync<JsonElement>(
            deadline, "measuring the page", "() => ({ inner: window.innerWidth, scroll: document.documentElement.scrollWidth })");
        Assert.True(
            fits.GetProperty("scroll").GetDouble() <= fits.GetProperty("inner").GetDouble() + 0.5,
            $"the page scrolls sideways: {fits}");
    }

    private static async Task AssertInsideTheWindowAsync(E2eHarness harness, Deadline deadline, string selector)
    {
        var box = await harness.EvaluateOnAsync<JsonElement>(
            deadline, $"measuring {selector}", selector,
            "(el) => { const r = el.getBoundingClientRect(); return { left: r.left, right: r.right, inner: window.innerWidth }; }");
        Assert.True(
            box.GetProperty("left").GetDouble() >= -0.5 && box.GetProperty("right").GetDouble() <= box.GetProperty("inner").GetDouble() + 0.5,
            $"{selector} runs off the window: {box}");
    }

    /// <summary>Two elements sit on one row: their tops are the same, give or take a pixel.</summary>
    private static async Task AssertSameTopAsync(E2eHarness harness, Deadline deadline, string a, string b)
    {
        var tops = await harness.EvaluateAsync<double[]>(
            deadline, $"measuring the tops of {a} and {b}",
            "([a, b]) => [a, b].map((s) => document.querySelector(s).getBoundingClientRect().top)", new[] { a, b });
        Assert.True(Math.Abs(tops[0] - tops[1]) <= 1, $"{a} and {b} do not share a top: {string.Join(", ", tops)}");
    }

    private static async Task AssertTallAsync(E2eHarness harness, Deadline deadline, string selector, int atLeast)
    {
        var heights = await harness.EvaluateAsync<double[]>(
            deadline, $"measuring {selector}",
            "(s) => [...document.querySelectorAll(s)].map((e) => e.getBoundingClientRect().height)", selector);
        Assert.True(heights.Length >= atLeast, $"{selector}: only {heights.Length} were measured");
        Assert.True(heights.All(h => h >= 43.5), $"{selector}: under 44px on the phone: {string.Join(", ", heights)}");
    }

    /// <summary>
    /// The project: each area with one capability that holds, which is its level now, and a level history dated
    /// by hand. Stations is a heading over Sensors.
    /// </summary>
    private static async Task SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("SNC", "Since"));
        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "ambition", "Raise every area", null, null, null, null));

        async Task<long> AreaAsync(string name, int? level, long? parentId = null)
        {
            var area = await PostAsync<AreaCreateRequest, AreaDto>(
                http, $"/api/projects/{project.Id}/areas", new(name, null, parentId));
            if (level is null) return area.Id;

            var capability = await PostAsync<object, JsonElement>(
                http, $"/api/issues/{ambition.Key}/capabilities",
                new { statement = $"{name} works", howToTell = "Look at it", areaId = area.Id, level });
            await PostAsync<object, JsonElement>(
                http, $"/api/issues/{ambition.Key}/capabilities/{capability.GetProperty("id").GetInt64()}/verdicts",
                new { verdict = "holds", lookedAt = "the trunk", sha = "3f2a91c" });
            return area.Id;
        }

        var alerts = await AreaAsync("Alerts", 5);
        var billing = await AreaAsync("Billing", 6);
        var menus = await AreaAsync("Menus", 4);
        var search = await AreaAsync("Search", 3);
        var stations = await AreaAsync("Stations", null);
        var sensors = await AreaAsync("Sensors", 2, stations);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        db.AreaLevels.RemoveRange(await db.AreaLevels.ToListAsync());

        var now = DateTimeOffset.UtcNow;
        void Level(long areaId, int level, int daysAgo) => db.AreaLevels.Add(new EfHatchAreaLevel
        {
            ProjectId = project.Id, AreaId = areaId, Level = level, At = now.AddDays(-daysAgo), Cause = AreaLevelCause.Verdict,
        });

        Level(alerts, 0, 70);
        Level(alerts, 4, 60);
        Level(alerts, 5, 3);
        Level(billing, 7, 60);
        Level(billing, 6, 2);
        Level(menus, 2, 60);
        Level(menus, 4, 20);
        Level(search, 3, 60);
        Level(sensors, 2, 60);
        await db.SaveChangesAsync();
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
