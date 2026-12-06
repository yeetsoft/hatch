using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using Peck = Hatch.Api.Tests.E2e.PeckSendsQueueTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3115's acceptance, in a real browser: with no signal Peck shows its strip,
/// the strip opens its sheet, a queue of saved changes is counted on it, and
/// once signal returns and the queue has gone up the strip goes. Chromium at the
/// phone's width only: Chromium's offline switch is the one that stops the
/// page's own requests, and WebKit's has the caveat <see cref="PeckOfflineTests"/>
/// spells out. The wall is off, so the person is the one at the machine.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckStripTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Strip = ".peck-strip";

    private const string NoSignalStrip = ".peck-strip--no-signal";

    private const string SheetTitle = "dialog.peck-sheet[open] h2:text-is(\"Waits for signal\")";

    private const string Sheet = "dialog.peck-sheet";

    private const string StripColourScript = """
        () => {
          const strip = document.querySelector('.peck-strip');
          return {
            strip: getComputedStyle(strip).backgroundColor,
            body: getComputedStyle(document.body).backgroundColor,
            html: getComputedStyle(document.documentElement).backgroundColor,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_ShowsItsStripWithNoSignalAndDropsItOnceTheQueueIsSent()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckStrip");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // With signal: a list and a todo, kept on the phone, and no strip.
            await harness.OpenAsync(deadline, baseUrl, "/peck/");
            await harness.WaitForVisibleAsync(deadline, Peck.Heading);
            await harness.WaitForVisibleAsync(deadline, Peck.Name);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "making a list", Peck.SeedScript, new[] { Peck.ListKey, Peck.SeededTitle });
            output.WriteLine($"seeded: {seeded}");
            Assert.Equal(201, seeded.GetProperty("list").GetInt32());
            Assert.Equal(201, seeded.GetProperty("todo").GetInt32());

            await deadline.BoundAsync(
                "waiting for the worker",
                () => harness.Page!.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => true)"));
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Peck.Name);
            await Peck.WaitForTheKeptAsync(harness, deadline, "waiting for the list to be kept", list =>
                Peck.Titles(list, "open").SequenceEqual([Peck.SeededTitle]));

            // Read now, while there is signal: the todo's key and the time it was made.
            var before = await Peck.ReadListAsync(harness, deadline);
            var seededTodo = before.GetProperty("open").EnumerateArray().Single();
            var seededKey = seededTodo.GetProperty("key").GetString()!;
            var madeFrom = DateTimeOffset.Parse(seededTodo.GetProperty("createdAt").GetString()!).ToUnixTimeMilliseconds();
            output.WriteLine($"seeded todo {seededKey} created unix ms {madeFrom}");

            Assert.False(await harness.IsVisibleAsync(deadline, Strip), "the strip showed with signal");

            // No signal: the strip appears, says so, and is tall enough to press.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await harness.WaitForVisibleAsync(deadline, NoSignalStrip);
            Assert.Equal("No signal. Everything still works.", await StripTextAsync(harness, deadline));

            var box = await deadline.BoundAsync("measuring the strip", () => harness.Page!.Locator(Strip).First.BoundingBoxAsync());
            output.WriteLine($"strip box: {box?.X},{box?.Y} {box?.Width}x{box?.Height}");
            Assert.NotNull(box);
            Assert.True(box!.Height >= 44, $"the strip is {box.Height}px tall, under 44");
            await AssertNoSidewaysScrollAsync(harness, deadline, "with the strip");

            // At 390px, the narrowest phone: still a thumb tall, nothing clipped, no sideways scroll.
            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertStripFitsAsync(harness, deadline, "at 390px with no signal", counted: false);
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-strip-no-signal")}");

            // A tap opens the sheet: its title, its three points in order, and a way to close it.
            await harness.ClickAsync(deadline, Strip);
            await harness.WaitForVisibleAsync(deadline, SheetTitle);
            var points = await deadline.BoundAsync(
                "reading the sheet's points",
                () => harness.Page!.Locator($"{Sheet} h3").AllTextContentsAsync());
            Assert.Equal(["Filing tickets", "Your agent", "News from others"], points);
            await AssertNoSidewaysScrollAsync(harness, deadline, "with the sheet");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-strip-sheet")}");

            await harness.ClickAsync(deadline, ".peck-sheet-close");
            await harness.WaitForHiddenAsync(deadline, Sheet);

            // Three changes left in the queue, as the phone would have left them. A row written
            // straight into the database tells nobody, so a reload is how the strip hears of it.
            var makeId = Guid.NewGuid().ToString();
            var rows = new object[]
            {
                new { id = makeId, madeAt = madeFrom + 1_000, list = Peck.ListKey, kind = "make", fields = new { title = Peck.MadeTitle } },
                new
                {
                    id = Guid.NewGuid().ToString(), madeAt = madeFrom + 2_000, list = Peck.ListKey, kind = "edit", todo = seededKey,
                    fields = new { title = new { was = Peck.SeededTitle, to = Peck.EditedTitle } },
                },
                new { id = Guid.NewGuid().ToString(), madeAt = madeFrom + 3_000, list = Peck.ListKey, kind = "state", todo = makeId, state = "done", was = "open" },
            };

            await deadline.BoundAsync("waiting for the clock to pass the last change", async () =>
            {
                while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() <= madeFrom + 5_000) await Task.Delay(100);
            });

            var held = await harness.EvaluateAsync<int>(deadline, "leaving three changes in the queue", Peck.QueueScript, rows);
            Assert.Equal(3, held);

            // Still offline: the worker serves the page. Its name needs Hatch, so the heading is what it waits for.
            await deadline.BoundAsync("reloading with no signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Peck.Heading);
            await WaitForStripTextAsync(harness, deadline, "No signal. Everything still works. 3 saved");
            Assert.Equal("No signal. Everything still works. 3 saved", await StripTextAsync(harness, deadline));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-strip-saved")}");

            // The count sits at the right in IBM Plex Mono, and the row holds at 390px.
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertStripFitsAsync(harness, deadline, "at 390px, light", counted: true);

            // Night: cream on ink, and not the page's own ground.
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            var dark = await harness.EvaluateAsync<JsonElement>(deadline, "reading the dark colours", StripColourScript);
            output.WriteLine($"dark: {dark}");
            Assert.Equal("rgb(250, 247, 242)", dark.GetProperty("strip").GetString());
            Assert.NotEqual(dark.GetProperty("strip").GetString(), dark.GetProperty("body").GetString());
            Assert.NotEqual(dark.GetProperty("strip").GetString(), dark.GetProperty("html").GetString());
            await AssertStripFitsAsync(harness, deadline, "at 390px, dark", counted: true);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-strip-no-signal-dark")}");

            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            var light = await harness.EvaluateAsync<JsonElement>(deadline, "reading the light colours", StripColourScript);
            output.WriteLine($"light: {light}");
            Assert.Equal("rgb(20, 18, 15)", light.GetProperty("strip").GetString());
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            // Signal returns: Playwright's switch makes the page hear `online` itself, and nothing else tells it.
            await deadline.BoundAsync("coming back online", () => harness.Page!.Context.SetOfflineAsync(false));

            await deadline.BoundAsync("waiting for the queue to be sent", async () =>
            {
                while (true)
                {
                    var queue = await harness.Page!.EvaluateAsync<JsonElement>(Peck.ReadQueueScript);
                    var aside = queue.GetProperty("aside");
                    if (aside.GetArrayLength() > 0)
                        throw new Xunit.Sdk.XunitException($"Hatch set a change aside while sending the queue: {aside}");
                    if (queue.GetProperty("changes").GetInt32() == 0) return;

                    await Task.Delay(250);
                }
            });

            await harness.WaitForHiddenAsync(deadline, Strip);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-strip-gone")}");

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

    /// <summary>Polls the strip's text until it is <paramref name="wanted"/>; a stall names the text it last read. Not a text selector: the count sits in its own span, so no selector matches the button itself.</summary>
    private static Task WaitForStripTextAsync(E2eHarness harness, Deadline deadline, string wanted) =>
        deadline.BoundAsync($"waiting for the strip to say \"{wanted}\"", async () =>
        {
            var last = "(none)";
            while (true)
            {
                if (await harness.Page!.Locator(Strip).CountAsync() > 0)
                {
                    last = Collapse(await harness.Page!.Locator(Strip).First.InnerTextAsync());
                    if (last == wanted) return;
                }

                await Task.Delay(250);
            }
        });

    private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private const string StripFitScript = """
        () => {
          const strip = document.querySelector('.peck-strip');
          const count = document.querySelector('.peck-strip-count');
          return {
            height: strip.getBoundingClientRect().height,
            scroll: strip.scrollWidth,
            client: strip.clientWidth,
            count: count ? getComputedStyle(count).fontFamily : null,
            page: document.documentElement.scrollWidth,
            view: window.innerWidth,
          };
        }
        """;

    /// <summary>The strip's height, that nothing in it is wider than it, that the page does not scroll sideways, and, where there is a count, the face it is set in.</summary>
    private async Task<JsonElement> AssertStripFitsAsync(E2eHarness harness, Deadline deadline, string when, bool counted)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the strip", StripFitScript);
        output.WriteLine($"strip {when}: {read}");
        Assert.True(read.GetProperty("height").GetDouble() >= 44, $"the strip is {read.GetProperty("height").GetDouble()}px tall {when}, under 44");
        Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"the strip is wider than itself {when}: {read.GetProperty("scroll")}px in {read.GetProperty("client")}px");
        Assert.True(read.GetProperty("page").GetInt32() <= read.GetProperty("view").GetInt32(), $"the page scrolls sideways {when}: {read.GetProperty("page")}px in a {read.GetProperty("view")}px window");
        if (counted)
        {
            var face = read.GetProperty("count").GetString();
            Assert.True(face is not null && face.TrimStart('"', '\'').StartsWith("IBM Plex Mono", StringComparison.Ordinal), $"the count is set in {face ?? "(no count)"}, not IBM Plex Mono");
        }

        return read;
    }

    private static Task<string> StripTextAsync(E2eHarness harness, Deadline deadline) =>
        deadline.BoundAsync("reading the strip", async () => Collapse(await harness.Page!.Locator(Strip).First.InnerTextAsync()));

    private static async Task AssertNoSidewaysScrollAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var widths = await harness.EvaluateAsync<JsonElement>(deadline, "measuring the page's width", "() => ({ scroll: document.documentElement.scrollWidth, view: window.innerWidth })");
        var (scroll, view) = (widths.GetProperty("scroll").GetInt32(), widths.GetProperty("view").GetInt32());
        Assert.True(scroll <= view, $"the page scrolls sideways {when}: {scroll}px wide in a {view}px window");
    }
}
