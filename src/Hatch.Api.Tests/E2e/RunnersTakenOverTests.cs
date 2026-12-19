using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3717: a runner a conversation holds, rendered by a real browser from
/// stubbed runners - an owner's, whose conversation is named and who may give it
/// back, and a viewer's, who may do neither.
///
/// <para>Each page is drawn in both themes at the desktop and the phone profile.
/// The row's amber ring and its line, and the page's band, are read from the DOM;
/// then Give back is pressed, which must send one DELETE to that runner and no
/// more, and the stub's next read, which no longer carries the takeover, must
/// take the band away. The component tests prove what is drawn; a press and a
/// theme are only provable here, since the web app has no DOM test environment.</para>
/// </summary>
public class RunnersTakenOverTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Owned = "e2e-taken-over-owned";
    private const string Viewed = "e2e-taken-over-viewed";

    private static readonly Guid Conversation = Guid.Parse("5b1e7f40-2c3d-4a5e-9f60-7a8b9c0d1e2f");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ATakenOverRunner_IsAmberAndGivenBack_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "RunnersTakenOver", "runners-taken-over");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ATakenOverRunner_IsAmberAndGivenBack_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "RunnersTakenOverPhone", "runners-taken-over-phone");
    }

    private async Task RunAsync(DeviceProfile? profile, string name, string screenshot)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        var sent = new List<string>();
        var given = new Given();
        var device = profile?.Device ?? "desktop";
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile);

            Assert.True(
                File.Exists(E2eHarness.BundleIndex()),
                $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");

            // The runners read and the press are stubbed, but the host still serves the bundle.
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            // The list: both rows draw the ring, in the warn ink, and say who holds the runner.
            await harness.OpenAsync(deadline, baseUrl, "/runners", context => Stub(context, sent, given));
            await harness.WaitForVisibleAsync(deadline, ".hatch-runner-row");
            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var rows = JsonSerializer.Deserialize<RowsReading>(await harness.EvaluateAsync<string>(deadline, $"reading the {theme} rows", ReadRows), Web)!;
                output.WriteLine($"--- rows, {device}, {theme}: {JsonSerializer.Serialize(rows, Web)} screenshot: {await harness.ScreenshotAsync(deadline, $"{screenshot}-rows-{theme}")}");

                Assert.Equal(2, rows.Held);
                Assert.All(rows.Seconds, second => Assert.StartsWith("Taken over by Ada since ", second));
                Assert.All(rows.Inks, ink => Assert.Equal(rows.Warn, ink));
                Assert.All(rows.Fills, fill => Assert.True(fill, "the ring has a filled centre"));
            }

            // The owner's page, in both themes: the band, the button, the link.
            await harness.GoToAsync(deadline, $"runners/{Owned}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-takeover-band");
            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var band = await ReadBandAsync(harness, deadline, $"the owner's {theme} band");
                output.WriteLine($"--- owner, {device}, {theme}: {JsonSerializer.Serialize(band, Web)} screenshot: {await harness.ScreenshotAsync(deadline, $"{screenshot}-owner-{theme}")}");

                Assert.StartsWith("Taken over by Ada since ", band.Text);
                Assert.Contains("Its loop takes no ticket until it is given back.", band.Text);
                Assert.Equal(1, band.GiveBack);
                Assert.Equal($"/assistant/{Conversation}", band.Link);
                Assert.Equal("Ship the runner page", band.LinkText);
                AssertDrawn(band, theme);
            }

            // Pressing it sends one DELETE to this runner, and the next read has no band.
            var page = harness.Page!;
            await deadline.BoundAsync("pressing Give back", () => page.GetByRole(AriaRole.Button, new() { Name = "Give back", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the press", () => WaitForRequests(sent, 1));
            await harness.WaitForHiddenAsync(deadline, ".hatch-takeover-band");
            Assert.Equal([$"DELETE /api/runners/{Owned}/takeover"], sent);

            // A viewer sees the band and its words, and nothing to press or follow.
            await harness.GoToAsync(deadline, $"runners/{Viewed}");
            await harness.WaitForVisibleAsync(deadline, ".hatch-takeover-band");
            foreach (var theme in new[] { "light", "dark" })
            {
                await SetThemeAsync(harness, deadline, theme);
                var band = await ReadBandAsync(harness, deadline, $"the viewer's {theme} band");
                output.WriteLine($"--- viewer, {device}, {theme}: {JsonSerializer.Serialize(band, Web)} screenshot: {await harness.ScreenshotAsync(deadline, $"{screenshot}-viewer-{theme}")}");

                Assert.StartsWith("Taken over by Ada since ", band.Text);
                Assert.Equal(0, band.GiveBack);
                Assert.Null(band.Link);
                AssertDrawn(band, theme);
            }

            Assert.Single(sent);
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

    private static void AssertDrawn(BandReading band, string theme)
    {
        Assert.False(band.Overflows, $"the document scrolls sideways in {theme}");
        Assert.NotEqual("rgba(0, 0, 0, 0)", band.Background);
        Assert.Equal(band.WarnBackground, band.Background);
        Assert.Equal(band.WarnInk, band.Ink);
        Assert.Equal(band.Warn, band.Border);
    }

    /// <summary>Flips the theme and lets its colour transitions finish, so a screenshot shows the page at rest rather than halfway between two themes.</summary>
    private static async Task SetThemeAsync(E2eHarness harness, Deadline deadline, string theme)
    {
        await harness.EvaluateAsync<bool>(
            deadline, $"setting the {theme} theme", """
            (theme) => {
              document.documentElement.setAttribute('data-theme', theme);
              document.activeElement?.blur();
              return true;
            }
            """, theme);
        await harness.EvaluateAsync<bool>(
            deadline, $"letting the {theme} theme settle", """
            async () => {
              await Promise.all(document.getAnimations().map(a => a.finished.catch(() => {})));
              return true;
            }
            """);
    }

    private static async Task<BandReading> ReadBandAsync(E2eHarness harness, Deadline deadline, string phase) =>
        JsonSerializer.Deserialize<BandReading>(await harness.EvaluateAsync<string>(deadline, phase, ReadBand), Web)!;

    private static async Task WaitForRequests(List<string> sent, int count)
    {
        while (true)
        {
            lock (sent) if (sent.Count >= count) return;
            await Task.Delay(50);
        }
    }

    /// <summary>The colours the theme resolves a token to, asked of the browser by painting an element with it.</summary>
    private const string Resolve = """
        const resolve = (property, token) => {
          const probe = document.createElement('span');
          probe.style[property] = `var(${token})`;
          document.body.appendChild(probe);
          const value = getComputedStyle(probe)[property];
          probe.remove();
          return value;
        };
        """;

    private const string ReadBand = $$"""
        () => {
          {{Resolve}}
          const band = document.querySelector('.hatch-takeover-band');
          const style = getComputedStyle(band);
          const link = band.querySelector('a');
          return JSON.stringify({
            text: [...band.querySelectorAll('span, p, div')].filter(e => e.children.length === 0).map(e => e.textContent).join(' ').replace(/\s+/g, ' ').trim(),
            giveBack: [...band.querySelectorAll('button')].filter(b => b.textContent === 'Give back').length,
            link: link ? link.getAttribute('href') : null,
            linkText: link ? link.textContent : null,
            background: style.backgroundColor,
            ink: style.color,
            border: style.borderTopColor,
            warn: resolve('color', '--warn'),
            warnBackground: resolve('backgroundColor', '--warn-bg'),
            warnInk: resolve('color', '--warn-ink'),
            overflows: document.documentElement.scrollWidth !== document.documentElement.clientWidth,
          });
        }
        """;

    private const string ReadRows = $$"""
        () => {
          {{Resolve}}
          const glyphs = [...document.querySelectorAll('.hatch-runner-row .hatch-runner-glyph--held')];
          return JSON.stringify({
            held: glyphs.length,
            seconds: [...document.querySelectorAll('.hatch-runner-row__second')].map(e => e.textContent),
            inks: glyphs.map(g => getComputedStyle(g).color),
            fills: glyphs.map(g => g.querySelectorAll('circle').length === 2 && g.querySelector('circle[fill=currentColor]') !== null),
            warn: resolve('color', '--warn'),
          });
        }
        """;

    private record BandReading(
        string Text, int GiveBack, string? Link, string? LinkText,
        string Background, string Ink, string Border, string Warn, string WarnBackground, string WarnInk, bool Overflows);

    private record RowsReading(int Held, string[] Seconds, string[] Inks, bool[] Fills, string Warn);

    /// <summary>Whether Give back has been pressed: every read after it carries no takeover.</summary>
    private sealed class Given
    {
        public volatile bool Owned;
    }

    /// <summary>
    /// Two runners with invented names and one live loop session each, both held
    /// by Ada's conversation. The first is the caller's: it may be given back and
    /// names the conversation. The second is somebody else's: neither. The press
    /// is recorded, not performed - the delete answers 204 and flips what the
    /// next read of the first one says.
    /// </summary>
    private static async Task Stub(IBrowserContext context, List<string> sent, Given given)
    {
        var now = DateTimeOffset.UtcNow;

        RunnerDto Runner(string runnerName, bool canControl, string? owner, RunnerTakenOverDto? takenOver) => new(
            Name: runnerName,
            Kind: "loop",
            FirstSeenAt: now.AddHours(-2),
            LastSeenAt: now,
            ClaimKey: null,
            Line: null,
            LineAt: null,
            State: RunnerStates.Running,
            Under: null,
            MaxRuns: null,
            MaxSpend: null,
            UntilAt: null,
            GoneAfterSeconds: 300,
            Repositories: [],
            Clones: null,
            Mine: null,
            Standing: null,
            Where: null,
            Agent: null,
            Drives: [],
            Tags: [],
            Projects: [],
            For: owner,
            CanControl: canControl,
            ApiKeyId: Guid.NewGuid(),
            Prefix: "hatch_ak_e2e",
            CreatedAt: now.AddHours(-2),
            Sessions:
            [
                new RunnerSessionDto(
                    Id: runnerName == Owned ? 1 : 2,
                    Where: $"example-host.invalid:/e2e/{runnerName}",
                    Kind: "loop",
                    Host: null,
                    State: RunnerStates.Running,
                    StartedAt: now.AddMinutes(-30),
                    LastSeenAt: now,
                    EndedAt: null),
            ],
            TakenOver: takenOver);

        RunnerDto[] Runners() =>
        [
            Runner(
                Owned, true, null,
                given.Owned ? null : new RunnerTakenOverDto("Ada", now.AddMinutes(-5), "held", true, Conversation, "Ship the runner page")),
            Runner(
                Viewed, false, "an invented owner",
                new RunnerTakenOverDto("Ada", now.AddMinutes(-5), "held", false, null, null)),
        ];

        await context.RouteAsync("**/api/runners*", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(Runners(), Web),
        }));

        await context.RouteAsync("**/api/runners/**", async route =>
        {
            var request = route.Request;
            var path = new Uri(request.Url).AbsolutePath;

            // The page reads the picked runner by name, as the server answers it, and the failures read answers empty;
            // neither is a press, so neither is recorded.
            var byName = Runners().FirstOrDefault(r => request.Method == "GET" && path == $"/api/runners/{r.Name}");
            if (byName is not null)
            {
                await route.FulfillAsync(new() { ContentType = "application/json", Body = JsonSerializer.Serialize(byName, Web) });
                return;
            }

            if (request.Method != "GET")
            {
                lock (sent) sent.Add($"{request.Method} {path}");
                if (request.Method == "DELETE" && path == $"/api/runners/{Owned}/takeover") given.Owned = true;
            }

            await route.FulfillAsync(new() { Status = 204 });
        });
    }
}
