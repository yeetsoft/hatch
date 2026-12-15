using System.Text;
using System.Text.Json;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3252's acceptance, in a real browser: on the running session's note form a file is attached three ways - the
/// <c>Attach</c> button, a drop on the box, a paste into it - each through <c>POST /api/attachments</c> with no project
/// named. While one uploads the box says so and <c>Save</c> waits; the link lands in the text as markdown; a refused
/// file shows the route's own sentence and leaves the text alone; and a saved note draws a picture inside the column
/// and a file as a link that downloads. With no signal <c>Attach</c> says so. Drawn at 390 and 1280 pixels, light and
/// dark; the shots are left in the case's artifact directory.
///
/// <para>Run on the phone profile, so the box is the plain one: a touch screen never loads the editor, and the paste
/// and the drop listeners it shares with Monaco are the same code. Drag and paste events are dispatched in the page,
/// as <see cref="DescriptionDropTests"/> and <see cref="DescriptionPasteTests"/> do for the board's.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckAttachTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 100;

    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "ATCH";

    private const string Bar = "section.peck-clocked-in";

    private const string Box = "#peck-note-box";

    private const string DropZone = ".peck-dropzone";

    private const string FileInput = ".peck-dropzone ~ .peck-ticket-row input[type=file]";

    private const string Notes = ".peck-note-list .peck-note";

    private static readonly byte[] FakePdfBytes = Encoding.UTF8.GetBytes("not really a pdf, just bytes the server never looks inside");

    private const string SeedScript = """
        async ([key]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true })).status, (await call('POST', '/api/lists', { key, name: 'Chores' })).status];
          const made = await call('POST', `/api/lists/${key}/todos`, { title: 'Water the herbs' });
          statuses.push(made.status);
          statuses.push((await call('PUT', `/api/todos/${made.json?.key}/place`)).status);
          statuses.push((await call('PUT', `/api/lists/${key}/today`, { afterKey: made.json?.key })).status);
          return { statuses };
        }
        """;

    private const string ClockScript = """
        async ([path]) => {
          const response = await fetch(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
          return response.status;
        }
        """;

    /// <summary>Runs in the page: a drag of one file over the drop zone, ending in the drop. A picture is drawn on a canvas at the width asked for, so what the note draws is a real PNG wider than the phone.</summary>
    private const string DropScript = """
        async ([selector, name, type, base64, width]) => {
          let blob;
          if (width > 0) {
            const canvas = document.createElement('canvas');
            canvas.width = width;
            canvas.height = 40;
            const ctx = canvas.getContext('2d');
            ctx.fillStyle = '#c33';
            ctx.fillRect(0, 0, width, 40);
            blob = await new Promise((resolve) => canvas.toBlob(resolve, 'image/png'));
          } else {
            blob = new Blob([Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))], { type });
          }
          const transfer = new DataTransfer();
          transfer.items.add(new File([blob], name, { type }));
          const host = document.querySelector(selector);
          for (const eventType of ['dragenter', 'dragover']) host.dispatchEvent(new DragEvent(eventType, { dataTransfer: transfer, bubbles: true, cancelable: true }));
          // React draws the overlay after the event, not during it.
          await new Promise((resolve) => setTimeout(resolve, 100));
          const shown = document.querySelector('.peck-dropzone__overlay')?.textContent ?? null;
          const canceled = !host.dispatchEvent(new DragEvent('drop', { dataTransfer: transfer, bubbles: true, cancelable: true }));
          return { shown, canceled };
        }
        """;

    /// <summary>Runs in the page: a text drag, which the zone must leave alone.</summary>
    private const string TextDragScript = """
        async ([selector]) => {
          const transfer = new DataTransfer();
          transfer.setData('text/plain', 'x');
          const host = document.querySelector(selector);
          host.dispatchEvent(new DragEvent('dragenter', { dataTransfer: transfer, bubbles: true, cancelable: true }));
          await new Promise((resolve) => setTimeout(resolve, 100));
          return {
            shown: document.querySelector('.peck-dropzone__overlay') !== null,
            canceled: !host.dispatchEvent(new DragEvent('drop', { dataTransfer: transfer, bubbles: true, cancelable: true })),
          };
        }
        """;

    /// <summary>Runs in the page: a picture pasted into the box, drawn on a canvas so the page can decode it.</summary>
    private const string PasteScript = """
        async ([selector]) => {
          const canvas = document.createElement('canvas');
          canvas.width = 900;
          canvas.height = 40;
          const ctx = canvas.getContext('2d');
          ctx.fillStyle = '#36c';
          ctx.fillRect(0, 0, 900, 40);
          const blob = await new Promise((resolve) => canvas.toBlob(resolve, 'image/png'));
          const transfer = new DataTransfer();
          transfer.items.add(new File([blob], 'pasted.png', { type: 'image/png' }));
          const host = document.querySelector(selector);
          return !host.dispatchEvent(new ClipboardEvent('paste', { clipboardData: transfer, bubbles: true, cancelable: true }));
        }
        """;

    /// <summary>Runs in the page: what the form and the notes are, as a person sees them.</summary>
    private const string ReadScript = """
        () => {
          const root = document.scrollingElement;
          const small = [...document.querySelectorAll('.peck-note-form button, .peck-note-box, .peck-todo-back')]
            .filter((el) => el.getBoundingClientRect().height < 43.5)
            .map((el) => `${el.className}: ${el.getBoundingClientRect().height}`);
          const attach = [...document.querySelectorAll('.peck-note-form button')].find((b) => b.textContent.trim() === 'Attach');
          const save = [...document.querySelectorAll('.peck-note-form button[type=submit]')][0];
          return {
            scroll: root.scrollWidth,
            client: root.clientWidth,
            small,
            box: document.querySelector('#peck-note-box')?.value ?? null,
            attachDisabled: attach?.disabled ?? null,
            saveDisabled: save?.disabled ?? null,
            said: [...document.querySelectorAll('.peck-attach-said')].map((s) => s.textContent.trim()),
            alert: document.querySelector('.peck-note-form [role=alert]')?.textContent ?? null,
          };
        }
        """;

    /// <summary>Runs in the page: the saved note's pictures and links, and how wide each picture is drawn beside the text it sits in.</summary>
    private const string SavedScript = """
        () => {
          const text = document.querySelector('.peck-note-list .peck-note-text');
          const column = text.getBoundingClientRect().width;
          return {
            column,
            pictures: [...text.querySelectorAll('img')].map((img) => ({ src: img.getAttribute('src'), loaded: img.complete && img.naturalWidth > 0, natural: img.naturalWidth, drawn: img.getBoundingClientRect().width })),
            links: [...text.querySelectorAll('a')].map((a) => ({ href: a.getAttribute('href'), text: a.textContent })),
          };
        }
        """;

    private const string HeadersScript = """
        async ([path]) => {
          const response = await fetch(path);
          return { status: response.status, disposition: response.headers.get('Content-Disposition'), type: response.headers.get('Content-Type') };
        }
        """;

    private async Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", ReadScript);

    private async Task ShotsAsync(E2eHarness harness, Deadline deadline, string name, bool computer = true)
    {
        var page = harness.Page!;
        foreach (var (width, height, label) in computer ? new[] { (390, 844, "390"), (1280, 900, "1280") } : new[] { (390, 844, "390") })
        {
            await harness.SetViewportAsync(deadline, width, height);
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("emulating the scheme", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await deadline.BoundAsync("letting it draw", () => page.WaitForTimeoutAsync(150));
                var read = await ReadAsync(harness, deadline);
                Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"{name} scrolls sideways at {label} {scheme}: {read}");
                Assert.True(read.GetProperty("small").GetArrayLength() == 0, $"{name} has a control under 44px at {label} {scheme}: {read}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-attach-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    private async Task<(E2eHarness Harness, Deadline Deadline, IPage Page)> StartAsync(string name)
    {
        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
        Assert.True(File.Exists(E2eHarness.PeckBundleIndex()), "build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");
        await harness.CreateDatabasesAsync(deadline);
        var baseUrl = await harness.StartHostAsync(deadline);

        await harness.OpenAsync(deadline, baseUrl, $"/peck/lists/{ListKey}");
        var page = harness.Page!;
        await harness.WaitForVisibleAsync(deadline, "h1:text-is(\"Today\")");
        var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey });
        Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.True(status.GetInt32() is 200 or 201 or 204, seeded.ToString()));
        await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
        await harness.SetViewportAsync(deadline, 390, 844);

        Assert.Equal(200, (await harness.EvaluateAsync<JsonElement>(deadline, "clocking in", ClockScript, new object[] { "/api/me/work-sessions/clock-in" })).GetInt32());
        await deadline.BoundAsync("reloading", () => page.ReloadAsync());
        await harness.WaitForVisibleAsync(deadline, Bar);
        await harness.GoToAsync(deadline, "/peck/note");
        await harness.WaitForVisibleAsync(deadline, Box);
        return (harness, deadline, page);
    }

    private static async Task EndAsync(E2eHarness harness, Exception? failure)
    {
        if (failure is not null) harness.Fail();
        await harness.DisposeAsync();
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task AFile_IsAttachedByTheButtonADropAndAPaste_WaitsForSave_AndShowsInTheSavedNote()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckAttach");
        Exception? failure = null;
        try
        {
            var empty = await ReadAsync(harness, deadline);
            output.WriteLine($"the empty form: {empty}");
            Assert.False(empty.GetProperty("attachDisabled").GetBoolean());
            await ShotsAsync(harness, deadline, "1-the-button");

            // The button's file input takes any file: no accept, so a phone's chooser offers the camera, the photos and the files.
            Assert.Null(await page.Locator(FileInput).GetAttributeAsync("accept"));
            Assert.Null(await page.Locator(FileInput).GetAttributeAsync("multiple"));

            // The upload is held, so the wait is there to be seen: the box says so and Save is shut, though there is text.
            await deadline.BoundAsync("typing", () => page.Keyboard.TypeAsync("Sent the invoice: "));
            var release = new TaskCompletionSource();
            await deadline.BoundAsync("holding the upload", () => page.RouteAsync("**/api/attachments", async route =>
            {
                await release.Task;
                await route.ContinueAsync();
            }));
            await harness.SetInputFilesAsync(deadline, FileInput, "invoice.pdf", "application/pdf", FakePdfBytes);
            await deadline.BoundAsync("reading the wait", () => Assertions.Expect(page.GetByText("Uploading a file…")).ToBeVisibleAsync());
            var waiting = await ReadAsync(harness, deadline);
            output.WriteLine($"while it uploads: {waiting}");
            Assert.True(waiting.GetProperty("saveDisabled").GetBoolean());
            Assert.True(waiting.GetProperty("attachDisabled").GetBoolean());
            await ShotsAsync(harness, deadline, "2-uploading", computer: false);
            release.SetResult();
            await deadline.BoundAsync("waiting for the link", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(@"^Sent the invoice: \[invoice\.pdf\]\(/api/attachments/[0-9a-f-]{36}\)$")));
            await harness.UnrouteAllAsync(deadline);
            var done = await ReadAsync(harness, deadline);
            Assert.False(done.GetProperty("saveDisabled").GetBoolean());
            Assert.Equal(0, done.GetProperty("said").GetArrayLength());

            // A file the route refuses: its own sentence, and the text as it was.
            var before = done.GetProperty("box").GetString();
            await harness.SetInputFilesAsync(deadline, FileInput, "empty.txt", "text/plain", []);
            await deadline.BoundAsync("reading the refusal", () => Assertions.Expect(page.GetByRole(AriaRole.Alert).GetByText("that file is empty")).ToBeVisibleAsync());
            Assert.Equal(before, (await ReadAsync(harness, deadline)).GetProperty("box").GetString());
            await ShotsAsync(harness, deadline, "3-refused", computer: false);

            // A text drag is none of the zone's business.
            var text = await harness.EvaluateAsync<JsonElement>(deadline, "dragging text", TextDragScript, new object[] { DropZone });
            Assert.False(text.GetProperty("shown").GetBoolean());
            Assert.False(text.GetProperty("canceled").GetBoolean());

            // A dropped picture wider than the phone: the zone says so while it is over, claims the drop, and the link is an image.
            var dropped = await harness.EvaluateAsync<JsonElement>(deadline, "dropping a picture", DropScript, new object[] { DropZone, "wide.png", "image/png", "", 1200 });
            Assert.Equal("Drop to attach", dropped.GetProperty("shown").GetString());
            Assert.True(dropped.GetProperty("canceled").GetBoolean());
            await deadline.BoundAsync("waiting for the picture", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(@"!\[wide\.png\]\(/api/images/[0-9a-f-]{36}\)")));

            // A pasted picture, in the plain box.
            Assert.True(await harness.EvaluateAsync<bool>(deadline, "pasting a picture", PasteScript, new object[] { Box }));
            await deadline.BoundAsync("waiting for the pasted picture", () => Assertions.Expect(page.Locator(Box)).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(@"!\[pasted\.png\]\(/api/images/[0-9a-f-]{36}\)")));
            var all = await ReadAsync(harness, deadline);
            output.WriteLine($"the text: {all.GetProperty("box").GetString()}");
            Assert.False(all.GetProperty("saveDisabled").GetBoolean());
            await ShotsAsync(harness, deadline, "4-linked");

            // Saved: the picture inside the column, the file a link that downloads.
            await deadline.BoundAsync("saving", () => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the note", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(1));
            await deadline.BoundAsync("waiting for the pictures", () => page.WaitForFunctionAsync("() => [...document.querySelectorAll('.peck-note-text img')].length === 2 && [...document.querySelectorAll('.peck-note-text img')].every((i) => i.complete && i.naturalWidth > 0)"));
            var saved = await harness.EvaluateAsync<JsonElement>(deadline, "reading the saved note", SavedScript);
            output.WriteLine($"the saved note: {saved}");
            var column = saved.GetProperty("column").GetDouble();
            var pictures = saved.GetProperty("pictures").EnumerateArray().ToArray();
            Assert.Equal(2, pictures.Length);
            Assert.All(pictures, picture => Assert.True(picture.GetProperty("drawn").GetDouble() <= column + 0.5, $"a picture is wider than its column: {picture} in {column}"));
            Assert.Contains(pictures, picture => picture.GetProperty("natural").GetInt32() > column);
            var link = Assert.Single(saved.GetProperty("links").EnumerateArray());
            Assert.Equal("invoice.pdf", link.GetProperty("text").GetString());
            var served = await harness.EvaluateAsync<JsonElement>(deadline, "reading the file", HeadersScript, new object[] { link.GetProperty("href").GetString()! });
            Assert.Equal(200, served.GetProperty("status").GetInt32());
            Assert.StartsWith("attachment", served.GetProperty("disposition").GetString());
            await ShotsAsync(harness, deadline, "5-saved");

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Attach_NeedsSignal()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckAttachOffline");
        Exception? failure = null;
        try
        {
            await deadline.BoundAsync("typing", () => page.Keyboard.TypeAsync("written with no signal"));
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await deadline.BoundAsync("reading the sentence", () => Assertions.Expect(page.GetByText("Attach needs signal.")).ToBeVisibleAsync());
            var offline = await ReadAsync(harness, deadline);
            output.WriteLine($"offline: {offline}");
            Assert.True(offline.GetProperty("attachDisabled").GetBoolean());
            Assert.Equal("written with no signal", offline.GetProperty("box").GetString());
            await ShotsAsync(harness, deadline, "6-needs-signal", computer: false);

            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await deadline.BoundAsync("reading the button again", () => Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Attach", Exact = true })).ToBeEnabledAsync());
            Assert.Equal(0, await page.GetByText("Attach needs signal.").CountAsync());

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }

    /// <summary>Runs in the page: how many Attach buttons are drawn, whether any control is under 44px, and whether the page scrolls sideways.</summary>
    private const string OtherBoxesScript = """
        () => {
          const root = document.scrollingElement;
          const attach = [...document.querySelectorAll('button')].filter((b) => b.textContent.trim() === 'Attach');
          return {
            attach: attach.length,
            small: attach.filter((b) => b.getBoundingClientRect().height < 43.5).length,
            scroll: root.scrollWidth,
            client: root.clientWidth,
          };
        }
        """;

    private async Task OtherShotsAsync(E2eHarness harness, Deadline deadline, string name, int attach)
    {
        var page = harness.Page!;
        foreach (var (width, height, label) in new[] { (390, 844, "390"), (1280, 900, "1280") })
        {
            await harness.SetViewportAsync(deadline, width, height);
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await deadline.BoundAsync("emulating the scheme", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));
                await deadline.BoundAsync("letting it draw", () => page.WaitForTimeoutAsync(150));
                var read = await harness.EvaluateAsync<JsonElement>(deadline, "reading the screen", OtherBoxesScript);
                Assert.Equal(attach, read.GetProperty("attach").GetInt32());
                Assert.Equal(0, read.GetProperty("small").GetInt32());
                Assert.True(read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(), $"{name} scrolls sideways at {label} {scheme}: {read}");
                output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-attach-{name}-{label}-{scheme.ToString().ToLowerInvariant()}")}");
            }
        }

        await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
        await harness.SetViewportAsync(deadline, 390, 844);
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task EveryOtherNoteBox_HasAttach_EditAndAddASession()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (harness, deadline, page) = await StartAsync("PeckAttachBoxes");
        Exception? failure = null;
        try
        {
            // A note to edit, written through the API; Edit opens the same form a session's page opens for Add a note.
            await harness.EvaluateAsync<JsonElement>(deadline, "writing a note", """
                async () => {
                  const running = await (await fetch('/api/me/work-sessions/running')).json();
                  const response = await fetch(`/api/me/work-sessions/${running.session.id}/entries`, {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ id: crypto.randomUUID(), text: 'A note to edit' }),
                  });
                  return response.status;
                }
                """);
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await deadline.BoundAsync("waiting for the note", () => Assertions.Expect(page.Locator(Notes)).ToHaveCountAsync(1));
            await deadline.BoundAsync("pressing Edit", () => page.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync());
            await deadline.BoundAsync("waiting for the edit form", () => Assertions.Expect(page.Locator("form.peck-note-edit")).ToBeVisibleAsync());
            // The new note's form above it, and the edit form's own: two.
            await OtherShotsAsync(harness, deadline, "7-edit", attach: 2);

            // Add a session: a box for each note, each with its own Attach.
            await harness.GoToAsync(deadline, "/peck/time/new");
            await deadline.BoundAsync("waiting for the form", () => Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Add a note", Exact = true })).ToBeVisibleAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a note", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Add a note", Exact = true }).ClickAsync();
            await OtherShotsAsync(harness, deadline, "8-add-a-session", attach: 2);

            harness.AssertNoPageErrors();
        }
        catch (Exception e) when (e is not Xunit.SkipException)
        {
            failure = e;
            throw;
        }
        finally
        {
            await EndAsync(harness, failure);
        }
    }
}
