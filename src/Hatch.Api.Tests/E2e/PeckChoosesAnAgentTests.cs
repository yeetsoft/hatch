using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3075's acceptance, in a real browser: Mary, alone in a list with no key of her own, sees the
/// "Your agent" row say None and its picker say she has no keys, with a link to the docs. She mints
/// a key through <c>fetch('/api/runners', …)</c> in the page - Peck mints none, so the test does -
/// and lets it in; it reads back after a reload. The key is then given one of the list's todos
/// through <c>PUT /api/issues/{key}/assignee</c>, the way HA-3074's write already allows for a
/// member's own agent. Taking the agent out again shows the open-todo count and asks to go on
/// before it does, and the todo lands back on Mary's own row once it has. The sheet is measured at
/// 390px wide in light and dark, on <see cref="DeviceProfile.IPhone14ProChromium"/> as
/// <see cref="PeckMakesAListTests"/> explains; offline, the row says it needs signal and opens
/// nothing.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class PeckChoosesAnAgentTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 180;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string MaryName = "Mary Garden";

    private const string ListKey = "GRDN";

    private const string TodoTitle = "Water the plants";

    private const string KeyName = "Loop One";

    private const string PeopleSheet = "dialog.peck-sheet[open] h2:text-is(\"People in this list\")";

    private const string AgentSheet = "dialog.peck-sheet[open] h2:text-is(\"Your agent\")";

    private const string AddMark = "button.peck-list-others--add";

    private const string AgentRow = "dialog.peck-sheet[open] button.peck-field-button";

    /// <summary>Runs in the page: makes the list, with Mary as its owner, and one todo in it. Answers the todo's key.</summary>
    private const string SeedScript = """
        async ([key, title]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
            return { status: response.status, json: await response.json().catch(() => null) };
          };
          const statuses = [(await call('POST', '/api/lists', { key, name: 'Garden' })).status];
          const made = await call('POST', `/api/lists/${key}/todos`, { title });
          statuses.push(made.status);
          return { statuses, todoKey: made.json?.key };
        }
        """;

    /// <summary>Runs in the page: mints a runner of Mary's own, the way the Runners page would. Answers its key's id.</summary>
    private const string MintKeyScript = """
        async (name) => {
          const response = await fetch('/api/runners', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name }) });
          const json = await response.json().catch(() => null);
          return { status: response.status, apiKeyId: json?.runner?.apiKeyId ?? null };
        }
        """;

    /// <summary>Runs in the page: gives a todo to a key, as a member gives their own agent one.</summary>
    private const string AssignToKeyScript = """
        async ([todoKey, apiKeyId]) => {
          const response = await fetch(`/api/issues/${todoKey}/assignee`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ kind: 'key', id: apiKeyId }),
          });
          return { status: response.status, body: await response.json().catch(() => null) };
        }
        """;

    /// <summary>Runs in the page: Hatch's own answer for the list, read fresh.</summary>
    private const string ReadListScript = """
        async (key) => {
          const response = await fetch(`/api/lists/${key}/full`);
          if (!response.ok) throw new Error(`the list answered ${response.status}`);
          return await response.json();
        }
        """;

    /// <summary>Runs in the page: whether anything spills sideways, and how tall each thing to press in the open sheet is.</summary>
    private const string FitScript = """
        () => {
          const root = document.scrollingElement;
          const sheets = [...document.querySelectorAll('dialog.peck-sheet[open]')];
          const top = sheets[sheets.length - 1];
          const pressable = top ? [...top.querySelectorAll('button, input')].map((el) => el.getBoundingClientRect().height) : [];
          return {
            scroll: root.scrollWidth,
            client: root.clientWidth,
            sheetScroll: top?.scrollWidth ?? 0,
            sheetClient: top?.clientWidth ?? 0,
            shortest: pressable.length ? Math.min(...pressable) : 0,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task Peck_LetsAnOwnKeyInAsAnAgentAndTakesItOutAgain()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness("PeckChoosesAnAgent");
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await SignedOut.AddPersonAsync(harness, deadline, MaryName, PersonRole.User);
            await harness.OpenAsync(deadline, baseUrl, "/auth/");
            await SignedOut.SignInAsync(harness, deadline, mary, "the phone");
            await harness.GoToAsync(deadline, "/peck/");

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "seeding the list", SeedScript, new[] { ListKey, TodoTitle });
            Assert.All(seeded.GetProperty("statuses").EnumerateArray(), status => Assert.InRange(status.GetInt32(), 200, 204));
            var todoKey = seeded.GetProperty("todoKey").GetString()!;

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, AddMark);

            // With no key, the picker says so and links to the docs.
            await harness.ClickAsync(deadline, AddMark);
            await harness.WaitForVisibleAsync(deadline, PeopleSheet);
            await harness.WaitForVisibleAsync(deadline, $"{AgentRow}[aria-label=\"Your agent: None. Change\"]");
            await harness.ClickAsync(deadline, AgentRow);
            await harness.WaitForVisibleAsync(deadline, AgentSheet);
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet[open] p:text-is(\"You have no keys.\")");
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet[open] a[href=\"/docs/peck#setting-up-your-agent\"]");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, AgentSheet);
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, PeopleSheet);

            // Mary mints a key of her own - Peck has no way to, so the test does, as the Runners page would.
            var minted = await harness.EvaluateAsync<JsonElement>(deadline, "minting a key", MintKeyScript, KeyName);
            Assert.InRange(minted.GetProperty("status").GetInt32(), 200, 201);
            var apiKeyId = minted.GetProperty("apiKeyId").GetString()!;

            // She lets it in: there was no agent before, so it goes through at once.
            await harness.ClickAsync(deadline, AddMark);
            await harness.WaitForVisibleAsync(deadline, PeopleSheet);
            await harness.ClickAsync(deadline, AgentRow);
            await harness.WaitForVisibleAsync(deadline, AgentSheet);
            await harness.ClickAsync(deadline, $"dialog.peck-sheet[open] button.peck-choice .peck-choice-label:text-is(\"{KeyName}\")");
            await harness.WaitForHiddenAsync(deadline, AgentSheet);
            await harness.WaitForVisibleAsync(deadline, $"{AgentRow}[aria-label=\"Your agent: {KeyName}. Change\"]");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, PeopleSheet);

            // It reads back after a reload.
            await harness.Page!.ReloadAsync();
            await harness.WaitForVisibleAsync(deadline, AddMark);
            await harness.ClickAsync(deadline, AddMark);
            await harness.WaitForVisibleAsync(deadline, PeopleSheet);
            await harness.WaitForVisibleAsync(deadline, $"{AgentRow}[aria-label=\"Your agent: {KeyName}. Change\"]");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, PeopleSheet);

            // The key is given the todo, the way a member gives their own agent one.
            var assigned = await harness.EvaluateAsync<JsonElement>(deadline, "giving the todo to the key", AssignToKeyScript, new[] { todoKey, apiKeyId });
            Assert.Equal(200, assigned.GetProperty("status").GetInt32());

            // Taking the agent out says how many open todos come back, and fits a phone in light and dark.
            await harness.ClickAsync(deadline, AddMark);
            await harness.WaitForVisibleAsync(deadline, PeopleSheet);
            await harness.ClickAsync(deadline, AgentRow);
            await harness.WaitForVisibleAsync(deadline, AgentSheet);
            await harness.ClickAsync(deadline, "dialog.peck-sheet[open] button.peck-choice .peck-choice-label:text-is(\"None\")");
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet[open] p:text-is(\"1 will come back to you.\")");

            var phone = harness.Page!.ViewportSize!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await AssertFitsAsync(harness, deadline, "the confirm step at 390px, light");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-confirm-light")}");
            await deadline.BoundAsync("emulating dark", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await AssertFitsAsync(harness, deadline, "the confirm step at 390px, dark");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-agent-confirm-dark")}");
            await deadline.BoundAsync("emulating light", () => harness.Page!.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, phone.Width, phone.Height);

            await harness.ClickAsync(deadline, "dialog.peck-sheet[open] button.peck-button:text-is(\"Confirm\")");
            await harness.WaitForHiddenAsync(deadline, AgentSheet);
            await harness.WaitForVisibleAsync(deadline, $"{AgentRow}[aria-label=\"Your agent: None. Change\"]");
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, PeopleSheet);

            // The todo is back on Mary's own row.
            var after = await harness.EvaluateAsync<JsonElement>(deadline, "reading the list", ReadListScript, ListKey);
            var todo = after.GetProperty("open").EnumerateArray().Single(one => one.GetProperty("key").GetString() == todoKey);
            Assert.Equal(MaryName, todo.GetProperty("assignee").GetProperty("name").GetString());

            // With no signal the row says so, disabled, and opens nothing: a disabled button takes no click.
            await deadline.BoundAsync("going offline", () => harness.Page!.Context.SetOfflineAsync(true));
            await harness.ClickAsync(deadline, AddMark);
            await harness.WaitForVisibleAsync(deadline, PeopleSheet);
            await harness.WaitForVisibleAsync(deadline, "dialog.peck-sheet[open] :text-is(\"Changing your agent needs signal.\")");
            await deadline.BoundAsync("waiting for the agent row to be disabled", () => Assertions.Expect(harness.Page!.Locator(AgentRow)).ToBeDisabledAsync());
            Assert.Equal(1, await harness.Page!.Locator("dialog.peck-sheet[open] h2").CountAsync());
            await deadline.BoundAsync("going back online", () => harness.Page!.Context.SetOfflineAsync(false));
            await harness.PressKeyAsync(deadline, "Escape");
            await harness.WaitForHiddenAsync(deadline, PeopleSheet);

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

    private async Task AssertFitsAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var read = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {when}", FitScript);
        output.WriteLine($"fit {when}: {read}");

        Assert.True(
            read.GetProperty("scroll").GetInt32() <= read.GetProperty("client").GetInt32(),
            $"the page scrolls sideways in {when}: {read}");
        Assert.True(
            read.GetProperty("sheetScroll").GetInt32() <= read.GetProperty("sheetClient").GetInt32(),
            $"the sheet scrolls sideways in {when}: {read}");
        var shortest = read.GetProperty("shortest").GetDouble();
        Assert.True(shortest == 0 || shortest >= 43.5, $"something to press is {shortest}px tall in {when}");
    }
}
