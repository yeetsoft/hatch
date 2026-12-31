using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// What the classes of HA-4037's holiday looks cases share, on the real pages. The days are set on the browser's
/// clock, in UTC. The pictures are for a person to look at. The cases are in several classes, because a class runs
/// its own one after another.
/// </summary>
public abstract class HolidayLooksCases
{
    protected readonly ITestOutputHelper output;

    protected HolidayLooksCases(ITestOutputHelper output) => this.output = output;

    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    protected const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    protected const string Swagger = "/swagger/index.html";
    protected const string BarEgg = "header.hatch-topbar svg.hatch-mark--bar";

    /// <summary>Only a costume clips to the egg: the house mark has no clip path.</summary>
    protected const string CostumedEgg = BarEgg + " clipPath";

    protected static readonly (string Id, DateTime Noon)[] Days =
    [
        ("christmas-eve", Utc(2026, 12, 24, 12, 0)),
        ("christmas-day", Utc(2026, 12, 25, 12, 0)),
        ("new-years-eve", Utc(2026, 12, 31, 12, 0)),
        ("new-years-day", Utc(2027, 1, 1, 12, 0)),
        ("valentines-day", Utc(2027, 2, 14, 12, 0)),
        ("st-patricks-day", Utc(2027, 3, 17, 12, 0)),
        ("easter", Utc(2027, 3, 28, 12, 0)),
    ];

    /// <summary>HA-4046's three celebrations, each as dressed as Christmas: July 4, Halloween and the fourth Thursday of November.</summary>
    protected static readonly (string Id, DateTime Noon)[] OtherDays =
    [
        ("independence-day", Utc(2027, 7, 4, 12, 0)),
        ("halloween", Utc(2027, 10, 31, 12, 0)),
        ("thanksgiving", Utc(2026, 11, 26, 12, 0)),
    ];

    /// <summary>Every day whose look is a costume, an ornament and three icons.</summary>
    protected static readonly (string Id, DateTime Noon)[] DressedDays = [.. Days, .. OtherDays];

    /// <summary>The observances' days, whose quiet looks are off until switched on.</summary>
    protected static readonly (string Id, DateTime Noon)[] QuietDays =
    [
        ("mlk-day", Utc(2027, 1, 18, 12, 0)),
        ("presidents-day", Utc(2027, 2, 15, 12, 0)),
        ("memorial-day", Utc(2027, 5, 31, 12, 0)),
        ("juneteenth", Utc(2027, 6, 19, 12, 0)),
        ("labor-day", Utc(2027, 9, 6, 12, 0)),
        ("second-monday-of-october", Utc(2027, 10, 11, 12, 0)),
        ("veterans-day", Utc(2027, 11, 11, 12, 0)),
    ];

    /// <summary>After Thanksgiving, so the next day named is Christmas Eve.</summary>
    protected static readonly DateTime OrdinaryDay = Utc(2026, 12, 1, 12, 0);

    private protected async Task RunAsync(
        string name, Func<E2eHarness, Deadline, string, Task> body, DeviceProfile? profile = null, bool walled = false)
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
            var baseUrl = await harness.StartHostAsync(deadline, walled: walled);
            await body(harness, deadline, baseUrl);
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

    /// <summary>A UTC page. With <paramref name="holidays"/> the person's switch is as they left it, which is on.</summary>
    private protected static Task OpenAsync(
        E2eHarness harness, Deadline deadline, string baseUrl, string path, Func<IBrowserContext, Task>? beforeNavigate = null, bool holidays = true) =>
        harness.OpenAsync(deadline, baseUrl, path, beforeNavigate, reducedMotion: true, timezoneId: "UTC", holidays: holidays);

    private protected static Task ReloadAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reloading", () => harness.Page!.ReloadAsync());

    private protected static async Task WaitForBoardAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.WaitForTopBarAsync(deadline);
        await harness.WaitForFirstColumnAsync(deadline);
    }

    private protected static async Task PictureBoardAsync(E2eHarness harness, Deadline deadline, string id, string label)
    {
        await WaitForBoardAsync(harness, deadline);
        await WaitForLookAsync(harness, deadline, id);
        await WaitForCostumeAsync(harness, deadline);
        await deadline.BoundAsync("letting the page settle", () => harness.Page!.WaitForTimeoutAsync(500));
        await harness.ScreenshotAsync(deadline, label);
    }

    private protected static Task<string?> LookAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<string?>(deadline, "reading data-holiday", "() => document.documentElement.getAttribute('data-holiday')");

    private protected static Task WaitForLookAsync(E2eHarness harness, Deadline deadline, string? id) =>
        harness.WaitForFunctionAsync(deadline, $"waiting for the look to be {id ?? "none"}",
            "(id) => document.documentElement.getAttribute('data-holiday') === id", id);

    /// <summary>A clip path is in <c>&lt;defs&gt;</c>, so it is never "visible": it is waited for as an element.</summary>
    private protected static Task WaitForCostumeAsync(E2eHarness harness, Deadline deadline) =>
        harness.WaitForFunctionAsync(deadline, "waiting for the costumed egg", "(selector) => !!document.querySelector(selector)", CostumedEgg);

    /// <summary>Two projects, so the bar draws its scope control, and a few issues for the board to hold.</summary>
    protected static async Task SeedAsync(string baseUrl)
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        async Task<T> PostAsync<TRequest, T>(string path, TRequest body)
        {
            using var response = await http.PostAsJsonAsync(path, body, web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
            return JsonSerializer.Deserialize<T>(text, web)!;
        }

        var cafe = await PostAsync<ProjectCreateRequest, ProjectDto>("/api/projects", new("CAFE", "Cafe"));
        await PostAsync<ProjectCreateRequest, ProjectDto>("/api/projects", new("SHOP", "Shop"));
        foreach (var (type, title) in new[] { ("story", "Loyalty stamps"), ("task", "Write the stuck-order runbook"), ("story", "Swap the menu by day") })
            await PostAsync<IssueCreateRequest, IssueDto>("/api/issues", new(cafe.Id, type, title, null, null, null, null));
    }

    protected static DateTime Utc(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
