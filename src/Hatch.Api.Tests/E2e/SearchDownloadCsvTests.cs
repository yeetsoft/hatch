using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3545's acceptance, rendered: Search draws a Download CSV link on the
/// results line once hits are listed, whose address is the search's own words
/// with no <c>limit</c> and no <c>offset</c>, and which stays the same with Bulk
/// edit on. At the desktop profile the link is clicked and the file it saves is
/// opened and read against the table; at the <c>iPhone 14 Pro</c> profile the
/// line wraps, so the link is checked to be visible and the page not to scroll
/// sideways.
///
/// <para>One project and four issues, three of them sharing a word, so the
/// search matches some and not all. Each look is saved as a PNG beside the
/// case's other artifacts.</para>
/// </summary>
public class SearchDownloadCsvTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Word = "Ledger";
    private const string Link = "a.hatch-search-csv";
    private const string BulkButton = ".hatch-search-results-line button:text-is(\"Bulk edit\")";

    private static readonly string[] Titles = [$"{Word} one", $"{Word} two", $"{Word} three"];
    private const string Distractor = "Something unrelated";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The link's attributes, the keys in the table's key column, and whether the page scrolls sideways, read in one script so it is one moment.</summary>
    private const string ReadScript = """
        () => {
          const link = document.querySelector('a.hatch-search-csv');
          const rect = link ? link.getBoundingClientRect() : null;
          return {
            href: link ? link.getAttribute('href') : null,
            download: link ? link.hasAttribute('download') : false,
            title: link ? link.getAttribute('title') : null,
            visible: rect ? rect.width > 0 && rect.height > 0 : false,
            line: document.querySelector('.hatch-search-results-line')?.textContent ?? '',
            keys: [...document.querySelectorAll('tbody tr td:nth-child(2)')].map((e) => e.textContent),
            scrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Search_DownloadsTheCsvAtTheDesktopProfile() => RunAsync("SearchDownloadCsvDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task Search_DrawsTheLinkAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("SearchDownloadCsvPhone", "phone", DeviceProfile.IPhone14Pro);
    }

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
            await deadline.BoundAsync("filing a project and four issues", () => FileIssuesAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, $"/search?q={Word}");
            await harness.WaitForVisibleAsync(deadline, $"tbody td:text-is(\"{Titles[0]}\")");
            await harness.WaitForVisibleAsync(deadline, Link);

            var before = await ReadAsync(harness, deadline, "results", profileName);
            var expectedHref = $"/api/search.csv?q={Word}";
            Assert.Equal(expectedHref, before.GetProperty("href").GetString());
            Assert.True(before.GetProperty("download").GetBoolean(), "the link carries no download attribute");
            Assert.True(before.GetProperty("visible").GetBoolean(), "the link is not drawn");
            Assert.Equal("Every match, ticked or not", before.GetProperty("title").GetString());
            Assert.Contains("every match, ticked or not", before.GetProperty("line").GetString());
            Assert.Equal(Titles.Length, before.GetProperty("keys").GetArrayLength());
            AssertFits(before, profileName);

            // Bulk edit changes neither the link nor its muted words.
            await harness.ClickAsync(deadline, BulkButton);
            await harness.WaitForFunctionAsync(
                deadline,
                "waiting for Bulk edit to be on",
                "() => new URLSearchParams(location.search).get('bulk') === '1'");
            var bulk = await ReadAsync(harness, deadline, "bulk-edit-on", profileName);
            Assert.Equal(expectedHref, bulk.GetProperty("href").GetString());
            Assert.Contains("every match, ticked or not", bulk.GetProperty("line").GetString());
            AssertFits(bulk, profileName);

            if (profile is null)
            {
                var download = await deadline.BoundAsync(
                    "downloading the CSV",
                    () => harness.Page!.RunAndWaitForDownloadAsync(() => harness.ClickAsync(deadline, Link)));

                Assert.Matches("^issues-\\d{4}-\\d{2}-\\d{2}\\.csv$", download.SuggestedFilename);

                var path = await download.PathAsync();
                Assert.NotNull(path);
                var bytes = await File.ReadAllBytesAsync(path!);
                Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "the file has no byte-order mark");

                // The titles filed contain no comma or quote, so a plain split reads every row.
                var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
                    .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(string.Join(',', SearchCsv.Header), lines[0]);

                var fileKeys = lines.Skip(1).Select(l => l.Split(',')[0]).ToArray();
                var tableKeys = before.GetProperty("keys").EnumerateArray().Select(e => e.GetString()!).ToArray();
                Assert.Equal(tableKeys, fileKeys);
                Assert.DoesNotContain(lines.Skip(1), l => l.Contains(Distractor));
                output.WriteLine($"file: {string.Join(" | ", lines)}");

                output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "search-after-download"));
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

    private static void AssertFits(JsonElement read, string profileName) =>
        Assert.True(
            read.GetProperty("scrollWidth").GetDouble() <= read.GetProperty("innerWidth").GetDouble() + 0.5,
            $"the page scrolls sideways at {profileName}: {read}");

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline, string label, string profileName)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"reading the {label} look", ReadScript);
        output.WriteLine($"{profileName} {label}: {read}");
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"{label}-{profileName}")}");
        return read;
    }

    /// <summary>One project and four issues, three sharing <see cref="Word"/>, filed with the wall off.</summary>
    private static async Task FileIssuesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("CSV", "CSV"));
        foreach (var title in Titles.Append(Distractor))
            await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", title, null, null, null, null));
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
