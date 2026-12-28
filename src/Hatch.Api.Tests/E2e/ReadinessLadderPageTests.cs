using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3936's acceptance, rendered: a project's own level and stage names on the Readiness page and in its file. Run at
/// the desktop viewport in Chromium and at the <c>iPhone 14 Pro</c> profile in WebKit, against the real API serving the
/// built bundle.
///
/// <para>Three projects. <c>LAD</c> has a ladder that names level 3 and its meaning, names level 4 only, and calls
/// Concept <i>Ideas</i>; it is seeded straight into <see cref="HatchContext"/> as <see cref="ProjectDialogLadderTests"/>
/// does. <c>PLN</c> has none. <c>LNG</c> has a level and a stage named in forty characters, the longest a ladder allows.
/// The page is read alone for each, then for two together, where the shared parts go back to the house scale while each
/// area keeps its own project's words. An open area's goal, headings and level picker are read, then
/// <c>/readiness/print</c> for the client and the team, and at the desk the text of the PDF Chromium prints.</para>
/// </summary>
public class ReadinessLadderPageTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 240;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Ready = ".hatch-paper[data-ready=\"true\"]";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The longest name a ladder allows, for a level and for a stage.</summary>
    private static readonly string Long40 = "Quarterly regulatory readiness review ok";

    /// <summary>The page as it stands, read in one script so it is one moment.</summary>
    private const string ReadScript = """
        () => {
          const t = (el) => (el ? el.textContent.replace(/\s+/g, ' ').trim() : null);
          const all = (selector) => [...document.querySelectorAll(selector)];
          const rowOf = (name) => all('.hatch-readiness-row').find((r) => t(r.querySelector('.hatch-readiness-row__title'))?.startsWith(name));
          const heads = document.querySelector('.hatch-readiness-heads');
          return {
            description: t(document.querySelector('.hatch-page-header__description')),
            lead: t(document.querySelector('.hatch-readiness-lead')),
            headsShown: heads ? getComputedStyle(heads).display !== 'none' : false,
            headLabel: t(document.querySelector('.hatch-readiness-heads__trl')),
            headNames: all('.hatch-readiness-heads__name').map(t),
            headTitles: all('.hatch-readiness-heads__level').map((el) => el.getAttribute('title')),
            bands: all('.hatch-trl-band').map((b) => ({
              word: t(b.querySelector('.hatch-trl-band__word')),
              range: t(b.querySelector('.hatch-trl-band__range')),
              cls: b.className,
            })),
            rows: all('.hatch-readiness-row').map((r) => ({
              name: t(r.querySelector('.hatch-readiness-row__title')),
              stage: t(r.querySelector('.hatch-readiness-row__stage')),
              sentence: t(r.querySelector('.hatch-readiness-row__sentence')),
              bar: r.querySelector('.hatch-trl-bar')?.getAttribute('aria-label') ?? null,
            })),
            aboutLead: t(document.querySelector('.hatch-readiness-about__lead')),
            aboutColumns: all('.hatch-readiness-scale__table th[scope=col]').map(t),
            aboutRows: all('.hatch-readiness-scale__table tbody tr').map((r) => ({
              number: t(r.querySelector('.hatch-readiness-scale__number')),
              name: t(r.querySelector('.hatch-readiness-scale__name')),
              stage: t(r.querySelector('.hatch-readiness-scale__stage')),
              meaning: t(r.querySelector('.hatch-readiness-scale__meaning')),
              proof: t(r.querySelector('.hatch-readiness-scale__proof')),
            })),
            zero: t(document.querySelector('.hatch-readiness-scale__zero')),
            inner: window.innerWidth,
            scroll: document.documentElement.scrollWidth,
          };
        }
        """;

    /// <summary>
    /// Whether a long name stays in its box: the stage word in its column, the band's word in its band, each head's
    /// name in its head, and how wide the area's own name is left. A box whose words run past it is named.
    /// </summary>
    private const string FitScript = """
        () => {
          const spills = [];
          const check = (selector) => document.querySelectorAll(selector).forEach((el) => {
            const box = el.getBoundingClientRect();
            if (box.width === 0) return;
            if (el.scrollWidth > el.clientWidth + 1) spills.push(`${selector} "${el.textContent.trim().slice(0, 30)}" holds ${el.scrollWidth}px in ${el.clientWidth}px`);
            const line = el.closest('.hatch-readiness-row__line, .hatch-trl-band, .hatch-readiness-heads__level');
            if (line) {
              const edge = line.getBoundingClientRect();
              if (box.right > edge.right + 1 || box.left < edge.left - 1) spills.push(`${selector} "${el.textContent.trim().slice(0, 30)}" runs ${box.left}-${box.right} outside ${edge.left}-${edge.right}`);
            }
          });
          check('.hatch-readiness-row__stage');
          check('.hatch-trl-band__word');
          check('.hatch-readiness-heads__name');
          const name = document.querySelector('.hatch-readiness-row__name');
          return { spills, nameWidth: name ? name.getBoundingClientRect().width : 0, inner: window.innerWidth, scroll: document.documentElement.scrollWidth };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLadderNames_ReadOnThePageAndItsFile_AtTheDesktopProfile() => RunAsync("ReadinessLadderDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheLadderNames_ReadOnThePageAndItsFile_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("ReadinessLadderPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var phone = profile is not null;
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
            var ids = await deadline.BoundAsync("filing the projects", () => FileAsync(baseUrl));
            await deadline.BoundAsync("seeding the ladders", () => SeedLaddersAsync(harness.Services, ids));

            var violations = new List<string>();

            // 1. The laddered project alone: every shared part and every row in its own words.
            await harness.OpenAsync(deadline, baseUrl, "/portfolio?view=report&scope=LAD");
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-chart");
            await harness.WaitForVisibleAsync(deadline, Row("Billing"));
            var one = await ReadAsync(harness, deadline);
            await FullShot(harness, deadline, $"readiness-ladder-one-{profileName}");

            Expect(one.Description.Contains("this project’s nine levels") && one.Description.Contains("How the levels work"), $"one: the heading reads \"{one.Description}\"", violations);
            Expect(one.Lead.Contains("on the 1 to 9 scale") && Regex.IsMatch(one.Lead, @"median Level \d") && !one.Lead.Contains("TRL"), $"one: the lead reads \"{one.Lead}\"", violations);
            Expect(one.Bands.Select(b => b.Word).SequenceEqual(["Ideas", "Prototype", "Beta", "Live"]), $"one: the bands read {string.Join("|", one.Bands.Select(b => b.Word))}", violations);
            Expect(one.Bands.Select(b => b.Range).SequenceEqual(["Level 1 to 3", "Level 4 and 5", "Level 6", "Level 7 to 9"]), $"one: the ranges read {string.Join("|", one.Bands.Select(b => b.Range))}", violations);
            Expect(one.Bands[0].Cls.Contains("hatch-trl-band--concept"), "one: the Ideas band lost the Concept colour", violations);
            Expect(one.Stages.GetValueOrDefault("Billing") == "Ideas" && one.Stages.GetValueOrDefault("Partner API") == "Prototype", $"one: the rows' stages read {string.Join(", ", one.Stages.Select(kv => $"{kv.Key}={kv.Value}"))}", violations);
            Expect(one.Sentences.GetValueOrDefault("Billing")?.StartsWith("To Level 3:") == true, $"one: Billing's sentence reads \"{one.Sentences.GetValueOrDefault("Billing")}\"", violations);
            Expect(one.BarLabels.GetValueOrDefault("Billing")?.StartsWith("Level 2 of 9, Ideas;") == true, $"one: Billing's bar reads \"{one.BarLabels.GetValueOrDefault("Billing")}\"", violations);
            Expect(one.AboutLead.Contains("About Ladder project’s levels.") && one.AboutLead.Contains("It renames 2 of the nine."), $"one: About reads \"{one.AboutLead}\"", violations);
            Expect(one.AboutColumns.Contains("Level") && one.AboutColumns.Contains("What it means") && !one.AboutColumns.Contains("TRL"), $"one: About's columns are {string.Join("|", one.AboutColumns)}", violations);
            var three = one.AboutRows.FirstOrDefault(r => r.Number == "3");
            var four = one.AboutRows.FirstOrDefault(r => r.Number == "4");
            Expect(three is { Name: "Sketched", Stage: "Ideas", Meaning: "Drawn on paper by hand.", Proof: "" }, $"one: About's level 3 reads {Describe(three)}", violations);
            Expect(four is { Name: "Clickable", Proof.Length: > 0 }, $"one: About's level 4 reads {Describe(four)}", violations);
            Expect(one.Zero?.StartsWith("Level 0,") == true, $"one: the level 0 line reads \"{one.Zero}\"", violations);
            if (!phone)
            {
                Expect(one.HeadsShown && one.HeadLabel == "Level", $"one: the column head reads \"{one.HeadLabel}\"", violations);
                Expect(one.HeadNames.ElementAtOrDefault(2) == "Sketched" && one.HeadNames.ElementAtOrDefault(3) == "Clickable", $"one: the heads read {string.Join("|", one.HeadNames)}", violations);
                Expect(one.HeadTitles.ElementAtOrDefault(2) == "Drawn on paper by hand.", $"one: level 3's hover reads \"{one.HeadTitles.ElementAtOrDefault(2)}\"", violations);
            }
            else
            {
                Expect(!one.HeadsShown, "one: the column heads are drawn on a phone", violations);
            }

            // 2. An open area: its goal, its level headings and its picker.
            await harness.ClickAsync(deadline, Row("Billing"));
            await harness.WaitForVisibleAsync(deadline, ".hatch-readiness-goal__head");
            var head = await TextAsync(harness, deadline, ".hatch-readiness-goal__head");
            Expect(head.StartsWith("Level 5"), $"open: the goal reads \"{head}\"", violations);
            var gap = await TextAsync(harness, deadline, ".hatch-readiness-goal__gap");
            Expect(gap.Contains("between Level 2 and 5"), $"open: the gap reads \"{gap}\"", violations);
            var headings = await harness.EvaluateAsync<string[]>(
                deadline, "reading the level headings", "() => [...document.querySelectorAll('.hatch-readiness-detail__level-heading')].map((h) => h.textContent.trim())");
            Expect(headings.Contains("3 Sketched"), $"open: the level headings read {string.Join("|", headings)}", violations);
            await Shot(harness, deadline, $"readiness-ladder-open-{profileName}");

            await harness.ClickAsync(deadline, "button[aria-label=\"Change the goal: Billing\"]");
            const string Picker = "select[aria-label=\"Level: goal of Billing\"]";
            await harness.WaitForVisibleAsync(deadline, Picker);
            var options = await harness.EvaluateOnAsync<string[]>(
                deadline, "reading the picker", Picker, "(el) => [...el.options].map((o) => o.textContent.trim())");
            Expect(options.Contains("3 · Sketched") && options.Contains("4 · Clickable"), $"picker: the options read {string.Join("|", options)}", violations);
            await harness.SelectOptionAsync(deadline, Picker, "3");
            var meansThree = await TextAsync(harness, deadline, ".hatch-readiness-means");
            Expect(meansThree.Contains("Level 3, Ideas.") && meansThree.Contains("Drawn on paper by hand.") && !meansThree.Contains("What proves it"), $"picker: level 3 reads \"{meansThree}\"", violations);
            await harness.SelectOptionAsync(deadline, Picker, "4");
            var meansFour = await TextAsync(harness, deadline, ".hatch-readiness-means");
            Expect(meansFour.Contains("Level 4, Prototype.") && meansFour.Contains("What proves it:"), $"picker: level 4 reads \"{meansFour}\"", violations);
            await Shot(harness, deadline, $"readiness-ladder-picker-{profileName}");
            await harness.PressKeyAsync(deadline, "Escape");

            // 3. Two projects: the shared parts go back to the house scale, each area keeps its own project's words.
            await harness.GoToAsync(deadline, "/portfolio?view=report&scope=LAD,PLN");
            await harness.WaitForVisibleAsync(deadline, Row("Reports"));
            var two = await ReadAsync(harness, deadline);
            await FullShot(harness, deadline, $"readiness-ladder-two-{profileName}");
            Expect(two.Description.Contains("Technology Readiness scale") && two.Description.Contains("How TRL works"), $"two: the heading reads \"{two.Description}\"", violations);
            Expect(two.Lead.Contains("TRL scale") && two.Lead.Contains("median TRL"), $"two: the lead reads \"{two.Lead}\"", violations);
            Expect(two.Bands.Select(b => b.Word).SequenceEqual(["Concept", "Prototype", "Beta", "Live"]), $"two: the bands read {string.Join("|", two.Bands.Select(b => b.Word))}", violations);
            Expect(two.AboutLead.Contains("About TRL."), $"two: About reads \"{two.AboutLead}\"", violations);
            Expect(two.Stages.GetValueOrDefault("Billing") == "Ideas" && two.Stages.GetValueOrDefault("Reports") == "Concept", $"two: the rows' stages read {string.Join(", ", two.Stages.Select(kv => $"{kv.Key}={kv.Value}"))}", violations);
            Expect(two.Sentences.GetValueOrDefault("Billing")?.StartsWith("To Level 3:") == true && two.Sentences.GetValueOrDefault("Reports")?.StartsWith("To TRL 3:") == true, "two: a sentence did not read its own project's word", violations);
            if (!phone) Expect(two.HeadLabel == "TRL" && !two.HeadNames.Contains("Sketched"), $"two: the heads read {two.HeadLabel} {string.Join("|", two.HeadNames)}", violations);

            // 3b. The old address: /readiness lands on /portfolio with its query kept, and draws the same ladder.
            await harness.GoToAsync(deadline, "/readiness?view=report&scope=LAD");
            await harness.WaitForVisibleAsync(deadline, Row("Billing"));
            var landed = new Uri(harness.Page!.Url);
            Expect(landed.AbsolutePath == "/portfolio" && landed.Query.Contains("view=report") && landed.Query.Contains("scope=LAD"), $"old address: it landed on \"{landed.PathAndQuery}\"", violations);
            var oldRead = await ReadAsync(harness, deadline);
            Expect(oldRead.Stages.GetValueOrDefault("Billing") == "Ideas" && oldRead.Lead.Contains("on the 1 to 9 scale"), $"old address: the ladder drawn reads {string.Join(", ", oldRead.Stages.Select(kv => $"{kv.Key}={kv.Value}"))}", violations);

            // 4. A project with no ladder reads as it always did.
            await harness.GoToAsync(deadline, "/portfolio?view=report&scope=PLN");
            await harness.WaitForVisibleAsync(deadline, Row("Reports"));
            var plain = await ReadAsync(harness, deadline);
            Expect(plain.Lead.Contains("on the 1 to 9 TRL scale") && plain.Lead.Contains("median TRL"), $"plain: the lead reads \"{plain.Lead}\"", violations);
            Expect(plain.Bands.Select(b => b.Word).SequenceEqual(["Concept", "Prototype", "Beta", "Live"]) && plain.Bands[0].Range == "TRL 1 to 3", "plain: the bands changed", violations);
            Expect(plain.AboutLead.Contains("About TRL.") && plain.AboutColumns.Contains("TRL"), $"plain: About reads \"{plain.AboutLead}\"", violations);
            Expect(plain.Description.Contains("How TRL works"), $"plain: the heading reads \"{plain.Description}\"", violations);

            // 5. Names of forty characters, for a level and a stage: nothing runs out of its box.
            await harness.GoToAsync(deadline, "/portfolio?view=report&scope=LNG");
            await harness.WaitForVisibleAsync(deadline, Row("Search"));
            var fit = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the long names", FitScript);
            await FullShot(harness, deadline, $"readiness-ladder-long-{profileName}");
            var spills = fit.GetProperty("spills").EnumerateArray().Select(e => e.GetString()!).ToList();
            Expect(spills.Count == 0, $"long: {string.Join("; ", spills)}", violations);
            Expect(fit.GetProperty("scroll").GetDouble() <= fit.GetProperty("inner").GetDouble() + 0.5, $"long: the page scrolls sideways: {fit}", violations);
            if (phone) Expect(fit.GetProperty("nameWidth").GetDouble() >= 100, $"long: the area's name is left {fit.GetProperty("nameWidth").GetDouble():0}px", violations);
            var longRead = await ReadAsync(harness, deadline);
            Expect(longRead.Stages.GetValueOrDefault("Search") == Long40, $"long: the stage reads \"{longRead.Stages.GetValueOrDefault("Search")}\"", violations);

            // 6. The file, written for the client and for the team.
            foreach (var written in new[] { "client", "team" })
            {
                await harness.GoToAsync(deadline, $"/readiness/print?projectId={ids["LAD"]}&written={written}");
                await harness.WaitForVisibleAsync(deadline, Ready);
                var paper = await harness.EvaluateAsync<string>(deadline, "reading the sheet", "() => document.querySelector('.hatch-paper').innerText.replace(/\\s+/g, ' ')");
                Expect(paper.Contains("on the 1 to 9 scale") && Regex.IsMatch(paper, @"median Level \d"), $"{written} file: the lead did not say Level", violations);
                Expect(paper.Contains("About Ladder project’s levels") && paper.Contains("It renames 2 of the nine."), $"{written} file: About is not the project's own", violations);
                Expect(!paper.Contains("TRL"), $"{written} file: it still says TRL: {Around(paper, "TRL")}", violations);
                Expect(paper.Contains("SKETCHED", StringComparison.OrdinalIgnoreCase) && paper.Contains("Drawn on paper by hand."), $"{written} file: level 3's words are missing", violations);
                Expect(Regex.IsMatch(paper, @"Ideas\s*Level 1 to 3") || paper.Contains("Ideas Level 1 to 3") || paper.Contains("Ideas 1 to 3"), $"{written} file: the Ideas band or stage is missing", violations);
                if (written == "team") Expect(paper.Contains("To Level 3:"), "team file: its sentences did not say Level", violations);
                await Shot(harness, deadline, $"readiness-ladder-print-{written}-{profileName}");
            }

            Assert.True(
                violations.Count == 0,
                $"The ladder names do not read out as asked at {profileName} ({violations.Count} violation(s)):{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");

            // 7. The PDF Chromium prints, at the desk: its text is the file's.
            if (!phone) await AssertPdfAsync(baseUrl, ids["LAD"], deadline);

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

    private static string Squeezed(string text) => Regex.Replace(text, @"\s+", "").ToUpperInvariant();

    private static string Describe(object? value) => value is null ? "(none)" : JsonSerializer.Serialize(value);

    private static string Around(string text, string word)
    {
        var at = text.IndexOf(word, StringComparison.Ordinal);
        return at < 0 ? "" : text[Math.Max(0, at - 40)..Math.Min(text.Length, at + 40)];
    }

    private static async Task AssertPdfAsync(string baseUrl, int projectId, Deadline deadline)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(CaseBudgetSeconds) };
        foreach (var written in new[] { "client", "team" })
        {
            using var response = await deadline.BoundAsync($"printing the {written} file", () => http.GetAsync($"/api/readiness.pdf?projectId={projectId}&offsetMinutes=0&written={written}"));
            var body = await response.Content.ReadAsByteArrayAsync();

            if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                && Encoding.UTF8.GetString(body) is var sentence
                && (sentence == ReportPrinter.NoBrowserSentence || sentence == ReportPrinter.NoBundleSentence))
                throw new SkipException(sentence);

            Assert.True(response.IsSuccessStatusCode, $"the {written} PDF answered {(int)response.StatusCode}: {Encoding.UTF8.GetString(body)}");

            using var pdf = PdfDocument.Open(body);
            var text = Squeezed(string.Join("\n", pdf.GetPages().Select(p => p.Text)));
            Assert.Contains("ABOUTLADDERPROJECT", text);
            Assert.Contains("ITRENAMES2OFTHENINE", text);
            Assert.Contains("SKETCHED", text);
            Assert.Contains("DRAWNONPAPERBYHAND", text);
            Assert.Contains("IDEAS", text);
            Assert.DoesNotContain("TRL", text);
            Assert.DoesNotContain("ABOUTTRL", text);
        }
    }

    private static void Expect(bool ok, string violation, List<string> violations)
    {
        if (!ok) violations.Add(violation);
    }

    private static string Row(string name) => $".hatch-readiness-row__title:text-is(\"{name}\")";

    private static async Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(el) => el.textContent.replace(/\\s+/g, ' ').trim()");

    private async Task Shot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, label)}");

    private async Task FullShot(E2eHarness harness, Deadline deadline, string label) =>
        output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, label)}");

    private static Task<PageRead> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<PageRead>(deadline, "reading the page", ReadScript);

    private sealed class Band
    {
        public string Word { get; set; } = "";

        public string Range { get; set; } = "";

        public string Cls { get; set; } = "";
    }

    private sealed class RowRead
    {
        public string Name { get; set; } = "";

        public string? Stage { get; set; }

        public string? Sentence { get; set; }

        public string? Bar { get; set; }
    }

    private sealed class ScaleRow
    {
        public string Number { get; set; } = "";

        public string Name { get; set; } = "";

        public string Stage { get; set; } = "";

        public string Meaning { get; set; } = "";

        public string Proof { get; set; } = "";
    }

    private sealed class PageRead
    {
        public string Description { get; set; } = "";

        public string Lead { get; set; } = "";

        public bool HeadsShown { get; set; }

        public string? HeadLabel { get; set; }

        public string?[] HeadNames { get; set; } = [];

        public string?[] HeadTitles { get; set; } = [];

        public Band[] Bands { get; set; } = [];

        public RowRead[] Rows { get; set; } = [];

        public Dictionary<string, string?> Stages => Rows.ToDictionary(r => r.Name, r => r.Stage);

        public Dictionary<string, string?> Sentences => Rows.ToDictionary(r => r.Name, r => r.Sentence);

        public Dictionary<string, string?> BarLabels => Rows.ToDictionary(r => r.Name, r => r.Bar);

        public string AboutLead { get; set; } = "";

        public string[] AboutColumns { get; set; } = [];

        public ScaleRow[] AboutRows { get; set; } = [];

        public string? Zero { get; set; }
    }

    /// <summary>
    /// <c>LAD</c>: Partner API stands at level 4 (levels 1 to 4 hold); Billing at 2 with a goal of 5 and level 3 unchecked.
    /// <c>PLN</c>: Reports at 2, level 3 unchecked. <c>LNG</c>: Search at 2, level 3 unchecked. Returns each project's id.
    /// </summary>
    private static async Task<Dictionary<string, int>> FileAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var ids = new Dictionary<string, int>();

        async Task<long> AreaAsync(int project, string name, int holds)
        {
            var area = await PostAsync<AreaCreateRequest, AreaDto>(http, $"/api/projects/{project}/areas", new(name));
            for (var level = 1; level <= holds + 1; level++)
            {
                var cap = await PostAsync<object, CapabilityDto>(
                    http, $"/api/projects/{project}/capabilities",
                    new { statement = $"{name} works at level {level}", howToTell = "Look at it", areaId = area.Id, level });
                if (level <= holds)
                {
                    await PostAsync<CapabilityVerdictRequest, CapabilityVerdictDto>(
                        http, $"/api/capabilities/{cap.Id}/verdicts", new("holds", "the code", "abc1234"));
                }
            }

            return area.Id;
        }

        foreach (var (key, name) in new[] { ("LAD", "Ladder project"), ("PLN", "Plain project"), ("LNG", "Long project") })
        {
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new(key, name));
            ids[key] = project.Id;
        }

        await AreaAsync(ids["LAD"], "Partner API", 4);
        var billing = await AreaAsync(ids["LAD"], "Billing", 2);
        await AreaAsync(ids["PLN"], "Reports", 2);
        await AreaAsync(ids["LNG"], "Search", 2);

        using var goal = await http.PutAsJsonAsync($"/api/areas/{billing}/goal", new AreaGoalRequest(5), Web);
        Assert.True(goal.IsSuccessStatusCode, $"PUT the goal answered {(int)goal.StatusCode}: {await goal.Content.ReadAsStringAsync()}");

        return ids;
    }

    /// <summary>Writes the two ladders straight into <see cref="HatchContext"/>, as <see cref="ProjectDialogLadderTests"/> seeds its own.</summary>
    private static async Task SeedLaddersAsync(IServiceProvider services, Dictionary<string, int> ids)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
        var now = DateTimeOffset.UtcNow;

        void Add(string key, Dictionary<string, string> stages, Dictionary<string, LadderLevelDto> levels) =>
            db.ProjectLadders.Add(new EfHatchProjectLadder
            {
                ProjectId = ids[key],
                Stages = JsonSerializer.Serialize(stages, LadderWrites.Json),
                Levels = JsonSerializer.Serialize(levels, LadderWrites.Json),
                Version = 1,
                UpdatedAt = now,
                UpdatedBy = "Ada",
            });

        Add(
            "LAD",
            new() { ["concept"] = "Ideas" },
            new()
            {
                ["3"] = new(Name: "Sketched", Meaning: "Drawn on paper by hand."),
                ["4"] = new(Name: "Clickable"),
            });
        Add(
            "LNG",
            new() { ["concept"] = Long40 },
            new() { ["3"] = new(Name: Long40, Meaning: "A level named as long as a ladder allows.") });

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
