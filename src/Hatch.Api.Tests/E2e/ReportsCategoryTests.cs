using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4198's acceptance, rendered: the Consumption, Cumulative flow and Where
/// the time went pages each draw a Category control, even with one project on
/// the board (where Cumulative flow drew no filters before). Choosing Bug
/// writes <c>category=bug</c> into the address and lights the control, and a
/// reload of that address opens on it. The Consumption page's CSV link carries
/// the same choice. Run at the desktop and the phone profile, since the row of
/// controls is longest on a phone.
///
/// <para>Every selector is scoped to the report's own <c>Filters</c> group, as
/// <see cref="CumulativeFlowProjectsNoneOnlyTests"/> does, and the address and
/// the control are waited on with <c>WaitForFunctionAsync</c> rather than read
/// inside an assert.</para>
/// </summary>
public class ReportsCategoryTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string Filters = "[role=\"group\"][aria-label=\"Filters\"]";

    private const string Control = $"{Filters} label:has(.hatch-facet__label:text-is(\"Category\"))";
    private const string Select = $"{Control} select";

    private const string InTheAddress = "() => new URLSearchParams(location.search).get('category') === 'bug'";
    private const string NotInTheAddress = "() => !new URLSearchParams(location.search).has('category')";
    /// <summary>The select inside the Category control, found by its label's text: <c>:text-is</c> is Playwright's, not the document's.</summary>
    private const string CategorySelect = $"[...document.querySelectorAll('{Filters} label')].find((l) => l.querySelector('.hatch-facet__label')?.textContent === 'Category')?.querySelector('select')";

    private const string ChosenBug = $"() => {CategorySelect}?.value === 'bug'";
    private const string ChosenAny = $"() => {CategorySelect}?.value === ''";

    /// <summary>Consumption opens on bug-type tickets, so the one the case seeds is a row under Bug and the CSV link is drawn.</summary>
    private static readonly string[] Pages = ["/reports/consumption?type=bug", "/reports/cumulative-flow", "/reports/time-split"];

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheReports_ChooseACategory_AndKeepItInTheAddress_AtTheDesktopProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        return RunAsync("ReportsCategoryDesktop", profile: null);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheReports_ChooseACategory_AndKeepItInTheAddress_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("ReportsCategoryPhone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, DeviceProfile? profile)
    {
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
            var key = await deadline.BoundAsync("filing a project and a bug", () => FileAsync(baseUrl));
            await deadline.BoundAsync("logging a session", () => LogAsync(harness.Services, key));

            foreach (var path in Pages)
            {
                await harness.OpenAsync(deadline, baseUrl, path);
                await harness.WaitForTopBarAsync(deadline);
                await harness.WaitForVisibleAsync(deadline, Control);

                // It opens on Any, and Any writes nothing.
                await harness.WaitForFunctionAsync(deadline, $"{path}: opening on Any", ChosenAny);
                await harness.WaitForFunctionAsync(deadline, $"{path}: nothing in the address", NotInTheAddress);

                await harness.SelectOptionAsync(deadline, Select, "bug");
                await harness.WaitForFunctionAsync(deadline, $"{path}: category=bug in the address", InTheAddress);
                await harness.WaitForFunctionAsync(deadline, $"{path}: Bug chosen", ChosenBug);
                output.WriteLine("screenshot: " + await harness.FullPageScreenshotAsync(deadline, $"{name}-{path.Split('/')[2].Split('?')[0]}-bug"));

                // The address alone brings the choice back.
                await deadline.BoundAsync($"{path}: reloading", () => harness.Page!.ReloadAsync());
                await harness.WaitForTopBarAsync(deadline);
                await harness.WaitForVisibleAsync(deadline, Control);
                await harness.WaitForFunctionAsync(deadline, $"{path}: Bug chosen after the reload", ChosenBug);
                await harness.WaitForFunctionAsync(deadline, $"{path}: category=bug after the reload", InTheAddress);

                if (path.StartsWith("/reports/consumption"))
                {
                    await harness.WaitForFunctionAsync(
                        deadline,
                        "the CSV link carrying the category",
                        "() => new URL(document.querySelector('a.hatch-consumption-csv')?.href ?? 'http://none/').searchParams.get('category') === 'bug'");
                    await harness.WaitForFunctionAsync(
                        deadline,
                        "the line under the title saying what is counted",
                        "() => document.body.innerText.includes('Only work on bug fixes is counted.')");
                }

                // Back to Any: the address is clean again.
                await harness.SelectOptionAsync(deadline, Select, "");
                await harness.WaitForFunctionAsync(deadline, $"{path}: Any writes nothing", NotInTheAddress);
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

    /// <summary>One project with a bug, filed the way any caller files them with the wall off. Returns the bug's key.</summary>
    private static async Task<string> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("RCA", "RCA"));
        var issue = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "bug", "A bug in RCA", null, null, null, null));

        return issue.Key;
    }

    /// <summary>One priced session on the bug, a day ago, so Consumption has a row to count under Bug.</summary>
    private static async Task LogAsync(IServiceProvider services, string key)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
        var issueId = db.Issues.WithKey(projectKey, number).Select(i => i.Id).Single();

        var at = now.AddDays(-1);
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = issueId,
            SessionId = "rca-1",
            StartedAt = at.AddMinutes(-30),
            EndedAt = at,
            DurationMs = 1_800_000,
            IssueType = "bug",
            CostUsd = 2.40m,
            InputTokens = 90_000,
            OutputTokens = 90_000,
            CacheCreationTokens = 90_000,
            CacheReadTokens = 630_000,
            CreatedAt = now,
        });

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
