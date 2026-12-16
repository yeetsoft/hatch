using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3155's acceptance, in a real browser at 390px: Focus's menu has "Keep time on my todos"; turning it
/// off removes the clock card at once and a reload keeps it off; turning it on brings the card back; and
/// a clock turned off from another device (<c>PUT /api/me/clock</c>) takes the card away on the next
/// refresh. The queue, the order of the changes and the refresh rules are held by <c>clock.test.ts</c>.
///
/// <para>Seeded through the API on an unwalled host, as <see cref="PeckClockTests"/> does, and runs on the
/// same <see cref="DeviceProfile.IPhone14ProChromium"/> profile.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckClockOffTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "CLOF";

    private const string Today = "h1:text-is(\"Today\")";

    private const string FocusTitle = ".peck-focus-title";

    private const string ClockCard = ".peck-focus-clock";

    private const string Switch = "dialog.peck-sheet[open] input[role=switch]";

    private static readonly string[] Titles = ["Draft the scope note", "Water the herbs"];

    /// <summary>Runs in the page: the list, and two todos placed in order with the line under the second.</summary>
    private const string SeedScript = """
        async ([key, titles]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const keys = [];
          for (const title of titles) {
            const made = await call('POST', `/api/lists/${key}/todos`, { title });
            statuses.push(made.status);
            keys.push(made.json?.key);
            statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          }
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: keys[keys.length - 1] })).status);
          return { statuses, keys };
        }
        """;

    /// <summary>Runs in the page: what Hatch says the caller's clock is, as <c>GET /api/me</c> answers it.</summary>
    private const string ReadServerClockScript = """
        async () => {
          const response = await fetch('/api/me', { headers: { Accept: 'application/json' } });
          return (await response.json()).clock ?? null;
        }
        """;

    /// <summary>Runs in the page: another device turns the clock off, as <c>PUT /api/me/clock</c> does.</summary>
    private const string PutClockOffScript = """
        async () => {
          const response = await fetch('/api/me/clock', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ on: false }) });
          return response.status;
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheClockSwitch_TurnsTheClockOffAndOn_AndAnotherDeviceTurnsItOff_AtPhoneWidth()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckClockOff");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);
            await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Titles });
            output.WriteLine($"seeded: {seeded}");
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);
            await harness.SetViewportAsync(deadline, 390, 844);
            var page = harness.Page!;

            // Focus opens with the clock on: the card is there.
            await harness.ClickAsync(deadline, "a.peck-focus-button");
            await harness.WaitForVisibleAsync(deadline, ClockCard);
            Assert.Equal(Titles[0], await page.Locator(FocusTitle).TextContentAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-off-1-card")}");

            // The menu holds the switch, on, with its line.
            await deadline.BoundAsync("opening the menu", () => page.GetByRole(AriaRole.Button, new() { Name = "Focus menu", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Switch);
            // The switch mounts disabled and unchecked while the stored value is read; wait for it to settle.
            await deadline.BoundAsync("the switch loading", () => Assertions.Expect(page.Locator(Switch)).ToBeEnabledAsync());
            await deadline.BoundAsync("the switch starting on", () => Assertions.Expect(page.Locator(Switch)).ToBeCheckedAsync());
            Assert.Equal("Keep time on my todos", (await page.Locator("dialog.peck-sheet[open] .peck-focus-clock-switch label").TextContentAsync())?.Trim());
            await deadline.BoundAsync("reading the line under it", () => Assertions.Expect(page.Locator("dialog.peck-sheet[open]")).ToContainTextAsync("Off: focus keeps no time on any device. Time already kept stays."));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-off-2-menu-on")}");

            // Off: the card goes at once.
            await deadline.BoundAsync("turning it off", () => page.Locator(Switch).UncheckAsync());
            await deadline.BoundAsync("reading the card gone", () => Assertions.Expect(page.Locator(ClockCard)).ToHaveCountAsync(0));
            Assert.False(await page.Locator(Switch).IsCheckedAsync(), "the switch reads off");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-off-3-menu-off")}");

            // A reload keeps it off, and starts no clock.
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, FocusTitle);
            await deadline.BoundAsync("letting a clock start, were one going to", () => page.WaitForTimeoutAsync(1500));
            Assert.Equal(0, await page.Locator(ClockCard).CountAsync());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-off-4-after-reload")}");

            // Hatch heard of it: the queue was sent, so it reads off there too.
            await WaitForServerClockAsync(harness, deadline, false);

            // On: the card comes back.
            await deadline.BoundAsync("opening the menu again", () => page.GetByRole(AriaRole.Button, new() { Name = "Focus menu", Exact = true }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, Switch);
            // Wait for the stored value first, or the loading state would read as off.
            await deadline.BoundAsync("the switch loading", () => Assertions.Expect(page.Locator(Switch)).ToBeEnabledAsync());
            await deadline.BoundAsync("the switch still off after a reload", () => Assertions.Expect(page.Locator(Switch)).ToBeCheckedAsync(new() { Checked = false }));
            await deadline.BoundAsync("turning it on", () => page.Locator(Switch).CheckAsync());
            await deadline.BoundAsync("closing the menu", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForVisibleAsync(deadline, ClockCard);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-off-5-card-back")}");
            await WaitForServerClockAsync(harness, deadline, true);

            // Another device turns it off: the next refresh on the phone takes it, and the card goes.
            var status = await harness.EvaluateAsync<int>(deadline, "turning it off from another device", PutClockOffScript);
            Assert.Equal(200, status);
            await deadline.BoundAsync("refreshing", () => page.EvaluateAsync("() => window.dispatchEvent(new Event('online'))"));
            await deadline.BoundAsync("reading the card gone after the refresh", () => Assertions.Expect(page.Locator(ClockCard)).ToHaveCountAsync(0));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-clock-off-6-turned-off-elsewhere")}");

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

    /// <summary>Waits for the queue to have carried the switch to Hatch: its own read of the clock is the proof.</summary>
    private static async Task WaitForServerClockAsync(E2eHarness harness, Deadline deadline, bool expected)
    {
        for (var poll = 0; poll < 40; poll++)
        {
            var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading Hatch's clock", ReadServerClockScript);
            if (read.ValueKind is JsonValueKind.True or JsonValueKind.False && read.GetBoolean() == expected) return;
            await Task.Delay(250);
        }

        Assert.Fail($"Hatch never read the clock as {expected}");
    }
}
