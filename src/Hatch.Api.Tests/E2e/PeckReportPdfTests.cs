using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3096's acceptance, in a real browser: Mary presses Download PDF in the Send it panel on the
/// client's version of her list's report, and the file that comes carries every delivered todo's
/// title and the ticket she shipped, none of the todo she left out of the report, and is named for
/// the list and the period's last day. Pressed at 1280px wide and at the <c>iPhone 14 Pro</c>
/// profile, as <see cref="AmbitionReportDownloadTests"/> presses the board's two ways. The words are
/// read with PdfPig, as <see cref="ReportPrinterTests"/> reads a stub page.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckReportPdfTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string PersonName = "Mary Peck";

    private const string ListKey = "PDFL";

    private const string ListName = "Clients";

    private const string ProjectKey = "ENG";

    private const string Delivered = "Repaint the gate";

    private const string LeftOut = "A private note";

    private const string FiledTodo = "Send it to engineering";

    private const string TicketTitle = "Mend the latch";

    private const string PressSelector = ".peck-client-pdf";

    /// <summary>Runs in the page: the project, the list, three todos - one done, one left out and done, one filed - the filed one's
    /// ticket moved to a terminal column, and every status this took.</summary>
    private const string SeedScript = """
        async ([key, projectKey]) => {
          const call = async (method, path, body) => {
            const init = { method, headers: { 'Content-Type': 'application/json' } };
            if (body !== undefined) init.body = JSON.stringify(body);
            const response = await fetch(path, init);
            return { status: response.status, json: await response.json().catch(() => null) };
          };

          const statuses = [];
          statuses.push((await call('POST', '/api/projects', { key: projectKey, name: 'Engineering' })).status);
          statuses.push((await call('POST', '/api/lists', { key, name: 'Clients' })).status);

          const deliver = await call('POST', `/api/lists/${key}/todos`, { title: 'Repaint the gate' });
          statuses.push(deliver.status);
          const leaveOut = await call('POST', `/api/lists/${key}/todos`, { title: 'A private note' });
          statuses.push(leaveOut.status);
          const file = await call('POST', `/api/lists/${key}/todos`, { title: 'Send it to engineering' });
          statuses.push(file.status);

          statuses.push((await call('PUT', `/api/todos/${deliver.json.key}/state`, { state: 'done' })).status);
          statuses.push((await call('PATCH', `/api/issues/${leaveOut.json.key}`, { leftOutOfReport: true })).status);
          statuses.push((await call('PUT', `/api/todos/${leaveOut.json.key}/state`, { state: 'done' })).status);

          const filed = await call('POST', '/api/todos/changes', {
            changes: [{ id: crypto.randomUUID(), kind: 'file', todo: file.json.key, project: projectKey, type: 'task', title: 'Mend the latch' }],
          });
          statuses.push(filed.status);
          const ticketKey = filed.json.results[0].key;

          const columns = await call('GET', '/api/statuses');
          statuses.push(columns.status);
          const done = columns.json.find((s) => s.isTerminal);

          statuses.push((await call('POST', `/api/issues/${ticketKey}/move`, { statusId: done.id, afterKey: null, beforeKey: null })).status);

          return { statuses, ticketKey };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePress_DownloadsTheFile_AtTheDesktopWidth() => PressAsync("PeckReportPdfDesktop", null, (1280, 900));

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePress_DownloadsTheFile_AtThePhoneProfile() => PressAsync("PeckReportPdfPhone", DeviceProfile.IPhone14ProChromium, null);

    private async Task PressAsync(string name, DeviceProfile? profile, (int Width, int Height)? viewport)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        await AmbitionReportPdfRouteTests.RequireChromiumAsync();

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);
            var mary = await SignedOut.AddPersonAsync(harness, deadline, PersonName, PersonRole.User);

            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            if (viewport is { } size) await harness.SetViewportAsync(deadline, size.Width, size.Height);
            await SignedOut.SignInAsync(harness, deadline, mary, "the phone");

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "seeding the list and its ticket", SeedScript, new object[] { ListKey, ProjectKey });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.InRange(status.GetInt32(), 200, 204));
            var ticketKey = seeded.GetProperty("ticketKey").GetString()!;

            // A range well inside the 366-day limit, with a last day that does not depend on the day the case runs.
            var to = DateTime.UtcNow.Date.AddDays(1);
            var from = to.AddDays(-30);
            var lastDay = to.ToString("yyyy-MM-dd");
            var expectedName = $"{ListName} report {lastDay}.pdf";

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report?from={from:yyyy-MM-dd}&to={lastDay}&for=client");
            await harness.WaitForVisibleAsync(deadline, PressSelector);
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "peck-report-pdf-before"));

            var download = await deadline.BoundAsync(
                "downloading the PDF", () => harness.Page!.RunAndWaitForDownloadAsync(() => harness.ClickAsync(deadline, PressSelector)));

            Assert.Equal(expectedName, download.SuggestedFilename);

            var path = await download.PathAsync();
            Assert.NotNull(path);
            var bytes = await File.ReadAllBytesAsync(path!);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
            var text = string.Join("\n", Enumerable.Range(1, pdf.NumberOfPages).Select(i => pdf.GetPage(i).Text));

            Assert.Contains(Delivered, text);
            Assert.Contains(ticketKey, text);
            Assert.Contains(TicketTitle, text);
            Assert.DoesNotContain(LeftOut, text);
            Assert.DoesNotContain(FiledTodo, text);

            output.WriteLine($"downloaded: {download.SuggestedFilename} ({bytes.Length} bytes) at {(profile is null ? $"{viewport!.Value.Width}px" : profile.Device)}");
            output.WriteLine("screenshot: " + await harness.ScreenshotAsync(deadline, "peck-report-pdf-after"));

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
}
