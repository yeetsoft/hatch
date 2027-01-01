# Hatch: seeing a screen render

Read this when you change a web app and need to see the screen, not stop at
"it builds". The driver is [Playwright](https://playwright.dev/dotnet/) through
its .NET binding, in `src/Hatch.Api.Tests`: it runs a real browser headlessly
against the real API serving the built bundle, so a case can assert on a page
and a session with no display can still look at one. Why it is this and not the
Vite dev server is HA-1030's to say, not this file's.

## Install the browsers

```
make browsers
```

Once per machine, and again whenever the `Microsoft.Playwright` package version
moves. It builds the test project, then installs Chromium and WebKit into
Playwright's own per-user cache, not this checkout. It needs PowerShell 7
(`pwsh`) on `PATH` — the installer is a PowerShell script.

This installs WebKit as well, for the phone-sized cases. The API image installs
Chromium only, so the WebKit on a test machine is not what ships: only the
Chromium cases say anything about the browser the report is printed with.

## Run the browser cases

```
make db
make test-e2e
```

`make db` first: the cases make their own scratch databases beside the test
database. `make test-e2e` builds the hatch bundle and runs only the browser
cases.

It runs them in two passes, and each pass prints its own `Passed:` count. The
first is the cases without `Phone` in their name; the second is those with it,
one class at a time. A new phone case needs `Phone` in its class or method name,
or it runs in the first pass.

**WebKit on macOS 14 does not open a page.** Playwright stopped updating its
WebKit build for macOS 14 (`make browsers` prints "frozen webkit browser"), and
the current client sets `PushAPIEnabled` on every new page, which that build
rejects as an unknown setting; the close that follows (`Playwright.closePage`)
is missing from it too, so the page never opens and the call never returns. The
Chromium smoke passes there; the two `iPhone 14 Pro` cases time out inside
`opening the page`, leaving a `trace.zip` with no `page.png`. Playwright's
warning says to update the OS; the builds for newer macOS releases are the ones
it still updates.

**`make test-e2e` runs the phone cases apart, one class at a time.** With classes running
together, several queue for the one WebKit case and each spends its own budget waiting, so
phone cases fail `waiting for the WebKit lease` with nothing wrong in them. The cases with
`Phone` in their name run in a second pass, with `xUnit.MaxParallelThreads=1`, and each
pass prints its own count. A new phone case needs `Phone` in its class or method name. A
WebKit case without it runs in the first pass, beside other classes. `make test-api` and
`make test-api-db` still run every class together.

**WebKit runs one case at a time, on a browser replaced every ten, on every platform.**
On macOS, WebKit's GPU process draws into IOSurfaces, graphics buffers the
kernel counts across the whole machine and caps. A full run once spent the cap:
the kernel logged `IOSurface: init error - failed to alloc surface id`, then
WindowServer aborted, which closes every app the person has open (HA-3392). So
`SharedBrowsers.WebKit` (`WebKitGate`) lets one WebKit case use the shared
browser at a time, because the cases would otherwise overlap once
nothing else keeps them in turn, and `SharedBrowsers` closes the shared WebKit
browser and launches a new one every `WebKitCasesPerBrowser` (10) cases,
because the surfaces its GPU process held after each case closed its context
climbed over a 65-case batch and stayed level with the relaunch. Linux has no
such cap, but it needed the same two things for another reason: the test process
runs as many classes at once as it has cores (4 on CI), so up to four
`iPhone 14 Pro` pages at device scale 3 lived in the one shared WebKit browser,
and two of them still crashed (`Target crashed`, `page was crashed`) after the
trace change below was in (HA-3490). Measured on the Playwright image, eight
shards of ten loops each: before the change 2 of 8 shards crashed a phone case
in the one run looked at; with the gate and the relaunch, 2 of 80 shard loops did
(on a different phone case each time). It is fewer, not none. Adding `--init` to
the container, or device scale 2 for the phone pages, did not lower it (4 of 80
each), so the rest is likely occasional WebKit page deaths in the container, not
one bad page; that is open. The cost: WebKit cases wait their turn, so a shard's
wall time can rise by what its phone cases no longer overlap; the other cases
(Chromium, desktop) still run beside the one WebKit case. The slowest shard loop
took 298 s and typical ones 150-280 s; no loop was timed before the change, so
the rise is not measured as a difference. On macOS trace screenshots stay on; measured, they were not
what held the surfaces. That measurement was of those surfaces; the Linux page crash
described next is a different one, and does not contradict it.

**A WebKit trace has snapshots and no screenshots strip.** `E2eHarness.OpenAsync` starts
tracing with `Screenshots = false` for the phone profile, so WebKit does not encode
screencast frames of an `iPhone 14 Pro` page at device scale 3 for the whole case. With
them, the `e2e` job in Playwright's Linux image crashed a different phone case on most runs
(`Target crashed`, `Navigation failed because page was crashed`; HA-3418). The cost: a
WebKit `trace.zip` opens with its DOM snapshots, actions and network, but no filmstrip of
screenshots; the viewport `page.png` a failed case leaves is the picture. Chromium's
trace is unchanged.

`DreamsScopeTests` saves its phone screenshots at CSS pixels (`E2eHarness.ScreenshotAsync`'s
`cssPixels`), not the device-scaled 1179x2556 a plain screenshot would take at `iPhone 14 Pro`'s
scale of 3, since a full-page capture at that scale has already crashed a WebKit page twice
(above); the case's phone screenshots are now 393 pixels wide (HA-4113). `E2eHarness.OpenAsync`
also logs "the page crashed" when WebKit's own `Crash` event fires. A `TargetClosedException`
carries no log, so that line alone could not say what closed a page; since HA-4138 `ActAsync`
catches it and rethrows with the cause (`the page crashed`, `the page closed with no crash
event` or `the browser disconnected`), the phase and the host's log so far. The phone case's
first composer press stalled waiting for the textarea to be "stable" (an animation frame)
before the page closed, in four runs in a week, so that press is now `E2eHarness.FocusAsync`,
which waits for the element and not for a settled box; the desktop branch is unchanged. The
cause of those four closes was never named, since the harness could not then. Measured in
Playwright's own image (`mcr.microsoft.com/playwright/dotnet:v1.63.0-noble`), the phone case
alone passed 30 of 30 both before and after this change - it needs the wide Chromium lane
CI now runs beside it to reproduce the crash at all, which a local measurement did not
attempt; the pull request's own `e2e` checks are the evidence for that condition.

**A CSS `filter` must not ease to or from `none`.** That is what crashed the phone case of
`DreamsScopeTests` (HA-4219). In Playwright 1.63's Linux WebKit, when the compositor samples
the `none` end of a filter animation or transition it gets an empty filter and dereferences a
null pointer in `WPEWebProcess`. An animation that holds at `none` crashes the page at once;
a transition is at that end for an instant, so it takes a busy machine to hit. Every button had `transition: all`, and the gradient Post button
brightens on hover, so a tap started one. Buttons now ease everything but `filter`
(`base.css`, `Button.css`, held by `buttonFilterCss.test.ts`). The board's spotlight dim
(`.hatch-card.hatch-spot-dim`) still eases a blur from `none`; no case hovers it in WebKit.

To name a WebKit crash, run the lanes in Playwright's image with `ulimit -c unlimited`, and
open the `core` file it leaves with `gdb`. The library is stripped, so read the fault from
the disassembly and the source paths left in its assertion strings.

`make test-api API_FILTER=<fragment>` and `make test-api-db API_FILTER=<fragment>`
narrow the API suite the same way, to the classes whose full name contains the
fragment; a coding session runs the tests its change needs this way and leaves the
full suite to the pull request's checks. A fragment that matches nothing still exits 0:
read the `Passed:` count.

An unfiltered `make test-e2e`, or `make test-api` (which runs these cases too),
has not been measured past that 65-case batch, so on a Mac somebody is using,
run a small batch with a fragment (`make test-e2e E2E_FILTER=<fragment>`) and
watch the kernel beside it, and stop the tests if it prints:

```
/usr/bin/log stream --predicate 'eventMessage CONTAINS "failed to alloc surface"' | grep --line-buffered 'kernel\['
```

Write `/usr/bin/log`: zsh has a builtin called `log` that takes no such
arguments. The grep is for `kernel[` because `log stream` prints its own
predicate as a header line. To count surfaces during a batch, run
`vmmap -summary <pid>` on the WebKit GPU process (`pgrep -f
'ms-playwright/webkit.*com.apple.WebKit.GPU'`) and read the `IOSurface` row's
last column; `ioreg -r -c IOSurfaceRoot -l` lists only each client's creator,
with no count.

## Where a case lives

`src/Hatch.Api.Tests/E2e/`, built on `E2eHarness.cs`, which starts the API on
a port the OS picks, with its own scratch databases, and hands a case a page.
The board smoke, `BoardRendersTests.cs`, is the one to copy: it asserts the
top bar (`E2eHarness.TopBar`, `header.hatch-topbar`), a column
(`E2eHarness.Column`, `.hatch-column`), and that the page threw no uncaught
error (`AssertNoPageErrors`).

The smoke runs in Chromium, headless. The `iPhone 14 Pro` profile runs in
WebKit.

A case gets its two databases from a per-process template (migrated once, then
copied) and its browser from a per-process shared launch
(`E2e/SharedBrowsers.cs`); only the browser context is made per case. A browser
that is not installed is a skip, as before.
`make test-e2e E2E_FILTER=<fragment>` narrows a run to the classes whose full
name contains the fragment, so `make test-e2e E2E_FILTER=E2e.Board` runs the
board cases alone. `API_FILTER` does the same for `make test-api` and
`make test-api-db`.

`OmittedRunnersTests.cs` drives the issue page's Omitted runners section against
the real host: an own, a recused and an inherited row, Lift, Omit, the refusal
sentences, and the fit of every row and add control inside the Details card, on
both profiles. A card overflow at the iPhone 14 Pro width (HA-2172) was seen on
a Windows dev machine but does not reproduce under the Linux WebKit this case's
own CI job runs, most likely a font-fallback difference between the two rather
than a bug every browser hits - the phone case runs whole and holds the same
bar the desktop case does, since the CI e2e gate fails on any skip.

## Which wait to use

The harness (`E2eHarness`) waits for the thing a case cares about, and every
wait is bounded by the case's `Deadline`, so a stuck one fails naming its phase.

| Waiting for | Use | Not |
| --- | --- | --- |
| An element to be shown, or gone | `WaitForVisibleAsync`, `WaitForHiddenAsync` | `Task.Delay` |
| The address to change | `WaitForAddressAsync` with a glob (`**/issues/AAA-*`); the static form takes any page, for a second tab | `page.WaitForURLAsync`, which can lose a `pushState` made as it starts |
| A save, or any call's answer | `ClickAndWaitForResponseAsync(deadline, selector, "PUT", "/api/path")`: it presses, then returns the answer, status unchecked | A hand `RunAndWaitForResponseAsync` |
| A value the page works out | `WaitForFunctionAsync` | Reading it once and hoping |
| A count, a text, a value or a state to be right | `Assertions.Expect(...)` inside `deadline.BoundAsync`, as `AssistantPanelFollowsTests.cs:79` does (`ToHaveCountAsync`, `ToHaveTextAsync`, `ToHaveValueAsync`, `ToBeVisibleAsync` and the like) | An `Assert` around a one-time read (`CountAsync`, `InputValueAsync`, `IsVisibleAsync`) |
| The board, ready to be measured or pressed | `WaitForFirstColumnAsync`, after every load of the board | Reading where a card is as soon as the cards show |

The board draws its health strip above the columns when the strip's own read
answers, which is after the cards are already on the page, and the strip moves
every card down by its own height. A box, a position or a press point read in
between is wrong a moment later. So the page's root, `.hatch-board-page`,
carries `data-strip="pending"` from its first draw until that read has been
answered, and `WaitForFirstColumnAsync` returns only once nothing matches
`E2eHarness.StripPending`. A case that loads the board again (`GoToAsync("/")`,
a reload) calls it again. A hidden strip is not coming, so its board carries no
mark and the wait does not hold for it. `BoardWaitTests` holds the health read
and fails if the wait returns early.

A case that stalls in `waiting for the board's health strip` has a board whose
strip never got an answer: the case holds `/api/board/health` open, or the
project list the strip waits for (`/api/projects`) never loaded. Let the read
answer, or store the strip hidden before the page loads, as
`BoardOneLinePhoneTests` does. Do not take the wait out.

A press, fill or pick (`ClickAsync`, `FillAsync`, `SelectOptionAsync`) waits
for its element to be there, visible and enabled, but gives up after
`PressLimit` (30 s unless a case lowers it) or what is left of the deadline,
whichever is less. It then says which was missing: `pressing <selector> gave up
after 30s: ` followed by "nothing on the page matches it", "it is on the page
but hidden", "it is visible but disabled", or "it is visible and enabled but
something else was in the way". Read that sentence before touching the wait.

`BrowserWaitRulesTests` fails the build on a new `WaitForURLAsync` call
anywhere under `src/Hatch.Api.Tests/E2e/`, naming `WaitForAddressAsync`
instead. It also counts every `Task.Delay`/`WaitForTimeoutAsync` against that
file's number in `E2e/PauseCounts.txt` (0 where the file is unlisted); a
deliberate pause clears it with a `// Pause: <reason>` comment on the line
above it.

It also counts every one-time read inside the brackets of an `Assert.` call:
`CountAsync`; `InnerTextAsync`, `TextContentAsync`, `AllInnerTextsAsync` and
`AllTextContentsAsync`; `InputValueAsync`; `GetAttributeAsync`; and the `Is...Async`
reads (`IsVisible`, `IsHidden`, `IsEnabled`, `IsDisabled`, `IsEditable`,
`IsChecked`). Each is counted against that file's number in `E2e/ReadCounts.txt`
(0 where the file is unlisted), and every read past it fails the build,
naming the file, the line, the read and the call to use instead
(`ToHaveCountAsync`, `ToHaveTextAsync` or `ToContainTextAsync`,
`ToHaveValueAsync`, `ToHaveAttributeAsync`, `ToBeVisibleAsync` and so on). A read
that is meant is excused with `// Read once: <reason>` on the line above its
`Assert`. The number only goes down: a file with fewer reads than its number, or
an entry for a file that is gone, fails until the line is lowered or removed.
The failure on a number that is too high says what to lower it to. The rule
follows the brackets, so an `Assert` over several lines is read whole, and it
skips comments and string text. It sees names only: a read behind a test's own
helper, such as `Count(...)` in `NewIssueFromConsoleTests`, is not seen.

`Assertions.Expect` waits up to 5 seconds unless it is given a `Timeout`. Bound
it with `deadline.BoundAsync` so a stuck one names its phase. A check that
something did *not* happen passes at once with `Expect` (a count of 0 is true
before the page has drawn anything), so it needs a real wait on the thing that
would have happened before it.

## Render any page with no code written

The screenshot CLI renders one URL to one image. It is `playwright.ps1`, built
beside the test binary by `make browsers`, and run under `pwsh` on every
platform.

From a fresh checkout, in order:

1. **Build the bundle.** `npm run build -w apps/hatch` in `src/Hatch.Web`
   (`make test-e2e` does it too). `Program.cs` mounts the board at the root
   only when `src/Hatch.Api/wwwroot/apps/hatch` exists; without it the page
   is a 404.
2. **Migrate.** `HATCH_MIGRATE=1 make run` migrates and exits. Compose's
   `migrate` service is the same thing. A serving process never migrates on
   its own.
3. **Serve.** `make run`, and read the address off its own `Now listening on:`
   line. Under compose it is `docker compose ps api`, and `HATCH_PORT`. Use the
   address your server printed; this file writes none.
4. **Render.**

   ```
   pwsh src/Hatch.Api.Tests/bin/Debug/net10.0/playwright.ps1 screenshot <address>/ <path>.png --device="iPhone 14 Pro" --wait-for-selector=".hatch-column"
   ```

`<address>` is the one step 3 printed. The page paths are `/` for the board,
`/issues/<key>` for an issue and `/plan` for the plan.

- **`--device="iPhone 14 Pro"` alone picks WebKit** — the descriptor carries its
  browser — at a 393×660 CSS-px viewport (the descriptor's viewport, not its
  393×852 screen) and 3× scale, so the image is 1179×1980.
- **Always name something to wait for.** The CLI captures at load, before the app
  has drawn: without `--wait-for-selector` a page that renders client-side comes
  back as an empty background. `.hatch-column` is the board's; pick the one
  element the page you are looking at cannot be without. The board's health
  strip arrives after its columns, so a picture that should have it waits for
  `.hatch-board-page:not([data-strip])`, which matches once the strip has landed.
- **`--color-scheme dark` renders night.** A fresh profile has no stored
  `hatch.theme`, so `auto` defers to `prefers-color-scheme`. Light is the default.
- **No sign-in locally.** The wall is off in Development (`Auth:Enabled` in
  `appsettings.Development.json`) and in compose (`HATCH_AUTH`, off by default),
  so a local `make run` or compose stack needs none. Against a Hatch with the
  wall up, `--load-storage` is the way in.
- **Never the Vite dev server.** What the browser renders has to be what ships.
- `screenshot --help` also lists `--viewport-size`, `--full-page` and the rest.

## Starting a browser by hand

Prefer `hatch render` or the Playwright driver. Both already pass
`--use-mock-keychain`, which stops macOS asking for the login keychain
password. A browser started any other way, such as a one-off script or
`chrome --headless`, passes that flag too. It is harmless off macOS.

- Give it its own `--user-data-dir`, so it shares nothing with the operator's
  browser.
- Close it when the check ends, in a `finally` or a `trap`, so a failed check
  closes it too. A browser left running is a menu bar icon the operator has to
  clear.
- End a leftover one by its id, never by program name: the house rule in the
  runner prompt.

## Open a trace

```
pwsh src/Hatch.Api.Tests/bin/Debug/net10.0/playwright.ps1 show-trace <trace.zip>
```

This opens a window, so it is a person's tool; an agent reads `page.png`
instead. Never send anyone to an online trace viewer: opening a trace there
uploads it.

A failed case leaves both under `src/Hatch.Api.Tests/TestResults/e2e/<case>-<pid>/`
(`E2eHarness.LeaveEvidenceAsync`). A WebKit (phone) case's `page.png` is the viewport, not the
full page: the full-page capture at device scale 3 crashed the page twice, and a screenshot that
throws is logged rather than allowed to replace the case's own failure. A passing case leaves nothing by itself, but
the ambition page cases and the scope control cases save their screenshots
whether they pass or fail. Any `e2e` run - a pull request that could change a screen, every push to
`main`, and a dispatched one (`gh workflow run ci.yml --ref <branch>`) - keeps
those as the `ambition-page-screenshots-<group>` and
`scope-control-screenshots-<group>` artifacts.

CI runs the cases in Playwright's own image (`mcr.microsoft.com/playwright/dotnet`,
tagged with the version of the `Microsoft.Playwright` package). `e2e-build` builds
the tests and the bundles once, and eight `e2e` jobs run them in two lanes side by side:
the cases with `Phone` in their name one class at a time, and the rest four classes at a
time. Each job gets about an eighth of each lane's time, not of its cases: `TestShard`
deals whole classes by their time in the times file that `make test-times` writes. A pull
request that no screen is drawn from skips these jobs (`browser` in
`.github/ci-scope.sh`); a push to the trunk never does.
To run CI's own eighth of a lane here, set `HATCH_TEST_SHARD=3/8` and
`HATCH_TEST_SHARD_TIMES=phone` (or `wide`) on the `dotnet test` command, with that lane's
filter: `FullyQualifiedName~E2e&FullyQualifiedName~Phone` for phone,
`FullyQualifiedName~E2e&FullyQualifiedName!~Phone` for wide. With
`HATCH_TEST_SHARD_TIMES` unset the eighths are dealt by number of cases.
The first pass sets `HATCH_TEST_TRACE=off`, so it records no trace. Up to three cases
that fail are run once more, with a trace. One that then passes leaves the check green
and a warning on the run, "Passed on the second try". Its first line is the case; the rest is the error of its
first try. That case has a fault of timing, and is worth a bug.
`make test-times` rebuilds `src/Hatch.Api.Tests/test-times.json`, each test class's
time and case count, from the newest green push run of CI, or from `RUN=<id>`.
Nobody edits that file by hand.
`make browsers` is for a developer's machine only.

## When the test host stalls

The limits nest, so the one nearest a stall speaks first and names it. In order:
an e2e case's own `Deadline` budget (150 seconds, which names the step that
did not finish), its xUnit timeout (160 seconds), the run watchdog's case limit
(210 seconds: the budget, the 45 seconds a case may take to dispose its harness
and leave evidence, and a margin), then blame's hang limit (4 minutes, from
`E2E_TEST_CLAMP` in the Makefile and the e2e step in CI). A step that waits on
the browser, the database or HTTP is bound with the case's `Deadline`; the
browser's own timeout is off, so an unbound step waits for the watchdog and is
named by nothing.

A case that runs 210 seconds, or a host with no test running for 150 seconds
after one has, is a stalled host (`RunWatchdog`, an assembly-level hook in the
test project). It writes `src/Hatch.Api.Tests/TestResults/e2e/hung-host.txt`
(the stalled case or the last case to finish, the thread pool's counters and
the browser and node processes still alive), then fails the host fast. The
step ends inside its cap with the case's name in the log, and the run leaves a
trx. 210 seconds is under blame's 4 minute limit, so the watchdog reports first.
Only cases in the `E2e` namespace are watched for running too long.
A debugger attached turns it off.

## Rendering two checkouts side by side

Do not, with the CLI. `make run` holds one fixed port (`launchSettings.json`) and
the compose stack is one per machine (`name: hatch-local`), so a second
checkout's screenshot can show whichever checkout's build holds the port, not
its own. Side by side, the safe rendering is an e2e case: the harness binds a
loopback port Kestrel picks (port `0`) and makes a scratch database pair per process
(`MinimalDatabases`), so two cannot meet.

A session that could not render for this reason says so on its ticket, and why.

## What to write on the ticket

In place of "it builds":

- the page's **path**, never a URL with a host in it;
- the **profile** — `iPhone 14 Pro`, or the viewport size and colour scheme;
- **what was seen**.

The image goes under the gitignored `src/Hatch.Api.Tests/TestResults/` or the OS
temp directory, never a tracked path: tickets take no attachments, so the words
are what the next reader gets.
