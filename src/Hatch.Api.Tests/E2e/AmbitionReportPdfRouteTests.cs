using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2894's and HA-2896's acceptance, run against real Chromium. <c>GET /api/ambitions/report.pdf</c> on the
/// real host answers a file that begins <c>%PDF-</c>, as an attachment, named for one project, for two and for
/// every project. <see cref="ReportPdf.ForProjectsAsync"/>, with no request, makes the same file under the same
/// name. Skips where no browser is installed or the web bundle is not built, as
/// <see cref="ReportPrinterTests"/> does; the refusals, the header and the 503 are
/// <see cref="AmbitionReportPdfControllerTests"/>', and what the file holds with no request is
/// <see cref="AmbitionReportPdfForProjectsTests"/>', which run everywhere.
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

    /// <summary>How many sheets the file has.</summary>
    private static int Sheets(byte[] pdf) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheFileMadeWithNoRequest_HasTheRoutesNameAndPageCount()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await RequireChromiumAsync();

        var harness = new E2eHarness("ReportPdfNoRequest");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await deadline.BoundAsync("filing two ambitions with landed work",
                () => AmbitionPrintViewTests.SeedPrintedReportAsync(baseUrl, harness.Services, "client"));

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(CaseBudgetSeconds) };
            var project = JsonSerializer.Deserialize<ProjectDto[]>(await http.GetStringAsync("/api/projects"), Web)!
                .OrderBy(p => p.Key).First();

            // Whole seconds, which the route keeps too, around the work the seed has just landed.
            var now = DateTimeOffset.UtcNow;
            var to = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero).AddSeconds(1);
            var from = to.AddDays(-13);
            const int offsetMinutes = 120;

            // A scope with no request behind it, as a job has. The bounds are handed over in another
            // offset, which Postgres takes only once they are said in UTC.
            await using var scope = harness.Services.CreateAsyncScope();
            var pdfs = scope.ServiceProvider.GetRequiredService<ReportPdf>();
            var file = await deadline.BoundAsync("printing with no request", () => pdfs.ForProjectsAsync(
                [project.Id], from.ToOffset(TimeSpan.FromMinutes(offsetMinutes)), to.ToOffset(TimeSpan.FromMinutes(offsetMinutes)),
                offsetMinutes, "client", default));

            if (file.Sentence is ReportPrinter.NoBrowserSentence or ReportPrinter.NoBundleSentence)
                throw new SkipException(file.Sentence);

            Assert.True(file.Made, file.Sentence);
            Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(file.Pdf!, 0, 5));
            Assert.Equal($"{project.Name} progress {AmbitionProgress.DayOf(to, offsetMinutes):yyyy-MM-dd}.pdf", file.FileName);

            const string instant = "yyyy-MM-dd'T'HH:mm:ss'Z'";
            var query = $"projectId={project.Id}&from={from.ToString(instant, CultureInfo.InvariantCulture)}"
                + $"&to={to.ToString(instant, CultureInfo.InvariantCulture)}&offsetMinutes={offsetMinutes}&written=client";
            using var response = await deadline.BoundAsync("printing through the route", () => http.GetAsync($"/api/ambitions/report.pdf?{query}"));
            var body = await response.Content.ReadAsByteArrayAsync();

            Assert.True(response.IsSuccessStatusCode, $"{query} answered {(int)response.StatusCode}: {Encoding.UTF8.GetString(body)}");
            Assert.Equal(file.FileName, response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            Assert.True(Sheets(body) >= 2, $"the report printed on {Sheets(body)} sheet(s)");
            Assert.Equal(Sheets(body), Sheets(file.Pdf!));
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
