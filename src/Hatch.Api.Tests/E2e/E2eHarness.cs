using Hatch.Api.Tests.Hatch;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// What a browser case needs and no case should write twice: a scratch pair of
/// databases, the real host listening on a loopback port Kestrel picks, a
/// headless Chromium pointed at it, and - when the case fails - the evidence
/// left under <c>TestResults/e2e/</c>.
///
/// <para>Every phase is a method taking the case's <see cref="Deadline"/>, and
/// Playwright's own timeouts are set to zero (none), so a stall is reported by
/// the phase that stalled, with the host's log, rather than by a Playwright
/// timeout that knows nothing of either.</para>
///
/// <para>A case calls the phases in order inside a <c>try</c>, calls
/// <see cref="Fail"/> from the <c>catch</c>, and disposes in the <c>finally</c>;
/// disposal runs under a budget of its own, so a case that spent all of its
/// own is still reported for what it was.</para>
/// </summary>
internal sealed class E2eHarness(string name) : IAsyncDisposable
{
    /// <summary>The top bar, <c>packages/ui/src/components/TopBar.tsx</c>. Constants so "point at a missing class" is one edit.</summary>
    public const string TopBar = "header.hatch-topbar";

    /// <summary>A column of the board, <c>apps/hatch/src/pages/BoardPage.tsx</c>.</summary>
    public const string Column = ".hatch-column";

    /// <summary>
    /// The board page while its health strip is still to come: the page's root carries <c>data-strip="pending"</c>
    /// from its first draw until the strip's first read has been answered, and not at all when the strip is
    /// hidden (<c>stripMark</c>, <c>apps/hatch/src/lib/boardStrip.ts</c>). The strip lands above the columns and
    /// moves every card down, so <see cref="WaitForFirstColumnAsync"/> waits for this to match nothing.
    /// </summary>
    public const string StripPending = ".hatch-board-page[data-strip='pending']";

    /// <summary>
    /// The issue page's Description section, found by its heading: <c>#description</c> is a storage key
    /// and never an element id (<c>IssueSection.tsx</c>). The heading is matched as a prefix because it grows a
    /// suffix once a person has written the text (<c>descriptionHeading</c>, <c>issueTexts.ts</c>), and an exact
    /// match would stop finding the section after the first save.
    /// </summary>
    public const string DescriptionSection = "details.hatch-issue-section:has(> summary:text-matches(\"^Description\"))";

    /// <summary>The bar's controls, named by <see cref="BarMeasurement.Controls"/> and in bar order: <c>TopBar.tsx</c>, <c>UtilizationBattery.tsx</c>, <c>NavAttention.tsx</c>, and the gear <c>Menu</c> trigger.</summary>
    public const string BrandSelector = ".hatch-topbar__brand";

    public const string NewIssueSelector = ".hatch-topbar-new";

    /// <summary>The scope control's trigger, <c>ScopeControl.tsx</c>: drawn only with two or more projects.</summary>
    public const string ScopeSelector = "button.hatch-menu__trigger[aria-label^=\"Projects in scope\"]";

    public const string BatterySelector = ".hatch-battery";

    public const string AttentionSelector = ".hatch-attention-control";

    public const string GearSelector = "header.hatch-topbar button[aria-label^=\"Settings and theme\"]";

    /// <summary>The bar's menu button, <c>MainMenu.tsx</c>, plain or marked: drawn on a phone and where the three menus fold.</summary>
    public const string MenuSelector = "header.hatch-topbar button[aria-label^=\"Menu\"]";

    /// <summary>What the board says when the module migrations did not run (BoardPage.tsx).</summary>
    public const string BoardTrailingSelector = ".hatch-filter-trailing";

    public const string TypesOnlySelector = ".hatch-types-only";

    public const string EmptyBoard = "This board has no columns yet.";

    /// <summary>Wider than the phone breakpoint: a phone takes the stacked <c>details</c> branch, a different render.</summary>
    private const int ViewportWidth = 1280;

    private const int ViewportHeight = 800;

    /// <summary>
    /// Runs in the page and reads it as it stands. A <c>DOMRect</c> does not
    /// serialise, so each box is copied to a plain object; a selector that finds
    /// nothing is <c>null</c>. <c>PrimaryNav</c> is left out of the tree on a
    /// phone, so its presence is a fact worth reading (<c>lib/viewport.ts</c>).
    /// </summary>
    private const string MeasureBarScript = """
        (selectors) => {
          const box = (selector) => {
            const element = document.querySelector(selector);
            if (element === null) return null;
            const r = element.getBoundingClientRect();
            return { x: r.x, y: r.y, width: r.width, height: r.height };
          };
          const root = document.scrollingElement;
          return {
            innerWidth: window.innerWidth,
            scrollWidth: root.scrollWidth,
            clientWidth: root.clientWidth,
            phoneQueryMatches: window.matchMedia('(max-width: 40rem)').matches,
            coarsePointerMatches: window.matchMedia('(pointer: coarse)').matches,
            primaryNavDrawn: document.querySelector('.hatch-primary-nav') !== null,
            controls: selectors.map(([name, selector]) => [name, box(selector)]),
          };
        }
        """;

    /// <summary>
    /// Runs in the page and reads the board's filter bar trailing group: every
    /// element child, named by its <c>aria-label</c> or text. The Go to Work
    /// button is drawn inside a wrapper, so it is read as the wrapper: a span
    /// named for its visible label.
    /// </summary>
    private const string MeasureBoardBarScript = """
        (trailingSelector) => {
          const plain = (r) => ({ x: r.x, y: r.y, width: r.width, height: r.height });
          const trailing = document.querySelector(trailingSelector);
          if (trailing === null) return null;
          const root = document.scrollingElement;
          return {
            innerWidth: window.innerWidth,
            scrollWidth: root.scrollWidth,
            clientWidth: root.clientWidth,
            coarsePointerMatches: window.matchMedia('(pointer: coarse)').matches,
            search: (() => {
              const search = document.querySelector('.hatch-board-search');
              return search === null ? null : plain(search.getBoundingClientRect());
            })(),
            trailing: [...trailing.children].map((element) => ({
              name: element.tagName.toLowerCase() + ' "' + (element.getAttribute('aria-label') || element.textContent.trim()) + '"',
              box: plain(element.getBoundingClientRect()),
            })),
          };
        }
        """;

    /// <summary>
    /// Runs in the page and reads the open Types panel: every Only button's box
    /// and the box of the menu panel that holds them. A <c>DOMRect</c> does not
    /// serialise, so each is copied to a plain object.
    /// </summary>
    private const string MeasureTypesOnlyScript = """
        (onlySelector) => {
          const plain = (r) => ({ x: r.x, y: r.y, width: r.width, height: r.height });
          const only = [...document.querySelectorAll(onlySelector)];
          const panel = only.length === 0 ? null : only[0].closest('.hatch-menu__panel');
          const root = document.scrollingElement;
          return {
            innerWidth: window.innerWidth,
            scrollWidth: root.scrollWidth,
            clientWidth: root.clientWidth,
            coarsePointerMatches: window.matchMedia('(pointer: coarse)').matches,
            panel: panel === null ? null : plain(panel.getBoundingClientRect()),
            only: only.map((element) => ({
              name: element.getAttribute('aria-label') || element.textContent.trim(),
              box: plain(element.getBoundingClientRect()),
            })),
          };
        }
        """;

    /// <summary>
    /// Runs in the page and reads the card holding the Omitted runners section
    /// and every element inside its rows and its add form. Null when the
    /// section is not drawn.
    /// </summary>
    private const string MeasureOmittedRunnersScript = """
        () => {
          const plain = (r) => ({ x: r.x, y: r.y, width: r.width, height: r.height });
          const anchor = document.querySelector('.hatch-omission-add');
          const card = anchor === null ? null : anchor.closest('.hatch-card');
          if (card === null) return null;
          const root = document.scrollingElement;
          const named = (element) => {
            const tag = element.tagName.toLowerCase();
            const cls = [...element.classList].filter((c) => c.startsWith('hatch-omission')).map((c) => '.' + c).join('');
            const label = element.getAttribute('aria-label') || element.textContent.trim().slice(0, 40);
            return tag + cls + ' "' + label + '"';
          };
          const elements = [...document.querySelectorAll('.hatch-omission, .hatch-omission *, .hatch-omission-add, .hatch-omission-add *')]
            .filter((element) => element.tagName !== 'DATALIST' && element.tagName !== 'OPTION')
            .map((element) => ({
              name: named(element),
              control: element.tagName === 'BUTTON' || element.tagName === 'INPUT',
              box: plain(element.getBoundingClientRect()),
              scrollWidth: element.scrollWidth,
              clientWidth: element.clientWidth,
            }));
          return {
            innerWidth: window.innerWidth,
            scrollWidth: root.scrollWidth,
            clientWidth: root.clientWidth,
            card: plain(card.getBoundingClientRect()),
            elements,
          };
        }
        """;

    private static readonly TimeSpan CleanupBudget = TimeSpan.FromSeconds(30);

    private readonly CapturedLogs logs = new();
    private readonly List<string> pageErrors = [];
    private string? openedAt;

    /// <summary>
    /// Set to <c>off</c>, no case records a trace. CI's first pass sets it: recording took about a fifth of the
    /// CPU, and a trace is thrown away unless the case fails. A case that fails there is run again with one.
    /// </summary>
    public const string TraceVariable = "HATCH_TEST_TRACE";

    private static readonly bool Traces = Environment.GetEnvironmentVariable(TraceVariable) != "off";

    private string? hatch;
    private string? quartz;
    private MinimalFactory? factory;
    private IPlaywright? playwright;
    private IBrowser? browser;
    private IBrowserContext? context;
    private IPage? page;
    private bool failed;
    private volatile bool pageCrashed;
    private volatile bool pageClosed;
    private DeviceProfile? profile;
    private WebKitGate.Lease? webKitLease;

    /// <summary>The host's log so far, for <see cref="Deadline"/>'s failure message.</summary>
    public Func<string> LogsSoFar => () => string.Join(Environment.NewLine, logs.Messages);

    /// <summary>Marks the case failed, so disposal leaves a screenshot and a trace behind.</summary>
    public void Fail() => failed = true;

    public static string BundleIndex() =>
        Path.Combine(WebRoot(), "apps", "hatch", "index.html");

    /// <summary>Peck's page; absent until `npm run build -w apps/peck` has run.</summary>
    public static string PeckBundleIndex() =>
        Path.Combine(WebRoot(), "apps", "peck", "index.html");

    /// <summary>The standalone bar apps/chrome builds for Swagger UI; absent until `npm run build -w apps/chrome` has run.</summary>
    public static string ChromeBundle() =>
        Path.Combine(WebRoot(), "apps", "chrome", "topbar.js");

    private static string WebRoot() =>
        Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api", "wwwroot");

    private string ArtifactDirectory() =>
        Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests", "TestResults", "e2e", $"{name}-{Environment.ProcessId}");

    /// <summary>
    /// The shared headless browser, on the profile's engine (Chromium with no profile). A browser
    /// nobody has installed is a skip naming the command that installs it, not
    /// a failure: CI's api job has none until the job that runs these cases
    /// does. Anything else propagates.
    /// </summary>
    public async Task LaunchBrowserAsync(Deadline deadline, DeviceProfile? profile = null)
    {
        this.profile = profile;
        var engine = profile?.Engine ?? "chromium";

        // One WebKit case at a time (SharedBrowsers.WebKit, HA-3392, HA-3490). Taken here and not before
        // the case's skip for a frozen WebKit, so a case that never runs never holds it; given back by
        // DisposeAsync, even when this launch threw or gave up waiting.
        if (engine == "webkit")
        {
            webKitLease = SharedBrowsers.WebKit.Take();
            await deadline.BoundAsync("waiting for the WebKit lease", () => webKitLease.Held);
        }

        playwright = await deadline.BoundAsync("starting Playwright", SharedBrowsers.PlaywrightAsync);
        browser = await deadline.BoundAsync($"launching {engine}", () => SharedBrowsers.BrowserAsync(engine));
    }

    /// <summary>The scratch <c>hatch</c> database's connection string, for a case that seeds what no route writes.</summary>
    public string HatchConnection => hatch ?? throw new InvalidOperationException("CreateDatabasesAsync has not run");

    /// <summary>A migrated pair, each a copy of the process's one migrated template (see <see cref="MinimalDatabases.CreateMigratedAsync"/>).</summary>
    public async Task CreateDatabasesAsync(Deadline deadline) =>
        (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);

    /// <summary>
    /// The real host on a loopback port of Kestrel's choosing - never its
    /// default port and never an inherited <c>ASPNETCORE_URLS</c> - serving
    /// the built SPA out of the repository's own <c>wwwroot</c>. Returns the
    /// address it is listening on. <paramref name="services"/> replaces services
    /// the host registered, for a case that needs a fake of something it reaches
    /// out to. <paramref name="secretKey"/> is the host's <c>Hatch:SecretKey</c>;
    /// left out, the host has none. <paramref name="walled"/> puts the wall up, so a browser
    /// has to sign in; a case that does so makes its own people and invites through
    /// <see cref="Services"/>. <paramref name="settings"/> are host settings by their full name: a case that
    /// writes rows around the change tracker (<c>ExecuteUpdateAsync</c>) and then reads the board inside five
    /// seconds sets <c>Hatch:ReviewShareSeconds</c> to <c>0</c> here, since a write the version counter never saw
    /// does not end what the board shares (<c>BoardVersion</c>).
    /// </summary>
    public async Task<string> StartHostAsync(
        Deadline deadline, Action<IServiceCollection>? services = null, string? secretKey = null, bool walled = false,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        factory = new MinimalFactory(hatch!, quartz!, logs, WebRoot(), walled: walled, services: services, secretKey: secretKey, settings: settings);
        factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));

        // StartServer blocks, so Task.Run is what gives Deadline something to race.
        await deadline.BoundAsync("starting the host", () => Task.Run(factory.StartServer));

        return factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    }

    /// <summary>
    /// A time zone in which it is about noon now, for a case that seeds moments some hours ago and reads them as
    /// today's: soon after midnight they would fall in the day before, and on the 1st in the month before. The
    /// <c>Etc</c> zones have their sign reversed: <c>Etc/GMT-3</c> is three hours ahead of UTC.
    /// </summary>
    public static string MiddayZone()
    {
        var ahead = 12 - DateTime.UtcNow.Hour;
        return ahead == 0 ? "Etc/GMT" : $"Etc/GMT{(ahead > 0 ? "-" : "+")}{Math.Abs(ahead)}";
    }

    /// <summary>A fresh context with tracing on and <c>PageError</c> recorded from before the first navigation, then the board's address.</summary>
    public Task OpenBoardAsync(Deadline deadline, string baseUrl) =>
        OpenAsync(deadline, baseUrl, "/");

    /// <summary>
    /// A fresh context - the launch profile's device, or 1280x800 with none -
    /// with tracing on and <c>PageError</c> recorded from before the first
    /// navigation, then the given path under the SPA's own address.
    /// <paramref name="beforeNavigate"/> runs once the context exists and before
    /// the first request, so a case's routes are in place for it.
    /// <paramref name="deviceScaleFactor"/> draws at that many device pixels to a
    /// CSS one, for a screenshot of something a few pixels across.
    /// <paramref name="timezoneId"/> sets the phone's clock to that zone, for a
    /// case that reads a time the app words by the phone's offset; with none, the
    /// machine's own zone is the phone's.
    /// Holiday looks are switched off unless <paramref name="holidays"/>, so a run on December 24 draws what a
    /// run on any other day does.
    /// </summary>
    public async Task OpenAsync(
        Deadline deadline, string baseUrl, string path, Func<IBrowserContext, Task>? beforeNavigate = null, bool reducedMotion = false, float? deviceScaleFactor = null, string? timezoneId = null, bool holidays = false)
    {
        openedAt = baseUrl;
        await deadline.BoundAsync("opening the page", async () =>
        {
            var options = profile is null
                ? new BrowserNewContextOptions { BaseURL = baseUrl, ViewportSize = new() { Width = ViewportWidth, Height = ViewportHeight } }
                : new BrowserNewContextOptions(playwright!.Devices[profile.Device]) { BaseURL = baseUrl };

            if (reducedMotion) options.ReducedMotion = ReducedMotion.Reduce;
            if (deviceScaleFactor is { } scale) options.DeviceScaleFactor = scale;
            if (timezoneId is not null) options.TimezoneId = timezoneId;

            context = await browser!.NewContextAsync(options);
            // A WebKit trace keeps its snapshots and has no filmstrip: the screencast frames of a
            // device-scale-3 phone page, encoded for the whole case across a shared browser's many
            // cases, are what the page was dying under in the Linux container (HA-3418).
            if (Traces) await context.Tracing.StartAsync(new() { Screenshots = profile?.Engine != "webkit", Snapshots = true });

            // In a try: an init script also runs on about:blank, where localStorage throws.
            if (!holidays) await context.AddInitScriptAsync("try { localStorage.setItem('hatch.holidays', 'off'); } catch { }");

            if (beforeNavigate is not null) await beforeNavigate(context);

            page = await context.NewPageAsync();
            page.SetDefaultTimeout(0);
            page.SetDefaultNavigationTimeout(0);
            page.PageError += (_, message) => { lock (pageErrors) pageErrors.Add(message); };
            // The flags, not only the log line, are what ActAsync reads to say why a press found the page closed (HA-4138).
            page.Crash += (_, _) =>
            {
                pageCrashed = true;
                logs.CreateLogger("E2eHarness").LogWarning("the page crashed");
            };
            page.Close += (_, _) => pageClosed = true;

            await page.GotoAsync(path);
        });
    }

    /// <summary>Any path under the board's own root, in the context <see cref="OpenBoardAsync"/> or <see cref="OpenAsync"/> already opened.</summary>
    public Task GoToAsync(Deadline deadline, string path) =>
        deadline.BoundAsync($"going to {path}", () => page!.GotoAsync("/" + path.TrimStart('/')));

    /// <summary>The running host's services, for a case that seeds its own rows once <see cref="StartHostAsync"/> has returned.</summary>
    public IServiceProvider Services => factory!.Services;

    /// <summary>
    /// The longest one press, fill or pick may wait for its element to be there, visible and enabled, before it
    /// gives up and says which of those it was missing. Never more than what is left of the case's deadline.
    /// A case that expects a press to fail lowers it.
    /// </summary>
    internal TimeSpan PressLimit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Clicks the first element matching <paramref name="selector"/>, once it is visible and enabled.</summary>
    public Task ClickAsync(Deadline deadline, string selector) =>
        ActAsync(deadline, $"clicking {selector}", "pressing", selector, (locator, timeout) => locator.ClickAsync(new() { Timeout = timeout }));

    /// <summary>
    /// Focuses the first element matching <paramref name="selector"/> once it is there. Unlike <see cref="ClickAsync"/> it
    /// does not wait for the element's box to stop moving, so it needs no animation frame to have fired.
    /// </summary>
    public Task FocusAsync(Deadline deadline, string selector) =>
        ActAsync(deadline, $"focusing {selector}", "focusing", selector, (locator, timeout) => locator.FocusAsync(new() { Timeout = timeout }));

    /// <summary>Replaces what the first input matching <paramref name="selector"/> holds with <paramref name="text"/>, firing the events a person typing it would.</summary>
    public Task FillAsync(Deadline deadline, string selector, string text) =>
        ActAsync(deadline, $"filling {selector}", "filling", selector, (locator, timeout) => locator.FillAsync(text, new() { Timeout = timeout }));

    /// <summary>Picks the option whose value is <paramref name="value"/> in the first <c>select</c> matching <paramref name="selector"/>, firing the events a person's pick would.</summary>
    public Task SelectOptionAsync(Deadline deadline, string selector, string value) =>
        ActAsync(deadline, $"choosing {value} in {selector}", "choosing in", selector, (locator, timeout) => locator.SelectOptionAsync(value, new() { Timeout = timeout }));

    /// <summary>
    /// One press, fill or pick on the first match of <paramref name="selector"/>, given <see cref="PressLimit"/> or
    /// what is left of the deadline, whichever is less. Playwright reads a timeout of 0 as none, so the limit is
    /// never below a millisecond. When Playwright gives up, the locator is asked, without waiting, why.
    /// </summary>
    private Task ActAsync(Deadline deadline, string phase, string verb, string selector, Func<ILocator, float, Task> act) =>
        deadline.BoundAsync(phase, async () =>
        {
            var limit = Smaller(PressLimit, deadline.Remaining);
            try
            {
                await act(page!.Locator(selector).First, (float)limit.TotalMilliseconds);
            }
            catch (System.TimeoutException)
            {
                string why;
                try
                {
                    why = await WhyStuckAsync(selector);
                }
                catch (PlaywrightException e) when (IsClosed(e))
                {
                    // The press stalled to its limit and the page was gone when it was asked why.
                    throw Closed(phase, $"{verb} {selector} gave up after {limit.TotalSeconds:0.#}s and then", e);
                }

                throw new System.TimeoutException($"{verb} {selector} gave up after {limit.TotalSeconds:0.#}s: {why}");
            }
            catch (PlaywrightException e) when (IsClosed(e))
            {
                throw Closed(phase, $"{verb} {selector}:", e);
            }
        });

    private static bool IsClosed(PlaywrightException e) =>
        e.Message.StartsWith("Target page, context or browser has been closed", StringComparison.Ordinal);

    /// <summary>
    /// A <c>TargetClosedException</c> carries no log, so a crash cannot be told from another close by reading it.
    /// This one says which it was, in which phase, and what the host had logged by then (HA-4138).
    /// </summary>
    private PlaywrightException Closed(string phase, string doing, PlaywrightException e)
    {
        var cause = NameTheClose(pageCrashed, pageClosed, browser?.IsConnected ?? false);
        return new PlaywrightException($"{doing} {cause} (during {phase}). {e.Message}{Environment.NewLine}Host log so far:{Environment.NewLine}{LogsSoFar()}", e);
    }

    /// <summary>
    /// Names what closed a page, from the flags the page's <c>Crash</c> and <c>Close</c> events set and whether the
    /// browser is still connected. A disconnected browser is named first, since it takes its pages with it.
    /// </summary>
    internal static string NameTheClose(bool crashed, bool closed, bool browserConnected)
    {
        if (!browserConnected) return "the browser disconnected";
        if (crashed) return "the page crashed";
        return closed ? "the page closed with no crash event" : "the page's context closed with no crash or close event";
    }

    private static TimeSpan Smaller(TimeSpan limit, TimeSpan remaining)
    {
        var smaller = limit < remaining ? limit : remaining;
        return smaller < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : smaller;
    }

    /// <summary>Why a press found nothing to press: asks the locator right now, never waiting for it to be there.</summary>
    private async Task<string> WhyStuckAsync(string selector)
    {
        var all = page!.Locator(selector);
        if (await all.CountAsync() == 0) return "nothing on the page matches it";

        var first = all.First;
        if (!await first.IsVisibleAsync()) return "it is on the page but hidden";

        // IsEnabledAsync waits for the element, so it is asked only of one that is there and shown.
        if (!await first.IsEnabledAsync(new() { Timeout = 1000 })) return "it is visible but disabled";

        return "it is visible and enabled but something else was in the way";
    }

    /// <summary>
    /// Turns a Playwright URL glob into the regular expression that matches the same whole address: everything is
    /// literal except <c>**</c>, which is any run of characters, and <c>*</c>, which is any run that has no slash.
    /// A <c>?</c> stays a literal question mark, as it does in Playwright's own globs.
    /// </summary>
    internal static Regex GlobToRegex(string glob)
    {
        var pattern = new System.Text.StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            if (glob[i] == '*' && i + 1 < glob.Length && glob[i + 1] == '*') { pattern.Append(".*"); i++; }
            else if (glob[i] == '*') pattern.Append("[^/]*");
            else pattern.Append(Regex.Escape(glob[i].ToString()));
        }

        // No options: Playwright takes only the flags a JavaScript expression has.
        return new Regex(pattern.Append('$').ToString());
    }

    /// <summary>
    /// Waits until <paramref name="page"/>'s address matches <paramref name="glob"/> (<c>**/issues/AAA-*</c>), by
    /// polling it, so a <c>pushState</c> made just before the wait starts is seen: Playwright's own address wait
    /// listens for navigations and can miss one. Static so a case can wait on a second tab. Gives up after
    /// <paramref name="limit"/> or the deadline, whichever comes first, naming the address it was waiting for.
    /// </summary>
    public static Task WaitForAddressAsync(Deadline deadline, IPage page, string glob, TimeSpan? limit = null) =>
        WaitForAddressAsync(deadline, page, GlobToRegex(glob), glob, limit);

    /// <summary><see cref="WaitForAddressAsync(Deadline, IPage, string, TimeSpan?)"/> for an address a glob cannot say; the whole address is matched as <see cref="Regex.IsMatch(string)"/> does.</summary>
    public static Task WaitForAddressAsync(Deadline deadline, IPage page, Regex address, TimeSpan? limit = null) =>
        WaitForAddressAsync(deadline, page, address, address.ToString(), limit);

    /// <summary><see cref="WaitForAddressAsync(Deadline, IPage, string, TimeSpan?)"/> on the harness's own page.</summary>
    public Task WaitForAddressAsync(Deadline deadline, string glob, TimeSpan? limit = null) =>
        WaitForAddressAsync(deadline, page!, glob, limit);

    private static Task WaitForAddressAsync(Deadline deadline, IPage page, Regex address, string described, TimeSpan? limit) =>
        deadline.BoundAsync($"waiting for the address {described}", async () =>
        {
            var wait = Smaller(limit ?? TimeSpan.MaxValue, deadline.Remaining);
            try
            {
                await Assertions.Expect(page).ToHaveURLAsync(address, new() { Timeout = (float)wait.TotalMilliseconds });
            }
            catch (PlaywrightException)
            {
                throw new System.TimeoutException($"waiting for the address {described} gave up after {wait.TotalSeconds:0.#}s; the page is at {page.Url}");
            }
        });

    /// <summary>
    /// Presses <paramref name="selector"/> and returns the answer to the <paramref name="method"/> call to
    /// <paramref name="path"/> that the press sets going, not before it has come. The status is not checked: a
    /// case that expects a refusal reads it. For a button that disables itself while it saves, where waiting for
    /// the page to settle would wait for a state that is never seen.
    /// </summary>
    public Task<IResponse> ClickAndWaitForResponseAsync(Deadline deadline, string selector, string method, string path) =>
        deadline.BoundAsync($"pressing {selector} and waiting for the answer to {method} {path}", () => page!.RunAndWaitForResponseAsync(
            () => ClickAsync(deadline, selector),
            r => string.Equals(r.Request.Method, method, StringComparison.OrdinalIgnoreCase) && new Uri(r.Url).AbsolutePath == path));

    /// <summary>Hands the first file input matching <paramref name="selector"/> one file of <paramref name="bytes"/>, firing the <c>change</c> a person's pick from the file chooser would.</summary>
    public Task SetInputFilesAsync(Deadline deadline, string selector, string name, string mime, byte[] bytes) =>
        deadline.BoundAsync($"choosing {name} in {selector}", () => page!.Locator(selector).First.SetInputFilesAsync(
            new FilePayload { Name = name, MimeType = mime, Buffer = bytes }));

    /// <summary>Selects everything in whichever element holds the page's focus.</summary>
    public Task SelectAllAsync(Deadline deadline) =>
        deadline.BoundAsync("selecting all", () => page!.Keyboard.PressAsync("ControlOrMeta+A"));

    /// <summary>
    /// Inserts <paramref name="text"/> as one operation, with no per-key
    /// bracket pairing - unlike <c>Keyboard.TypeAsync</c>, which Monaco would
    /// meet one key at a time, auto-closing <c>[</c>/<c>(</c> as they land.
    /// </summary>
    public Task InsertTextAsync(Deadline deadline, string text) =>
        deadline.BoundAsync("inserting text", () => page!.Keyboard.InsertTextAsync(text));

    /// <summary>
    /// Arms a one-shot handler that accepts the next browser dialog
    /// (<c>confirm</c>, <c>alert</c> or <c>prompt</c>) the page raises. Call
    /// immediately before the click that raises it - a dialog fired before
    /// this is armed is unhandled and the case hangs.
    /// </summary>
    public Task AcceptNextDialogAsync(Deadline deadline) =>
        deadline.BoundAsync("arming the next dialog to accept", () =>
        {
            void Handler(object? s, IDialog d) { page!.Dialog -= Handler; _ = d.AcceptAsync(); }
            page!.Dialog += Handler;
            return Task.CompletedTask;
        });

    /// <summary>Presses <paramref name="key"/> - <c>Tab</c>, <c>Escape</c> - on whatever holds focus.</summary>
    public Task PressKeyAsync(Deadline deadline, string key) =>
        deadline.BoundAsync($"pressing {key}", () => page!.Keyboard.PressAsync(key));

    /// <summary><see cref="AcceptNextDialogAsync"/>'s mirror: dismisses the next dialog instead.</summary>
    public Task DismissNextDialogAsync(Deadline deadline) =>
        deadline.BoundAsync("arming the next dialog to dismiss", () =>
        {
            void Handler(object? s, IDialog d) { page!.Dialog -= Handler; _ = d.DismissAsync(); }
            page!.Dialog += Handler;
            return Task.CompletedTask;
        });

    /// <summary>
    /// Sets the first input matching <paramref name="selector"/> to <paramref name="value"/> through the DOM's own
    /// <c>value</c> setter and fires <c>input</c>, which a <c>maxlength</c> does not hold back - unlike <c>FillAsync</c>,
    /// which stops at it - so a case can send the server more than the box lets a person type.
    /// </summary>
    public Task SetValuePastMaxLengthAsync(Deadline deadline, string selector, string value) =>
        deadline.BoundAsync($"setting {selector} past its maxlength", () => page!.Locator(selector).First.EvaluateAsync(
            """
            (input, value) => {
              Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, value);
              input.dispatchEvent(new Event('input', { bubbles: true }));
            }
            """,
            value));

    /// <summary>Runs <paramref name="script"/> in the page, a function taking <paramref name="arg"/>.</summary>
    public Task<T> EvaluateAsync<T>(Deadline deadline, string phase, string script, object? arg = null) =>
        deadline.BoundAsync(phase, () => page!.EvaluateAsync<T>(script, arg));

    /// <summary>
    /// A CDP session on the open page, for a case that needs an emulation knob
    /// Playwright's own API does not expose - CPU throttling, to widen a race
    /// that only shows under real contention.
    /// </summary>
    public Task<ICDPSession> NewCdpSessionAsync(Deadline deadline) =>
        deadline.BoundAsync("opening a CDP session", () => context!.NewCDPSessionAsync(page!));

    /// <summary>
    /// One touch event on a <see cref="NewCdpSessionAsync"/> session: <c>touchStart</c>,
    /// <c>touchMove</c> or <c>touchEnd</c> at a point of the page, for the one finger
    /// (id 1). Playwright's mouse cannot press and hold, so a case that lifts
    /// something by a long press sends these.
    /// </summary>
    public static Task TouchAsync(Deadline deadline, ICDPSession cdp, string type, (double X, double Y) at) =>
        deadline.BoundAsync($"sending {type}", () => cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
        {
            ["type"] = type,
            ["touchPoints"] = type == "touchEnd"
                ? Array.Empty<object>()
                : new object[] { new Dictionary<string, object> { ["x"] = at.X, ["y"] = at.Y, ["id"] = 1 } },
        }));

    /// <summary>
    /// Runs <paramref name="script"/> in the page against the first element matching
    /// <paramref name="selector"/> - found by Playwright's own selector engine, which
    /// knows <c>:has()</c> and <c>:text-is()</c> where a page script's own
    /// <c>document.querySelector</c> does not. <paramref name="script"/> is a function
    /// taking the matched element and then <paramref name="arg"/>.
    /// </summary>
    public Task<T> EvaluateOnAsync<T>(Deadline deadline, string phase, string selector, string script, object? arg = null) =>
        deadline.BoundAsync(phase, () => page!.Locator(selector).First.EvaluateAsync<T>(script, arg));

    /// <summary>
    /// Polls <paramref name="script"/> in the page until it answers truthy, within
    /// the case's deadline. Polled from here rather than by Playwright's own
    /// <c>WaitForFunctionAsync</c>, which treats the promise an <c>async</c>
    /// function returns as true and so returns on the first answer, even
    /// <c>false</c>. The script may be sync or <c>async</c>; <paramref name="arg"/>
    /// goes through unchanged. A navigation that destroys the page's context
    /// between two polls is "not yet".
    /// </summary>
    public Task WaitForFunctionAsync(Deadline deadline, string phase, string script, object? arg = null) =>
        deadline.BoundAsync(phase, async () =>
        {
            // Cancelled when this wait ends however it ends, so a wait the
            // deadline gave up on does not keep polling the page.
            using var own = CancellationTokenSource.CreateLinkedTokenSource(waitCts.Token);
            var token = own.Token;
            var wrapped = "async (arg) => !!(await (" + script + ")(arg))";

            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();

                    try
                    {
                        if (await page!.EvaluateAsync<bool>(wrapped, arg)) return;
                    }
                    catch (PlaywrightException e) when (ContextWentAway(e))
                    {
                    }

                    await Task.Delay(WaitPollInterval, token);
                }
            }
            finally
            {
                own.Cancel();
            }
        });

    private static readonly TimeSpan WaitPollInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>Stops every wait still polling; cancelled when the harness is disposed.</summary>
    private readonly CancellationTokenSource waitCts = new();

    private bool ContextWentAway(PlaywrightException e) =>
        e.Message.Contains("Execution context was destroyed", StringComparison.Ordinal)
        || (e.Message.Contains("Target page, context or browser has been closed", StringComparison.Ordinal) && !(page?.IsClosed ?? true));

    /// <summary>Drops every route a case installed, so the next load meets the real host: one context goes from a stubbed state to the state at rest.</summary>
    public Task UnrouteAllAsync(Deadline deadline) =>
        deadline.BoundAsync("removing the routes", () => context!.UnrouteAllAsync());

    /// <summary>The first element matching <paramref name="selector"/>, visible; the selector is in the phase so a stall names what it waited for.</summary>
    public Task WaitForVisibleAsync(Deadline deadline, string selector) =>
        deadline.BoundAsync($"waiting for {selector}", () => page!.Locator(selector).First.WaitForAsync(new() { State = WaitForSelectorState.Visible }));

    /// <summary>The first element matching <paramref name="selector"/>, hidden or gone.</summary>
    public Task WaitForHiddenAsync(Deadline deadline, string selector) =>
        deadline.BoundAsync($"waiting for {selector} to hide", () => page!.Locator(selector).First.WaitForAsync(new() { State = WaitForSelectorState.Hidden }));

    /// <summary>
    /// Whether <paramref name="selector"/> matches a visible element right now - no
    /// wait, so a negative assertion ("the overlay never appears") cannot pass
    /// just by outrunning a redraw with a wait that times out and is swallowed.
    /// False when nothing matches at all.
    /// </summary>
    public Task<bool> IsVisibleAsync(Deadline deadline, string selector) =>
        deadline.BoundAsync($"checking {selector}", () => page!.Locator(selector).First.IsVisibleAsync());

    public Task WaitForTopBarAsync(Deadline deadline) =>
        deadline.BoundAsync("waiting for the top bar", () => page!.Locator(TopBar).WaitForAsync(new() { State = WaitForSelectorState.Visible }));

    /// <summary>
    /// The board, ready to be measured or pressed: the first column, or the board's own statement that it
    /// has none - which is not a render failure but a database one, and says so - and then the health
    /// strip landed.
    ///
    /// <para>The strip is drawn above the columns when its own read answers, which is after the cards are
    /// already on the page, and it moves every card down. A case that read where something was in between
    /// measured a board about to move: four cases were mended for it one at a time, and a fifth turned the
    /// trunk red, before this waited for all of them (HA-3377, HA-3384, HA-4274). The page says its strip is
    /// still to come (<see cref="StripPending"/>), so this waits on the page and not on the clock: a board
    /// with its strip hidden carries no mark and is not held, and neither is one whose strip's first read
    /// failed, which draws nothing. <c>BoardWaitTests</c> holds the read and fails if this returns early.</para>
    ///
    /// <para>A case that stalls here has a board whose strip never got an answer: it holds
    /// <c>/api/board/health</c> open, or the project list the strip waits for never loaded.</para>
    /// </summary>
    public async Task WaitForFirstColumnAsync(Deadline deadline)
    {
        var columns = page!.Locator(Column);

        await deadline.BoundAsync("waiting for the first column", () =>
            columns.Or(page.GetByText(EmptyBoard)).First.WaitForAsync(new() { State = WaitForSelectorState.Visible }));

        if (await columns.CountAsync() == 0)
            throw new InvalidOperationException($"The board said \"{EmptyBoard}\": the module migrations did not run against the scratch database.");

        await deadline.BoundAsync("waiting for the board's health strip", () =>
            page.Locator(StripPending).WaitForAsync(new() { State = WaitForSelectorState.Detached }));
    }

    /// <summary>
    /// Waits until exactly the columns at <paramref name="narrowIndices"/> (zero-based, board order)
    /// carry <c>hatch-column--narrow</c>, then reads every column's drawn width. The wait is on
    /// the class, which React sets in the render that changes the width; run with reduced motion
    /// the width follows at once.
    /// </summary>
    public async Task<IReadOnlyList<double>> MeasureColumnWidthsAsync(Deadline deadline, IReadOnlyList<int> narrowIndices)
    {
        await deadline.BoundAsync($"waiting for narrow columns [{string.Join(", ", narrowIndices)}]", () =>
            page!.WaitForFunctionAsync(
                """
                ([selector, expected]) => {
                  const narrow = [...document.querySelectorAll(selector)]
                    .map((c, i) => (c.classList.contains('hatch-column--narrow') ? i : -1))
                    .filter((i) => i >= 0);
                  return narrow.length === expected.length && narrow.every((i, n) => i === expected[n]);
                }
                """,
                new object[] { Column, narrowIndices }));

        var read = await deadline.BoundAsync("measuring the columns", () =>
            page!.EvaluateAsync<JsonElement>(
                "(selector) => [...document.querySelectorAll(selector)].map((c) => c.getBoundingClientRect().width)", Column));

        return read.EnumerateArray().Select(w => w.GetDouble()).ToList();
    }

    /// <summary>Types into the board's search box, replacing what is there; empty clears it.</summary>
    public Task SearchBoardAsync(Deadline deadline, string text) =>
        deadline.BoundAsync($"searching the board for \"{text}\"", () =>
            page!.Locator("input[aria-label=\"Search the board\"]").FillAsync(text));

    /// <summary>Whether the <paramref name="index"/>th column (zero-based) is saying "N hidden by the filter".</summary>
    public Task<bool> ColumnSaysHiddenAsync(Deadline deadline, int index) =>
        deadline.BoundAsync("reading the column's hidden note", () =>
            page!.Locator(Column).Nth(index).Locator(".hatch-column-hidden").IsVisibleAsync());

    /// <summary>The open page, for a case that fills, clicks or reads it directly; null until <see cref="OpenAsync"/> has run. Wrap each call in the case's own <c>deadline.BoundAsync</c>.</summary>
    public IPage? Page => page;

    /// <summary>Saves the page as <c>{label}.png</c> in the case's artifact directory, whether or not the case fails, and returns the path. <paramref name="cssPixels"/> takes the shot at the page's CSS size rather than its device-scaled size, for a profile whose device scale would otherwise make the file (and the risk of a WebKit crash) needlessly large.</summary>
    public async Task<string> ScreenshotAsync(Deadline deadline, string label, bool cssPixels = false)
    {
        var directory = ArtifactDirectory();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{label}.png");
        var options = new PageScreenshotOptions { Path = path };
        if (cssPixels)
            options.Scale = ScreenshotScale.Css;
        await deadline.BoundAsync($"taking the {label} screenshot", () => page!.ScreenshotAsync(options));
        return path;
    }

    /// <summary>Saves the whole scrollable page as <c>{label}.png</c> - for a section the plain screenshot would leave below the fold.</summary>
    public async Task<string> FullPageScreenshotAsync(Deadline deadline, string label)
    {
        var directory = ArtifactDirectory();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{label}.png");
        await deadline.BoundAsync($"taking the {label} screenshot", () => page!.ScreenshotAsync(new() { Path = path, FullPage = true }));
        return path;
    }

    /// <summary>
    /// The top bar's geometry as the page stands: nothing is scrolled or
    /// resized first, so a case that wants a settled page waits for it before
    /// calling.
    /// </summary>
    public async Task<BarMeasurement> MeasureBarAsync(Deadline deadline)
    {
        (string Name, string Selector)[] controls =
        [
            ("brand", BrandSelector),
            ("menu", MenuSelector),
            ("scope", ScopeSelector),
            ("new", NewIssueSelector),
            ("battery", BatterySelector),
            ("attention", AttentionSelector),
            ("gear", GearSelector),
        ];

        var read = await deadline.BoundAsync("measuring the top bar", () =>
            page!.EvaluateAsync<JsonElement>(MeasureBarScript, controls.Select(c => new[] { c.Name, c.Selector }).ToArray()));

        return new BarMeasurement(
            read.GetProperty("innerWidth").GetInt32(),
            read.GetProperty("scrollWidth").GetInt32(),
            read.GetProperty("clientWidth").GetInt32(),
            read.GetProperty("phoneQueryMatches").GetBoolean(),
            read.GetProperty("coarsePointerMatches").GetBoolean(),
            read.GetProperty("primaryNavDrawn").GetBoolean(),
            read.GetProperty("controls").EnumerateArray().ToDictionary(
                pair => pair[0].GetString()!,
                pair => pair[1].ValueKind == JsonValueKind.Null ? null : ReadBox(pair[1])));
    }

    /// <summary>
    /// The board filter bar's trailing group as the page stands; the board must be drawn first. A phone has no
    /// trailing group: <paramref name="groupSelector"/> names the Filters section's group to read instead,
    /// which must be open.
    /// </summary>
    public async Task<BoardBarMeasurement> MeasureBoardBarAsync(Deadline deadline, string? groupSelector = null)
    {
        var read = await deadline.BoundAsync("measuring the board filter bar", () =>
            page!.EvaluateAsync<JsonElement>(MeasureBoardBarScript, groupSelector ?? BoardTrailingSelector));

        return new BoardBarMeasurement(
            read.GetProperty("innerWidth").GetInt32(),
            read.GetProperty("scrollWidth").GetInt32(),
            read.GetProperty("clientWidth").GetInt32(),
            read.GetProperty("coarsePointerMatches").GetBoolean(),
            read.GetProperty("trailing").EnumerateArray()
                .Select(c => (c.GetProperty("name").GetString()!, ReadBox(c.GetProperty("box"))))
                .ToList(),
            read.GetProperty("search").ValueKind == JsonValueKind.Null ? null : ReadBox(read.GetProperty("search")));
    }

    /// <summary>The open Types panel's Only buttons and the panel itself as the page stands; the panel must be open.</summary>
    public async Task<TypesOnlyMeasurement> MeasureTypesOnlyAsync(Deadline deadline)
    {
        var read = await deadline.BoundAsync("measuring the Types panel", () =>
            page!.EvaluateAsync<JsonElement>(MeasureTypesOnlyScript, TypesOnlySelector));

        return new TypesOnlyMeasurement(
            read.GetProperty("innerWidth").GetInt32(),
            read.GetProperty("scrollWidth").GetInt32(),
            read.GetProperty("clientWidth").GetInt32(),
            read.GetProperty("coarsePointerMatches").GetBoolean(),
            read.GetProperty("panel").ValueKind == JsonValueKind.Null ? null : ReadBox(read.GetProperty("panel")),
            read.GetProperty("only").EnumerateArray()
                .Select(c => (c.GetProperty("name").GetString()!, ReadBox(c.GetProperty("box"))))
                .ToList());
    }

    /// <summary>Resizes the open page, for a case that asks about a width other than the launch profile's.</summary>
    public Task SetViewportAsync(Deadline deadline, int width, int height) =>
        deadline.BoundAsync($"resizing the viewport to {width}x{height}", () =>
            page!.SetViewportSizeAsync(width, height));

    /// <summary>The Details card, every Omitted runners row and the add form's elements as the page stands; the card is its border box.</summary>
    public async Task<OmittedRunnersMeasurement> MeasureOmittedRunnersAsync(Deadline deadline)
    {
        var read = await deadline.BoundAsync("measuring the Omitted runners section", () =>
            page!.EvaluateAsync<JsonElement>(MeasureOmittedRunnersScript));

        Assert.True(read.ValueKind != JsonValueKind.Null, "the Omitted runners add form is not inside a card on the page");

        return new OmittedRunnersMeasurement(
            read.GetProperty("innerWidth").GetInt32(),
            read.GetProperty("scrollWidth").GetInt32(),
            read.GetProperty("clientWidth").GetInt32(),
            ReadBox(read.GetProperty("card")),
            read.GetProperty("elements").EnumerateArray().Select(e => new OmissionElement(
                e.GetProperty("name").GetString()!,
                e.GetProperty("control").GetBoolean(),
                ReadBox(e.GetProperty("box")),
                e.GetProperty("scrollWidth").GetInt32(),
                e.GetProperty("clientWidth").GetInt32())).ToList());
    }

    private static Box ReadBox(JsonElement box) => new(
        box.GetProperty("x").GetDouble(),
        box.GetProperty("y").GetDouble(),
        box.GetProperty("width").GetDouble(),
        box.GetProperty("height").GetDouble());

    /// <summary>
    /// Uncaught exceptions only: console messages and failed requests are not render failures, and an offline runner would make the latter flaky.
    /// A case that reloads on purpose passes the fragments of the messages a reload is known to cause (a fetch aborted in flight); the rest still fail it.
    /// A read WebKit cancelled is forgiven in every case: see <see cref="IsCancelledRead"/>.
    /// </summary>
    public void AssertNoPageErrors(params string[] ignoring)
    {
        lock (pageErrors)
        {
            var thrown = pageErrors
                .Where(e => !IsCancelledRead(e, openedAt))
                .Where(e => !ignoring.Any(fragment => e.Contains(fragment, StringComparison.Ordinal)))
                .ToList();
            Assert.True(thrown.Count == 0, $"The page threw {thrown.Count} uncaught exception(s):{Environment.NewLine}{string.Join(Environment.NewLine, thrown)}");
        }
    }

    /// <summary>
    /// Whether <paramref name="message"/> is WebKit's report of a read the page cancelled by moving on.
    /// WebKit words that as a failed cross-origin check, "Fetch API cannot load … due to access control
    /// checks", and reports it even where the app catches the rejection (HA-4094). The host the page came
    /// from is its own origin, where that check cannot fail, so there the words only ever mean cancelled. The same
    /// words about any other address are a real refusal, and are not forgiven.
    /// </summary>
    internal static bool IsCancelledRead(string message, string? baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var own) || own.Scheme is not ("http" or "https")) return false;

        var line = message.Split('\n', 2)[0].TrimEnd();
        return line.StartsWith($"Fetch API cannot load {own.GetLeftPart(UriPartial.Authority)}/", StringComparison.Ordinal)
            && line.EndsWith(" due to access control checks.", StringComparison.Ordinal);
    }

    /// <summary>A little past <see cref="CleanupBudget"/>, so disposal that behaves never trips it - only a native call stuck underneath one of its own bounded phases does.</summary>
    private static readonly TimeSpan HardDisposeBudget = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Races the whole of <see cref="DisposeCoreAsync"/> against a budget of its own: each of its
    /// phases is already raced against <see cref="CleanupBudget"/>, but that only bounds the phase's
    /// own call to <c>Deadline.BoundAsync</c>, not the native Playwright call underneath it - a dead
    /// browser context can leave that call's <c>Task</c> permanently incomplete with nothing else
    /// racing disposal as a whole.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        var hard = new Deadline(HardDisposeBudget, LogsSoFar);
        try
        {
            await hard.BoundAsync("disposing the harness", () => DisposeCoreAsync().AsTask());
        }
        finally
        {
            // Again, for disposal abandoned past its budget: the next WebKit case must not wait on this one for ever.
            webKitLease?.Release();
        }
    }

    /// <summary>
    /// Evidence first, when the case failed, then everything closed in order:
    /// context, host. The browser and the driver are the process's (<see cref="SharedBrowsers"/>) and are not closed here. The drop sits in its own
    /// <c>finally</c> so a close that fails is not a reason to leave the pair
    /// on the server beside it.
    /// </summary>
    private async ValueTask DisposeCoreAsync()
    {
        var deadline = new Deadline(CleanupBudget, LogsSoFar);

        waitCts.Cancel();
        waitCts.Dispose();

        try
        {
            try
            {
                await LeaveEvidenceAsync(deadline);

                if (context is not null) await deadline.BoundAsync("closing the context", () => context.CloseAsync());
                if (factory is not null) await deadline.BoundAsync("stopping the host", () => factory.DisposeAsync().AsTask());
            }
            finally
            {
                if (hatch is not null && quartz is not null)
                    await deadline.BoundAsync("dropping the scratch databases", () => MinimalDatabases.DropAsync(hatch, quartz));
            }
        }
        finally
        {
            // Last, so the next WebKit case starts after this one's context is closed. Release is idempotent
            // and safe on a lease that never got its turn.
            webKitLease?.Release();
        }
    }

    private async Task LeaveEvidenceAsync(Deadline deadline)
    {
        if (context is null) return;

        if (!failed)
        {
            if (Traces) await deadline.BoundAsync("stopping the trace", () => context.Tracing.StopAsync());
            return;
        }

        var directory = ArtifactDirectory();
        Directory.CreateDirectory(directory);

        // A WebKit phone page has died inside the full-page capture at device scale 3 twice
        // (runs 49738823341 and 49709694293, `Target crashed`), and the throw from here replaced the
        // case's own failure. So WebKit's evidence is the viewport; the trace holds the snapshots and,
        // for WebKit, no screenshots strip (see OpenAsync).
        var fullPage = profile?.Engine != "webkit";
        var note = logs.CreateLogger("E2eHarness");

        await SaveEvidenceAsync(
            page is null ? null : () => deadline.BoundAsync("taking the screenshot", () => page.ScreenshotAsync(new() { Path = Path.Combine(directory, "page.png"), FullPage = fullPage })),
            () => Traces ? deadline.BoundAsync("saving the trace", () => context.Tracing.StopAsync(new() { Path = Path.Combine(directory, "trace.zip") })) : Task.CompletedTask,
            message => note.LogWarning("{Message}", message));
    }

    /// <summary>
    /// Takes the screenshot, then saves the trace. A screenshot that throws is written to the log and
    /// the trace is saved anyway, so the case's own exception is the one reported. A failure
    /// of the trace save is not caught here.
    /// </summary>
    internal static async Task SaveEvidenceAsync(Func<Task>? screenshot, Func<Task> trace, Action<string> note)
    {
        if (screenshot is not null)
        {
            try
            {
                await screenshot();
            }
            catch (Exception e)
            {
                note($"evidence screenshot failed: {e.Message}");
            }
        }

        await trace();
    }
}
