using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4049: a choice between designs, rendered. A question whose options carry
/// pictures draws each as a card - three to a row at the desktop, one on a
/// phone, the recommended one first on the Ballot and an empty frame where there
/// is no picture. A picture opens the viewer on its option, and Choose there
/// presses that option. The thread draws the same cards with no Choose, and a
/// picture shown on an option is not repeated in the ticket's row.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotDesignChoiceTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The smallest a press may be for a finger, in CSS pixels.</summary>
    private const double PressPx = 44;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADesignChoice_IsDrawnAsCards_AtTheDesktopProfile() => RunAsync("BallotDesignDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ADesignChoice_IsDrawnAsCards_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BallotDesignPhone", "phone", DeviceProfile.IPhone14Pro);
    }

    private async Task RunAsync(string name, string profileName, DeviceProfile? profile)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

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
            var seeded = await deadline.BoundAsync("filing the two design choices", () => SeedAsync(harness.Services, baseUrl));
            await harness.OpenAsync(deadline, baseUrl, "/ballot");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card .hatch-options.cards");
            var page = harness.Page!;
            var card = page.Locator(".hatch-ballot-card");
            var dialog = page.GetByRole(AriaRole.Dialog);
            ILocator Viewer(string title) => page.GetByRole(AriaRole.Dialog, new() { Name = title, Exact = true });
            ILocator Press(ILocator within, string label) => within.GetByRole(AriaRole.Button, new() { Name = label, Exact = true });
            ILocator Label(ILocator within, string label) => within.Locator("button.hatch-option").Filter(new() { HasText = label });

            async Task Shot(string step)
            {
                // The card and the dialog fade in, so wait that out before the look.
                await deadline.BoundAsync("letting the page settle", () => Task.Delay(500));
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"designs-{step}-{profileName}")}");
                if (profile is not null)
                {
                    var widths = await harness.EvaluateAsync<int[]>(
                        deadline, "measuring the page", "() => [document.documentElement.scrollWidth, window.innerWidth]");
                    Assert.True(widths[0] <= widths[1], $"{step} scrolls sideways on the phone: {widths[0]}px in {widths[1]}px");
                }
            }

            async Task<LocatorBoundingBoxResult> Box(ILocator of, string what) =>
                (await deadline.BoundAsync($"measuring {what}", () => of.BoundingBoxAsync()))!;

            async Task TallEnough(ILocator press, string what)
            {
                if (profile is null) return;
                var box = await Box(press, what);
                Assert.True(box.Height >= PressPx, $"{what} is {box.Height}px tall on the phone");
            }

            // The picture has arrived and is drawn, not a broken one.
            Task Loaded(string title) => deadline.BoundAsync($"loading {title}", () => Assertions.Expect(Viewer(title).Locator("img"))
                .ToHaveJSPropertyAsync("naturalWidth", BallotPicturesTests.PictureWidth));

            Task Gone() => deadline.BoundAsync("reading the viewer gone", () => Assertions.Expect(dialog).ToHaveCountAsync(0));

            // ---- The card: three cards, the recommended first, frames of one size ----
            var cards = card.Locator(".hatch-options.cards li");
            await deadline.BoundAsync("counting the cards", () => Assertions.Expect(cards).ToHaveCountAsync(3));
            await deadline.BoundAsync("reading the first card", () => Assertions.Expect(cards.Nth(0)).ToContainTextAsync("Tabs"));
            await deadline.BoundAsync("reading its mark", () => Assertions.Expect(cards.Nth(0).Locator(".hatch-option-recommended")).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the empty frame", () => Assertions.Expect(cards.Nth(2).Locator(".hatch-option-picture.empty")).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the pictures on the cards", () => Assertions.Expect(card.Locator("button.hatch-option-picture img")).ToHaveCountAsync(2));
            // The row keeps only the picture no option shows.
            await deadline.BoundAsync("reading the row", () => Assertions.Expect(card.Locator(".hatch-picture")).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading what the row holds", () => Assertions.Expect(Press(card, "Today")).ToHaveCountAsync(1));

            var boxes = new List<LocatorBoundingBoxResult>();
            var frames = new List<LocatorBoundingBoxResult>();
            for (var i = 0; i < 3; i++)
            {
                boxes.Add(await Box(cards.Nth(i), $"card {i}"));
                frames.Add(await Box(cards.Nth(i).Locator(".hatch-option-picture"), $"frame {i}"));
            }

            foreach (var frame in frames)
            {
                Assert.InRange(frame.Width, frames[0].Width - 1, frames[0].Width + 1);
                Assert.InRange(frame.Height, frames[0].Height - 1, frames[0].Height + 1);
            }

            for (var i = 1; i < 3; i++)
            {
                if (profile is null)
                {
                    Assert.InRange(boxes[i].Y, boxes[0].Y - 1, boxes[0].Y + 1);
                    Assert.True(boxes[i].X >= boxes[i - 1].X + boxes[i - 1].Width, $"card {i} is not to the right of card {i - 1}");
                }
                else
                {
                    Assert.InRange(boxes[i].X, boxes[0].X - 1, boxes[0].X + 1);
                    Assert.True(boxes[i].Y >= boxes[i - 1].Y + boxes[i - 1].Height, $"card {i} is not below card {i - 1}");
                }
            }

            foreach (var label in new[] { "Tabs", "Sidebar", "Drawer" })
                await TallEnough(Label(card, label), $"the {label} press");
            await TallEnough(Press(card, "Picture of Tabs"), "the Tabs picture");
            await TallEnough(Press(card, "Picture of Sidebar"), "the Sidebar picture");
            await TallEnough(Press(card, "Today"), "the row's picture");
            await Shot("card");

            // ---- The viewer: every option, then Choose ----
            await deadline.BoundAsync("pressing a card's picture", () => Press(card, "Picture of Tabs").ClickAsync());
            await Loaded("Tabs");
            await deadline.BoundAsync("reading its detail", () => Assertions.Expect(Viewer("Tabs")).ToContainTextAsync("One strip under the header"));
            foreach (var press in new[] { "Previous", "Next", "Close", "Choose" })
                await TallEnough(Press(Viewer("Tabs"), press), press);
            await Shot("viewer");

            await deadline.BoundAsync("pressing Next", () => Press(Viewer("Tabs"), "Next").ClickAsync());
            await Loaded("Sidebar");
            await deadline.BoundAsync("pressing Next again", () => Press(Viewer("Sidebar"), "Next").ClickAsync());
            await deadline.BoundAsync("reading the empty frame in the viewer", () => Assertions.Expect(Viewer("Drawer").Locator(".hatch-picture-viewer-image.empty")).ToBeVisibleAsync());
            await deadline.BoundAsync("reading no picture there", () => Assertions.Expect(Viewer("Drawer").Locator("img")).ToHaveCountAsync(0));
            await TallEnough(Press(Viewer("Drawer"), "Choose"), "Choose on the empty frame");
            await Shot("viewer-empty");

            await deadline.BoundAsync("choosing Drawer", () => Press(Viewer("Drawer"), "Choose").ClickAsync());
            await Gone();
            await deadline.BoundAsync("reading the next card", () => Assertions.Expect(card.Locator(".hatch-ballot-card-issue .hatch-ballot-key")).ToHaveTextAsync(seeded.OnlyOptions));
            Assert.Equal("Drawer", await deadline.BoundAsync("reading the answer back", () => AnswerAsync(baseUrl, seeded.Shown)));

            // ---- A ticket whose pictures are all on options has no row ----
            await deadline.BoundAsync("counting its cards", () => Assertions.Expect(card.Locator(".hatch-options.cards li")).ToHaveCountAsync(2));
            await deadline.BoundAsync("reading no row", () => Assertions.Expect(card.Locator(".hatch-pictures")).ToHaveCountAsync(0));
            await Shot("card-no-row");

            // ---- The thread: the same cards, and no Choose ----
            await harness.GoToAsync(deadline, $"/issues/{seeded.Shown}");
            var thread = page.Locator(".hatch-comment-question");
            await deadline.BoundAsync("counting the thread's cards", () => Assertions.Expect(thread.Locator(".hatch-options.cards li")).ToHaveCountAsync(3));
            await TallEnough(Press(thread, "Picture of Sidebar"), "the thread's picture");
            await Shot("thread");
            await deadline.BoundAsync("opening from the thread", () => Press(thread, "Picture of Sidebar").ClickAsync());
            await Loaded("Sidebar");
            await deadline.BoundAsync("reading its detail", () => Assertions.Expect(Viewer("Sidebar")).ToContainTextAsync("A column down the left"));
            await deadline.BoundAsync("reading no Choose", () => Assertions.Expect(Press(Viewer("Sidebar"), "Choose")).ToHaveCountAsync(0));
            await Shot("thread-viewer");
            await deadline.BoundAsync("closing it", () => Press(Viewer("Sidebar"), "Close").ClickAsync());
            await Gone();

            // ---- The issue page: Choose fills the box, as pressing a label does ----
            await harness.GoToAsync(deadline, $"/issues/{seeded.OnlyOptions}");
            var waiting = page.Locator(".hatch-waiting");
            var answer = waiting.GetByLabel("Your answer");
            await deadline.BoundAsync("counting the waiting cards", () => Assertions.Expect(waiting.Locator(".hatch-options.cards li")).ToHaveCountAsync(2));
            await deadline.BoundAsync("reading no row on the issue page", () => Assertions.Expect(waiting.Locator(".hatch-pictures")).ToHaveCountAsync(0));
            await Shot("issue-page");
            await deadline.BoundAsync("opening Grid", () => Press(waiting, "Picture of Grid").ClickAsync());
            await Loaded("Grid");
            await deadline.BoundAsync("choosing Grid", () => Press(Viewer("Grid"), "Choose").ClickAsync());
            await Gone();
            await deadline.BoundAsync("reading the box filled", () => Assertions.Expect(answer).ToHaveValueAsync("Grid"));
            await deadline.BoundAsync("reading Grid pressed", () => Assertions.Expect(Label(waiting, "Grid")).ToHaveAttributeAsync("aria-pressed", "true"));
            await Shot("issue-page-chosen");
            await deadline.BoundAsync("pressing the List label", () => Label(waiting, "List").ClickAsync());
            await deadline.BoundAsync("reading the box refilled", () => Assertions.Expect(answer).ToHaveValueAsync("List"));

            // ---- A label on the card sends, as it did ----
            await harness.GoToAsync(deadline, "/ballot");
            await deadline.BoundAsync("pressing the List label on the card", () => Label(card, "List").ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-clear");
            Assert.Equal("List", await deadline.BoundAsync("reading that answer back", () => AnswerAsync(baseUrl, seeded.OnlyOptions)));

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

    private sealed record Seeded(string Shown, string OnlyOptions);

    /// <summary>
    /// A task with three pictures, two of them on options of its question and a
    /// third option with none; and a task whose only pictures are on options.
    /// </summary>
    private static async Task<Seeded> SeedAsync(IServiceProvider services, string baseUrl)
    {
        var sidebar = BallotPicturesTests.Stored(BallotPicturesTests.Png(214, 122, 74));
        var tabs = BallotPicturesTests.Stored(BallotPicturesTests.Png(64, 128, 116));
        var today = BallotPicturesTests.Stored(BallotPicturesTests.Png(96, 96, 140));
        var list = BallotPicturesTests.Stored(BallotPicturesTests.Png(150, 90, 120));
        var grid = BallotPicturesTests.Stored(BallotPicturesTests.Png(120, 140, 70));
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.AddRange(sidebar, tabs, today, list, grid);
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));

        async Task<string> FileAsync(string title, string specification, string question, QuestionOptionDto[] options)
        {
            var issue = await SendAsync<IssueCreateRequest, IssueDto>(
                http, HttpMethod.Post, "/api/issues", new(project.Id, "task", title, null, null, null, null));
            await SendAsync<object, IssueDto>(http, HttpMethod.Patch, $"/api/issues/{issue.Key}", new { specification });
            await SendAsync<CommentCreateRequest, CommentDto>(
                http, HttpMethod.Post, $"/api/issues/{issue.Key}/comments", new(question, "question", null, options));
            return issue.Key;
        }

        var shown = await FileAsync(
            "The task with three looks",
            $"![Sidebar](/api/images/{sidebar.Id})\n![Tabs](/api/images/{tabs.Id})\n![Today](/api/images/{today.Id})",
            "Q-shown: where does the navigation go?",
            [
                new("Sidebar", "A column down the left", Picture: sidebar.Id.ToString()),
                new("Tabs", "One strip under the header", Recommended: true, Picture: tabs.Id.ToString()),
                new("Drawer", "Hidden until asked for"),
            ]);

        var onlyOptions = await FileAsync(
            "The task with two looks",
            $"![List](/api/images/{list.Id})\n![Grid](/api/images/{grid.Id})",
            "Q-only: a list or a grid?",
            [
                new("List", "One to a row", Recommended: true, Picture: list.Id.ToString()),
                new("Grid", "Several to a row", Picture: grid.Id.ToString()),
            ]);

        return new(shown, onlyOptions);
    }

    /// <summary>What the question on <paramref name="key"/> was answered with.</summary>
    private static async Task<string> AnswerAsync(string baseUrl, string key)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        // The card moves on after the answer is stored, so it is there to read.
        var comments = await http.GetFromJsonAsync<List<CommentDto>>($"/api/issues/{key}/comments", Web);
        return Assert.Single(comments!, c => c.Kind == "answer").Body;
    }

    private static async Task<TResponse> SendAsync<TRequest, TResponse>(HttpClient http, HttpMethod method, string path, TRequest body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Web) };
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
