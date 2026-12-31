using Microsoft.Playwright;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// The harness's address wait, save wait and press limit. The glob cases need no browser; the rest open a
/// page the case writes itself, so they need Chromium and nothing else, and skip where it is not installed.
/// </summary>
public class E2eHarnessWaitHelpersTests
{
    private const string Origin = "http://127.0.0.1:1";

    private const string Page = """
        <!doctype html><title>start</title>
        <button id="save" onclick="fetch('/api/save', { method: 'PUT' })">Save</button>
        <input id="field">
        <button id="off" disabled>Off</button>
        <button id="hidden" style="display:none">Hidden</button>
        <button id="covered" style="position:fixed;bottom:0;right:0;width:100px;height:40px">Covered</button>
        <div style="position:fixed;bottom:0;right:0;width:200px;height:100px;background:#ccc"></div>
        """;

    [Theory]
    [InlineData("**/issues/AAA-*", "/issues/AAA-3", true)]
    [InlineData("**/issues/AAA-*", "/issues/BBB-3", false)]
    [InlineData("**/issues/AAA-*", "/issues/AAA-3/x", false)]
    [InlineData("**/issues/AAA-*", "http://127.0.0.1:1/issues/AAA-3", true)]
    [InlineData("**/peck/time?month=*", "/peck/time?month=2026-12", true)]
    [InlineData("**/peck/time?month=*", "/peck/timeXmonth=1", false)]
    public void AGlob_BecomesAnAnchoredExpression(string glob, string address, bool matches) =>
        Assert.Equal(matches, E2eHarness.GlobToRegex(glob).IsMatch(address));

    [Theory]
    [InlineData(true, true, true, "the page crashed")]
    [InlineData(false, true, true, "the page closed with no crash event")]
    [InlineData(false, false, true, "context closed with no crash or close event")]
    [InlineData(false, true, false, "the browser disconnected")]
    [InlineData(true, true, false, "the browser disconnected")]
    public void ACloseIsNamedByItsCause(bool crashed, bool closed, bool connected, string expected) =>
        Assert.Contains(expected, E2eHarness.NameTheClose(crashed, closed, connected));

    [SkippableFact(Timeout = 120_000)]
    public Task AFocusedInput_IsTheActiveElement() => RunAsync(nameof(AFocusedInput_IsTheActiveElement), async (harness, deadline) =>
    {
        await harness.FocusAsync(deadline, "#field");

        Assert.Equal("field", await harness.EvaluateAsync<string>(deadline, "reading the focus", "() => document.activeElement.id"));
    });

    [SkippableFact(Timeout = 120_000)]
    public Task AnAddressMadeJustBeforeTheWait_IsSeenAtOnce() => RunAsync(nameof(AnAddressMadeJustBeforeTheWait_IsSeenAtOnce), async (harness, deadline) =>
    {
        await harness.EvaluateAsync<bool>(deadline, "moving the address", "() => { history.pushState({}, '', '/issues/AAA-3'); return true; }");

        var wait = new Deadline(TimeSpan.FromSeconds(3), harness.LogsSoFar);
        await harness.WaitForAddressAsync(wait, "**/issues/AAA-*");
    });

    [SkippableFact(Timeout = 120_000)]
    public Task AnAddressMadeAfterTheWaitStarts_IsSeen() => RunAsync(nameof(AnAddressMadeAfterTheWaitStarts_IsSeen), async (harness, deadline) =>
    {
        await harness.EvaluateAsync<bool>(deadline, "moving the address later", "() => { setTimeout(() => history.pushState({}, '', '/issues/AAA-3'), 300); return true; }");

        var wait = new Deadline(TimeSpan.FromSeconds(10), harness.LogsSoFar);
        await E2eHarness.WaitForAddressAsync(wait, harness.Page!, "**/issues/AAA-*");
        Assert.EndsWith("/issues/AAA-3", harness.Page!.Url);
    });

    [SkippableFact(Timeout = 120_000)]
    public Task AnAddressThatNeverMatches_TimesOutNamingThePhase() => RunAsync(nameof(AnAddressThatNeverMatches_TimesOutNamingThePhase), async (harness, deadline) =>
    {
        var wait = new Deadline(TimeSpan.FromSeconds(3), harness.LogsSoFar);
        var thrown = await Assert.ThrowsAnyAsync<TimeoutException>(() => harness.WaitForAddressAsync(wait, "**/issues/ZZZ-*"));

        Assert.Contains("waiting for the address", thrown.Message);
    });

    [SkippableFact(Timeout = 120_000)]
    public Task TheSaveWait_DoesNotReturnBeforeTheAnswer() => RunAsync(nameof(TheSaveWait_DoesNotReturnBeforeTheAnswer), async (harness, deadline) =>
    {
        var held = new TaskCompletionSource();
        await harness.Page!.Context.RouteAsync("**/api/save", async route =>
        {
            await held.Task;
            await route.FulfillAsync(new() { Status = 202, Body = "{}" });
        });

        var wait = harness.ClickAndWaitForResponseAsync(deadline, "#save", "PUT", "/api/save");
        await Task.Delay(500);
        Assert.False(wait.IsCompleted);

        held.SetResult();
        var response = await wait;
        Assert.Equal(202, response.Status);
    });

    [SkippableTheory(Timeout = 120_000)]
    [InlineData("#off", "disabled")]
    [InlineData("#nope", "nothing on the page matches it")]
    [InlineData("#hidden", "hidden")]
    [InlineData("#covered", "something else was in the way")]
    public Task APressThatCannotLand_FailsAtTheLimit_AndSaysWhy(string selector, string reason) => RunAsync("APressThatCannotLand_" + selector.TrimStart('#'), async (harness, deadline) =>
    {
        harness.PressLimit = TimeSpan.FromSeconds(1);

        var thrown = await Assert.ThrowsAnyAsync<TimeoutException>(() => harness.ClickAsync(deadline, selector));

        Assert.Contains($"pressing {selector} gave up after 1s", thrown.Message);
        Assert.Contains(reason, thrown.Message);
    });

    /// <summary>A harness on a page this class writes: every address answers with <see cref="Page"/>, and the case adds its own route for <c>/api/save</c>.</summary>
    private static async Task RunAsync(string name, Func<E2eHarness, Deadline, Task> body)
    {
        var harness = new E2eHarness(name);

        try
        {
            var deadline = new Deadline(TimeSpan.FromSeconds(60), harness.LogsSoFar);
            await harness.LaunchBrowserAsync(deadline);
            await harness.OpenAsync(deadline, Origin, "/start", context => context.RouteAsync("**/*", route =>
                route.FulfillAsync(new() { ContentType = "text/html", Body = Page })));

            await body(harness, deadline);
        }
        finally
        {
            await harness.DisposeAsync();
        }
    }
}
