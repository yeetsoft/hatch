using System.Text;
using System.Text.Json;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2894's acceptance, run against real Chromium: <c>GET /api/ambitions/report.pdf</c> on the real host
/// answers a file that begins <c>%PDF-</c>, as an attachment, named for one project, for two and for every
/// project. Skips where no browser is installed or the web bundle is not built, as
/// <see cref="ReportPrinterTests"/> does; the refusals, the header and the 503 are
/// <see cref="AmbitionReportPdfControllerTests"/>', which run everywhere.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionReportPdfRouteTests
{
    private const int CaseBudgetSeconds = 120;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Skips the case where no Chromium is installed: the only place the whole route can be seen to print.</summary>
    internal static async Task RequireChromiumAsync()
    {
        using var playwright = await Playwright.CreateAsync();
        try
        {
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        }
        catch (PlaywrightException e) when (e.Message.Contains("Executable doesn't exist", StringComparison.Ordinal))
        {
            throw new SkipException("Chromium is not installed for Playwright: run `make browsers`");
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheRoute_AnswersAPdf_NamedForItsProjects()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await RequireChromiumAsync();

        var harness = new E2eHarness("ReportPdfRoute");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing two ambitions with landed work",
                () => AmbitionPrintViewTests.SeedPrintedReportAsync(baseUrl, harness.Services, "client"));

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(CaseBudgetSeconds) };
            var projects = JsonSerializer.Deserialize<ProjectDto[]>(await http.GetStringAsync("/api/projects"), Web)!
                .OrderBy(p => p.Key).ToArray();
            Assert.Equal(2, projects.Length);

            // An explicit last day, so the names do not depend on the day the case runs.
            const string period = "from=2026-11-17T00:00:00Z&to=2026-11-30T12:00:00Z";
            var cases = new (string Query, string Name)[]
            {
                ($"projectId={projects[0].Id}&{period}", $"{projects[0].Name} progress 2026-11-30.pdf"),
                ($"projectId={projects[0].Id}&projectId={projects[1].Id}&{period}", $"{projects[0].Name} and {projects[1].Name} progress 2026-11-30.pdf"),
                (period, "Every project progress 2026-11-30.pdf"),
            };

            foreach (var (query, name) in cases)
            {
                using var response = await deadline.BoundAsync($"printing {name}", () => http.GetAsync($"/api/ambitions/report.pdf?{query}"));
                var body = await response.Content.ReadAsByteArrayAsync();

                if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                    && Encoding.UTF8.GetString(body) is var sentence
                    && (sentence == ReportPrinter.NoBrowserSentence || sentence == ReportPrinter.NoBundleSentence))
                    throw new SkipException(sentence);

                Assert.True(response.IsSuccessStatusCode, $"{query} answered {(int)response.StatusCode}: {Encoding.UTF8.GetString(body)}");
                Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
                Assert.Equal(name, response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
                Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(body, 0, 5));
            }
        }
        catch (Exception e) when (e is not SkipException)
        {
            harness.Fail();
            throw;
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }
}
