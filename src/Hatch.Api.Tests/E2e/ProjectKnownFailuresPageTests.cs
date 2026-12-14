using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3276's acceptance, rendered: the Projects page's <b>Known failures</b>
/// column and the dialog it opens. A project holding one fresh, one stale
/// (confirmed 120 days ago) and one retired failure shows a count of two; the
/// dialog lists the two active ones with the stale one marked, <b>Show
/// retired</b> adds the third with who retired it and why, a failure is retired
/// with a note, and one is recorded. Run at the desktop viewport in Chromium
/// and at the <c>iPhone 14 Pro</c> profile emulated in Chromium, where nothing may scroll
/// sideways.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class ProjectKnownFailuresPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Dialog = "[role=dialog]";
    private const string Item = ".hatch-known-failures__item";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string StateScript = """
        () => {
          const items = [...document.querySelectorAll('.hatch-known-failures__item')];
          const panel = document.querySelector('[role=dialog]');
          const box = panel?.getBoundingClientRect();
          return {
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            panelLeft: box?.left ?? null,
            panelRight: box?.right ?? null,
            rowButton: document.querySelector('tbody tr button[aria-label^="Known failures"]')?.textContent ?? null,
            header: [...document.querySelectorAll('thead th')].map((th) => th.textContent),
            names: items.map((i) => i.querySelector('code')?.textContent),
            stale: items.filter((i) => i.textContent.includes('Possibly stale')).map((i) => i.querySelector('code')?.textContent),
            retired: items.filter((i) => i.textContent.includes('Retired by')).map((i) => i.textContent),
            markup: document.querySelectorAll('.hatch-known-failures__item b, .hatch-known-failures__item img').length,
            empty: document.querySelector('.hatch-known-failures')?.textContent.includes('No known failures.') ?? false,
          };
        }
        """;

    /// <summary>Finds a field by its label inside the dialog (or, with no label, by a CSS selector) and types into it the way a person would, so React sees an input event.</summary>
    private const string TypeScript = """
        ([where, value]) => {
          const label = [...document.querySelectorAll('[role=dialog] .hatch-field__label')].find((l) => l.textContent.trim() === where);
          const el = label ? label.closest('.hatch-field').querySelector('input, textarea') : document.querySelector(where);
          const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
          Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, value);
          el.dispatchEvent(new Event('input', { bubbles: true }));
          return true;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheKnownFailures_ReadRetiredAndRecordedAtTheDesktopProfile() => RunAsync("KnownFailuresDesktop", "desktop", null);

    /// <summary>The <c>iPhone 14 Pro</c> descriptor emulated in Chromium, which opens a page where WebKit does not.</summary>
    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheKnownFailures_ReadRetiredAndRecordedAtThePhoneProfileInChromium() =>
        RunAsync("KnownFailuresPhone", "phone", DeviceProfile.IPhone14ProChromium);

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("seeding the failures", () => SeedAsync(baseUrl, harness.Services));

            async Task<JsonElement> ReadAsync(string label)
            {
                var m = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the page, {label}", StateScript);
                output.WriteLine($"{profileName} {label}: {m}");
                Assert.True(
                    m.GetProperty("scrollWidth").GetInt32() <= m.GetProperty("innerWidth").GetInt32(),
                    $"{label}: the page scrolls sideways ({m.GetProperty("scrollWidth")} over {m.GetProperty("innerWidth")})");
                return m;
            }

            static string[] Strings(JsonElement e, string key) => e.GetProperty(key).EnumerateArray().Select(x => x.GetString()!).ToArray();

            Task WaitItemsAsync(int count) => harness.WaitForFunctionAsync(
                deadline, $"waiting for {count} failures to be listed",
                $"() => document.querySelectorAll('{Item}').length === {count}");

            Task TypeAsync(string target, string value) =>
                harness.EvaluateAsync<bool>(deadline, "typing", TypeScript, new object[] { target, value });

            await harness.OpenAsync(deadline, baseUrl, "/projects", _ => Task.CompletedTask, reducedMotion: true);

            // The count: two active, and the retired one is not among them.
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the count",
                "() => document.querySelector('tbody tr button[aria-label=\"Known failures: 2\"]') !== null");
            var page = await ReadAsync("the page");
            Assert.Contains("Known failures", Strings(page, "header"));
            Assert.Equal("2", page.GetProperty("rowButton").GetString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"known-failures-{profileName}-page")}");

            // Open the list: the two active ones, the old one marked and the fresh one not.
            await harness.ClickAsync(deadline, "tbody tr button[aria-label^=\"Known failures\"]");
            await WaitItemsAsync(2);
            var open = await ReadAsync("the dialog");
            Assert.Equal(["Fresh.Case", "Old.Flake"], Strings(open, "names"));
            Assert.Equal(["Old.Flake"], Strings(open, "stale"));
            Assert.Empty(Strings(open, "retired"));
            Assert.Equal(0, open.GetProperty("markup").GetInt32());
            Assert.True(open.GetProperty("panelLeft").GetDouble() >= -0.5 && open.GetProperty("panelRight").GetDouble() <= open.GetProperty("innerWidth").GetInt32() + 0.5, "the dialog does not fit the screen");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"known-failures-{profileName}-dialog")}");

            // Show retired: the third, with who retired it and why.
            await harness.ClickAsync(deadline, ".hatch-known-failures__toggle input");
            await WaitItemsAsync(3);
            var shown = await ReadAsync("retired shown");
            var retired = Strings(shown, "retired");
            Assert.Single(retired);
            Assert.Contains("The clock is pinned now.", retired[0]);
            Assert.DoesNotContain("Gone.Case", Strings(shown, "stale"));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"known-failures-{profileName}-retired")}");

            // Retire the fresh one with a note: the count falls to one.
            await harness.ClickAsync(deadline, $"{Item}:has(code:text-is(\"Fresh.Case\")) button:text-is(\"Retire\")");
            await harness.WaitForVisibleAsync(deadline, ".hatch-known-failures__retire textarea");
            await TypeAsync(".hatch-known-failures__retire textarea", "Fixed in the last release.");
            await harness.ClickAsync(deadline, ".hatch-known-failures__retire button:text-is(\"Retire\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the retirement",
                "() => document.querySelector('tbody tr button[aria-label=\"Known failures: 1\"]') !== null && document.querySelector('.hatch-known-failures__retire') === null");
            var afterRetire = await ReadAsync("after retiring");
            Assert.Equal(2, Strings(afterRetire, "retired").Length);
            Assert.Contains(Strings(afterRetire, "retired"), t => t.Contains("Fixed in the last release."));

            // Record one: its fields cleared, the count back to two.
            Assert.True(
                await harness.EvaluateAsync<bool>(deadline, "checking Record is disabled", $"() => document.evaluate('//button[normalize-space()=\"Record\"]', document, null, 9, null).singleNodeValue.disabled"),
                "Record is pressable with nothing written");
            await TypeAsync("Name", "Cache.WarmupTests");
            await TypeAsync("Where", "CI agents");
            await TypeAsync("Summary", "Fails once on a cold cache.");
            await TypeAsync("Evidence", "Builds 12 and 14, untouched files.");
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Record\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the record",
                "() => document.querySelector('tbody tr button[aria-label=\"Known failures: 2\"]') !== null && [...document.querySelectorAll('.hatch-known-failures__item code')].some((c) => c.textContent === 'Cache.WarmupTests')");
            var recorded = await ReadAsync("after recording");
            Assert.Contains("Cache.WarmupTests", Strings(recorded, "names"));
            Assert.Equal("", await harness.EvaluateAsync<string>(
                deadline, "reading the cleared name",
                "() => [...document.querySelectorAll('[role=dialog] .hatch-field__label')].find((l) => l.textContent.trim() === 'Name').closest('.hatch-field').querySelector('input').value"));

            foreach (var theme in new[] { "light", "dark" })
            {
                await harness.EvaluateAsync<bool>(deadline, $"setting the {theme} theme", "(t) => { document.documentElement.setAttribute('data-theme', t); return true; }", theme);
                await harness.WaitForFunctionAsync(
                    deadline, $"waiting for the {theme} theme to settle", "() => document.getAnimations().every((a) => !(a instanceof CSSTransition))");
                await ReadAsync($"recorded {theme}");
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"known-failures-{profileName}-recorded-{theme}")}");
            }

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            harness.Fail();
            throw;
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }

    /// <summary>A project with a fresh, a stale and a retired failure: written through the routes, then the stale one's confirmation moved back 120 days in the database, which no route does.</summary>
    private static async Task SeedAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("ALP", "Alpha"));
        var path = $"/api/projects/{project.Id}/known-failures";

        await PostAsync<KnownFailureRequest, KnownFailureDto>(http, path, new("Fresh.Case", "Times out on a cold cache.", "Linux agents", "Builds 3 and 4."));
        await PostAsync<KnownFailureRequest, KnownFailureDto>(http, path, new("Old.Flake", "Fails when the clock is slow.", null, "Build 1."));
        var gone = await PostAsync<KnownFailureRequest, KnownFailureDto>(http, path, new("Gone.Case", "Fixed since.", null, "Build 2."));
        await PostAsync<KnownFailureRetireRequest, KnownFailureDto>(http, $"{path}/{gone.Id}/retire", new("The clock is pinned now."));

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var old = await db.ProjectKnownFailures.SingleAsync(f => f.Name == "Old.Flake");
        old.ConfirmedAt = DateTimeOffset.UtcNow.AddDays(-120);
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
