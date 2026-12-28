using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4047: a ticket's pictures beside its questions, rendered. A ticket whose
/// Specification links two pictures shows both under its question on the
/// Ballot's card, the list by issue, the peek and the issue page; one that links
/// none shows no row. Pressing one opens the viewer, the arrows and Previous
/// step, and Escape closes the viewer alone. At the phone profile every press is
/// at least 44px tall and the viewer fills the screen.
///
/// <para>The real API and bundle against the harness's own scratch databases,
/// never a real board. Each look is saved as a PNG beside the case's artifacts.</para>
/// </summary>
public class BallotPicturesTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    /// <summary>The smallest a press may be for a finger, in CSS pixels.</summary>
    private const double PressPx = 44;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBallot_ShowsATicketsPictures_AtTheDesktopProfile() => RunAsync("BallotPicturesDesktop", "desktop", null);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBallot_ShowsATicketsPictures_AtThePhoneProfile()
    {
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);
        return RunAsync("BallotPicturesPhone", "phone", DeviceProfile.IPhone14Pro);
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
            var seeded = await deadline.BoundAsync("filing the two questions", () => SeedAsync(harness.Services, baseUrl));
            await harness.OpenAsync(deadline, baseUrl, "/ballot");
            await harness.WaitForTopBarAsync(deadline);
            await harness.WaitForVisibleAsync(deadline, ".hatch-ballot-card");
            var page = harness.Page!;
            var card = page.Locator(".hatch-ballot-card");
            var dialog = page.GetByRole(AriaRole.Dialog);
            ILocator Viewer(string title) => page.GetByRole(AriaRole.Dialog, new() { Name = title, Exact = true });
            ILocator Press(ILocator within, string label) => within.GetByRole(AriaRole.Button, new() { Name = label, Exact = true });

            async Task Shot(string step)
            {
                // The card and the dialog fade in, so wait that out before the look.
                await deadline.BoundAsync("letting the page settle", () => Task.Delay(500));
                output.WriteLine($"saved {await harness.FullPageScreenshotAsync(deadline, $"pictures-{step}-{profileName}")}");
                if (profile is not null)
                {
                    var widths = await harness.EvaluateAsync<int[]>(
                        deadline, "measuring the page", "() => [document.documentElement.scrollWidth, window.innerWidth]");
                    Assert.True(widths[0] <= widths[1], $"{step} scrolls sideways on the phone: {widths[0]}px in {widths[1]}px");
                }
            }

            async Task TallEnough(ILocator press, string what)
            {
                if (profile is null) return;
                var box = await deadline.BoundAsync($"measuring {what}", () => press.BoundingBoxAsync());
                Assert.True(box!.Height >= PressPx, $"{what} is {box.Height}px tall on the phone");
            }

            // The picture has arrived and is drawn, not a broken one.
            Task Loaded(string title) => deadline.BoundAsync($"loading {title}", () => Assertions.Expect(Viewer(title).Locator("img"))
                .ToHaveJSPropertyAsync("naturalWidth", PictureWidth));

            // ---- The card ----
            await deadline.BoundAsync("reading the card's pictures", () => Assertions.Expect(card.Locator(".hatch-picture")).ToHaveCountAsync(2));
            await TallEnough(Press(card, "Before"), "the card's first picture");
            await TallEnough(Press(card, "After"), "the card's second picture");
            await Shot("card");

            await deadline.BoundAsync("pressing the second picture", () => Press(card, "After").ClickAsync());
            await Loaded("After");
            await TallEnough(Press(Viewer("After"), "Previous"), "Previous");
            await TallEnough(Press(Viewer("After"), "Next"), "Next");
            await TallEnough(Press(Viewer("After"), "Close"), "Close");
            await deadline.BoundAsync("reading Next as spent", () => Assertions.Expect(Press(Viewer("After"), "Next")).ToBeDisabledAsync());
            if (profile is not null)
            {
                var fill = await harness.EvaluateAsync<int[]>(
                    deadline, "measuring the viewer",
                    "() => { const b = document.querySelector('[aria-modal=true]').getBoundingClientRect();"
                    + " return [Math.round(b.width), window.innerWidth, Math.round(b.height), window.innerHeight]; }");
                Assert.True(fill[0] == fill[1] && fill[2] == fill[3], $"the viewer is {fill[0]}x{fill[2]} on a {fill[1]}x{fill[3]} screen");
            }
            await Shot("viewer");

            await deadline.BoundAsync("pressing Previous", () => Press(Viewer("After"), "Previous").ClickAsync());
            await Loaded("Before");
            await deadline.BoundAsync("stepping right", () => page.Keyboard.PressAsync("ArrowRight"));
            await Loaded("After");
            await deadline.BoundAsync("stepping left", () => page.Keyboard.PressAsync("ArrowLeft"));
            await Loaded("Before");

            await deadline.BoundAsync("pressing Escape", () => page.Keyboard.PressAsync("Escape"));
            await deadline.BoundAsync("reading the viewer gone", () => Assertions.Expect(dialog).ToHaveCountAsync(0));
            await deadline.BoundAsync("reading the card as it was", () => Assertions.Expect(card.Locator(".hatch-ballot-card-issue .hatch-ballot-key")).ToHaveTextAsync(seeded.Shown));
            await deadline.BoundAsync("reading the card's row again", () => Assertions.Expect(card.Locator(".hatch-picture")).ToHaveCountAsync(2));

            // ---- The list by issue: one row, and none on the bare ticket ----
            await deadline.BoundAsync("showing the list", () => Press(page.Locator(".hatch-ballot-switch"), "By issue").ClickAsync());
            var nodes = page.Locator(".hatch-ballot-node");
            await deadline.BoundAsync("counting the issues", () => Assertions.Expect(nodes).ToHaveCountAsync(2));
            var shown = nodes.Filter(new() { HasText = "Q-shown" });
            var bare = nodes.Filter(new() { HasText = "Q-bare" });
            await deadline.BoundAsync("reading the list's row", () => Assertions.Expect(shown.Locator(".hatch-picture")).ToHaveCountAsync(2));
            await deadline.BoundAsync("reading no row on the bare ticket", () => Assertions.Expect(bare.Locator(".hatch-pictures")).ToHaveCountAsync(0));
            await TallEnough(Press(shown, "Before"), "the list's picture");
            await Shot("list");

            // ---- The peek: Escape closes the viewer and leaves the peek ----
            await deadline.BoundAsync("opening the peek", () => Press(shown, "Preview").ClickAsync());
            var peek = page.Locator("[aria-modal=true]:has(.hatch-peek)");
            await deadline.BoundAsync("reading the peek's row", () => Assertions.Expect(peek.Locator(".hatch-picture")).ToHaveCountAsync(2));
            await TallEnough(Press(peek, "After"), "the peek's picture");
            await Shot("peek");
            await deadline.BoundAsync("opening a picture over the peek", () => Press(peek, "After").ClickAsync());
            await Loaded("After");
            await deadline.BoundAsync("counting both dialogs", () => Assertions.Expect(dialog).ToHaveCountAsync(2));
            await Shot("viewer-over-peek");
            await deadline.BoundAsync("pressing Escape over the peek", () => page.Keyboard.PressAsync("Escape"));
            await deadline.BoundAsync("reading the peek still open", () => Assertions.Expect(dialog).ToHaveCountAsync(1));
            await deadline.BoundAsync("reading the peek itself", () => Assertions.Expect(peek).ToBeVisibleAsync());
            await deadline.BoundAsync("closing the peek", () => page.Keyboard.PressAsync("Escape"));
            await deadline.BoundAsync("reading the peek gone", () => Assertions.Expect(dialog).ToHaveCountAsync(0));

            // ---- The issue page's Waiting on you card ----
            await harness.GoToAsync(deadline, $"/issues/{seeded.Shown}");
            var waiting = page.Locator(".hatch-waiting");
            await deadline.BoundAsync("reading the issue page's row", () => Assertions.Expect(waiting.Locator(".hatch-picture")).ToHaveCountAsync(2));
            await TallEnough(Press(waiting, "Before"), "the issue page's picture");
            await Shot("issue-page");
            await deadline.BoundAsync("opening from the issue page", () => Press(waiting, "Before").ClickAsync());
            await Loaded("Before");
            await deadline.BoundAsync("closing with its Close", () => Press(Viewer("Before"), "Close").ClickAsync());
            await deadline.BoundAsync("reading it gone", () => Assertions.Expect(dialog).ToHaveCountAsync(0));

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

    internal const int PictureWidth = 1200;
    private const int PictureHeight = 800;

    private sealed record Seeded(string Shown, string Bare);

    /// <summary>A task whose Specification links two stored pictures, and one that links none, each with a question.</summary>
    private static async Task<Seeded> SeedAsync(IServiceProvider services, string baseUrl)
    {
        var before = Stored(Png(214, 122, 74));
        var after = Stored(Png(64, 128, 116));
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            db.AddRange(before, after);
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await SendAsync<ProjectCreateRequest, ProjectDto>(http, HttpMethod.Post, "/api/projects", new("E2E", "E2E"));

        async Task<IssueDto> FileIssue(string title) =>
            await SendAsync<IssueCreateRequest, IssueDto>(http, HttpMethod.Post, "/api/issues", new(project.Id, "task", title, null, null, null, null));

        async Task Ask(IssueDto issue, string body) =>
            await SendAsync<CommentCreateRequest, CommentDto>(
                http, HttpMethod.Post, $"/api/issues/{issue.Key}/comments",
                new(body, "question", null, [new("keep", "Costs nothing", true), new("drop", "Costs a rewrite", false)]));

        var shown = await FileIssue("The task with two pictures");
        await SendAsync<object, IssueDto>(
            http, HttpMethod.Patch, $"/api/issues/{shown.Key}",
            new { specification = $"Two looks.\n\n![Before](/api/images/{before.Id})\n![After](/api/images/{after.Id})" });
        await Ask(shown, "Q-shown: which of the two looks?");

        var bare = await FileIssue("The task with no picture");
        await Ask(bare, "Q-bare: keep it or drop it?");

        return new(shown.Key, bare.Key);
    }

    internal static EfHatchAttachment Stored(byte[] png) => new()
    {
        Id = Guid.NewGuid(),
        Bytes = png,
        ContentType = "image/png",
        FileName = "image.png",
        Size = png.Length,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    /// <summary>
    /// A PNG of one colour with a paler border, large enough that how it is scaled
    /// shows in a screenshot.
    /// </summary>
    internal static byte[] Png(byte r, byte g, byte b)
    {
        var raw = new byte[PictureHeight * (1 + PictureWidth * 3)];
        for (var y = 0; y < PictureHeight; y++)
        {
            for (var x = 0; x < PictureWidth; x++)
            {
                var edge = x < 40 || y < 40 || x >= PictureWidth - 40 || y >= PictureHeight - 40;
                var at = y * (1 + PictureWidth * 3) + 1 + x * 3;
                (raw[at], raw[at + 1], raw[at + 2]) = edge ? ((byte)235, (byte)225, (byte)200) : (r, g, b);
            }
        }

        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, PictureWidth);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), PictureHeight);
        header[8] = 8; // bits a channel
        header[9] = 2; // red, green, blue

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", packed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var body = new byte[4 + data.Length];
        for (var i = 0; i < 4; i++) body[i] = (byte)type[i];
        data.CopyTo(body, 4);

        var crc = 0xFFFFFFFFu;
        foreach (var value in body)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }

        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        png.Write(number);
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
