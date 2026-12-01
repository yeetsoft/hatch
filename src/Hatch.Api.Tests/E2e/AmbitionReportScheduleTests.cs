using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-2902's acceptance, rendered: the report's <b>Share</b> menu opens "Post this report to Slack" on the wall-off
/// host, where the local person is the admin and may set a schedule. A workspace with two rooms that carry one
/// project is seeded through a <see cref="FakeChatProvider"/>, with no Slack. In the light theme a person opens the
/// dialog, ticks a room, changes <b>Every</b>, reads the "Next post" line the server worked out, saves, and the
/// dialog closes with focus back on <b>Share</b>. In the dark theme the dialog is opened again and finds the
/// schedule, a second room is ticked, and <b>Post one now</b> says the room's sentence and saves nothing. Escape
/// closes the dialog and writes nothing. Run at the desk profile in Chromium and at <c>iPhone 14 Pro</c> in
/// WebKit, where the fields stack, each control is at least 44px tall, and nothing scrolls sideways.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionReportScheduleTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>Sub-pixel layout is fractional; two boxes that touch are not overlapping.</summary>
    private const double Tolerance = 0.5;

    private const string Share = ".hatch-ambition-report-share .hatch-menu__trigger";
    private const string Dialog = "[aria-modal=\"true\"]:has-text(\"Post this report to Slack\")";
    private const string First = "#spotlite-updates";
    private const string Second = "#client-news";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSchedule_IsSetFromShare_AtTheDeskProfile() => RunAsync("AmbitionScheduleDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheSchedule_IsSetFromShare_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        return RunAsync("AmbitionSchedulePhone", "iPhone 14 Pro", DeviceProfile.IPhone14Pro);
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
                new("C1", "spotlite-updates", false, true),
                new("C2", "client-news", false, true),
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

            await deadline.BoundAsync("filing a project and a workspace with two rooms", () => SeedAsync(baseUrl));

            await harness.OpenAsync(deadline, baseUrl, "/ambitions?view=report", reducedMotion: true);
            await harness.WaitForVisibleAsync(deadline, Share);

            // ---- Light: tick a room, change Every, read the line, save.
            await SetThemeAsync(harness, deadline, "light");
            await OpenDialogAsync(harness, deadline);
            var opened = await MeasureAsync(harness, deadline);
            output.WriteLine($"{profileName} light, opened: {opened}");
            Assert.Equal(2, opened.GetProperty("rooms").GetInt32());
            Assert.Equal(0, opened.GetProperty("ticked").GetInt32());
            Assert.Equal(
                [First, Second],
                opened.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToList());
            Assert.StartsWith("The Spotlite report, as it stands when each post goes out", opened.GetProperty("scope").GetString());
            Assert.Contains("Rooms come from the Chat screen; a room carrying Spotlite is listed here.", opened.GetProperty("scope").GetString());
            Assert.Equal("Chat screen", opened.GetProperty("chatLink").GetString());
            Assert.Contains("Carries Spotlite", opened.GetProperty("carries").EnumerateArray().First().GetString());
            Assert.StartsWith("Times are in your own time zone.", opened.GetProperty("foot").GetString());
            Assert.False(opened.GetProperty("pdfTick").GetBoolean(), "an Attach the PDF tick was drawn");
            Assert.True(opened.GetProperty("postDisabled").GetBoolean(), "Post one now is on with no room ticked");

            await TickAsync(harness, deadline, First);
            await harness.WaitForVisibleAsync(deadline, FieldSelector("Every", First));
            Assert.Equal("2", await ValueAsync(harness, deadline, FieldSelector("Every", First)));
            Assert.Equal("friday", await ValueAsync(harness, deadline, FieldSelector("On", First)));
            Assert.Equal("09:00", await ValueAsync(harness, deadline, FieldSelector("At", First)));
            Assert.Equal("Client", await PressedAsync(harness, deadline, First));

            await harness.SelectOptionAsync(deadline, FieldSelector("Every", First), "4");
            var next = await NextPostAsync(harness, deadline, First);
            output.WriteLine($"{profileName} light: {next}");
            Assert.Matches(@"^Next post: (Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday) \d{1,2} [A-Z][a-z]+( \d{4})? at \d\d:\d\d, covering .+\.$", next);
            Assert.Contains("Friday", next);
            Assert.Contains("at 09:00", next);

            // The PDF tick is drawn for the ticked room, named for it, and off until it is ticked.
            await harness.WaitForVisibleAsync(deadline, PdfSelector(First));
            Assert.False(await CheckedAsync(harness, deadline, PdfSelector(First)), "the PDF tick opened ticked");
            var pdfNote = await harness.EvaluateAsync<string>(
                deadline, "reading the PDF note",
                "() => document.querySelector('[aria-modal=\"true\"] .hatch-report-schedule-attach__note').textContent.trim()");
            Assert.Contains("files:write", pdfNote);
            Assert.Equal(
                "/docs/hatch-in-slack#the-pdf",
                await harness.EvaluateAsync<string>(
                    deadline, "reading the PDF link",
                    "() => document.querySelector('[aria-modal=\"true\"] .hatch-report-schedule-attach__note a').getAttribute('href')"));
            await harness.ClickAsync(deadline, PdfSelector(First));
            Assert.True(await CheckedAsync(harness, deadline, PdfSelector(First)));

            var fields = await MeasureAsync(harness, deadline);
            output.WriteLine($"{profileName} light, ticked: {fields}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-schedule-{profileName}-light")}");
            AssertFits(fields, phone, $"{profileName} light");

            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            await harness.WaitForFunctionAsync(
                deadline, "waiting for focus to return to Share",
                "() => document.activeElement?.classList.contains('hatch-menu__trigger') && document.activeElement.closest('.hatch-ambition-report-share') !== null");

            var saved = await SchedulesAsync(baseUrl);
            var set = saved.Single(r => r.GetProperty("channelName").GetString() == "spotlite-updates").GetProperty("schedule");
            Assert.Equal(4, set.GetProperty("every").GetInt32());
            Assert.Equal("friday", set.GetProperty("weekday").GetString());
            Assert.Equal("09:00", set.GetProperty("at").GetString());
            Assert.Equal("client", set.GetProperty("writtenFor").GetString());
            Assert.True(set.GetProperty("attachPdf").GetBoolean(), "the PDF tick was not saved");
            var zone = await harness.EvaluateAsync<string>(deadline, "reading the browser's zone", "() => Intl.DateTimeFormat().resolvedOptions().timeZone");
            Assert.Equal(zone, set.GetProperty("timeZone").GetString());
            Assert.Equal(JsonValueKind.Null, saved.Single(r => r.GetProperty("channelName").GetString() == "client-news").GetProperty("schedule").ValueKind);

            // ---- Dark: the dialog is opened again and finds the schedule; Post one now saves nothing.
            await SetThemeAsync(harness, deadline, "dark");
            await OpenDialogAsync(harness, deadline);
            await harness.WaitForVisibleAsync(deadline, FieldSelector("Every", First));
            Assert.Equal("4", await ValueAsync(harness, deadline, FieldSelector("Every", First)));
            Assert.True(await CheckedAsync(harness, deadline, PdfSelector(First)), "a second look did not find the PDF tick ticked");
            Assert.Equal(1, (await MeasureAsync(harness, deadline)).GetProperty("ticked").GetInt32());

            await TickAsync(harness, deadline, Second);
            await harness.WaitForVisibleAsync(deadline, FieldSelector("Every", Second));
            Assert.Equal("2", await ValueAsync(harness, deadline, FieldSelector("Every", Second)));
            Assert.False(await CheckedAsync(harness, deadline, PdfSelector(Second)), "a room ticked for the first time started with the PDF on");
            await NextPostAsync(harness, deadline, Second);

            var both = await MeasureAsync(harness, deadline);
            output.WriteLine($"{profileName} dark, two ticked: {both}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-schedule-{profileName}-dark")}");
            AssertFits(both, phone, $"{profileName} dark");
            Assert.False(both.GetProperty("postDisabled").GetBoolean());

            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Post one now\")");
            await harness.WaitForFunctionAsync(
                deadline, "waiting for each room to say its sentence",
                "() => [...document.querySelectorAll('.hatch-report-schedule__note')].filter((n) => n.textContent.trim() !== '').length === 2");
            var sentences = await harness.EvaluateAsync<string[]>(
                deadline, "reading the rooms' sentences",
                "() => [...document.querySelectorAll('.hatch-report-schedule__note')].map((n) => n.textContent.trim())");
            output.WriteLine($"{profileName} dark, sentences: {string.Join(" | ", sentences)}");
            output.WriteLine($"saved {await harness.ScreenshotAsync(deadline, $"ambition-schedule-{profileName}-posted")}");
            // The project has no ambition, so the server says there is nothing to report; a room that had something would say Queued.
            Assert.All(sentences, s => Assert.Equal("No ambition is running in this room's projects, and none finished in this period.", s));

            // Saved nothing: the second room, ticked and posted to, has no schedule, and the first is as it was.
            var after = await SchedulesAsync(baseUrl);
            Assert.Equal(JsonValueKind.Null, after.Single(r => r.GetProperty("channelName").GetString() == "client-news").GetProperty("schedule").ValueKind);
            Assert.Equal(4, after.Single(r => r.GetProperty("channelName").GetString() == "spotlite-updates").GetProperty("schedule").GetProperty("every").GetInt32());

            // Escape closes the dialog and writes nothing: the second room stays without a schedule.
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            var escaped = await SchedulesAsync(baseUrl);
            Assert.Equal(JsonValueKind.Null, escaped.Single(r => r.GetProperty("channelName").GetString() == "client-news").GetProperty("schedule").ValueKind);

            // Unticking a room that has a schedule removes it on Save.
            await OpenDialogAsync(harness, deadline);
            await TickAsync(harness, deadline, First);
            await harness.WaitForHiddenAsync(deadline, FieldSelector("Every", First));
            await harness.ClickAsync(deadline, $"{Dialog} button:text-is(\"Save\")");
            await harness.WaitForHiddenAsync(deadline, Dialog);
            var removed = await SchedulesAsync(baseUrl);
            Assert.Equal(JsonValueKind.Null, removed.Single(r => r.GetProperty("channelName").GetString() == "spotlite-updates").GetProperty("schedule").ValueKind);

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

    private static string FieldSelector(string label, string room) => $"[aria-label=\"{label}, {room}\"]";

    /// <summary>Share, then its schedule item, then the dialog.</summary>
    private static async Task OpenDialogAsync(E2eHarness harness, Deadline deadline)
    {
        await harness.ClickAsync(deadline, Share);
        await harness.ClickAsync(deadline, ".hatch-ambition-report-share .hatch-menu__item:has-text(\"Post to Slack on a schedule\")");
        await harness.WaitForVisibleAsync(deadline, Dialog);
        await harness.WaitForVisibleAsync(deadline, $"{Dialog} .hatch-report-schedule__room");
    }

    private static Task TickAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.ClickAsync(deadline, $"{Dialog} .hatch-report-schedule__room:has-text(\"{room}\") .hatch-report-schedule__tick input[type=checkbox]");

    private static async Task<bool> CheckedAsync(E2eHarness harness, Deadline deadline, string selector) =>
        await harness.EvaluateOnAsync<bool>(deadline, $"reading {selector}", selector, "(e) => e.checked");

    /// <summary>The room's own <b>Attach the PDF</b> tick, found by its accessible name.</summary>
    private static string PdfSelector(string room) => $"{Dialog} {FieldSelector("Attach the PDF", room)}";

    private static Task<string> ValueAsync(E2eHarness harness, Deadline deadline, string selector) =>
        harness.EvaluateOnAsync<string>(deadline, $"reading {selector}", selector, "(e) => e.value");

    private static Task<string> PressedAsync(E2eHarness harness, Deadline deadline, string room) =>
        harness.EvaluateOnAsync<string>(
            deadline, "reading Written for", FieldSelector("Written for", room), "(e) => e.querySelector('[aria-pressed=true]').textContent.trim()");

    /// <summary>The "Next post" line of a room, once the server has answered it.</summary>
    private static async Task<string> NextPostAsync(E2eHarness harness, Deadline deadline, string room)
    {
        const string read = """
            (room) => {
              const row = [...document.querySelectorAll('[aria-modal="true"] .hatch-report-schedule__room')]
                .find((r) => r.querySelector('.hatch-report-schedule__name')?.textContent.trim() === room);
              return row?.querySelector('.hatch-report-schedule-fields__next')?.textContent.trim() ?? '';
            }
            """;
        await harness.WaitForFunctionAsync(
            deadline, $"waiting for {room}'s next post", $"(room) => /covering/.test(({read})(room))", room);

        return await harness.EvaluateAsync<string>(deadline, "reading the next post", read, room);
    }

    private static Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme) =>
        harness.EvaluateAsync<bool>(
            deadline, $"setting the {theme} theme", "(theme) => { document.documentElement.setAttribute('data-theme', theme); return true; }", theme);

    private const string MeasureScript = """
        () => {
          const dialog = document.querySelector('[aria-modal="true"]');
          const rooms = [...dialog.querySelectorAll('.hatch-report-schedule__room')];
          const select = dialog.querySelector('.hatch-report-schedule-field select');
          const selects = [...dialog.querySelectorAll('.hatch-report-schedule-field select')];
          const buttons = [...dialog.querySelectorAll('.hatch-modal__foot button')];
          const post = buttons.find((b) => b.textContent.trim() === 'Post one now');
          const rect = (e) => e.getBoundingClientRect();
          const panel = dialog.querySelector('.hatch-modal__body') ?? dialog;
          return {
            rooms: rooms.length,
            ticked: rooms.filter((r) => r.querySelector('.hatch-report-schedule__tick input[type=checkbox]').checked).length,
            names: rooms.map((r) => r.querySelector('.hatch-report-schedule__name').textContent.trim()),
            carries: rooms.map((r) => r.querySelector('.hatch-report-schedule__carries').textContent.trim()),
            scope: dialog.querySelector('.hatch-report-schedule__scope').textContent.trim(),
            chatLink: dialog.querySelector('.hatch-report-schedule__scope a')?.textContent ?? null,
            foot: dialog.querySelector('.hatch-report-schedule__foot').textContent.trim(),
            pdfTick: /attach the pdf/i.test(dialog.textContent),
            postDisabled: post.disabled,
            selectHeight: select ? rect(select).height : null,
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
        Assert.True(m.GetProperty("stacked").GetBoolean(), $"{at}: the fields did not stack: {m}");
    }

    /// <summary>Files Spotlite, connects a workspace, binds the project to it and sets up two rooms that carry it.</summary>
    private static async Task SeedAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var project = await PostAsync(http, "/api/projects", new ProjectCreateRequest("SPO", "Spotlite"));
        var projectId = project.GetProperty("id").GetInt32();
        var workspace = await PostAsync(http, "/api/chat/workspaces", new { token = FakeChatProvider.AcmeToken });
        var workspaceId = workspace.GetProperty("id").GetInt32();

        using (var bound = await http.PutAsJsonAsync($"/api/chat/workspaces/{workspaceId}/projects", new { projectIds = new[] { projectId } }, Web))
            Assert.True(bound.IsSuccessStatusCode, $"binding the project answered {(int)bound.StatusCode}: {await bound.Content.ReadAsStringAsync()}");

        await PostAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C1", "spotlite-updates", true, false, false, false, true, null));
        await PostAsync(http, $"/api/chat/workspaces/{workspaceId}/rooms",
            new ChatRoomCreateRequest("C2", "client-news", false, false, false, false, true, null));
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
        var text = await http.GetStringAsync("/api/chat/report-schedules");

        return [.. JsonDocument.Parse(text).RootElement.EnumerateArray().Select(e => e.Clone())];
    }
}
