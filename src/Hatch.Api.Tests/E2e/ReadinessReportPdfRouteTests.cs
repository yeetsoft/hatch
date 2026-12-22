using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3844's acceptance, run against real Chromium. A project is filed over HTTP - a heading over an area with a goal,
/// a second area with a goal and a note, capabilities with verdicts, and an ambition whose capability an epic serves -
/// and <c>GET /api/readiness.pdf</c> on the real host prints it for the client and for the team. Each file is an
/// attachment that begins <c>%PDF-</c>, is named for the project and the day, runs to two sheets or more with About TRL
/// alone on the last, and holds what its reader may see and none of what it may not. <see cref="ReadinessPdf.ForProjectAsync"/>,
/// with no request, makes a file of as many sheets as the Client route's. Skips where no browser is installed or the web
/// bundle is not built, as <see cref="AmbitionReportPdfRouteTests"/> does.
/// </summary>
public class ReadinessReportPdfRouteTests
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ProjectName = "Readyfile";

    private const string Sha = "abc1234";

    private const string NoteText = "Awaiting the card processor sign-off";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>How many sheets the file has.</summary>
    private static int Sheets(byte[] pdf) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count;

    /// <summary>What a text says with every space taken out, so a wrapped line still matches, in capitals.</summary>
    private static string Squeezed(string text) => Regex.Replace(text, @"\s+", "").ToUpperInvariant();

    private sealed record Filed(int ProjectId, string AmbitionKey, string EpicKey, string Author);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheRoute_PrintsTheClientsFileAndTheTeams_AndTheFileMadeWithNoRequestHasTheClientsSheets()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await AmbitionReportPdfRouteTests.RequireChromiumAsync();

        var harness = new E2eHarness("ReadinessPdfRoute");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var filed = await deadline.BoundAsync("filing the project", () => FileAsync(baseUrl));

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(CaseBudgetSeconds) };

            // Whole seconds, a week back: every verdict filed now stands after it, so the areas moved a level.
            const string instant = "yyyy-MM-dd'T'HH:mm:ss'Z'";
            var now = DateTimeOffset.UtcNow;
            var since = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero).AddDays(-7);
            var sinceText = since.ToString(instant, CultureInfo.InvariantCulture);

            byte[]? clientBody = null;
            foreach (var written in new[] { "client", "team" })
            {
                var query = $"projectId={filed.ProjectId}&since={sinceText}&offsetMinutes=0&written={written}";
                var before = DateTime.UtcNow.Date;
                using var response = await deadline.BoundAsync($"printing the {written} file", () => http.GetAsync($"/api/readiness.pdf?{query}"));
                var after = DateTime.UtcNow.Date;
                var body = await response.Content.ReadAsByteArrayAsync();

                if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                    && Encoding.UTF8.GetString(body) is var sentence
                    && (sentence == ReportPrinter.NoBrowserSentence || sentence == ReportPrinter.NoBundleSentence))
                    throw new SkipException(sentence);

                Assert.True(response.IsSuccessStatusCode, $"{query} answered {(int)response.StatusCode}: {Encoding.UTF8.GetString(body)}");
                Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
                Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(body, 0, 5));

                // Either day, so a run across midnight holds.
                var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
                var names = new[] { before, after }.Distinct()
                    .Select(d => FileNames.Safe($"{ProjectName} readiness {d:yyyy-MM-dd}.pdf")).ToArray();
                Assert.Contains(name, names);

                using var pdf = PdfDocument.Open(body);
                var pages = pdf.GetPages().Select(p => Squeezed(p.Text)).ToArray();
                Assert.True(pages.Length >= 2, $"the {written} file printed on {pages.Length} sheet(s)");

                const string About = "ABOUTTRL";
                Assert.Contains(About, pages[^1]);
                Assert.All(pages[..^1], page => Assert.DoesNotContain(About, page));

                var text = string.Join("\n", pdf.GetPages().Select(p => p.Text));
                var squeezed = Squeezed(text);

                if (written == "client")
                {
                    clientBody = body;
                    Assert.DoesNotMatch(@"[A-Z]+-\d+", text);
                    Assert.DoesNotContain(Squeezed(filed.Author), squeezed);
                    Assert.DoesNotContain(Squeezed(Sha), squeezed);
                    Assert.DoesNotContain(Squeezed(NoteText), squeezed);
                }
                else
                {
                    // Neither file draws an area's note, so the team's holds what its capabilities and ambition draw.
                    Assert.Contains(filed.AmbitionKey, text);
                    Assert.Contains(filed.EpicKey, text);
                    Assert.Contains(Squeezed(filed.Author), squeezed);
                    Assert.Contains(Squeezed(Sha), squeezed);
                }
            }

            // A scope with no request behind it, as a job has, handed the same instant.
            await using var scope = harness.Services.CreateAsyncScope();
            var pdfs = scope.ServiceProvider.GetRequiredService<ReadinessPdf>();
            var file = await deadline.BoundAsync("printing with no request",
                () => pdfs.ForProjectAsync(filed.ProjectId, since, 0, "client", [], default));

            if (file.Sentence is ReportPrinter.NoBrowserSentence or ReportPrinter.NoBundleSentence)
                throw new SkipException(file.Sentence);

            Assert.True(file.Made, file.Sentence);
            Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(file.Pdf!, 0, 5));
            Assert.Equal(Sheets(clientBody!), Sheets(file.Pdf!));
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

    /// <summary>
    /// A project with a heading over one area that has a goal, a second area with a goal and a note, capabilities with
    /// verdicts, and an ambition whose capability an epic serves.
    /// </summary>
    private static async Task<Filed> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("RDY", ProjectName));
        var heading = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Notifications"));
        var digests = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Email digests", null, heading.Id));
        var invoicing = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new("Invoicing"));

        async Task<CapabilityDto> AddAsync(long areaId, string statement, int level) =>
            await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities", new { statement, howToTell = "Look at it", areaId, level });

        async Task<CapabilityVerdictDto> HoldsAsync(long capabilityId) =>
            await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                http, $"/api/capabilities/{capabilityId}/verdicts", new("holds", "the code", Sha));

        var first = await AddAsync(digests.Id, "A digest is sent each morning", 1);
        await AddAsync(digests.Id, "A digest can be paused", 2);
        await AddAsync(digests.Id, "A digest reads in a phone", 3);
        var raised = await AddAsync(invoicing.Id, "An invoice is raised", 1);
        await AddAsync(invoicing.Id, "An invoice is paid by card", 2);

        var ambition = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "ambition", "Digest rollout", null, null, null, null));
        var served = await PostAsync<object, CapabilityDto>(
            http, $"/api/issues/{ambition.Key}/capabilities",
            new { statement = "A digest is sent on a phone", howToTell = "Open it", areaId = digests.Id, level = 3 });

        var epic = await PostAsync<IssueCreateRequest, IssueDto>(
            http, "/api/issues", new(project.Id, "epic", "Digest mail", null, ambition.Key, null, null));
        using (var serves = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([served.Id]), Web))
            Assert.True(serves.IsSuccessStatusCode, $"PUT the serves answered {(int)serves.StatusCode}: {await serves.Content.ReadAsStringAsync()}");

        var author = (await HoldsAsync(first.Id)).Author;
        await HoldsAsync(raised.Id);
        await HoldsAsync(served.Id);

        var by = DateTime.UtcNow.AddDays(60).ToString("yyyy-MM-dd");
        foreach (var (area, level) in new[] { (digests.Id, 3), (invoicing.Id, 2) })
        {
            using var set = await http.PutAsJsonAsync($"/api/areas/{area}/goal", new { level, by }, Web);
            Assert.True(set.IsSuccessStatusCode, $"PUT the goal answered {(int)set.StatusCode}: {await set.Content.ReadAsStringAsync()}");
        }

        using (var note = await http.PutAsJsonAsync($"/api/areas/{invoicing.Id}/note", new AreaNoteRequest(NoteText), Web))
            Assert.True(note.IsSuccessStatusCode, $"PUT the note answered {(int)note.StatusCode}: {await note.Content.ReadAsStringAsync()}");

        return new Filed(project.Id, ambition.Key, epic.Key, author);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
