using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3836's acceptance, rendered: <b>Post to Slack on a schedule…</b> in the Readiness page's heading opens "Post
/// readiness to Slack" on the wall-off host, where the local person is the admin. Two projects, one with three areas
/// and a capability, and a workspace with two rooms that carry them are seeded through a <see cref="FakeChatProvider"/>,
/// with no Slack. In the light theme a person opens the dialog, ticks a room, leaves an area out, saves, and the dialog
/// closes with focus back on the press. In the dark theme it is opened again and finds the area left out, a second room
/// is ticked, a refused save is read under its room, <b>Post one now</b> says <i>Queued</i> under each and saves
/// nothing, and Escape returns focus. The tick for the PDF (HA-3848) is saved, found ticked on reopen in both themes,
/// and sent by <b>Post one now</b>. Run at the desk profile in Chromium and at <c>iPhone 14 Pro</c> in WebKit, where
/// each control is at least 44px tall and nothing scrolls sideways.
/// </summary>
public class ReadinessScheduleDialogTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    private const string Press = ".hatch-readiness-post";
    private const string Dialog = "[aria-modal=\"true\"]:has-text(\"Post readiness to Slack\")";
    private const string First = "spotlite-updates";
    private const string Second = "client-news";
    private const string Quiet = "quiet";
    private const string Alerts = "Alerts";
    private const string AlertsEmail = "Alerts email";
    private const string Billing = "Billing";

    private static readonly string[] Areas = [Alerts, AlertsEmail, Billing];
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSchedule_IsSetFromTheReadinessPage_AtTheDeskProfile() => RunAsync("ReadinessScheduleDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSchedule_IsSetFromTheReadinessPage_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("ReadinessSchedulePhone", "iPhone 14 Pro", DeviceProfile.IPhone14Pro);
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

            var provider = new FakeChatProvider();
            provider.Channels[FakeChatProvider.AcmeToken] =
            [
                new("C1", First, false, true),
                new("C2", Second, false, true),
                new("C3", Quiet, false, true),
            ];

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(
                deadline,
                services =>
                {
                    services.RemoveAll<IChatProvider>();
                    services.AddSingleton<IChatProvider>(provider);
                },
                secretKey: Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

            await deadline.BoundAsync("filing two projects, three areas and a workspace with three rooms", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/readiness?view=report", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, Press);

            // The bodies Post one now sends, to see what each room's post asks for.
            var posted = new List<JsonElement>();
            harness.Page!.Request += (_, request) =>
            {
                if (request.Method == "POST" && Regex.IsMatch(request.Url, @"/api/chat/rooms/\d+/readiness$"))
                    posted.Add(JsonDocument.Parse(request.PostData!).RootElement.Clone());
            };

            // The press follows Download PDF in the heading.
            var heading = await harness.EvaluateAsync<string[]>(
                deadline, "reading the heading's presses",
                "() => [...document.querySelectorAll('header button, header .hatch-btn')].map((b) => b.textContent.trim()).filter((t) => t === 'Download PDF' || t.startsWith('Post to Slack'))");
            Assert.Equal(["Download PDF", "Post to Slack on a schedule…"], heading);

            // ---- Light: open, tick a room, leave an area out, save.
            await SetThemeAsync(harness, deadline, "light");
            await OpenAsync(harness, deadline);
            var opened = await MeasureAsync(harness, deadline);
            output.WriteLine($"{profileName} light, opened: {opened}");
            Assert.Equal(2, opened.GetProperty("rooms").GetInt32());
            Assert.Equal(0, opened.GetProperty("ticked").GetInt32());
            Assert.Equal(
                [$"#{First}", $"#{Second}"],
                opened.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToList());
            Assert.Contains("Rooms come from the Chat screen", opened.GetProperty("scope").GetString());
            Assert.Equal("Chat screen", opened.GetProperty("chatLink").GetString());
            Assert.Contains("Spotlite", opened.GetProperty("carries").EnumerateArray().First().GetString());
            Assert.True(opened.GetProperty("postDisabled").GetBoolean(), "Post one now is on with no room ticked");

            await TickRoomAsync(harness, deadline, First);
            await harness.WaitForVisibleAsync(deadline, FieldSelector("Every", First));
            Assert.Equal("2", await ValueAsync(harness, deadline, FieldSelector("Every", First)));
            Assert.Equal("friday", await ValueAsync(harness, deadline, FieldSelector("On", First)));
            Assert.Equal("09:00", await ValueAsync(harness, deadline, FieldSelector("At", First)));
            Assert.Equal("Client", await PressedAsync(harness, deadline, First));
            Assert.Equal("111", await AreaTicksAsync(harness, deadline, First));
            Assert.Equal(
                ["Areas in Hive", "Areas in Spotlite"],
                await harness.EvaluateAsync<string[]>(
                    deadline, "reading the legends", "(room) => [...document.querySelectorAll(`[aria-label=\"Areas, #${room}\"] legend`)].map((l) => l.textContent)", First));
            var next = await NextPostAsync(harness, deadline, First);
            output.WriteLine($"{profileName} light: {next}");
            Assert.Matches(@"^Next post: (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{1,2} [A-Z][a-z]+( \d{4})? at \d\d:\d\d, covering what moved since .+\.$", next);

            // Unticking an area unticks those under it; one under it unticks alone; ticking one under an unticked area ticks that too.
            await harness.ClickAsync(deadline, AreaBox(First, Alerts));
            Assert.Equal("001", await AreaTicksAsync(harness, deadline, First));
            await harness.ClickAsync(deadline, AreaBox(First, AlertsEmail));
            Assert.Equal("111", await AreaTicksAsync(harness, deadline, First));
            await harness.ClickAsync(deadline, AreaBox(First, AlertsEmail));
            Assert.Equal("101", await AreaTicksAsync(harness, deadline, First));

            // The PDF is off until someone ticks it.
            Assert.False(await PdfTickedAsync(harness, deadline, First), "the PDF is ticked on a room with no schedule");
            await harness.ClickAsync(deadline, PdfBox(First));
            Assert.True(await PdfTickedAsync(harness, deadline, First));

            var fields = await MeasureAsync(harness, deadline);
            output.WriteLine($"{profileName} light, ticked: {fields}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-schedule-{profileName}-light")}");
            AssertFits(fields, phone, $"{profileName} light");

            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForFocusOnPressAsync(harness, deadline);

            var saved = (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == First).GetProperty("schedule");
            Assert.Equal(2, saved.GetProperty("every").GetInt32());
            Assert.Equal("friday", saved.GetProperty("weekday").GetString());
            Assert.Equal("09:00", saved.GetProperty("at").GetString());
            Assert.Equal("client", saved.GetProperty("written").GetString());
            Assert.Equal(1, saved.GetProperty("leaveOut").GetArrayLength());
            Assert.True(saved.GetProperty("attachPdf").GetBoolean(), "the tick for the PDF was not saved");
            var zone = await harness.EvaluateAsync<string>(deadline, "reading the browser's zone", "() => Intl.DateTimeFormat().resolvedOptions().timeZone");
            Assert.Equal(zone, saved.GetProperty("timeZone").GetString());
            Assert.Equal(JsonValueKind.Null, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Second).GetProperty("schedule").ValueKind);

            // ---- Dark: the dialog finds the area left out; a second room is ticked.
            await SetThemeAsync(harness, deadline, "dark");
            await OpenAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, FieldSelector("Every", First));
            Assert.Equal("101", await AreaTicksAsync(harness, deadline, First));
            Assert.True(await PdfTickedAsync(harness, deadline, First), "the saved tick for the PDF is off on reopen");
            Assert.Equal(1, (await MeasureAsync(harness, deadline)).GetProperty("ticked").GetInt32());

            await TickRoomAsync(harness, deadline, Second);
            await harness.WaitForVisibleAsync(deadline, FieldSelector("Every", Second));
            Assert.Equal("2", await ValueAsync(harness, deadline, FieldSelector("Every", Second)));
            Assert.Equal("111", await AreaTicksAsync(harness, deadline, Second));
            await NextPostAsync(harness, deadline, Second);

            // With every area unticked, Save and Post one now are off, and the room says why.
            foreach (var area in new[] { Alerts, Billing }) await harness.ClickAsync(deadline, AreaBox(Second, area));
            Assert.Equal("000", await AreaTicksAsync(harness, deadline, Second));
            Assert.Equal(1, await CountAsync(harness, deadline, $"{Dialog} button:text-is(\"Save\")[disabled]"));
            Assert.Equal(1, await CountAsync(harness, deadline, $"{Dialog} button:text-is(\"Post one now\")[disabled]"));
            Assert.Equal("Tick at least one area.", (await TextAsync(harness, deadline, $"{Dialog} [role=alert]")).Trim());
            foreach (var area in new[] { Billing, Alerts }) await harness.ClickAsync(deadline, AreaBox(Second, area));
            Assert.Equal("101", await AreaTicksAsync(harness, deadline, Second));
            await harness.ClickAsync(deadline, AreaBox(Second, AlertsEmail));
            Assert.Equal("111", await AreaTicksAsync(harness, deadline, Second));
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Dialog} [role=alert]"));

            var both = await MeasureAsync(harness, deadline);
            output.WriteLine($"{profileName} dark, two ticked: {both}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-schedule-{profileName}-dark")}");
            AssertFits(both, phone, $"{profileName} dark");
            Assert.False(both.GetProperty("postDisabled").GetBoolean());

            // A refused save is the server's sentence under its room; the dialog stays open and the schedule is not written.
            const string Refusal = "every must be 1, 2 or 4 weeks";
            await deadline.BoundAsync("refusing the next readiness save", () => harness.Page!.RouteAsync(
                "**/api/chat/rooms/*/readiness-schedule",
                route => route.Request.Method == "PUT"
                    ? route.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = JsonSerializer.Serialize(Refusal) })
                    : route.ContinueAsync()));
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for the refusal",
                "(words) => [...document.querySelectorAll('[aria-modal=\"true\"] .hatch-report-schedule__note')].some((n) => n.textContent.includes(words) && n.classList.contains('text-danger'))", Refusal);
            Assert.True(await harness.Page!.Locator(Dialog).IsVisibleAsync(), "the dialog closed on a refused save");
            await deadline.BoundAsync("letting saves through", () => harness.Page!.UnrouteAsync("**/api/chat/rooms/*/readiness-schedule"));
            Assert.Equal(JsonValueKind.Null, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Second).GetProperty("schedule").ValueKind);

            // Post one now says Queued under each ticked room, and saves nothing.
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Post one now\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for each room to say its sentence",
                "() => [...document.querySelectorAll('[aria-modal=\"true\"] .hatch-report-schedule__note')].filter((n) => n.textContent.trim() === 'Queued').length === 2");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"readiness-schedule-{profileName}-posted")}");
            Assert.Equal(0, await CountAsync(harness, deadline, $"{Dialog} .hatch-report-schedule__note.text-danger"));
            Assert.Equal([false, true], posted.Select(b => b.GetProperty("attachPdf").GetBoolean()).Order());
            Assert.Equal(JsonValueKind.Null, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Second).GetProperty("schedule").ValueKind);
            Assert.Equal(1, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == First).GetProperty("schedule").GetProperty("leaveOut").GetArrayLength());

            // Escape closes the dialog, writes nothing, and focus returns to the press.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await WaitForFocusOnPressAsync(harness, deadline);
            Assert.Equal(JsonValueKind.Null, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == Second).GetProperty("schedule").ValueKind);

            // In the dark theme too: the tick for the PDF is saved off, then on again, and found so on reopen.
            foreach (var attach in new[] { false, true })
            {
                await OpenAsync(harness, deadline);
                await harness.WaitForVisibleAsync(deadline, PdfBox(First));
                await harness.ClickAsync(deadline, PdfBox(First));
                await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
                await harness.WaitForHiddenAsync(deadline, Dialog);
                Assert.Equal(attach, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == First).GetProperty("schedule").GetProperty("attachPdf").GetBoolean());
                await OpenAsync(harness, deadline);
                await harness.WaitForVisibleAsync(deadline, PdfBox(First));
                Assert.Equal(attach, await PdfTickedAsync(harness, deadline, First));
                await harness.PressKeyAsync(deadline, "Escape");
                await harness.WaitForHiddenAsync(deadline, Dialog);
            }

            // Unticking a room that has a schedule removes it on Save.
            await OpenAsync(harness, deadline);
            await TickRoomAsync(harness, deadline, First);
            await harness.WaitForHiddenAsync(deadline, FieldSelector("Every", First));
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            Assert.Equal(JsonValueKind.Null, (await SchedulesAsync(baseUrl)).Single(r => r.GetProperty("channelName").GetString() == First).GetProperty("schedule").ValueKind);

            // Where no room carries a project in scope, the dialog says so and links the Chat screen.
            await deadline.BoundAsync("reading no rooms", () => harness.Page!.RouteAsync(
                "**/api/chat/readiness-schedules*",
                route => route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = "[]" })));
            await OpenAsync(harness, deadline, rooms: false);
            var none = await harness.EvaluateAsync<string[]>(
                deadline, "reading the empty dialog",
                "() => { const d = document.querySelector('[aria-modal=\"true\"]'); const a = [...d.querySelectorAll('a')].find((x) => x.textContent === 'Chat screen' && !x.closest('.hatch-report-schedule__scope')); return [d.textContent, a?.getAttribute('href') ?? '']; }");
            Assert.Contains("No room carries a project on this page yet.", none[0]);
            Assert.Equal("/chat", none[1]);
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Dialog);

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

    private static string FieldSelector(string label, string room) => $"[aria-label=\"{label}, #{room}\"]";

    private static string PdfBox(string room) => FieldSelector("Attach the PDF", room);

    private static Task<bool> PdfTickedAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.EvaluateOnAsync<bool>(deadline, "reading the tick for the PDF", PdfBox(room), "(e) => e.checked");

    private static string AreaBox(string room, string area) => $"[aria-label=\"Areas, #{room}\"] label:text-is(\"{area}\") input";

    private static async Task OpenAsync(E2eHarness harness, Deadline deadline, bool rooms = true)
    {
        await harness.ClickAsync(deadline, Press);
        await harness.WaitForVisibleAsync(deadline, Dialog);
        if (rooms) await harness.WaitForVisibleAsync(deadline, $"{Dialog} .hatch-report-schedule__room");
        else await harness.WaitForVisibleAsync(deadline, $"{Dialog} .hatch-report-schedule__scope");
        if (!rooms) await harness.WaitForFunctionAsync(deadline, "waiting for the empty read", "() => /No room carries/.test(document.querySelector('[aria-modal=\"true\"]').textContent)");
    }

    private static Task WaitForFocusOnPressAsync(E2eHarness harness, Deadline deadline) =>
        harness.WaitForFunctionAsync(
            deadline, "waiting for focus to return to the press",
            "() => document.activeElement?.classList.contains('hatch-readiness-post') === true");

    private static Task TickRoomAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.ClickAsync(deadline, $"{Dialog} .hatch-report-schedule__room:has-text(\"#{room}\") .hatch-report-schedule__tick input[type=checkbox]");

    private static Task<string> ValueAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(e) => e.value");

    private static Task<string> PressedAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.EvaluateOnAsync<string>(
            deadline, "reading Written for", FieldSelector("Written for", room), "(e) => e.querySelector('[aria-pressed=true]').textContent.trim()");

    /// <summary>Whether each of the three areas is ticked in a room's open fields, in order: "101" is the first and third.</summary>
    private static Task<string> AreaTicksAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.EvaluateAsync<string>(
            deadline, "reading the ticks",
            "([room, names]) => names.map((n) => { const l = [...document.querySelectorAll(`[aria-label=\"Areas, #${room}\"] label`)].find((x) => x.textContent.trim() === n); return !!l && l.querySelector('input').checked ? '1' : '0'; }).join('')",
            new object[] { room, Areas });

    private static Task<int> CountAsync(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    private static async Task<string> TextAsync(E2eHarness harness, Deadline deadline, string selector) =>
        await deadline.BoundAsync($"reading {selector}", () => harness.Page!.Locator(selector).First.TextContentAsync()) ?? "";

    /// <summary>The "Next post" line of a room, once the server has answered it.</summary>
    private static async Task<string> NextPostAsync(E2eHarness harness, Deadline deadline, string room)
    {
        const string read = """
            (room) => {
              const row = [...document.querySelectorAll('[aria-modal="true"] .hatch-report-schedule__room')]
                .find((r) => r.querySelector('.hatch-report-schedule__name')?.textContent.trim() === '#' + room);
              return row?.querySelector('.hatch-report-schedule-fields__next')?.textContent.trim() ?? '';
            }
            """;
        await harness.WaitForFunctionAsync(
            deadline, $"waiting for {room}'s next post", $"(room) => /covering what moved since/.test(({read})(room))", room);

        return await harness.EvaluateAsync<string>(deadline, "reading the next post", read, room);
    }

    private static Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme) =>
        harness.EvaluateAsync<bool>(
            deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);

    private const string MeasureScript = """
        () => {
          const dialog = document.querySelector('[aria-modal="true"]');
          const rooms = [...dialog.querySelectorAll('.hatch-report-schedule__room')];
          const selects = [...dialog.querySelectorAll('.hatch-report-schedule-field select')];
          const buttons = [...dialog.querySelectorAll('.hatch-modal__foot button')];
          const post = buttons.find((b) => b.textContent.trim() === 'Post one now');
          const rect = (e) => e.getBoundingClientRect();
          const panel = dialog.querySelector('.hatch-modal__body') ?? dialog;
          const ticks = [...dialog.querySelectorAll('input[type=checkbox]')];
          return {
            rooms: rooms.length,
            ticked: rooms.filter((r) => r.querySelector('.hatch-report-schedule__tick input[type=checkbox]').checked).length,
            names: rooms.map((r) => r.querySelector('.hatch-report-schedule__name').textContent.trim()),
            carries: rooms.map((r) => r.querySelector('.hatch-report-schedule__carries').textContent.trim()),
            scope: dialog.querySelector('.hatch-report-schedule__scope').textContent.trim(),
            chatLink: dialog.querySelector('.hatch-report-schedule__scope a')?.textContent ?? null,
            postDisabled: post.disabled,
            selectHeight: selects.length > 0 ? rect(selects[0]).height : null,
            tickHeight: ticks.length > 0 ? Math.min(...ticks.map((t) => rect(t.closest('label') ?? t).height)) : null,
            stacked: selects.length >= 2 ? Math.abs(rect(selects[0]).top - rect(selects[1]).top) > 4 : null,
            innerWidth: window.innerWidth,
            docScrollWidth: document.documentElement.scrollWidth,
            bodyScrollWidth: panel.scrollWidth,
            bodyClientWidth: panel.clientWidth,
            dialogRight: rect(dialog).right,
            coarse: matchMedia('(pointer: coarse)').matches,
          };
        }
        """;

    private static Task<JsonElement> MeasureAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "measuring the dialog", MeasureScript);

    /// <summary>Nothing scrolls sideways; on a phone the fields stack and each control is at least 44px tall.</summary>
    private static void AssertFits(JsonElement m, bool phone, string at)
    {
        Assert.True(m.GetProperty("docScrollWidth").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"{at}: the document scrolls sideways: {m}");
        Assert.True(m.GetProperty("bodyScrollWidth").GetDouble() <= m.GetProperty("bodyClientWidth").GetDouble() + Tolerance, $"{at}: the dialog scrolls sideways: {m}");
        Assert.True(m.GetProperty("dialogRight").GetDouble() <= m.GetProperty("innerWidth").GetDouble() + Tolerance, $"{at}: the dialog runs off the screen: {m}");

        if (!phone) return;

        Assert.True(m.GetProperty("coarse").GetBoolean(), $"{at}: the phone profile has no coarse pointer: {m}");
        Assert.True(m.GetProperty("selectHeight").GetDouble() >= 44 - Tolerance, $"{at}: a field is under 44px tall: {m}");
        Assert.True(m.GetProperty("tickHeight").GetDouble() >= 44 - Tolerance, $"{at}: a tick box is under 44px tall: {m}");
        Assert.True(m.GetProperty("stacked").GetBoolean(), $"{at}: the fields did not stack: {m}");
    }

    /// <summary>
    /// Files Spotlite with Alerts, Alerts email under it and Billing, and a capability at level 3 under an ambition in
    /// Billing, so a readiness post has something to say; files Hive with no area; binds both to a workspace; and sets
    /// up three rooms, two that carry the projects and one that carries none.
    /// </summary>
    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var spotlite = await PostAsync(http, "/api/projects", new ProjectCreateRequest("SPO", "Spotlite"));
        var hive = await PostAsync(http, "/api/projects", new ProjectCreateRequest("BEE", "Hive"));
        var spotliteId = spotlite.GetProperty("id").GetInt32();

        var alerts = await PostAsync(http, $"/api/projects/{spotliteId}/areas", new AreaCreateRequest(Alerts));
        await PostAsync(http, $"/api/projects/{spotliteId}/areas", new AreaCreateRequest(AlertsEmail, ParentId: alerts.GetProperty("id").GetInt64()));
        var billing = await PostAsync(http, $"/api/projects/{spotliteId}/areas", new AreaCreateRequest(Billing));
        var ambition = await PostAsync(http, "/api/issues", new IssueCreateRequest(spotliteId, "ambition", "Bill partners", null, null, null, null));
        await PostAsync(
            http, $"/api/issues/{ambition.GetProperty("key").GetString()}/capabilities",
            new { statement = "A partner is billed once a month", howToTell = "Count the invoices", areaId = billing.GetProperty("id").GetInt64(), level = 3 });

        var workspace = await PostAsync(http, "/api/chat/workspaces", new { token = FakeChatProvider.AcmeToken });
        var workspaceId = workspace.GetProperty("id").GetInt32();
        using (var bound = await http.PutAsJsonAsync(
            $"/api/chat/workspaces/{workspaceId}/projects", new { projectIds = new[] { spotliteId, hive.GetProperty("id").GetInt32() } }, Web))
            Assert.True(bound.IsSuccessStatusCode, $"binding the projects answered {(int)bound.StatusCode}: {await bound.Content.ReadAsStringAsync()}");

        await PostAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C1", First, false, false, false, false, true, null));
        await PostAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C2", Second, true, false, false, false, true, null));
        await PostAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C3", Quiet, false, false, false, false, false, null));
    }

    private static async Task<JsonElement> PostAsync(HttpClient http, string path, object body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");

        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<List<JsonElement>> SchedulesAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var text = await http.GetStringAsync("/api/chat/readiness-schedules");

        return [.. JsonDocument.Parse(text).RootElement.EnumerateArray().Select(e => e.Clone())];
    }
}
