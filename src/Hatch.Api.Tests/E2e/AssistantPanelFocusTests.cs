using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3712, drawn: the docked Assistant panel gives the bar's entry its focus back on Escape and on Close, even
/// after the bar redrew the entry; opening it puts the cursor in the box while a reload or a change of page takes
/// none; its head reads the conversation's title and names its three icon buttons; a window under 66.25rem closes
/// it for good and keeps what was typed; and there Ask the Assistant goes to /assistant, which offers Ask about
/// the card.
///
/// <para>A scratch database has no runner to talk to, so the runner list is answered here with
/// <c>RouteAsync</c>. Everything else, and the bundle, is real. A phone has no docked panel, so this is a desktop
/// case, resized with <see cref="E2eHarness.SetViewportAsync"/>.</para>
/// </summary>
public class AssistantPanelFocusTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 150;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Prompt = ".hatch-omni-input";
    private const string Options = ".hatch-omni [role=option]";
    private const string Docked = "aside.hatch-assistant-panel";
    private const string Box = "aside.hatch-assistant-panel textarea";
    private const string Entry = "nav.hatch-primary-nav button.hatch-assistant-entry";
    private const string EntryLink = "nav.hatch-primary-nav a.hatch-assistant-entry";
    private const string Head = "aside.hatch-assistant-panel .hatch-assistant-head";
    private const string Offer = ".hatch-assistant-foot .hatch-assistant-suggestions button";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static Task AnswerRunners(IBrowserContext context) =>
        context.RouteAsync("**/api/conversations/runners", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new[] { new { name = "Nimbus", state = "idle", where = (string?)null, agent = (string?)null, claimKey = (string?)null, why = (string?)null } }),
        }));

    private async Task Shot(E2eHarness harness, Deadline deadline, string state)
    {
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await deadline.BoundAsync("emulating the scheme", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = scheme }));
            await deadline.BoundAsync("letting it draw", () => harness.Page!.WaitForTimeoutAsync(150));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"assistant-panel-focus-{state}-{scheme.ToString().ToLowerInvariant()}")}");
        }

        await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
    }

    /// <summary>Whether the element holding focus matches <paramref name="selector"/>, after a beat for any focus call to land.</summary>
    private static async Task<bool> Focused(E2eHarness harness, Deadline deadline, string selector)
    {
        await deadline.BoundAsync("letting focus settle", () => harness.Page!.WaitForTimeoutAsync(250));
        return await deadline.BoundAsync($"asking whether {selector} has focus", () =>
            harness.Page!.EvaluateAsync<bool>("s => document.activeElement !== null && document.activeElement.matches(s)", selector));
    }

    private static Task<int> Count(E2eHarness harness, Deadline deadline, string selector) =>
        deadline.BoundAsync($"counting {selector}", () => harness.Page!.Locator(selector).CountAsync());

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task ThePanel_GivesFocusBack_TakesItOnlyWhenOpened_ClosesWhenNarrowed_AndTheNarrowPageOffersTheCard()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("AssistantPanelFocus");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, profile: null);
            Assert.True(File.Exists(E2eHarness.BundleIndex()), $"{E2eHarness.BundleIndex()} is missing: build the SPA first (`make test-e2e`, or `npm run build -w apps/hatch` in src/Hatch.Web).");
            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("FOCA", "Focus Checks"));
            var task = await PostAsync<IssueCreateRequest, IssueDto>(http, "/api/issues", new(project.Id, "task", "A card to ask about", null, null, null, null));

            await harness.OpenAsync(deadline, baseUrl, "/", AnswerRunners);
            await harness.WaitForVisibleAsync(deadline, E2eHarness.Column);
            await harness.WaitForVisibleAsync(deadline, $"[data-issue-key='{task.Key}']");
            await harness.WaitForVisibleAsync(deadline, Entry);
            var page = harness.Page!;

            // 1. Pressing the entry puts the cursor in the box; the head names the conversation and its three buttons.
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Box);
            Assert.True(await Focused(harness, deadline, Box), "the box has no focus after the entry opened the panel");
            Assert.Equal("New conversation", (await page.Locator($"{Head} h2").InnerTextAsync()).Trim());
            foreach (var name in new[] { "New conversation", "Open as a page", "Close" })
                Assert.Equal(1, await Count(harness, deadline, $"{Head} button[aria-label='{name}'][title='{name}']"));
            await Shot(harness, deadline, "open");
            await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, Docked);
            Assert.True(await Focused(harness, deadline, Entry), "the entry has no focus after Escape");

            // 2. A reload, and a change of page, take no focus from wherever it was.
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Box);
            await harness.WaitForVisibleAsync(deadline, $"{Head} h2");
            Assert.False(await Focused(harness, deadline, Box), "the box took focus on a reload");
            await harness.ClickAsync(deadline, ".hatch-primary-nav button:text-is(\"Track\")");
            await harness.ClickAsync(deadline, ".hatch-primary-nav .hatch-menu__item[href$='/ambitions']");
            await deadline.BoundAsync("waiting for Ambitions", () => page.WaitForURLAsync("**/ambitions**"));
            await harness.WaitForVisibleAsync(deadline, Box);
            Assert.False(await Focused(harness, deadline, Box), "the box took focus on a change of page");
            await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, Docked);

            // 3. After the bar redrew the entry (to the page and back), Escape and Close both find it.
            foreach (var closeWith in new[] { "Escape", "Close" })
            {
                await harness.ClickAsync(deadline, Entry);
                await harness.WaitForVisibleAsync(deadline, Box);
                await harness.ClickAsync(deadline, $"{Head} button[aria-label='Open as a page']");
                await deadline.BoundAsync("waiting for the page", () => page.WaitForURLAsync("**/assistant"));
                await harness.WaitForVisibleAsync(deadline, EntryLink);
                await deadline.BoundAsync("going back", () => page.GoBackAsync());
                await harness.WaitForVisibleAsync(deadline, Entry);
                await harness.ClickAsync(deadline, Entry);
                await harness.WaitForVisibleAsync(deadline, Box);
                if (closeWith == "Escape") await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
                else await harness.ClickAsync(deadline, $"{Head} button[aria-label='Close']");
                await harness.WaitForHiddenAsync(deadline, Docked);
                Assert.True(await Focused(harness, deadline, Entry), $"the entry has no focus after {closeWith}, once the bar redrew it");
            }

            // 4. Narrowing closes the panel for good and keeps what was typed.
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Box);
            await deadline.BoundAsync("typing", () => page.Locator(Box).FillAsync("half a thought"));
            await harness.SetViewportAsync(deadline, 1000, 800);
            await harness.WaitForHiddenAsync(deadline, Docked);
            await harness.SetViewportAsync(deadline, 1280, 800);
            await harness.WaitForVisibleAsync(deadline, Entry);
            await deadline.BoundAsync("letting it draw", () => page.WaitForTimeoutAsync(250));
            Assert.Equal(0, await Count(harness, deadline, Docked));
            await harness.ClickAsync(deadline, Entry);
            await harness.WaitForVisibleAsync(deadline, Box);
            Assert.Equal("half a thought", await page.Locator(Box).InputValueAsync());
            await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
            await harness.WaitForHiddenAsync(deadline, Docked);
            Assert.True(await Focused(harness, deadline, Entry), "the entry has no focus after Escape, once the window was narrowed and widened");

            // 5. In a narrow window Ask the Assistant goes to the page, which offers Ask about the card.
            await deadline.BoundAsync("going to the board", () => page.GotoAsync(baseUrl + "/"));
            var card = $"[data-issue-key='{task.Key}']";
            await harness.WaitForVisibleAsync(deadline, card);
            await harness.SetViewportAsync(deadline, 1000, 800);
            await deadline.BoundAsync("peeking the card", () => page.Locator(card).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, "[aria-modal='true']");
            await deadline.BoundAsync("opening the console over the peek", () => page.Keyboard.PressAsync("/"));
            await harness.WaitForVisibleAsync(deadline, Prompt);
            await deadline.BoundAsync("typing", () => page.Locator(Prompt).FillAsync(">ask"));
            await deadline.BoundAsync("taking Ask the Assistant", () =>
                page.Locator($"{Options}:has(.hatch-omni-title:text-is('Ask the Assistant'))").First.ClickAsync());
            await deadline.BoundAsync("waiting for the page", () => page.WaitForURLAsync("**/assistant**"));
            await harness.WaitForVisibleAsync(deadline, Offer);
            Assert.Equal([$"Ask about {task.Key}"], await page.Locator(Offer).AllInnerTextsAsync());
            Assert.Equal(0, await Count(harness, deadline, Docked));
            output.WriteLine("narrow page: " + await harness.ScreenshotAsync(deadline, "assistant-panel-focus-narrow-page"));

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

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
