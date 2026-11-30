using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2892's acceptance, rendered: <c>/ambitions/print</c> at 816px wide - a
/// Letter page at 96 pixels to the inch - with print media emulated and the dark
/// theme chosen, for two ambitions with landed work. The report is put on the
/// window for the client and for the team, as a renderer would, and read live
/// once with nothing put there. The masthead's words, the chart's rows, the type
/// sizes, the page's width, the sheet's ground, the ready mark and what the page
/// asked for are read. Each run saves a screenshot, one in grayscale, and the
/// PDF Chromium prints from the page.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionPrintViewTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Letter's width, 8.5in, in CSS pixels.</summary>
    private const int PaperWidth = 816;

    private const string Ready = ".hatch-paper[data-ready=\"true\"]";

    /// <summary>The note the team wrote, under the summary.</summary>
    private const string Note = "A steady fortnight: cards are live, and refunds wait on one decision.";

    private const string QuotesShipped = "Quotes the same afternoon";
    private const string QuotesStory = "A clerk sends a quote from the counter";
    private const string ReceiptsOpen = "Receipts a customer can find";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    /// <summary>The sheet as it stands, read in one script so it is one moment. <c>spills</c> names anything drawn past either side of the sheet.</summary>
    private const string MeasureScript = """
        () => {
          const sheet = document.querySelector('.hatch-paper');
          const edge = sheet.getBoundingClientRect();
          const all = [...sheet.querySelectorAll('*')].filter((el) => !el.closest('.hatch-visually-hidden'));
          const size = (el) => parseFloat(getComputedStyle(el).fontSize);
          const named = (el) => `${el.tagName.toLowerCase()}.${el.getAttribute('class')} "${el.textContent.trim().slice(0, 40)}"`;
          const smallest = (selector) => {
            const found = [...sheet.querySelectorAll(selector)];
            return found.length === 0 ? null : Math.min(...found.map(size));
          };
          const text = (selector) => sheet.querySelector(selector)?.textContent ?? null;
          const logo = sheet.querySelector('.hatch-ambition-report-logo img');
          const now = new Date();
          return {
            ready: sheet.getAttribute('data-ready'),
            theme: document.documentElement.getAttribute('data-theme'),
            storedTheme: localStorage.getItem('hatch.theme'),
            kicker: text('.hatch-ambition-report-kicker'),
            title: text('.hatch-ambition-report-title'),
            date: text('.hatch-ambition-report-date'),
            period: text('.hatch-ambition-report-period'),
            year: now.getFullYear(),
            day: now.getDate(),
            logoLoaded: logo ? logo.complete && logo.naturalWidth > 0 : null,
            epicRows: sheet.querySelectorAll('.hatch-ambition-lane__epic, .hatch-ambition-lane__epics').length,
            lanes: sheet.querySelectorAll('.hatch-ambition-lane').length,
            cards: sheet.querySelectorAll('.hatch-ambition-card').length,
            tallestCard: Math.max(0, ...[...sheet.querySelectorAll('.hatch-ambition-card')].map((c) => c.getBoundingClientRect().height)),
            presses: [...document.querySelectorAll('a, button, select, input')].map(named),
            chrome: document.querySelectorAll('.hatch-topbar, .hatch-app, .hatch-page-header, .hatch-ambition-report-toolbar').length,
            summary: smallest('.hatch-ambition-report-summary'),
            note: smallest('.hatch-ambition-report-note__text'),
            releaseNote: smallest('.hatch-ambition-landed__note :is(p, li, td, th, strong)'),
            cardSummary: smallest('.hatch-ambition-card__summary'),
            small: all
              .filter((el) => [...el.childNodes].some((n) => n.nodeType === Node.TEXT_NODE && n.textContent.trim() !== ''))
              .filter((el) => size(el) < 11.99)
              .map((el) => `${named(el)} at ${size(el)}px`),
            sheetWidth: edge.width,
            spills: all
              .filter((el) => {
                const r = el.getBoundingClientRect();
                return r.width > 0 && (r.right > edge.right + 0.5 || r.left < edge.left - 0.5);
              })
              .map((el) => { const r = el.getBoundingClientRect(); return `${named(el)} from ${r.left} to ${r.right}`; }),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            ground: getComputedStyle(sheet).backgroundColor,
            bodyGround: getComputedStyle(document.body).backgroundColor,
            shadow: getComputedStyle(sheet).boxShadow,
            band: getComputedStyle(sheet, '::before').content,
            definitions: [...sheet.querySelectorAll('.hatch-ambition-report-definitions dt')].map((d) => d.textContent),
            keys: sheet.querySelectorAll('.hatch-ambition-lane__key').length,
            waiting: [...sheet.querySelectorAll('.hatch-ambition-card__dot-word')].map((w) => w.textContent),
            words: sheet.textContent,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_DrawsTheInjectedReportForTheClient() => RunAsync("AmbitionPrintClient", "client", injected: true);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_DrawsTheInjectedReportForTheTeam() => RunAsync("AmbitionPrintTeam", "team", injected: true);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_ReadsTheReportItselfWhereNoneIsInjected() => RunAsync("AmbitionPrintLive", "client", injected: false);

    private async Task RunAsync(string name, string reader, bool injected)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var report = await deadline.BoundAsync("filing two ambitions with landed work", () => SeedAsync(baseUrl, harness.Services, reader));

            var reads = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, $"/ambitions/print?scope=ALP&for={reader}", async context =>
            {
                await context.AddInitScriptAsync("localStorage.setItem('hatch.theme', 'dark');");
                if (injected) await context.AddInitScriptAsync(report);
                context.Request += (_, request) =>
                {
                    var path = new Uri(request.Url).AbsolutePath;
                    if (Regex.IsMatch(path, "^/api/(me|projects|ambitions|statuses)(/|$)")) lock (reads) reads.Add(path);
                };
            }, reducedMotion: true);

            await harness.SetViewportAsync(deadline, PaperWidth, 1056);
            await deadline.BoundAsync("emulating print", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Print }));
            await harness.WaitForVisibleAsync(deadline, Ready);

            var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the sheet for the {reader}", MeasureScript);
            output.WriteLine(m.ToString());
            var label = $"ambition-print-{(injected ? reader : "live")}";
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, label)}");

            AssertPaper(m, reader == "team");

            lock (reads)
            {
                if (injected) Assert.True(reads.Count == 0, $"the injected view asked for {string.Join(", ", reads)}");
                else
                {
                    Assert.Single(reads, "/api/ambitions/report");
                    Assert.Contains("/api/statuses", reads);
                    Assert.Contains("/api/projects", reads);
                    Assert.DoesNotContain("/api/me", reads);
                }
            }

            // The paper itself: two sheets or more, the second opened by the cards.
            var pdf = Path.ChangeExtension(Path.Combine(Path.GetDirectoryName(await harness.ScreenshotAsync(deadline, $"{label}-top"))!, label), ".pdf");
            var printed = await deadline.BoundAsync("printing the page", () => harness.Page!.PdfAsync(
                new() { Path = pdf, PreferCSSPageSize = true, PrintBackground = true }));
            var sheets = Regex.Matches(Encoding.Latin1.GetString(printed), @"/Type\s*/Page\b").Count;
            output.WriteLine($"saved {pdf}, {sheets} sheets");
            Assert.True(sheets >= 2, $"the report printed on {sheets} sheet(s)");

            // Grayscale, for the eye: every coloured mark keeps a word or a shape.
            var cdp = await harness.NewCdpSessionAsync(deadline);
            await deadline.BoundAsync("emulating achromatopsia", () => cdp.SendAsync(
                "Emulation.setEmulatedVisionDeficiency", new Dictionary<string, object> { ["type"] = "achromatopsia" }));
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"{label}-grayscale")}");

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

    private static void AssertPaper(JsonElement m, bool team)
    {
        string? Text(string name) => m.GetProperty(name).GetString();
        double Number(string name) => m.GetProperty(name).GetDouble();
        string[] List(string name) => m.GetProperty(name).EnumerateArray().Select(x => x.GetString()!).ToArray();

        Assert.Equal("true", Text("ready"));

        Assert.Equal("Progress report", Text("kicker"));
        Assert.Equal("Alpha", Text("title"));
        Assert.StartsWith($"{m.GetProperty("day").GetInt32()} ", Text("date"));
        Assert.EndsWith($" {m.GetProperty("year").GetInt32()}", Text("date"));
        Assert.StartsWith("Covering ", Text("period"));
        Assert.True(m.GetProperty("logoLoaded").GetBoolean(), $"the logo was not drawn: {m}");

        Assert.Equal(2, m.GetProperty("lanes").GetInt32());
        Assert.Equal(2, m.GetProperty("cards").GetInt32());
        Assert.Equal(0, m.GetProperty("epicRows").GetInt32());
        // 9.5in, a Letter page inside its margins: a taller card could not stay whole.
        Assert.True(Number("tallestCard") <= 912, $"a card is {Number("tallestCard")}px tall");
        Assert.Empty(List("presses"));
        Assert.Equal(0, m.GetProperty("chrome").GetInt32());

        // 12pt is 16px and 9pt is 12px.
        foreach (var part in new[] { "summary", "note", "releaseNote", "cardSummary" })
            Assert.True(Number(part) >= 15.99, $"the {part} text is {Number(part)}px");
        Assert.Empty(List("small"));

        Assert.Equal(672, Number("sheetWidth"), 0.5);
        Assert.Empty(List("spills"));
        Assert.True(Number("scrollWidth") <= Number("innerWidth"), $"the page scrolls sideways: {m}");

        // Light, though dark is chosen, and the choice is left as it was.
        Assert.Equal("light", Text("theme"));
        Assert.Equal("dark", Text("storedTheme"));
        Assert.Equal("rgb(255, 255, 255)", Text("ground"));
        Assert.Equal("rgb(255, 255, 255)", Text("bodyGround"));
        Assert.Equal("none", Text("shadow"));
        Assert.Equal("none", Text("band"));

        Assert.Equal([team ? "Holds." : "Delivered.", "Likely done."], List("definitions"));
        Assert.Equal(team, m.GetProperty("keys").GetInt32() > 0);
        Assert.NotEmpty(List("waiting"));
        Assert.All(List("waiting"), w => Assert.Equal(team ? "Waiting on a person" : "Waiting on a decision", w));
        Assert.Contains(Note, Text("words"));
        // The printer's footer carries these words on every sheet; the body does not.
        Assert.DoesNotContain("Prepared with Hatch", Text("words"));
    }

    /// <summary>
    /// What the landed case files, with a second shipped epic under its second
    /// ambition so that two have landed work, a second open epic so a capability
    /// is in progress beside the ones a question holds, a sentence on each
    /// ambition, a logo and a note. Answers the script that puts the report built
    /// from the live reads on the window, in the shape the renderer writes.
    /// </summary>
    private static async Task<string> SeedAsync(string baseUrl, IServiceProvider services, string reader)
    {
        var printed = await SeedPrintedReportAsync(baseUrl, services, reader);

        // The offset is the browser's own, as the renderer gives its browser the reader's zone.
        return $"window.__hatchReport = {{ ...{ReportPrinter.Serialize(printed)}, offsetMinutes: -new Date().getTimezoneOffset() }};";
    }

    /// <summary>
    /// HA-2909's board: two ambitions, one capability delivered, a one-sentence note, a logo, and two
    /// epics shipped in the period, each with a one-sentence release note and each serving a capability
    /// so that it carries a badge. The smallest board that should print on two sheets, with the
    /// definitions on the first.
    /// </summary>
    internal static async Task<PrintedReport> SeedShortReportAsync(string baseUrl, IServiceProvider services, string reader)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        async Task<T> ReadAsync<T>(HttpResponseMessage response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri} answered {(int)response.StatusCode}: {text}");
            return JsonSerializer.Deserialize<T>(text, Web)!;
        }

        var statuses = await ReadAsync<StatusDto[]>(await http.GetAsync("/api/statuses"));
        var board = statuses.Where(s => !s.IsDeferred).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var terminal = board.First(s => s.IsTerminal);
        var implementation = board.FirstOrDefault(s => s.IsImplementation && !s.IsTerminal) ?? board[board.IndexOf(terminal) - 2];

        var alpha = await ReadAsync<ProjectDto>(await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("ALP", "Alpha"), Web));

        async Task<IssueDto> FileAsync(string type, string title, string? parent, string? description = null) =>
            await ReadAsync<IssueDto>(await http.PostAsJsonAsync(
                "/api/issues", new IssueCreateRequest(alpha.Id, type, title, description, parent, null, null), Web));

        var paying = await FileAsync("ambition", "Customers pay by card", null, "A customer pays by card, and the shop sees the money the next day.");
        var quoting = await FileAsync("ambition", "Quotes the same afternoon", null, "A customer who asks for a quote has it before the shop closes.");

        var payingCapabilities = new List<long>();
        foreach (var name in new[] { "A customer pays by card", "The shop sees the money the next day", "A refund goes back to the card" })
            payingCapabilities.Add((await ReadAsync<CapabilityDto>(await http.PostAsJsonAsync(
                $"/api/issues/{paying.Key}/capabilities", new CapabilityCreateRequest(name, "Look at it and count"), Web))).Id);
        var quotingCapabilities = new List<long>();
        foreach (var name in new[] { "A clerk sends a quote from the counter", "A customer opens the quote" })
            quotingCapabilities.Add((await ReadAsync<CapabilityDto>(await http.PostAsJsonAsync(
                $"/api/issues/{quoting.Key}/capabilities", new CapabilityCreateRequest(name, "Look at it and count"), Web))).Id);
        await ReadAsync<CapabilityVerdictDto>(await http.PostAsJsonAsync(
            $"/api/issues/{paying.Key}/capabilities/{payingCapabilities[0]}/verdicts", new CapabilityVerdictRequest("holds", "the staging flow", "aaa1111"), Web));

        var cards = await FileAsync("epic", "Card payments at the counter", paying.Key);
        var sends = await FileAsync("epic", "Quotes sent from the counter", quoting.Key);
        foreach (var (epic, serves) in new[] { (cards, payingCapabilities[0]), (sends, quotingCapabilities[0]) })
        {
            using var response = await http.PutAsJsonAsync($"/api/issues/{epic.Key}/serves", new IssueServesWriteRequest([serves]), Web);
            Assert.True(response.IsSuccessStatusCode, $"PUT /api/issues/{epic.Key}/serves answered {(int)response.StatusCode}");
        }

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

            async Task<EfHatchIssue> IssueAsync(string key)
            {
                Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
                return await db.Issues.WithKey(projectKey, number).SingleAsync();
            }

            var now = DateTimeOffset.UtcNow;
            foreach (var key in new[] { paying.Key, quoting.Key })
            {
                var ambition = await IssueAsync(key);
                ambition.StatusId = implementation.Id;
                ambition.StartedAt = now.AddDays(-60);
            }

            foreach (var (key, ago, note) in new[]
                     {
                         (cards.Key, 3, "A card payment now reaches the shop **the next day**."),
                         (sends.Key, 6, "A clerk can send a quote **from the counter**."),
                     })
            {
                var epic = await IssueAsync(key);
                epic.StatusId = terminal.Id;
                epic.ClosedAt = now.AddDays(-ago);
                epic.ReleaseNote = note;
            }

            await db.SaveChangesAsync();
        }

        using var content = new ByteArrayContent(Convert.FromBase64String(OnePixelPng));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using (var put = await http.PutAsync($"/api/projects/{alpha.Id}/logo", content))
            Assert.True(put.IsSuccessStatusCode, $"PUT the logo answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");
        using (var put = await http.PutAsJsonAsync($"/api/projects/{alpha.Id}/report-note", new ProjectReportNoteRequest(Note), Web))
            Assert.True(put.IsSuccessStatusCode, $"PUT the note answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");

        var written = DateTimeOffset.UtcNow;
        var from = written.AddDays(-13).ToString("yyyy-MM-dd'T'00:00:00'Z'");
        var report = await ReadAsync<AmbitionReportDto>(await http.GetAsync($"/api/ambitions/report?projectId={alpha.Id}&from={Uri.EscapeDataString(from)}&offsetMinutes=0"));
        var read = await ReadAsync<StatusDto[]>(await http.GetAsync("/api/statuses"));

        return new PrintedReport(
            report, read, [new PrintedProject(alpha.Key, alpha.Name, alpha.Color, $"data:image/png;base64,{OnePixelPng}")],
            IsScoped: true, ScopeKeys: [alpha.Key], Covering: "2w", Dates: null, reader, written.ToString("O"), OffsetMinutes: 0);
    }

    /// <summary>The same seed as the report object itself, which <see cref="ReportPrinterTests"/> prints.</summary>
    internal static async Task<PrintedReport> SeedPrintedReportAsync(string baseUrl, IServiceProvider services, string reader)
    {
        var landed = await AmbitionReportPageTests.SeedLandedAsync(baseUrl, services);
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        async Task<T> ReadAsync<T>(HttpResponseMessage response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri} answered {(int)response.StatusCode}: {text}");
            return JsonSerializer.Deserialize<T>(text, Web)!;
        }

        var alpha = (await ReadAsync<ProjectDto[]>(await http.GetAsync("/api/projects"))).Single();
        // A second project, so the scope in the address names some of them and is kept.
        await ReadAsync<ProjectDto>(await http.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("BET", "Beta"), Web));

        var paying = landed.Keys[AmbitionReportPageTests.TitlePaying];
        var idle = landed.Keys[AmbitionReportPageTests.TitleIdle];

        async Task<IssueDto> FileAsync(string type, string title, string parent) =>
            await ReadAsync<IssueDto>(await http.PostAsJsonAsync(
                "/api/issues", new IssueCreateRequest(alpha.Id, type, title, null, parent, null, null), Web));

        var quotes = await FileAsync("epic", QuotesShipped, idle);
        var quote = await FileAsync("story", QuotesStory, quotes.Key);
        var receipts = await FileAsync("epic", ReceiptsOpen, paying);

        var capabilities = await ReadAsync<CapabilityDto[]>(await http.GetAsync($"/api/issues/{paying}/capabilities"));
        using (var serves = await http.PutAsJsonAsync(
                   $"/api/issues/{receipts.Key}/serves", new IssueServesWriteRequest([capabilities[1].Id]), Web))
            Assert.True(serves.IsSuccessStatusCode, $"setting what the receipts epic serves answered {(int)serves.StatusCode}");

        // A question held on the refunds epic, so what it serves waits on a person.
        var refunds = landed.Keys[AmbitionReportPageTests.OpenRefunds];
        var question = await ReadAsync<CommentDto>(await http.PostAsJsonAsync(
            $"/api/issues/{refunds}/comments",
            new CommentCreateRequest(
                "Which provider should refunds go through?", "question", null,
                [new("first provider", "Cheaper", true), new("second provider", "Faster")]),
            Web));
        using (var level = await http.PutAsJsonAsync(
                   $"/api/issues/{refunds}/questions/{question.Id}/level", new QuestionLevelRequest(QuestionLevels.HoldName), Web))
            Assert.True(level.IsSuccessStatusCode, $"setting the question's level answered {(int)level.StatusCode}");

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

            async Task<EfHatchIssue> IssueAsync(string key)
            {
                Assert.True(IssueKey.TryParse(key, out var projectKey, out var number));
                return await db.Issues.WithKey(projectKey, number).SingleAsync();
            }

            var terminal = (await IssueAsync(landed.TypeKey)).StatusId;
            var open = (await IssueAsync(paying)).StatusId;
            var now = DateTimeOffset.UtcNow;
            foreach (var (key, ago) in new[] { (quotes.Key, 3), (quote.Key, 4) })
            {
                var issue = await IssueAsync(key);
                issue.StatusId = terminal;
                issue.ClosedAt = now.AddDays(-ago);
            }

            (await IssueAsync(quotes.Key)).ReleaseNote = "A quote now reaches the customer **the same afternoon**.";
            (await IssueAsync(receipts.Key)).StatusId = open;
            (await IssueAsync(paying)).Description = "A customer pays by card, and the shop sees the money the next day.";
            (await IssueAsync(idle)).Description = "A customer who asks for a quote has it before the shop closes.";

            await db.SaveChangesAsync();
        }

        var logo = Convert.FromBase64String(OnePixelPng);
        using var content = new ByteArrayContent(logo);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using (var put = await http.PutAsync($"/api/projects/{alpha.Id}/logo", content))
            Assert.True(put.IsSuccessStatusCode, $"PUT the logo answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");
        using (var put = await http.PutAsJsonAsync($"/api/projects/{alpha.Id}/report-note", new ProjectReportNoteRequest(Note), Web))
            Assert.True(put.IsSuccessStatusCode, $"PUT the note answered {(int)put.StatusCode}: {await put.Content.ReadAsStringAsync()}");

        var written = DateTimeOffset.UtcNow;
        var from = written.AddDays(-13).ToString("yyyy-MM-dd'T'00:00:00'Z'");
        var report = await ReadAsync<AmbitionReportDto>(await http.GetAsync($"/api/ambitions/report?projectId={alpha.Id}&from={Uri.EscapeDataString(from)}&offsetMinutes=0"));
        var statuses = await ReadAsync<StatusDto[]>(await http.GetAsync("/api/statuses"));

        return new PrintedReport(
            report, statuses, [new PrintedProject(alpha.Key, alpha.Name, alpha.Color, $"data:image/png;base64,{OnePixelPng}")],
            IsScoped: true, ScopeKeys: [alpha.Key], Covering: "2w", Dates: null, reader, written.ToString("O"), OffsetMinutes: 0);
    }
}
