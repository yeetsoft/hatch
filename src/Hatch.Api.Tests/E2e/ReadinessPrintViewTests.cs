using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3829's acceptance, rendered: <c>/readiness/print</c> at 816px wide - a Letter page at 96 pixels to the inch -
/// with print media emulated and the dark theme chosen. A full read is put on the window, as a renderer would, and drawn
/// for the client and for the team; a second run files a real project and lets the page read it for itself, whole and
/// with an area left out; a third opens the client's file at the phone profile in screen media. What the page draws, its
/// type sizes, its width, its ground, its dots, its ready mark and what it asked the network for are read in the browser;
/// where a row, a goal and a heading fall on the sheets is read from the PDF Chromium prints from the page, because
/// emulated print media does not paginate the document the browser measures. Each run saves a screenshot, one in
/// grayscale, and the PDF.
/// </summary>
public class ReadinessPrintViewTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Letter's width, 8.5in, in CSS pixels.</summary>
    private const int PaperWidth = 816;

    private const string Ready = ".hatch-paper[data-ready=\"true\"]";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The sheet as it stands, read in one script so it is one moment.</summary>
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
          const words = (el) => (el?.innerText ?? '').replace(/\s+/g, ' ').trim();
          const look = (el) => {
            const own = getComputedStyle(el);
            const after = getComputedStyle(el, '::after');
            return [own.borderRadius, own.borderStyle, own.backgroundColor, own.backgroundImage, own.transform, own.boxShadow, after.content, after.transform].join(' | ');
          };
          return {
            ready: sheet.getAttribute('data-ready'),
            theme: document.documentElement.getAttribute('data-theme'),
            storedTheme: localStorage.getItem('hatch.theme'),
            title: words(sheet.querySelector('.hatch-ambition-report-title > span:last-child')),
            kicker: words(sheet.querySelector('.hatch-ambition-report-kicker')),
            date: words(sheet.querySelector('.hatch-ambition-report-date')),
            lead: words(sheet.querySelector('.hatch-readiness-lead')),
            goalLabels: [...sheet.querySelectorAll('.hatch-readiness-goalline__label')].map(words),
            metWords: [...sheet.querySelectorAll('.hatch-readiness-goal__met')].map(words),
            rows: sheet.querySelectorAll('.hatch-readiness-row').length,
            goals: sheet.querySelectorAll('.hatch-readiness-goal--paper').length,
            presses: sheet.querySelectorAll('button, a, details, [role=button], select, input').length,
            chrome: document.querySelectorAll('.hatch-topbar, .hatch-app, .hatch-page-header').length,
            goalHead: smallest('.hatch-readiness-goal__head'),
            moved: smallest('.hatch-readiness-sheet__moved li'),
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
            // A box whose own words run past it: a word broken or crossing into the next cell. A dot holds no words: the
            // stopped one's stroke is meant to run past its ring.
            overflowing: all
              .filter((el) => !['inline', 'contents'].includes(getComputedStyle(el).display) && !el.matches('.hatch-trl-dot') && el.clientWidth > 0 && el.scrollWidth > el.clientWidth + 1)
              .map((el) => `${named(el)} is ${el.clientWidth}px wide and holds ${el.scrollWidth}px`),
            innerWidth: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            ground: getComputedStyle(sheet).backgroundColor,
            bodyGround: getComputedStyle(document.body).backgroundColor,
            shadow: getComputedStyle(sheet).boxShadow,
            allDots: sheet.querySelectorAll('.hatch-trl-dot').length,
            rowDots: sheet.querySelectorAll('.hatch-readiness-dots').length,
            legendDots: [...sheet.querySelectorAll('.hatch-readiness-legend .hatch-trl-dot')].map(look),
            legendGaps: sheet.querySelectorAll('.hatch-readiness-legend__gap').length,
            about: sheet.querySelectorAll('.hatch-readiness-about').length,
            words: words(sheet),
          };
        }
        """;

    /// <summary>
    /// Every unit the paper must not part, in the document's order, as its text nodes with the spaces taken out so the
    /// PDF's own words can be searched for them: a chart row, a goal block, a capability, a moved line and the
    /// headings. <c>keep</c> is set where the unit must stand on the sheet of the one after it: a heading, and a
    /// top-level area with areas under it.
    /// </summary>
    private const string UnitsScript = """
        () => {
          const sheet = document.querySelector('.hatch-paper');
          const leaves = (el) => {
            const found = [];
            const walk = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
            while (walk.nextNode()) {
              // What a screen reader hears and nobody sees is not on the paper.
              if (walk.currentNode.parentElement.closest('.hatch-visually-hidden')) continue;
              const text = walk.currentNode.textContent.replace(/\s+/g, '');
              if (text.length >= 5) found.push(text);
            }
            return found;
          };
          const headings = '.hatch-readiness-sheet__heading, .hatch-readiness-sheet__area-name';
          const els = [...sheet.querySelectorAll(
            `.hatch-readiness-row, .hatch-readiness-goal--paper, ${headings}, .hatch-readiness-sheet__moved li, .hatch-readiness-sheet__none, .hatch-readiness-detail__cap`)];
          const kind = (el) =>
            el.matches('.hatch-readiness-row') ? 'row' : el.matches('.hatch-readiness-goal--paper') ? 'goal' : el.matches(headings) ? 'heading' : 'line';
          const units = els.map((el, i) => {
            const next = els[i + 1];
            const row = el.matches('.hatch-readiness-row');
            const keep = el.matches(headings) || el.matches('.hatch-readiness-row--heading')
              || (row && !el.classList.contains('hatch-readiness-row--under') && !!next?.classList.contains('hatch-readiness-row--under'));
            const group = el.matches(headings) ? el.closest('.hatch-readiness-sheet__area, .hatch-readiness-sheet__part') : sheet;
            return {
              kind: kind(el),
              what: `${kind(el)} "${el.textContent.trim().slice(0, 30)}"`,
              leaves: leaves(el),
              keep: keep && !!next && group.contains(next),
            };
          });
          return { units };
        }
        """;

    /// <summary>The sheet's reflow at a phone's width: the tracks of the grids the paper sets, and how tall its rows are.</summary>
    private const string ReflowScript = """
        () => {
          const sheet = document.querySelector('.hatch-paper');
          const tracks = (selector) => {
            const el = sheet.querySelector(selector);
            return el ? getComputedStyle(el).gridTemplateColumns.split(' ').length : 0;
          };
          return {
            viewport: window.innerWidth,
            sheetWidth: sheet.getBoundingClientRect().width,
            top: tracks('.hatch-readiness-top'),
            heads: tracks('.hatch-readiness-heads'),
            line: tracks('.hatch-readiness-row__line'),
            tallest: Math.max(0, ...[...sheet.querySelectorAll('.hatch-readiness-row')].map((r) => r.getBoundingClientRect().height)),
            rows: sheet.querySelectorAll('.hatch-readiness-row').length,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_DrawsTheInjectedReadForTheClient() => RunAsync("ReadinessPrintClient", "client");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_DrawsTheInjectedReadForTheTeam() => RunAsync("ReadinessPrintTeam", "team");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_ReadsTheReadinessItselfWhereNoneIsInjected() => RunLiveAsync("ReadinessPrintLive");

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePrintView_IsNotReflowedAtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunPhoneAsync("ReadinessPrintPhone");
    }

    private async Task RunAsync(string name, string written)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            await StartAsync(harness, deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            var asked = new List<string>();
            // UTC, so the read's 10:42 is the reader's 10:42 and the lead line can be matched whole.
            await harness.OpenAsync(deadline, baseUrl, "/readiness/print", async context =>
            {
                await context.AddInitScriptAsync("localStorage.setItem('hatch.theme', 'dark');");
                await context.AddInitScriptAsync(Injection(written));
                Log(context, asked);
            }, reducedMotion: true, timezoneId: "UTC");

            await harness.SetViewportAsync(deadline, PaperWidth, 1056);
            await deadline.BoundAsync("emulating print", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Print }));
            await harness.WaitForVisibleAsync(deadline, Ready);

            var m = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring the sheet for the {written}", MeasureScript);
            output.WriteLine(m.ToString());
            var label = $"readiness-print-{written}";
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, label)}");

            AssertPaper(m, written == "team");
            AssertRead(m, written == "team");
            lock (asked) Assert.True(asked.Count == 0, $"the injected view asked for {string.Join(", ", asked)}");

            var units = await harness.EvaluateAsync<JsonElement>(deadline, "reading the chart's rows", UnitsScript);
            var pdf = await PrintAsync(harness, deadline, label);
            AssertSheets(pdf, units, expectRows: m.GetProperty("rows").GetInt32(), expectGoals: m.GetProperty("goals").GetInt32());

            // Grayscale, for the eye: every coloured mark keeps a word or a shape.
            await GrayscaleAsync(harness, deadline, label);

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

    private async Task RunLiveAsync(string name)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline);
            await StartAsync(harness, deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            var live = await deadline.BoundAsync("filing a project to read", () => FileLiveAsync(baseUrl));

            var asked = new List<string>();
            await harness.OpenAsync(deadline, baseUrl, $"/readiness/print?projectId={live.ProjectId}&written=client", context =>
            {
                Log(context, asked);
                return context.AddInitScriptAsync("localStorage.setItem('hatch.theme', 'dark');");
            }, reducedMotion: true);

            await harness.SetViewportAsync(deadline, PaperWidth, 1056);
            await deadline.BoundAsync("emulating print", () => harness.Page!.EmulateMediaAsync(new() { Media = Media.Print }));
            await harness.WaitForVisibleAsync(deadline, Ready);

            // The client's file, whole: every name, one block for each goal, no key and no person.
            var whole = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the live client file", MeasureScript);
            output.WriteLine(whole.ToString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "readiness-print-live-client")}");
            var words = whole.GetProperty("words").GetString()!;
            Assert.All([LiveHeading, LiveChild, LiveOther], part => Assert.Contains(part, words));
            Assert.Equal(2, whole.GetProperty("goals").GetInt32());
            Assert.Equal(0, whole.GetProperty("presses").GetInt32());
            Assert.Equal("true", whole.GetProperty("ready").GetString());
            Assert.Equal("rgb(255, 255, 255)", whole.GetProperty("ground").GetString());
            AssertAsked(asked);

            // The same project written for the team: its keys and its dots appear.
            await harness.GoToAsync(deadline, $"/readiness/print?projectId={live.ProjectId}&written=team");
            await harness.WaitForVisibleAsync(deadline, Ready);
            var team = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the live team file", MeasureScript);
            output.WriteLine(team.ToString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "readiness-print-live-team")}");
            Assert.Equal(5, team.GetProperty("legendDots").GetArrayLength());
            Assert.True(team.GetProperty("rowDots").GetInt32() > 0, "the team's rows carry no dots");
            Assert.Contains("abc1234", team.GetProperty("words").GetString());
            // HA-3923: the team's file marks the draft, and the client's, above, never named it.
            Assert.Contains(LiveDraft, team.GetProperty("words").GetString());
            Assert.Contains("Draft", team.GetProperty("words").GetString());
            Assert.DoesNotContain(LiveDraft, words);
            Assert.DoesNotContain("draft", words, StringComparison.OrdinalIgnoreCase);
            await harness.EvaluateOnAsync<bool>(
                deadline, "scrolling to the draft's mark", ".hatch-readiness-detail__cap-draft",
                "(el) => { el.scrollIntoView({ block: 'center' }); return true; }");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, "readiness-print-live-team-draft")}");
            AssertAsked(asked);

            // An area left out takes everything under it: its row, its goal and its children's.
            await harness.GoToAsync(deadline, $"/readiness/print?projectId={live.ProjectId}&written=client&leaveOut={live.HeadingId}");
            await harness.WaitForVisibleAsync(deadline, Ready);
            var narrowed = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the narrowed file", MeasureScript);
            output.WriteLine(narrowed.ToString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "readiness-print-live-left-out")}");
            var left = narrowed.GetProperty("words").GetString()!;
            Assert.DoesNotContain(LiveHeading, left);
            Assert.DoesNotContain(LiveChild, left);
            Assert.Contains(LiveOther, left);
            Assert.Equal(1, narrowed.GetProperty("goals").GetInt32());
            AssertAsked(asked);

            // No project named: one sentence and no sheet.
            await harness.GoToAsync(deadline, "/readiness/print");
            await harness.WaitForVisibleAsync(deadline, ".hatch-paper__message");
            var none = await harness.EvaluateAsync<JsonElement>(
                deadline, "reading the sentence",
                "() => ({ sheets: document.querySelectorAll('.hatch-paper').length, message: document.querySelector('.hatch-paper__message').textContent })");
            output.WriteLine(none.ToString());
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "readiness-print-live-none")}");
            Assert.Equal(0, none.GetProperty("sheets").GetInt32());
            Assert.Equal("Readiness is printed for one project: name one the reader can see.", none.GetProperty("message").GetString());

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

    private async Task RunPhoneAsync(string name)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14Pro);
            await StartAsync(harness, deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // Screen media, as a phone's: print is not emulated, because the one rule that reflows a chart is screen-only.
            await harness.OpenAsync(deadline, baseUrl, "/readiness/print", context => context.AddInitScriptAsync(Injection("client")), reducedMotion: true, timezoneId: "UTC");
            await harness.WaitForVisibleAsync(deadline, Ready);

            var phone = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet on the phone", ReflowScript);
            output.WriteLine($"phone {phone}");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "readiness-print-phone")}");

            // The same sheet at a desk's width, for what the phone's must equal.
            await harness.SetViewportAsync(deadline, 1280, 900);
            await harness.WaitForVisibleAsync(deadline, Ready);
            var desk = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the sheet at a desk", ReflowScript);
            output.WriteLine($"desk {desk}");
            output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, "readiness-print-phone-at-a-desk")}");

            // The rule that stacks a chart is under 721px wide: the case is only a case where the phone is under it, and the desk over.
            Assert.True(phone.GetProperty("viewport").GetInt32() <= 720, $"the phone is {phone.GetProperty("viewport")}px wide");
            Assert.True(desk.GetProperty("viewport").GetInt32() > 720, $"the desk is {desk.GetProperty("viewport")}px wide");
            Assert.Equal(672, phone.GetProperty("sheetWidth").GetDouble(), 0.5);
            Assert.Equal(672, desk.GetProperty("sheetWidth").GetDouble(), 0.5);
            foreach (var grid in new[] { "top", "heads", "line" })
            {
                Assert.True(desk.GetProperty(grid).GetInt32() > 1, $"the desk's {grid} grid has one track: {desk}");
                Assert.True(
                    phone.GetProperty(grid).GetInt32() == desk.GetProperty(grid).GetInt32(),
                    $"the {grid} grid reflows at a phone's width: {phone.GetProperty(grid).GetInt32()} tracks, not {desk.GetProperty(grid).GetInt32()}");
            }

            Assert.True(
                phone.GetProperty("tallest").GetDouble() <= desk.GetProperty("tallest").GetDouble() * 2,
                $"a row is {phone.GetProperty("tallest").GetDouble()}px tall on the phone and {desk.GetProperty("tallest").GetDouble()}px at a desk");
            Assert.Equal(desk.GetProperty("rows").GetInt32(), phone.GetProperty("rows").GetInt32());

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

    private static async Task StartAsync(E2eHarness harness, Deadline deadline)
    {
        Assert.True(
            File.Exists(E2eHarness.BundleIndex()),
            $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

        await harness.CreateDatabasesAsync(deadline);
    }

    /// <summary>
    /// Every request under <c>/api/</c> the page makes, by path with the query. The client's own log post is left out: it
    /// reads nothing, and what it carries is written to the case's output instead.
    /// </summary>
    private void Log(IBrowserContext context, List<string> asked) =>
        context.Request += (_, request) =>
        {
            var uri = new Uri(request.Url);
            if (!uri.AbsolutePath.StartsWith("/api/", StringComparison.Ordinal)) return;

            if (uri.AbsolutePath == "/api/ui-logs") output.WriteLine($"the page logged: {request.PostData}");
            else lock (asked) asked.Add(uri.PathAndQuery);
        };

    /// <summary>The live read is asked for once, and the page asks for nothing else of the readiness. Clears the log for the next page.</summary>
    private static void AssertAsked(List<string> asked)
    {
        lock (asked)
        {
            Assert.Single(asked, a => a.StartsWith("/api/readiness", StringComparison.Ordinal));
            asked.Clear();
        }
    }

    private async Task<byte[]> PrintAsync(E2eHarness harness, Deadline deadline, string label)
    {
        var directory = Path.GetDirectoryName(await harness.ScreenshotAsync(deadline, $"{label}-top"))!;
        var path = Path.Combine(directory, $"{label}.pdf");
        var printed = await deadline.BoundAsync("printing the page", () => harness.Page!.PdfAsync(
            new() { Path = path, PreferCSSPageSize = true, PrintBackground = true }));
        output.WriteLine($"saved {path}");

        return printed;
    }

    private async Task GrayscaleAsync(E2eHarness harness, Deadline deadline, string label)
    {
        var cdp = await harness.NewCdpSessionAsync(deadline);
        await deadline.BoundAsync("emulating achromatopsia", () => cdp.SendAsync(
            "Emulation.setEmulatedVisionDeficiency", new Dictionary<string, object> { ["type"] = "achromatopsia" }));
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"{label}-grayscale")}");
    }

    private static void AssertPaper(JsonElement m, bool team)
    {
        string? Text(string name) => m.GetProperty(name).GetString();
        double Number(string name) => m.GetProperty(name).GetDouble();
        string[] List(string name) => m.GetProperty(name).EnumerateArray().Select(x => x.GetString()!).ToArray();

        Assert.Equal("true", Text("ready"));
        Assert.Equal(0, m.GetProperty("chrome").GetInt32());

        // Light, though dark is chosen, and the choice is left as it was.
        Assert.Equal("light", Text("theme"));
        Assert.Equal("dark", Text("storedTheme"));
        Assert.Equal("rgb(255, 255, 255)", Text("ground"));
        Assert.Equal("rgb(255, 255, 255)", Text("bodyGround"));
        Assert.Equal("none", Text("shadow"));

        // 12pt is 16px and 9pt is 12px.
        foreach (var part in new[] { "goalHead", "moved" })
            Assert.True(Number(part) >= 15.99, $"the {part} text is {Number(part)}px");
        Assert.Empty(List("small"));

        Assert.Equal(672, Number("sheetWidth"), 0.5);
        Assert.Empty(List("spills"));
        Assert.Empty(List("overflowing"));
        Assert.True(Number("scrollWidth") <= Number("innerWidth"), $"the page scrolls sideways: {m}");

        // The dots: the team's five looks in the legend differ by more than colour, and the client has none.
        if (team)
        {
            var looks = List("legendDots");
            Assert.Equal(5, looks.Length);
            Assert.True(looks.Distinct().Count() == 5, $"two of the legend's dots look alike: {string.Join(" // ", looks)}");
            Assert.Equal(1, m.GetProperty("legendGaps").GetInt32());
        }
        else
        {
            Assert.Equal(0, m.GetProperty("allDots").GetInt32());
            Assert.Equal(0, m.GetProperty("rowDots").GetInt32());
            Assert.Empty(List("legendDots"));
        }
    }

    private static void AssertRead(JsonElement m, bool team)
    {
        var words = m.GetProperty("words").GetString()!;
        var lead = m.GetProperty("lead").GetString()!;

        Assert.Equal("Readiness", m.GetProperty("kicker").GetString());
        Assert.Equal("Alpha", m.GetProperty("title").GetString());
        Assert.Equal("22 December 2026", m.GetProperty("date").GetString());

        // The read's day, in the reader's zone, and never the word a screen uses.
        Assert.EndsWith("read 22 Dec at 10:42", lead);
        Assert.DoesNotContain("today", lead);

        var labels = m.GetProperty("goalLabels").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Contains("Goal · 1 Dec · past its date", labels);
        Assert.Contains(labels, label => label.StartsWith("Goal · 15 Jan", StringComparison.Ordinal));
        Assert.Contains(m.GetProperty("metWords").EnumerateArray().Select(x => x.GetString()), w => w!.Contains("met"));

        Assert.Equal(1, m.GetProperty("about").GetInt32());
        Assert.Contains("About TRL", words);

        string[] keys = ["ALP-12", "ALP-160", "ALP-9", "maya", "3f2a91c"];
        if (team)
        {
            Assert.All(keys, key => Assert.Contains(key, words));
            Assert.Matches(@"On the board as\s*ALP-160", words);
            Assert.Contains("Nothing is written on it.", words);
        }
        else
        {
            Assert.DoesNotMatch(@"[A-Z]+-\d+", words);
            Assert.DoesNotContain("maya", words);
            Assert.DoesNotContain("3f2a91c", words);
            Assert.Equal(0, m.GetProperty("presses").GetInt32());
        }
    }

    /// <summary>
    /// What the PDF says of the sheets: there are two or more, About TRL stands alone on the last, every row, goal block,
    /// capability and line stands whole on one, and a heading is on the sheet of what follows it. Read from the PDF's own
    /// text, per sheet, with the spaces taken out so a wrapped line still matches.
    /// </summary>
    private void AssertSheets(byte[] bytes, JsonElement units, int expectRows, int expectGoals)
    {
        using var pdf = PdfDocument.Open(bytes);
        // Capitals, since some of the sheet's words are set in them: the PDF carries the capitals it drew.
        var pages = pdf.GetPages().Select(p => Regex.Replace(p.Text, @"\s+", "").ToUpperInvariant()).ToArray();
        output.WriteLine($"{pages.Length} sheets");
        Assert.True(pages.Length >= 2, $"the file printed on {pages.Length} sheet(s)");

        const string About = "ABOUTTRL";
        Assert.Contains(About, pages[^1]);
        Assert.All(pages[..^1], page => Assert.DoesNotContain(About, page));
        Assert.StartsWith(About, pages[^1]);

        // Which sheet a text is on, by the start of it. The PDF's text order is neither a row's nor a page's own order, so a
        // unit is placed by its longest text - a summary, a sentence, a statement, which no other unit repeats - on the
        // first sheet at or after the unit before it that holds it; -1 where none does.
        static string Probe(string leaf) => leaf[..Math.Min(leaf.Length, 40)].ToUpperInvariant();

        int Find(string leaf, int from)
        {
            for (var i = from; i < pages.Length; i++)
                if (pages[i].Contains(Probe(leaf), StringComparison.Ordinal)) return i;

            return -1;
        }

        var all = units.GetProperty("units").EnumerateArray().ToArray();
        Assert.Equal(expectRows, all.Count(u => u.GetProperty("kind").GetString() == "row"));
        Assert.Equal(expectGoals, all.Count(u => u.GetProperty("kind").GetString() == "goal"));

        var cursor = 0;
        var starts = new int[all.Length];
        for (var i = 0; i < all.Length; i++)
        {
            var leaves = all[i].GetProperty("leaves").EnumerateArray().Select(x => x.GetString()!).ToArray();
            var what = all[i].GetProperty("what").GetString();
            Assert.NotEmpty(leaves);

            var anchor = leaves.MaxBy(l => l.Length)!;
            starts[i] = cursor = Find(anchor, cursor);
            Assert.True(starts[i] >= 0, $"{what} is not in the PDF's text, after the one before it");

            // The rest of its texts are on the same sheet.
            foreach (var leaf in leaves)
                Assert.True(
                    pages[starts[i]].Contains(Probe(leaf), StringComparison.Ordinal),
                    $"{what} is cut across sheets: \"{leaf}\" is not on sheet {starts[i] + 1}, where \"{anchor}\" is");
        }

        for (var i = 0; i < all.Length - 1; i++)
            if (all[i].GetProperty("keep").GetBoolean())
                Assert.True(starts[i] == starts[i + 1], $"{all[i].GetProperty("what").GetString()} is on sheet {starts[i] + 1} and what follows it, {all[i + 1].GetProperty("what").GetString()}, is on sheet {starts[i + 1] + 1}");

        output.WriteLine($"{all.Length} units, {all.Count(u => u.GetProperty("keep").GetBoolean())} held to what follows them, over {pages.Length} sheets");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The read put on the window.

    private static readonly string[] LevelNames =
        ["Idea", "Sketch", "Spike", "Prototype", "Works end to end", "Beta", "Complete and qualified", "Launched", "Proven"];

    private static string StageOf(int level) => level <= 3 ? "Concept" : level <= 5 ? "Prototype" : level == 6 ? "Beta" : "Live";

    private static object Cap(
        int id, int level, string shortName, string state = "not_checked", string stage = "not_started", bool waits = false,
        object? verdict = null, string? stoppedAt = null, string? ambition = null, object[]? servedBy = null) => new
    {
        id,
        shortName,
        name = (string?)null,
        statement = $"Statement of {shortName}",
        howToTell = $"How to tell {shortName}",
        level,
        state,
        stage,
        waitsOnPerson = waits,
        newestVerdict = verdict,
        stoppedHoldingAt = stoppedAt,
        ambitionKey = ambition,
        ambitionTitle = ambition is null ? null : "An ambition",
        servedBy = servedBy ?? [],
    };

    private static object Area(
        int id, string name, int? parentId = null, int? level = 4, int? then = null, string? movedAt = null, string? summary = null,
        object[]? capabilities = null, object? goal = null, object? stops = null, string? note = null, string? noteBy = null,
        string? noteAt = null, bool stale = false) => new
    {
        id,
        projectId = 1,
        parentId,
        name,
        summary = summary ?? $"{name} is described in a sentence of some length",
        level,
        levelName = level is { } l ? LevelNames[l - 1] : null,
        levelStage = level is { } s ? StageOf(s) : null,
        stops,
        capabilities = capabilities ?? [],
        levelThen = level is null ? (int?)null : then ?? level,
        movedAt,
        goal,
        note,
        noteBy,
        noteAt,
        noteStale = stale,
    };

    private static object Goal(int level, string? by, bool met, bool past, bool nothing, object[] gap, object? board = null) => new
    {
        level,
        levelName = LevelNames[level - 1],
        by,
        met,
        pastDate = past,
        nothingWritten = nothing,
        gap,
        board,
    };

    private static object Gap(int id, string name, int level, string stage) => new { capabilityId = id, shortName = name, level, state = "not_checked", stage };

    /// <summary>
    /// The full read, as the page's own unit tests have it, with more: a heading over two areas, a goal still ahead, one
    /// past its date, one met, an area that rose and one that fell, a note by a person and a stale one, a capability for
    /// each of the five looks, verdicts with a person and a sha, and four more headings of three areas each, so the
    /// chart runs past one sheet.
    /// </summary>
    private static object Read()
    {
        var verdict = new { id = 1, capabilityId = 20, verdict = "holds", lookedAt = "2026-12-22T09:00:00Z", sha = "3f2a91cdef", author = "maya", at = "2026-12-22T09:00:00Z" };
        var served = new object[] { new { key = "ALP-12", title = "Digest epic" } };
        var areas = new List<object>
        {
            Area(1, "Alerts", level: null, summary: "Heading summary"),
            Area(
                2, "Email alerts", parentId: 1, level: 5, then: 4, movedAt: "2026-12-20T09:00:00Z",
                note: "Waiting on legal", noteBy: "ada", noteAt: "2026-12-15T09:00:00Z",
                stops: new { level = 6, levelName = "Beta", blockers = new[] { new { capabilityId = 21, shortName = "Digest emails", state = "not_checked" } } },
                capabilities:
                [
                    Cap(20, 5, "Alerts send", "holds", "delivered", verdict: verdict),
                    Cap(21, 6, "Digest emails", stage: "building", servedBy: served, ambition: "ALP-9"),
                    Cap(22, 7, "Quiet hours", ambition: "ALP-9"),
                ],
                goal: Goal(
                    8, "2027-01-15", false, false, false,
                    [Gap(21, "Digest emails", 6, "building"), Gap(22, "Quiet hours", 7, "not_started")],
                    new { key = "ALP-160", title = "Email to launch", stage = "building" })),
            Area(
                3, "Push alerts", parentId: 1, level: 3, capabilities: [Cap(30, 3, "Push sends", stage: "planned", ambition: "ALP-77")],
                goal: Goal(5, "2026-12-01", false, true, true, [Gap(30, "Push sends", 3, "planned")])),
            Area(
                4, "Billing", level: 6, then: 7, movedAt: "2026-12-20T09:00:00Z",
                capabilities: [Cap(40, 6, "Invoices", "holds", "delivered")],
                goal: Goal(6, null, true, false, false, [])),
            Area(5, "Search", level: 2),
            // A note saved before the level last changed, and one capability of each look.
            Area(
                6, "Reports", level: 4, note: "Numbers are being checked", noteBy: "ada", noteAt: "2026-11-01T09:00:00Z", stale: true,
                capabilities:
                [
                    Cap(60, 1, "Report holds", "holds", "delivered"),
                    Cap(61, 2, "Report stopped", "does_not_hold", stoppedAt: "2026-12-10T09:00:00Z"),
                    Cap(62, 3, "Report waits", waits: true, stage: "building"),
                    Cap(63, 4, "Report in flight", stage: "in_review"),
                    Cap(64, 5, "Report not started"),
                ]),
        };

        var id = 100;
        foreach (var (heading, children) in new[]
                 {
                     ("Harbour", new[] { "north", "south", "west" }),
                     ("Quarry", new[] { "north", "south", "west" }),
                     ("Meadow", new[] { "north", "south", "west" }),
                     ("Orchard", new[] { "north", "south", "west" }),
                 })
        {
            var headingId = id++;
            areas.Add(Area(headingId, heading, level: null, summary: $"{heading} gathers three areas that are read together"));
            for (var c = 0; c < children.Length; c++)
            {
                var level = 2 + (c * 2 + heading.Length) % 6;
                areas.Add(Area(
                    id++, $"{heading} {children[c]}", parentId: headingId, level: level, then: c == 1 ? level - 1 : level,
                    movedAt: c == 1 ? "2026-12-18T09:00:00Z" : null,
                    summary: $"{heading} {children[c]} is described at some length, so that the row wraps to a second line on paper",
                    note: c == 0 ? $"The {heading.ToLowerInvariant()} lot is waiting on a supplier" : null, noteBy: c == 0 ? "ada" : null, noteAt: c == 0 ? "2026-12-19T09:00:00Z" : null,
                    capabilities: [Cap(id * 10, level, $"{heading} {children[c]} works", "holds", "delivered"), Cap(id * 10 + 1, Math.Min(9, level + 1), $"{heading} {children[c]} scales", stage: "planned")]));
            }
        }

        return new
        {
            readAt = "2026-12-22T10:42:00Z",
            since = "2026-12-07T10:00:00Z",
            basis = "chosen",
            levels = LevelNames.Select((name, i) => new
            {
                level = i + 1,
                name,
                stage = StageOf(i + 1),
                meaning = $"{name} means something",
                proof = $"{name} is proved by something",
            }).ToArray(),
            stages = new[]
            {
                new { name = "Concept", from = 1, to = 3, summary = "On paper" },
                new { name = "Prototype", from = 4, to = 5, summary = "It runs" },
                new { name = "Beta", from = 6, to = 6, summary = "People try it" },
                new { name = "Live", from = 7, to = 9, summary = "In use" },
            },
            projects = new[] { new { id = 1, key = "ALP", name = "Alpha", areas } },
        };
    }

    /// <summary>The script that puts the read on the window, in the shape the renderer writes, with the browser's own offset.</summary>
    private static string Injection(string written) =>
        "window.__hatchReadiness = { read: " + JsonSerializer.Serialize(Read(), Web) +
        ", project: { key: 'ALP', name: 'Alpha', color: '#336699', logo: null }" +
        $", written: '{written}', offsetMinutes: -new Date().getTimezoneOffset() }};";

    // ---------------------------------------------------------------------------------------------------------------
    // The live read.

    private const string LiveHeading = "Notifications";
    private const string LiveChild = "Email digests";
    private const string LiveOther = "Invoicing";
    private const string LiveDraft = "Sends itself";

    private sealed record Live(long ProjectId, long HeadingId);

    /// <summary>
    /// A project with a heading over one area that has a goal, and a second top-level area that has a goal of its own,
    /// each with capabilities and a verdict or two: what leaving the heading out must take, and what it must leave.
    /// </summary>
    private static async Task<Live> FileLiveAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("LIV", "Livework"));
        var heading = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(LiveHeading));
        var digests = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(LiveChild, null, heading.Id));
        var invoicing = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project.Id}/areas", new(LiveOther));

        async Task AddAsync(long areaId, string statement, int level, string? verdict)
        {
            var cap = await PostAsync<object, CapabilityDto>(
                http, $"/api/projects/{project.Id}/capabilities", new { statement, howToTell = "Look at it", areaId, level });
            if (verdict is not null)
                await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(http, $"/api/capabilities/{cap.Id}/verdicts", new(verdict, "the code", "abc1234"));
        }

        await AddAsync(digests.Id, "A digest is sent each morning", 1, "holds");
        await AddAsync(digests.Id, "A digest can be paused", 2, null);
        await AddAsync(digests.Id, "A digest reads in a phone", 3, null);
        await AddAsync(invoicing.Id, "An invoice is raised", 1, "holds");
        await AddAsync(invoicing.Id, "An invoice is paid by card", 2, null);

        var by = DateTime.UtcNow.AddDays(60).ToString("yyyy-MM-dd");
        foreach (var (area, level) in new[] { (digests.Id, 3), (invoicing.Id, 2) })
        {
            using var set = await http.PutAsJsonAsync($"/api/areas/{area}/goal", new { level, by }, Web);
            Assert.True(set.IsSuccessStatusCode, $"PUT the goal answered {(int)set.StatusCode}: {await set.Content.ReadAsStringAsync()}");
        }

        // A key's capability above the goal, filed after it: a draft, which only the team's file names.
        var minted = await PostAsync<CreateRunnerRequest, JsonElement>(http, "/api/runners", new CreateRunnerRequest("Marsh"));
        using var asKey = new HttpClient { BaseAddress = new Uri(baseUrl) };
        asKey.DefaultRequestHeaders.Authorization = new("Bearer", minted.GetProperty("secret").GetString());
        await PostAsync<object, CapabilityDto>(
            asKey, $"/api/projects/{project.Id}/capabilities",
            new { name = LiveDraft, statement = "A digest sends itself", howToTell = "Wait a day", areaId = digests.Id, level = 8 });

        return new Live(project.Id, heading.Id);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
