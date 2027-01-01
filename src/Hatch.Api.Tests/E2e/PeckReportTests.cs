using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;
using SignedOut = Hatch.Api.Tests.E2e.PeckSignedOutTests;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-3091's acceptance, in a real browser: a list's report, reached from the list's masthead. A week with
/// todos made, done and dropped, time kept by two people a todo asked for again and a ticket sent and landed reads in the tiles, the
/// table, who asked, where it came from, engineering, the oldest still open and time by todo, at 390px, 1024px
/// and 1280px, in light and in dark. The period control refuses bad dates, the address keeps the days, an empty
/// week says so, a report with no signal says it needs it and reads again when it returns, and a key that is
/// no list says so. Runs on <see cref="DeviceProfile.IPhone14ProChromium"/> on a walled host,
/// as <see cref="PeckSortTests"/> explains.
/// </summary>
public class PeckReportTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 110;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "PECK";

    private const string Today = "h1:text-is(\"Today\")";

    private const string Shipped = "Mend the gate latch";

    /// <summary>
    /// Runs in the page: the list, twelve todos - two done, one dropped, the rest open and eight of them with
    /// nobody named, the fourth asked for twice more - and a ticket that one waits on, which then lands.
    /// </summary>
    private const string SeedScript = """
        async ([key, shipped]) => {
          const statuses = [];
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
            });
            if (response.status > 204) statuses.push(`${method} ${path} ${response.status}`);
            return response.json().catch(() => null);
          };
          await call('POST', '/api/statuses', { name: 'dropped', isDeferred: true });
          await call('POST', '/api/lists', { key, name: 'Garden' });
          const full = await call('GET', `/api/lists/${key}/full`);
          const me = full.members[0];
          const asks = [
            { title: 'Order seed', askedBy: { personId: me.personId }, source: { kind: 'meeting' } },
            { title: 'Mend the fence', askedBy: { name: 'Theo' }, source: { kind: 'meeting' } },
            { title: 'Return the ladder', askedBy: { name: 'Theo' }, source: { kind: 'slack' } },
            { title: 'Price the paint for the long shed wall and both doors', askedBy: { name: 'Priya' }, source: { kind: 'email' } },
            ...Array.from({ length: 8 }, (_, index) => ({ title: `Chore ${index + 1}` })),
          ];
          const keys = [];
          for (const ask of asks) keys.push((await call('POST', `/api/lists/${key}/todos`, ask)).key);
          await call('PUT', `/api/todos/${keys[0]}/state`, { state: 'done' });
          await call('PUT', `/api/todos/${keys[1]}/state`, { state: 'done' });
          await call('PUT', `/api/todos/${keys[2]}/state`, { state: 'dropped' });
          for (let again = 0; again < 2; again++) await call('POST', `/api/issues/${keys[3]}/comments`, { body: 'Asked again.', kind: 'repeat' });
          const project = await call('POST', '/api/projects', { key: 'BRD', name: 'Board' });
          const ticket = await call('POST', '/api/issues', { projectId: project.id, type: 'task', title: shipped });
          await call('PUT', `/api/todos/${keys[3]}/waits/${ticket.key}`);
          const columns = await call('GET', '/api/statuses');
          await call('POST', `/api/issues/${ticket.key}/move`, { statusId: columns.find((column) => column.isTerminal).id });
          return { statuses, keys, ticket: ticket.key, me: me.personId };
        }
        """;

    /// <summary>Runs in the page: what the report says, as its words.</summary>
    private const string ReadReportScript = """
        () => {
          const text = (el) => (el ? el.textContent.replace(/\s+/g, ' ').trim() : null);
          const all = (selector, read = text) => [...document.querySelectorAll(selector)].map(read);
          return {
            headline: text(document.querySelector('.peck-report-masthead h1')),
            label: text(document.querySelector('.peck-report-masthead .peck-list-masthead-name')),
            pressed: all('.peck-report-period .peck-report-choice[aria-pressed="true"]'),
            waiting: text(document.querySelector('.peck-report-waiting')),
            empty: text(document.querySelector('.peck-report-empty')),
            refusal: text(document.querySelector('.peck-report-refusal')),
            tiles: all('.peck-report-tile', (tile) => [...tile.children].map(text).join(' | ')),
            today: all('.peck-report-table tbody tr', (row) => [...row.cells].slice(1).map(text).join(' ')),
            totals: all('.peck-report-table tfoot th, .peck-report-table tfoot td').join(' '),
            askers: all('.peck-report-askers .peck-report-bar-row', (row) => [...row.children].map(text).filter(Boolean).join(' | ')),
            sources: all('.peck-report-sources .peck-report-bar-row', (row) => [...row.children].map(text).filter(Boolean).join(' | ')),
            figures: all('.peck-report-figures li'),
            shipped: all('.peck-report-engineering a', (a) => `${a.getAttribute('href')} ${a.getAttribute('target')} ${text(a)}`),
            oldest: all('.peck-report-oldest .peck-report-row'),
            times: all('.peck-report-times .peck-report-row'),
            more: text(document.querySelector('.peck-report-more')),
          };
        }
        """;

    /// <summary>Runs in the page: the layout's measures - the overflow, where each card stands, the choices' size and the masthead's ink.</summary>
    private const string MeasureScript = """
        () => {
          const box = (selector) => {
            const r = document.querySelector(selector).getBoundingClientRect();
            return { x: Math.round(r.x), y: Math.round(r.y), width: Math.round(r.width), bottom: Math.round(r.bottom) };
          };
          const tops = [...document.querySelectorAll('.peck-report-tile')].map((el) => Math.round(el.getBoundingClientRect().y));
          const targets = [...document.querySelectorAll('.peck-report-choice, .peck-report-show, .peck-report-pick input, .peck-report-more, .peck-report-oldest a')];
          const chosen = document.querySelector('.peck-report-choice[aria-pressed="true"]');
          const inks = [...document.querySelectorAll('.peck-report-masthead h1, .peck-report-masthead p, .peck-report-masthead .peck-todo-back, .peck-report-choice:not([aria-pressed="true"])')];
          return {
            scroll: document.documentElement.scrollWidth,
            view: window.innerWidth,
            tilesInFirstRow: tops.filter((top) => top === tops[0]).length,
            days: box('.peck-report-days'),
            askers: box('.peck-report-askers'),
            sources: box('.peck-report-sources'),
            engineering: box('.peck-report-engineering'),
            oldest: box('.peck-report-oldest'),
            times: box('.peck-report-times'),
            shortest: Math.min(...targets.map((el) => el.getBoundingClientRect().height)),
            underline: chosen ? getComputedStyle(chosen).textDecorationLine : null,
            inks: [...new Set(inks.map((el) => getComputedStyle(el).color))],
          };
        }
        """;

    /// <summary>The list's reader's own client version: a todo Theo asked, done, four times over, and one left out.</summary>
    private const string SecretTitle = "Hall deposit for the Okafor wedding";

    /// <summary>Runs in the page: four more todos Theo asked, done, and one Priya asked, done and left out of the client's report.</summary>
    private const string SeedClientScript = """
        async ([key, secret]) => {
          const call = async (method, path, body) => {
            const response = await fetch(path, {
              method,
              headers: { 'Content-Type': 'application/json' },
              body: method === 'GET' ? undefined : JSON.stringify(body ?? {}),
            });
            return response.json().catch(() => null);
          };
          const made = [];
          for (const title of ['Mow the verge', 'Clear the gutters', 'Paint the bench', 'Prune the hedge']) {
            const todo = await call('POST', `/api/lists/${key}/todos`, { title, askedBy: { name: 'Theo' } });
            await call('PUT', `/api/todos/${todo.key}/state`, { state: 'done' });
            made.push(todo.key);
          }
          const hidden = await call('POST', `/api/lists/${key}/todos`, { title: secret, askedBy: { name: 'Priya' } });
          await call('PUT', `/api/todos/${hidden.key}/state`, { state: 'done' });
          await call('PATCH', `/api/issues/${hidden.key}`, { leftOutOfReport: true });
          const full = await call('GET', `/api/lists/${key}/full`);
          return { made, hidden: hidden.key, me: full.members[0].personId };
        }
        """;

    /// <summary>Runs in the page: what the client's version says, as its words.</summary>
    private const string ReadClientScript = """
        () => {
          const text = (el) => (el ? el.textContent.replace(/\s+/g, ' ').trim() : null);
          const all = (selector, read = text) => [...document.querySelectorAll(selector)].map(read);
          const shipped = document.querySelector('#peck-client-shipped')?.closest('section');
          return {
            pressed: all('.peck-report-switch .peck-report-choice[aria-pressed="true"]'),
            waiting: text(document.querySelector('.peck-report-waiting')),
            sentences: all('.peck-client-sentences p'),
            headings: all('.peck-client-section > h2'),
            groups: all('.peck-client-group', (group) => ({
              heading: text(group.querySelector('h3')),
              lines: [...group.querySelectorAll('li a')].map((a) => `${a.getAttribute('href')} ${text(a)}`),
              more: text(group.querySelector('.peck-report-more')),
              expanded: group.querySelector('.peck-report-more')?.getAttribute('aria-expanded') ?? null,
            })),
            shipped: shipped ? [...shipped.querySelectorAll('li a')].map((a) => `${a.getAttribute('href')} ${a.getAttribute('target')} ${text(a)}`) : [],
            shippedNote: shipped ? text(shipped.querySelector('.peck-client-line')) : null,
            panel: text(document.querySelector('.peck-client-panel')),
            panelLabel: document.querySelector('.peck-client-panel')?.getAttribute('aria-labelledby') ?? null,
            tick: document.querySelector('.peck-client-hours input') ? document.querySelector('.peck-client-hours input').checked : null,
            reportTiles: document.querySelectorAll('.peck-report-tile, .peck-report-table').length,
          };
        }
        """;

    /// <summary>Runs in the page: where the panel and the version stand, the targets' size and whether the page scrolls sideways.</summary>
    private const string MeasureClientScript = """
        () => {
          const box = (selector) => {
            const r = document.querySelector(selector).getBoundingClientRect();
            return { x: Math.round(r.x), y: Math.round(r.y), width: Math.round(r.width), bottom: Math.round(r.bottom) };
          };
          const heights = (selector) => [...document.querySelectorAll(selector)].map((el) => Math.round(el.getBoundingClientRect().height));
          const first = document.querySelector('.peck-client-layout').firstElementChild;
          return {
            scroll: document.documentElement.scrollWidth,
            view: window.innerWidth,
            panel: box('.peck-client-panel'),
            report: box('.peck-client-report'),
            panelFirstInPage: first.classList.contains('peck-client-panel'),
            switchHeights: heights('.peck-report-switch .peck-report-choice'),
            tickHeights: heights('.peck-client-hours'),
            moreHeights: heights('.peck-client-group .peck-report-more'),
            rowHeights: heights('.peck-client-group .peck-report-row'),
          };
        }
        """;

    /// <summary>Runs in the page: the "In and out" card's chart as it is drawn - its name, sentence, pairs, figures, colours and room.</summary>
    private const string ReadChartScript = """
        () => {
          const text = (el) => (el ? el.textContent.replace(/\s+/g, ' ').trim() : null);
          const frame = document.querySelector('.peck-chart-frame');
          const described = frame?.getAttribute('aria-describedby');
          const scroller = document.querySelector('.peck-chart-scroll');
          const pairs = [...document.querySelectorAll('.peck-chart-pair')];
          const paint = (selector, property) => {
            const el = document.querySelector(selector);
            return el ? getComputedStyle(el)[property] : null;
          };
          const rect = (selector) => {
            const r = document.querySelector(selector)?.getBoundingClientRect();
            return r ? { x: r.x, width: r.width } : null;
          };
          return {
            heading: text(document.querySelector('.peck-report-days .peck-report-heading')),
            pressed: [...document.querySelectorAll('.peck-report-view .peck-report-choice')].map((b) => `${text(b)}:${b.getAttribute('aria-pressed')}`),
            switchGroup: document.querySelector('.peck-report-view')?.getAttribute('aria-label') ?? null,
            switchHeights: [...document.querySelectorAll('.peck-report-view .peck-report-choice')].map((b) => b.getBoundingClientRect().height),
            table: document.querySelector('.peck-report-table') !== null,
            svg: document.querySelector('.peck-chart-plot') !== null,
            name: frame?.getAttribute('aria-label') ?? null,
            sentence: described ? text(document.getElementById(described)) : null,
            labels: pairs.map((pair) => pair.getAttribute('aria-label')),
            names: pairs.map((pair) => text(pair.querySelector('.peck-chart-label'))),
            numbers: pairs.map((pair) => [...pair.querySelectorAll('.peck-chart-number')].map(text)),
            tabStops: pairs.filter((pair) => pair.getAttribute('tabindex') === '0').length,
            focused: document.activeElement?.getAttribute?.('aria-label') ?? null,
            ticks: [...document.querySelectorAll('.peck-chart-tick')].map(text),
            legend: [...document.querySelectorAll('.peck-chart-legend li')].map(text),
            cameIn: paint('.peck-chart-bar--came-in', 'fill'),
            wentOut: paint('.peck-chart-bar--went-out', 'fill'),
            keyCameIn: paint('.peck-chart-key--came-in', 'backgroundColor'),
            keyWentOut: paint('.peck-chart-key--went-out', 'backgroundColor'),
            firstPair: { in: rect('.peck-chart-pair .peck-chart-bar--came-in'), out: rect('.peck-chart-pair .peck-chart-bar--went-out') },
            scroller: scroller ? { client: scroller.clientWidth, scroll: scroller.scrollWidth } : null,
            card: document.querySelector('.peck-report-days')?.getBoundingClientRect().width ?? null,
            page: { scroll: document.documentElement.scrollWidth, view: window.innerWidth },
            note: text(document.querySelector('.peck-report-days > .peck-report-note')),
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task AMember_ReadsTheWeeksReport_AtPhoneAndDeskWidths_InLightAndDark() =>
        RunAsync("PeckReport", async (harness, deadline, ticket, keys) =>
        {
            var page = harness.Page!;
            await harness.SetViewportAsync(deadline, 390, 844);

            // 1. The list's masthead has the link, and the report opens on this week with the days written into its address.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, ".peck-list-report");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-0-list-link")}");
            await harness.ClickAsync(deadline, ".peck-list-report");

            var week = await WaitForReportAsync(harness, deadline, "waiting for the report", read => read.GetProperty("tiles").GetArrayLength() > 0);
            output.WriteLine($"week: {week}");

            var now = DateTime.Now.Date;
            var monday = now.AddDays(-(((int)now.DayOfWeek + 6) % 7));
            Assert.EndsWith($"/peck/lists/{ListKey}/report?week={monday:yyyy-MM-dd}", page.Url);
            Assert.StartsWith($"Week of {monday.Day} ", week.GetProperty("headline").GetString());
            Assert.Equal("Garden · Report", week.GetProperty("label").GetString());
            Assert.Equal(["This week"], Strings(week, "pressed"));

            // 2. The tiles. Eleven stretches: ten of one minute for the list's own person, ten minutes for Sam.
            var tiles = Strings(week, "tiles");
            Assert.Equal("Came in | 12 | 12 more than last week", tiles[0]);
            Assert.Equal("Went out | 3 | 2 done · 1 dropped", tiles[1]);
            Assert.Equal("Open now | 9 | +9 over the period", tiles[2]);
            Assert.Equal("Median to done | under a minute | from asked to done", tiles[3]);
            Assert.Equal("Time | 20 min | You 10 min Sam 10 min", tiles[4]);
            Assert.Equal("Asked again | 1 | asked for more than once", tiles[5]);

            // 3a. The card opens on the chart: named, summed up in a sentence, the switch pressed on Chart, no table.
            var today = DateTime.Now;
            var dayName = today.ToString("ddd d MMM", CultureInfo.InvariantCulture);
            var chart = await ReadChartAsync(harness, deadline, "waiting for the chart", read => read.GetProperty("svg").GetBoolean());
            Assert.Equal("In and out, by day", chart.GetProperty("heading").GetString());
            Assert.Equal("In and out, by day", chart.GetProperty("name").GetString());
            Assert.Equal($"12 came in and 3 went out over 7 days. The busiest day was {dayName}, with 12 in and 3 out.", chart.GetProperty("sentence").GetString());
            Assert.Equal("View", chart.GetProperty("switchGroup").GetString());
            Assert.Equal(["Chart:true", "Table:false"], Strings(chart, "pressed"));
            Assert.All(chart.GetProperty("switchHeights").EnumerateArray(), height => Assert.True(height.GetDouble() >= 44, $"a switch is under 44px: {chart}"));
            Assert.False(chart.GetProperty("table").GetBoolean());
            Assert.Equal(7, Strings(chart, "labels").Length);
            Assert.Contains($"{dayName}: 12 came in, 3 went out", Strings(chart, "labels"));
            Assert.Contains(today.ToString("ddd d", CultureInfo.InvariantCulture), Strings(chart, "names"));
            Assert.Equal(["0", "5", "10", "15"], Strings(chart, "ticks"));
            Assert.Equal(["Came in", "Went out"], Strings(chart, "legend"));
            Assert.Equal(1, chart.GetProperty("tabStops").GetInt32());
            Assert.True(chart.GetProperty("firstPair").GetProperty("in").GetProperty("x").GetDouble() < chart.GetProperty("firstPair").GetProperty("out").GetProperty("x").GetDouble(), $"came in is not the left bar: {chart}");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-1a-chart")}");

            // A bar's number: pointing at, or touching, a pair shows both of its figures.
            await deadline.BoundAsync("pointing at today's pair", () => page.GetByRole(AriaRole.Img, new() { Name = $"{dayName}: 12 came in, 3 went out" }).ClickAsync());
            var pointed = await ReadChartAsync(harness, deadline, "waiting for the pointed pair's numbers", read =>
                read.GetProperty("numbers").EnumerateArray().Any(pair => pair.GetArrayLength() == 2 && pair[0].GetString() == "12" && pair[1].GetString() == "3"));
            output.WriteLine($"pointed: {pointed}");

            // By keyboard: one tab stop, the arrows move between pairs, and the pair reached says its numbers.
            await deadline.BoundAsync("focusing the first pair", () => page.Locator(".peck-chart-pair").First.FocusAsync());
            await harness.PressKeyAsync(deadline, "ArrowRight");
            var moved = await ReadChartAsync(harness, deadline, "waiting for the second pair", read => read.GetProperty("focused").GetString() == Strings(read, "labels")[1]);
            Assert.Equal(2, moved.GetProperty("numbers")[1].GetArrayLength());
            await harness.PressKeyAsync(deadline, "End");
            await ReadChartAsync(harness, deadline, "waiting for the last pair", read => read.GetProperty("focused").GetString() == Strings(read, "labels")[6]);
            await harness.PressKeyAsync(deadline, "Home");
            await ReadChartAsync(harness, deadline, "waiting for the first pair", read => read.GetProperty("focused").GetString() == Strings(read, "labels")[0]);

            // The switch by keyboard: Table, with the same numbers; kept over a reload; and back to Chart.
            ILocator ViewButton(string name) => page.GetByRole(AriaRole.Group, new() { Name = "View" }).GetByRole(AriaRole.Button, new() { Name = name });
            await deadline.BoundAsync("focusing Table", () => ViewButton("Table").FocusAsync());
            await harness.PressKeyAsync(deadline, "Enter");
            var table = await ReadChartAsync(harness, deadline, "waiting for the table", read => read.GetProperty("table").GetBoolean());
            Assert.Equal(["Chart:false", "Table:true"], Strings(table, "pressed"));
            Assert.False(table.GetProperty("svg").GetBoolean());

            // 3. The table: a row a day of the week, and the totals.
            week = await WaitForReportAsync(harness, deadline, "waiting for the table's rows", read => read.GetProperty("today").GetArrayLength() > 0);
            Assert.Equal(7, Strings(week, "today").Length);
            Assert.Contains("12 2 1", Strings(week, "today"));
            Assert.Equal("Total 12 2 1", week.GetProperty("totals").GetString());

            // 4. Who asked, the reader as You; where it came from, all five.
            Assert.Equal(["Nobody named | 8 in · 0 out", "Theo | 2 in · 2 out", "You | 1 in · 1 out", "Priya | 1 in · 0 out"], Strings(week, "askers"));
            Assert.Equal(["Meetings | 2", "Slack | 1", "Email | 1", "Elsewhere | 0", "Not said | 8"], Strings(week, "sources"));

            // 5. Engineering: sent, landed and shipped, the shipped one linked to the board in a new tab.
            var figures = Strings(week, "figures");
            Assert.Equal("1 ticket sent", figures[0]);
            Assert.Equal("1 of those landed", figures[1]);
            Assert.Equal("0 shelved", figures[2]);
            Assert.Equal("1 shipped", figures[4]);
            Assert.Equal([$"/issues/{ticket} _blank {ticket}{Shipped}"], Strings(week, "shipped"));

            // 6. The five oldest open, and ten of the eleven todos with time.
            Assert.Equal(5, Strings(week, "oldest").Length);
            Assert.StartsWith("Price the paint", Strings(week, "oldest")[0]);
            Assert.Contains("Priya · ", Strings(week, "oldest")[0]);
            Assert.EndsWith(" · asked 3×", Strings(week, "oldest")[0]);
            Assert.All(Strings(week, "oldest").Skip(1), row => Assert.DoesNotContain("asked", row));
            Assert.Equal(10, Strings(week, "times").Length);
            Assert.Equal("Show 1 more", week.GetProperty("more").GetString());
            await harness.ClickAsync(deadline, ".peck-report-more");
            var everyTime = await WaitForReportAsync(harness, deadline, "waiting for the rest of the time", read => read.GetProperty("times").GetArrayLength() == 11);
            Assert.Equal("Show fewer", everyTime.GetProperty("more").GetString());

            // 6a. The choice is kept on the device: a reload opens on the table, and Chart brings the chart back, by keyboard.
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            var kept = await ReadChartAsync(harness, deadline, "waiting for the table after the reload", read => read.GetProperty("table").GetBoolean());
            Assert.Equal(["Chart:false", "Table:true"], Strings(kept, "pressed"));
            await deadline.BoundAsync("focusing Chart", () => ViewButton("Chart").FocusAsync());
            await harness.PressKeyAsync(deadline, "Space");
            var back = await ReadChartAsync(harness, deadline, "waiting for the chart again", read => read.GetProperty("svg").GetBoolean());
            Assert.Equal(["Chart:true", "Table:false"], Strings(back, "pressed"));

            // 7. At 390px: one column, tiles two to a row, nothing sideways, targets a thumb tall, ink on the masthead. Light and dark.
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                var name = scheme.ToString().ToLowerInvariant();
                await deadline.BoundAsync($"emulating {name}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));

                await harness.SetViewportAsync(deadline, 390, 844);
                var phone = await MeasureAsync(harness, deadline, $"390 {name}");
                await CheckChartAsync(harness, deadline, $"390 {name}", name, shows: false);
                Assert.Equal(2, phone.GetProperty("tilesInFirstRow").GetInt32());
                var cards = new[] { "days", "askers", "sources", "engineering", "oldest", "times" };
                Assert.Single(cards.Select(card => phone.GetProperty(card).GetProperty("x").GetInt32()).Distinct());
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-report-1-phone-{name}")}");

                // 1024px is where the desk layout begins.
                await harness.SetViewportAsync(deadline, 1024, 800);
                Assert.Equal(6, (await MeasureAsync(harness, deadline, $"1024 {name}")).GetProperty("tilesInFirstRow").GetInt32());
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-report-2-narrow-desk-{name}")}");

                await harness.SetViewportAsync(deadline, 1280, 900);
                var desk = await MeasureAsync(harness, deadline, $"1280 {name}");
                await CheckChartAsync(harness, deadline, $"1280 {name}", name, shows: true);
                Assert.Equal(6, desk.GetProperty("tilesInFirstRow").GetInt32());
                JsonElement Card(string card) => desk.GetProperty(card);
                int At(string card, string side) => Card(card).GetProperty(side).GetInt32();
                Assert.True(At("days", "width") > At("askers", "width"), $"the table is not the wide one: {desk}");
                Assert.Equal(At("days", "y"), At("askers", "y"));
                Assert.True(At("askers", "x") > At("days", "x"), $"who asked is not beside the table: {desk}");
                Assert.Equal(At("askers", "x"), At("sources", "x"));
                Assert.Equal(At("engineering", "y"), At("oldest", "y"));
                Assert.True(At("engineering", "y") >= At("days", "bottom"), $"engineering is not beneath: {desk}");
                Assert.True(At("times", "y") >= At("oldest", "bottom"), $"time by todo is not last: {desk}");
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-report-2-desk-{name}")}");
            }

            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, 390, 844);

            // 8. An oldest todo opens its page, and Back comes to the same report.
            var address = page.Url;
            await harness.ClickAsync(deadline, ".peck-report-oldest a");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-title");
            Assert.EndsWith($"/peck/lists/{ListKey}/todos/{keys[3]}", page.Url);
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, ".peck-report-tile");
            Assert.Equal(address, page.Url);

            // And the report's own Back comes to the list.
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, Today);
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task ThePeriod_IsChosenAndKeptInTheAddress_AndAReportNeedsSignal() =>
        RunAsync("PeckReportPeriod", async (harness, deadline, _, _) =>
        {
            var page = harness.Page!;
            await harness.SetViewportAsync(deadline, 390, 844);
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report");
            await WaitForReportAsync(harness, deadline, "waiting for the report", read => read.GetProperty("tiles").GetArrayLength() > 0);

            ILocator Choice(string name) => page.GetByRole(AriaRole.Group, new() { Name = "Period" }).GetByRole(AriaRole.Button, new() { Name = name });

            // 1. Last week from the keyboard: nothing in it, and it says so with zeros.
            await deadline.BoundAsync("focusing Last week", () => Choice("Last week").FocusAsync());
            await harness.PressKeyAsync(deadline, "Enter");
            var last = await WaitForReportAsync(harness, deadline, "waiting for last week", read => read.GetProperty("empty").ValueKind == JsonValueKind.String);
            output.WriteLine($"last week: {last}");
            Assert.Equal(["Last week"], Strings(last, "pressed"));
            Assert.Equal("Came in | 0 | Same as the week before", Strings(last, "tiles")[0]);
            Assert.StartsWith("Went out | 0 |", Strings(last, "tiles")[1]);
            Assert.Equal("Median to done | — | Nothing done", Strings(last, "tiles")[3]);
            Assert.Equal("Time | 0", Strings(last, "tiles")[4]);
            Assert.Equal("Asked again | 0 | asked for more than once", Strings(last, "tiles")[5]);
            // The card says so, with no axis and no picture.
            var emptyChart = await ReadChartAsync(harness, deadline, "waiting for the empty card", read => read.GetProperty("note").ValueKind == JsonValueKind.String);
            Assert.Equal("Nothing came in or went out in this period.", emptyChart.GetProperty("note").GetString());
            Assert.False(emptyChart.GetProperty("svg").GetBoolean());
            Assert.Empty(Strings(emptyChart, "ticks"));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-3-empty-week")}");

            // 2. Picked dates: a last day before the first and too long a stretch are refused in a sentence.
            await deadline.BoundAsync("opening Pick dates", () => Choice("Pick dates").ClickAsync());
            async Task Show(string first, string to)
            {
                await deadline.BoundAsync("filling the first day", () => page.GetByLabel("First day").FillAsync(first));
                await deadline.BoundAsync("filling the last day", () => page.GetByLabel("Last day").FillAsync(to));
                await harness.ClickAsync(deadline, ".peck-report-show");
            }

            var before = page.Url;
            await Show("2025-11-14", "2025-11-03");
            var refused = await WaitForReportAsync(harness, deadline, "waiting for the refusal", read => read.GetProperty("refusal").ValueKind == JsonValueKind.String);
            Assert.Equal("The last day is before the first.", refused.GetProperty("refusal").GetString());
            await Show("2024-01-01", "2025-11-03");
            await WaitForReportAsync(harness, deadline, "waiting for the second refusal", read => read.GetProperty("refusal").GetString() == "A report covers at most 366 days.");
            Assert.Equal(before, page.Url);
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-4-refusal")}");

            // 3. A good pair: the headline says the year, the address keeps the days, and a reload shows the same.
            await Show("2025-11-03", "2025-11-14");
            var picked = await WaitForReportAsync(harness, deadline, "waiting for the picked dates", read =>
                read.GetProperty("headline").GetString() == "3 to 14 Nov 2025" && read.GetProperty("tiles").GetArrayLength() > 0);
            Assert.EndsWith("/report?from=2025-11-03&to=2025-11-14", page.Url);
            Assert.Equal(["Pick dates"], Strings(picked, "pressed"));
            Assert.Equal("Came in | 0", Strings(picked, "tiles")[0]);
            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            await WaitForReportAsync(harness, deadline, "waiting after the reload", read =>
                read.GetProperty("headline").GetString() == "3 to 14 Nov 2025" && read.GetProperty("tiles").GetArrayLength() > 0);

            // 4. No signal: the report on screen stays; another period says it needs signal and keeps the control.
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            await harness.WaitForVisibleAsync(deadline, ".peck-strip");
            var kept = await ReadAsync(harness, deadline);
            Assert.NotEqual(0, kept.GetProperty("tiles").GetArrayLength());

            await deadline.BoundAsync("choosing This week offline", () => Choice("This week").ClickAsync());
            var offline = await WaitForReportAsync(harness, deadline, "waiting for the no-signal line", read =>
                read.GetProperty("waiting").GetString()?.StartsWith("A report needs signal.") == true);
            Assert.Equal(["This week"], Strings(offline, "pressed"));
            Assert.Equal(0, offline.GetProperty("tiles").GetArrayLength());
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-5-no-signal")}");

            // The signal returns and the report is read, with nothing pressed.
            await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            await WaitForReportAsync(harness, deadline, "waiting for the report to be read again", read =>
                read.GetProperty("tiles").GetArrayLength() > 0 && Strings(read, "tiles")[0].StartsWith("Came in | 12"));

            // 5. A month is named alone.
            await deadline.BoundAsync("choosing This month", () => Choice("This month").ClickAsync());
            var month = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(DateTime.Now.Month);
            await WaitForReportAsync(harness, deadline, "waiting for the month", read => read.GetProperty("headline").GetString() == month);
            Assert.EndsWith($"/report?month={DateTime.Now:yyyy-MM}", page.Url);

            // 6. Opened straight at its address, Back goes to the list.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report?month=2025-11");
            await harness.WaitForVisibleAsync(deadline, ".peck-report-tile");
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await harness.WaitForVisibleAsync(deadline, Today);

            // 7. A key that is no list says so and links to the lists.
            await harness.GoToAsync(deadline, "/peck/lists/NOPE/report");
            await harness.WaitForVisibleAsync(deadline, ".peck-list-notice");
            var notice = await deadline.BoundAsync("reading the notice", () => page.Locator(".peck-page").InnerTextAsync());
            Assert.Contains("NOPE isn’t a list", Regex.Replace(notice, @"\s+", " "));
            Assert.Equal("/peck/", await deadline.BoundAsync("reading the link", () => page.GetByRole(AriaRole.Link, new() { Name = "Your lists" }).GetAttributeAsync("href")));
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-6-no-list")}");
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheChart_DrawsAMonthByDayScrollingInsideItsCard_AndALongerStretchByWeek() =>
        RunAsync("PeckReportLong", async (harness, deadline, _, _) =>
        {
            var page = harness.Page!;
            await harness.SetViewportAsync(deadline, 390, 844);

            var today = DateTime.Now.Date;
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string Short(DateTime day) => day.ToString("d MMM", CultureInfo.InvariantCulture);
            // A week's name says its year where that is not this one; the label under its bars does not.
            string Week(DateTime day) => $"Week of {day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture)}";

            // 1. Thirty-one days, ending today: a pair a day, past what 390px holds, so the chart scrolls inside its own card and the page does not.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report?from={Day(today.AddDays(-30))}&to={Day(today)}");
            var month = await ReadChartAsync(harness, deadline, "waiting for the month's chart", read => read.GetProperty("svg").GetBoolean());
            output.WriteLine($"month: {month}");
            Assert.Equal("In and out, by day", month.GetProperty("heading").GetString());
            Assert.Equal(31, Strings(month, "labels").Length);
            Assert.StartsWith("12 came in and 3 went out over 31 days.", month.GetProperty("sentence").GetString());
            var room = month.GetProperty("scroller");
            Assert.True(room.GetProperty("scroll").GetInt32() > room.GetProperty("client").GetInt32(), $"31 days do not scroll inside the card at 390px: {month}");
            Assert.True(room.GetProperty("client").GetInt32() <= month.GetProperty("card").GetDouble(), $"the scroller is wider than its card: {month}");
            Assert.True(month.GetProperty("page").GetProperty("scroll").GetInt32() <= month.GetProperty("page").GetProperty("view").GetInt32(), $"the page scrolls sideways: {month}");
            await harness.EvaluateAsync<object?>(deadline, "scrolling the chart into view", "() => { document.querySelector('.peck-chart')?.scrollIntoView({ block: 'center' }); return null; }");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-7-month-by-day")}");

            // 2. Forty-two days (six weeks, Monday to Sunday): drawn by week, each named by its Monday, the heading and sentence saying week.
            var first = monday.AddDays(-35);
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report?from={Day(first)}&to={Day(monday.AddDays(6))}");
            var weeks = await ReadChartAsync(harness, deadline, "waiting for the weekly chart", read => read.GetProperty("heading").GetString() == "In and out, by week");
            output.WriteLine($"weeks: {weeks}");
            Assert.Equal("In and out, by week", weeks.GetProperty("name").GetString());
            Assert.Equal(Enumerable.Range(0, 6).Select(week => Short(first.AddDays(7 * week))), Strings(weeks, "names"));
            Assert.Equal($"12 came in and 3 went out over 6 weeks. The busiest week was {Week(monday)}, with 12 in and 3 out.", weeks.GetProperty("sentence").GetString());
            Assert.True(weeks.GetProperty("page").GetProperty("scroll").GetInt32() <= weeks.GetProperty("page").GetProperty("view").GetInt32(), $"the page scrolls sideways: {weeks}");
            await harness.EvaluateAsync<object?>(deadline, "scrolling the chart into view", "() => { document.querySelector('.peck-chart')?.scrollIntoView({ block: 'center' }); return null; }");
            output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, "peck-report-8-weeks")}");

            // The table holds the same rows, named the same, headed Week.
            await deadline.BoundAsync("choosing Table", () => page.GetByRole(AriaRole.Group, new() { Name = "View" }).GetByRole(AriaRole.Button, new() { Name = "Table" }).ClickAsync());
            var rows = await deadline.BoundAsync("reading the weekly table", async () =>
            {
                await page.Locator(".peck-report-table").WaitForAsync();
                return await page.Locator(".peck-report-table tbody th").AllInnerTextsAsync();
            });
            Assert.Equal(Enumerable.Range(0, 6).Select(week => Week(first.AddDays(7 * week))), rows);
            Assert.Equal("Week", await deadline.BoundAsync("reading the header", () => page.Locator(".peck-report-table thead th").First.InnerTextAsync()));
        });

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheClientsVersion_IsReadAndKept_AtPhoneAndDeskWidths_InLightAndDark() =>
        RunAsync("PeckClientReport", async (harness, deadline, ticket, keys) =>
        {
            var page = harness.Page!;
            await harness.SetViewportAsync(deadline, 1280, 900);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "adding the client's todos", SeedClientScript, new object[] { ListKey, SecretTitle });
            // Five minutes on the todo left out: the hours must not count them.
            await deadline.BoundAsync("writing the left-out time", () => KeepTimeAsync(harness.Services, [(seeded.GetProperty("hidden").GetString()!, Guid.Parse(seeded.GetProperty("me").GetString()!), 300L)]));

            // 1. The person's own report has the switch; "For Garden" opens the client's version and the address keeps it.
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report");
            await harness.WaitForVisibleAsync(deadline, ".peck-report-tile");
            var written = page.GetByRole(AriaRole.Group, new() { Name = "Written for" });
            var names = await deadline.BoundAsync("reading the switch", () => written.GetByRole(AriaRole.Button).AllInnerTextsAsync());
            Assert.Equal(["For you", "For Garden"], names.ToArray());
            await deadline.BoundAsync("choosing For Garden", () => written.GetByRole(AriaRole.Button, new() { Name = "For Garden" }).ClickAsync());
            var client = await WaitForClientAsync(harness, deadline, "waiting for the client's version", read => read.GetProperty("sentences").GetArrayLength() > 0);
            output.WriteLine($"client: {client}");
            Assert.Matches(@"/peck/lists/PECK/report\?week=\d{4}-\d{2}-\d{2}&for=client$", page.Url);
            Assert.Equal(["For Garden"], Strings(client, "pressed"));
            Assert.Equal(0, client.GetProperty("reportTiles").GetInt32());

            // 2. The sentences: six things done (the left-out one is none of them), sixteen new asks, one ticket sent and shipped. No hours yet.
            Assert.Equal(
                ["This week, 6 things were done.", "16 new asks were taken in, 1 went to engineering and 1 of those has shipped."],
                Strings(client, "sentences"));

            // 3. Delivered, by who asked: Theo's five first, what the reader asked under "Also done". Three lines of the five.
            Assert.Equal(["Delivered", "Shipped by engineering"], Strings(client, "headings"));
            var groups = client.GetProperty("groups").EnumerateArray().ToArray();
            Assert.Equal(["For Theo · 5", "Also done"], groups.Select(group => group.GetProperty("heading").GetString()).ToArray());
            var theo = groups[0].GetProperty("lines").EnumerateArray().Select(line => line.GetString()!).ToArray();
            Assert.Equal(3, theo.Length);
            Assert.StartsWith($"/peck/lists/{ListKey}/todos/{keys[1]} Mend the fence", theo[0]);
            Assert.Equal("Show 2 more", groups[0].GetProperty("more").GetString());
            Assert.Equal("false", groups[0].GetProperty("expanded").GetString());
            Assert.Null(groups[1].GetProperty("more").GetString());
            Assert.Equal([$"/peck/lists/{ListKey}/todos/{keys[0]} Order seed"], groups[1].GetProperty("lines").EnumerateArray().Select(line => line.GetString()!).ToArray());

            // 4. Shipped by engineering: the ticket, linked to the board in a new tab.
            Assert.Equal([$"/issues/{ticket} _blank {ticket}{Shipped}"], Strings(client, "shipped"));

            // 5. The panel: what the person sends, the left-out count, and the tick off, with the hours beside it.
            var panel = client.GetProperty("panel").GetString()!;
            Assert.Contains("Send it", panel);
            Assert.Contains("This is what you send. Clients never see Peck.", panel);
            Assert.Contains("1 todo was left out.", panel);
            Assert.DoesNotContain("between them", panel);
            Assert.Contains("Include hours 20 min", panel);
            Assert.False(client.GetProperty("tick").GetBoolean());

            // 6. The left-out todo is nowhere on the page, in its words or its key.
            await AssertNothingLeftOutAsync(harness, deadline, SecretTitle, seeded.GetProperty("hidden").GetString()!);

            // 7. A group's control shows the rest, from the keyboard's own button.
            await harness.ClickAsync(deadline, ".peck-client-group .peck-report-more");
            var opened = await WaitForClientAsync(harness, deadline, "waiting for the rest of Theo's todos", read =>
                read.GetProperty("groups")[0].GetProperty("lines").GetArrayLength() == 5);
            Assert.Equal("true", opened.GetProperty("groups")[0].GetProperty("expanded").GetString());
            Assert.Equal("Show fewer", opened.GetProperty("groups")[0].GetProperty("more").GetString());

            // 8. Ticking "Include hours" adds the time to the sentences, and the left-out time to the panel. A reload finds it kept.
            await deadline.BoundAsync("ticking Include hours", () => page.GetByLabel("Include hours").CheckAsync());
            var ticked = await WaitForClientAsync(harness, deadline, "waiting for the hours", read => read.GetProperty("sentences").GetArrayLength() == 2 && Strings(read, "sentences")[1].Contains("went into the work"));
            Assert.Equal("16 new asks were taken in, 1 went to engineering, 1 of those has shipped and 20 min went into the work.", Strings(ticked, "sentences")[1]);
            Assert.Contains("1 todo was left out, with 5 min between them.", ticked.GetProperty("panel").GetString());
            await AssertNothingLeftOutAsync(harness, deadline, SecretTitle, seeded.GetProperty("hidden").GetString()!);

            await deadline.BoundAsync("reloading", () => page.ReloadAsync());
            var kept = await WaitForClientAsync(harness, deadline, "waiting for the client's version after the reload", read => read.GetProperty("sentences").GetArrayLength() > 0);
            Assert.True(kept.GetProperty("tick").GetBoolean());
            Assert.Contains("20 min went into the work", Strings(kept, "sentences")[1]);
            Assert.Matches(@"&for=client$", page.Url);

            // 9. The layout, at both widths, in light and in dark.
            foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                var name = scheme.ToString().ToLowerInvariant();
                await deadline.BoundAsync($"emulating {name}", () => page.EmulateMediaAsync(new() { ColorScheme = scheme }));

                await harness.SetViewportAsync(deadline, 1280, 900);
                var desk = await MeasureClientAsync(harness, deadline, $"1280 {name}");
                Assert.True(desk.GetProperty("panel").GetProperty("x").GetInt32() > desk.GetProperty("report").GetProperty("x").GetInt32(), $"the panel is not beside the report: {desk}");
                Assert.True(Math.Abs(desk.GetProperty("panel").GetProperty("y").GetInt32() - desk.GetProperty("report").GetProperty("y").GetInt32()) <= 4, $"the panel and the report do not start together: {desk}");
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-client-1-desk-{name}")}");

                await harness.SetViewportAsync(deadline, 390, 844);
                var phone = await MeasureClientAsync(harness, deadline, $"390 {name}");
                Assert.True(phone.GetProperty("panel").GetProperty("bottom").GetInt32() <= phone.GetProperty("report").GetProperty("y").GetInt32() + 1, $"the panel is not above the report: {phone}");
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-client-2-phone-{name}")}");
            }

            await deadline.BoundAsync("emulating light", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light }));
            await harness.SetViewportAsync(deadline, 390, 844);

            // 10. A todo opens its page, and Back comes to the same version. "For you" goes back to the person's report, keeping the days.
            var address = page.Url;
            await harness.ClickAsync(deadline, ".peck-client-group a");
            await harness.WaitForVisibleAsync(deadline, ".peck-todo-title");
            Assert.EndsWith($"/peck/lists/{ListKey}/todos/{keys[1]}", page.Url);
            await harness.ClickAsync(deadline, ".peck-todo-back");
            await WaitForClientAsync(harness, deadline, "waiting for the client's version after Back", read => read.GetProperty("sentences").GetArrayLength() > 0);
            Assert.Equal(address, page.Url);

            await deadline.BoundAsync("choosing For you", () => written.GetByRole(AriaRole.Button, new() { Name = "For you" }).ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-report-tile");
            Assert.DoesNotContain("for=client", page.Url);
        });

    /// <summary>Runs in the page: puts a known text on the clipboard, so a press that writes nothing is seen.</summary>
    private const string ClearClipboardScript = "() => navigator.clipboard.writeText('nothing yet')";

    /// <summary>Runs in the page: what the clipboard holds now.</summary>
    private const string ReadClipboardScript = "() => navigator.clipboard.readText()";

    /// <summary>Runs in the page: the box shown where the clipboard was refused, and whether its text is selected and has the focus.</summary>
    private const string ReadBoxScript = """
        () => {
          const box = document.querySelector('.peck-copy-box');
          if (!box) return null;
          return {
            value: box.value,
            label: box.getAttribute('aria-label'),
            readOnly: box.readOnly,
            selected: box.selectionStart === 0 && box.selectionEnd === box.value.length && box.value.length > 0,
            focused: document.activeElement === box,
            note: box.nextElementSibling?.textContent ?? null,
          };
        }
        """;

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task CopyAsText_PutsTheClientsVersionOnTheClipboard_AtBothWidths_WithHoursOnlyWhileTicked_WithoutSignal_AndShowsABoxWhereRefused() =>
        RunAsync("PeckCopyAsText", async (harness, deadline, ticket, _) =>
        {
            var page = harness.Page!;
            await harness.SetViewportAsync(deadline, 1280, 900);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "adding the client's todos", SeedClientScript, new object[] { ListKey, SecretTitle });
            var hidden = seeded.GetProperty("hidden").GetString()!;
            await deadline.BoundAsync("writing the left-out time", () => KeepTimeAsync(harness.Services, [(hidden, Guid.Parse(seeded.GetProperty("me").GetString()!), 300L)]));

            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}/report?for=client");
            await WaitForClientAsync(harness, deadline, "waiting for the client's version", read => read.GetProperty("sentences").GetArrayLength() > 0);
            var title = await deadline.BoundAsync("reading the period", () => page.Locator("h1").InnerTextAsync());

            string Expected(bool hours) => string.Join('\n',
                $"Garden · {title}",
                "This week, 6 things were done.",
                hours
                    ? "16 new asks were taken in, 1 went to engineering, 1 of those has shipped and 20 min went into the work."
                    : "16 new asks were taken in, 1 went to engineering and 1 of those has shipped.",
                "",
                "Delivered",
                "For Theo · 5",
                "- Mend the fence",
                "- Mow the verge",
                "- Clear the gutters",
                "- Paint the bench",
                "- Prune the hedge",
                "",
                "Also done",
                "- Order seed",
                "",
                "Shipped by engineering",
                $"- {ticket} {Shipped}");

            var button = page.GetByRole(AriaRole.Button, new() { Name = "Copy as text" });
            var status = page.Locator(".peck-copy-status");

            async Task<string> PressAsync(string phase, Func<Task> press)
            {
                await deadline.BoundAsync($"clearing the clipboard before {phase}", () => page.EvaluateAsync<string>(ClearClipboardScript));
                await deadline.BoundAsync($"pressing {phase}", press);
                await harness.WaitForFunctionAsync(deadline, $"waiting for Copied after {phase}", "() => document.querySelector('.peck-copy-status')?.textContent === 'Copied'");
                // The system clipboard may hand line breaks back as CR LF (Windows does); the text itself is the one with LF.
                return (await deadline.BoundAsync($"reading the clipboard after {phase}", () => page.EvaluateAsync<string>(ReadClipboardScript))).ReplaceLineEndings("\n");
            }

            // 1. At both widths: the button is a thumb tall, one press puts the whole text on the clipboard, and the page says Copied, in a status region.
            foreach (var (width, height) in new[] { (1280, 900), (390, 844) })
            {
                await harness.SetViewportAsync(deadline, width, height);
                var box = await deadline.BoundAsync("measuring the button", () => button.BoundingBoxAsync());
                Assert.True(box!.Height >= 44, $"the button is {box.Height}px tall at {width}");
                Assert.Equal("status", await status.GetAttributeAsync("role"));

                var copied = await PressAsync($"at {width}", () => button.ClickAsync());
                Assert.Equal(Expected(hours: false), copied);
                Assert.Equal("Copied", await status.InnerTextAsync());
                output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, $"peck-copy-1-{width}")}");

                // "Copied" goes after a moment.
                await harness.WaitForFunctionAsync(deadline, "waiting for Copied to go", "() => document.querySelector('.peck-copy-status')?.textContent === ''");
            }

            // 2. By keyboard: Tab from the tick comes to the button, and Enter copies.
            await deadline.BoundAsync("focusing Include hours", () => page.GetByLabel("Include hours").FocusAsync());
            await deadline.BoundAsync("tabbing to the button", () => page.Keyboard.PressAsync("Tab"));
            Assert.True(await button.EvaluateAsync<bool>("el => el === document.activeElement"), "Tab did not come to the button");
            Assert.Equal(Expected(hours: false), await PressAsync("by Enter", () => page.Keyboard.PressAsync("Enter")));

            // 3. Hours are in the text only while ticked.
            await deadline.BoundAsync("ticking Include hours", () => page.GetByLabel("Include hours").CheckAsync());
            var withHours = await PressAsync("with the hours", () => button.ClickAsync());
            Assert.Equal(Expected(hours: true), withHours);
            Assert.DoesNotContain(SecretTitle, withHours);
            Assert.DoesNotContain(hidden, withHours);

            // 4. Without signal, from what is on the screen: no call is made.
            var calls = new List<string>();
            page.Request += (_, request) => { lock (calls) calls.Add(request.Url); };
            await deadline.BoundAsync("going offline", () => page.Context.SetOfflineAsync(true));
            try
            {
                Assert.Equal(Expected(hours: true), await PressAsync("offline", () => button.ClickAsync()));
                lock (calls) Assert.Empty(calls);
            }
            finally
            {
                await deadline.BoundAsync("coming back online", () => page.Context.SetOfflineAsync(false));
            }

            // 5. Where the browser refuses the clipboard: the text in a box, selected, and a sentence saying to copy it by hand.
            await deadline.BoundAsync("refusing the clipboard", () => page.EvaluateAsync("() => { navigator.clipboard.writeText = () => Promise.reject(new DOMException('refused', 'NotAllowedError')); }"));
            await deadline.BoundAsync("pressing the refused button", () => button.ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-copy-box");
            var refused = await harness.EvaluateAsync<JsonElement>(deadline, "reading the box", ReadBoxScript);
            output.WriteLine($"box: {refused}");
            Assert.Equal(Expected(hours: true), refused.GetProperty("value").GetString());
            Assert.Equal("The report as text", refused.GetProperty("label").GetString());
            Assert.True(refused.GetProperty("readOnly").GetBoolean());
            Assert.True(refused.GetProperty("selected").GetBoolean(), $"the text is not selected: {refused}");
            Assert.True(refused.GetProperty("focused").GetBoolean(), $"the box has not the focus: {refused}");
            Assert.Equal("Your browser would not copy it. Copy the text above by hand.", refused.GetProperty("note").GetString());
            Assert.Equal(string.Empty, await status.InnerTextAsync());
            Assert.DoesNotContain(SecretTitle, refused.GetProperty("value").GetString()!);
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-copy-2-refused")}");

            // 6. A changed tick never leaves a stale box behind.
            await deadline.BoundAsync("unticking Include hours", () => page.GetByLabel("Include hours").UncheckAsync());
            await harness.WaitForHiddenAsync(deadline, ".peck-copy-box");

            // 7. The refused box in dark, at the phone's width, with nothing sideways.
            await deadline.BoundAsync("emulating dark", () => page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark }));
            await harness.SetViewportAsync(deadline, 390, 844);
            await deadline.BoundAsync("pressing the refused button in dark", () => button.ClickAsync());
            await harness.WaitForVisibleAsync(deadline, ".peck-copy-box");
            var scroll = await harness.EvaluateAsync<JsonElement>(deadline, "measuring", "() => ({ scroll: document.documentElement.scrollWidth, view: document.documentElement.clientWidth })");
            Assert.True(scroll.GetProperty("scroll").GetInt32() <= scroll.GetProperty("view").GetInt32(), $"the page scrolls sideways: {scroll}");
            output.WriteLine($"shot: {await harness.FullPageScreenshotAsync(deadline, "peck-copy-3-refused-phone-dark")}");
        }, context => context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]));

    /// <summary>Whether the page holds the left-out todo's words or key anywhere, in what is drawn or in the markup.</summary>
    private static async Task AssertNothingLeftOutAsync(E2eHarness harness, Deadline deadline, string title, string key)
    {
        var content = await deadline.BoundAsync("reading the page", () => harness.Page!.ContentAsync());
        var drawn = await deadline.BoundAsync("reading what is drawn", () => harness.Page!.Locator("body").InnerTextAsync());
        Assert.DoesNotContain(title, content);
        Assert.DoesNotContain(title, drawn);
        Assert.DoesNotContain(key, content);
        Assert.DoesNotContain("Okafor", drawn);
    }

    private async Task<JsonElement> MeasureClientAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {when}", MeasureClientScript);
        output.WriteLine($"{when}: {measured}");

        Assert.True(measured.GetProperty("scroll").GetInt32() <= measured.GetProperty("view").GetInt32(), $"the page scrolls sideways at {when}: {measured}");
        Assert.True(measured.GetProperty("panelFirstInPage").GetBoolean(), $"the panel is not first in the page at {when}: {measured}");
        foreach (var target in new[] { "switchHeights", "tickHeights", "moreHeights", "rowHeights" })
        {
            var heights = measured.GetProperty(target).EnumerateArray().Select(height => height.GetInt32()).ToArray();
            Assert.NotEmpty(heights);
            Assert.True(heights.Min() >= 44, $"{target} is under 44px at {when}: {measured}");
        }

        return measured;
    }

    private Task<JsonElement> WaitForClientAsync(E2eHarness harness, Deadline deadline, string phase, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync(phase, async () =>
        {
            JsonElement last = default;
            for (var attempt = 0; attempt < 100; attempt++)
            {
                last = await harness.Page!.EvaluateAsync<JsonElement>(ReadClientScript);
                if (wanted(last)) return last.Clone();

                await Task.Delay(150);
            }

            output.WriteLine($"{phase}, last read: {last}");
            throw new Xunit.Sdk.XunitException($"{phase}: the client's version never said it. Last read: {last}");
        });

    /// <summary>Peck open on a walled host, signed in as Mary, with the list seeded, and time kept on eleven of its todos by two people.</summary>
    private async Task RunAsync(string name, Func<E2eHarness, Deadline, string, string[], Task> body, Func<IBrowserContext, Task>? beforeNavigate = null)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var harness = new E2eHarness(name);
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), harness.LogsSoFar);
        try
        {
            await harness.LaunchBrowserAsync(deadline, DeviceProfile.IPhone14ProChromium);
            Assert.True(
                File.Exists(E2eHarness.PeckBundleIndex()),
                $"{E2eHarness.PeckBundleIndex()} is missing: build Peck first (`make test-e2e`, or `npm run build -w apps/peck` in src/Hatch.Web).");

            await harness.CreateDatabasesAsync(deadline);
            var baseUrl = await harness.StartHostAsync(deadline, walled: true);

            var mary = await SignedOut.AddPersonAsync(harness, deadline, "Mary", PersonRole.Admin);
            await harness.OpenAsync(deadline, baseUrl, "/auth/", beforeNavigate);
            await SignedOut.SignInAsync(harness, deadline, mary, "the phone");
            await harness.GoToAsync(deadline, $"/peck/lists/{ListKey}");
            await harness.WaitForVisibleAsync(deadline, Today);

            var seeded = await harness.EvaluateAsync<JsonElement>(deadline, "building the list", SeedScript, new object[] { ListKey, Shipped });
            output.WriteLine($"seeded: {seeded}");
            Assert.Empty(seeded.GetProperty("statuses").EnumerateArray());
            var keys = seeded.GetProperty("keys").EnumerateArray().Select(key => key.GetString()!).ToArray();
            var me = Guid.Parse(seeded.GetProperty("me").GetString()!);

            var sam = await SignedOut.AddPersonAsync(harness, deadline, "Sam", PersonRole.User);
            await deadline.BoundAsync("writing the time", () => KeepTimeAsync(
                harness.Services,
                [.. keys.Skip(1).Take(10).Select(key => (key, me, 60L)), (keys[0], sam.Id, 600L)]));

            await harness.EvaluateAsync<object?>(deadline, "waiting for the worker", "() => navigator.serviceWorker.ready.then(() => null)");
            await deadline.BoundAsync("reloading with signal", () => harness.Page!.ReloadAsync());
            await harness.WaitForVisibleAsync(deadline, Today);

            await body(harness, deadline, seeded.GetProperty("ticket").GetString()!, keys);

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

    /// <summary>Writes stretches of counted time, as <see cref="PeckTodoTimeTests"/> does, each begun a quarter of an hour ago.</summary>
    private static async Task KeepTimeAsync(IServiceProvider services, (string Todo, Guid Person, long Seconds)[] stretches)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HatchContext>();

        foreach (var (key, person, seconds) in stretches)
        {
            Assert.True(IssueKey.TryParse(key, out var projectKey, out var number), key);
            var todo = await db.Issues.IgnoreQueryFilters().WithKey(projectKey, number).SingleAsync();
            db.TodoTimes.Add(new EfHatchTodoTime
            {
                IssueId = todo.Id,
                PersonId = person,
                StartedAt = DateTimeOffset.UtcNow.AddMinutes(-15),
                RanSeconds = seconds,
                CountedSeconds = seconds,
                ChangeId = Guid.NewGuid(),
                ReceivedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task<JsonElement> MeasureAsync(E2eHarness harness, Deadline deadline, string when)
    {
        var measured = await harness.EvaluateAsync<JsonElement>(deadline, $"measuring {when}", MeasureScript);
        output.WriteLine($"{when}: {measured}");

        Assert.True(measured.GetProperty("scroll").GetInt32() <= measured.GetProperty("view").GetInt32(), $"the page scrolls sideways at {when}: {measured}");
        Assert.True(measured.GetProperty("shortest").GetDouble() >= 44, $"a target is under 44px at {when}: {measured}");
        Assert.Equal("underline", measured.GetProperty("underline").GetString());
        // Ink: the near-black of light, the cream of dark. Never white.
        var ink = when.EndsWith("dark") ? "rgb(250, 247, 242)" : "rgb(20, 18, 15)";
        Assert.Equal([ink], Strings(measured, "inks"));
        return measured;
    }

    /// <summary>Reads the chart's card until <paramref name="wanted"/> accepts it, or the case's time is up.</summary>
    private Task<JsonElement> ReadChartAsync(E2eHarness harness, Deadline deadline, string phase, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync(phase, async () =>
        {
            JsonElement last = default;
            for (var attempt = 0; attempt < 100; attempt++)
            {
                last = await harness.Page!.EvaluateAsync<JsonElement>(ReadChartScript);
                if (wanted(last)) return last.Clone();

                await Task.Delay(150);
            }

            output.WriteLine($"{phase}, last read: {last}");
            throw new Xunit.Sdk.XunitException($"{phase}: the chart never said it. Last read: {last}");
        });

    /// <summary>
    /// The chart in one look at one width: the page does not scroll sideways, the bars are the fixed colours of that look and the
    /// legend's keys match them, and where <paramref name="shows"/> every bar has its number above it.
    /// </summary>
    private async Task CheckChartAsync(E2eHarness harness, Deadline deadline, string when, string scheme, bool shows)
    {
        // The plot is measured as the viewport changes, so wait for it to have taken the new width: seven days fit at both.
        var read = await ReadChartAsync(harness, deadline, $"reading the chart at {when}", read =>
            read.GetProperty("svg").GetBoolean() && read.GetProperty("scroller").GetProperty("scroll").GetInt32() <= read.GetProperty("scroller").GetProperty("client").GetInt32());
        output.WriteLine($"chart {when}: {read}");

        Assert.True(read.GetProperty("page").GetProperty("scroll").GetInt32() <= read.GetProperty("page").GetProperty("view").GetInt32(), $"the page scrolls sideways at {when}: {read}");
        var (cameIn, wentOut) = scheme == "dark" ? ("rgb(242, 100, 48)", "rgb(91, 143, 224)") : ("rgb(226, 83, 26)", "rgb(43, 95, 184)");
        Assert.Equal(cameIn, read.GetProperty("cameIn").GetString());
        Assert.Equal(wentOut, read.GetProperty("wentOut").GetString());
        Assert.Equal(cameIn, read.GetProperty("keyCameIn").GetString());
        Assert.Equal(wentOut, read.GetProperty("keyWentOut").GetString());

        // A week is seven pairs: they fit the card at 390px, so nothing scrolls inside it either.
        var room = read.GetProperty("scroller");
        Assert.True(room.GetProperty("scroll").GetInt32() <= room.GetProperty("client").GetInt32(), $"seven days do not fit at {when}: {read}");

        if (shows)
        {
            Assert.All(read.GetProperty("numbers").EnumerateArray(), pair => Assert.Equal(2, pair.GetArrayLength()));
        }

        await harness.EvaluateAsync<object?>(deadline, "scrolling the chart into view", "() => { document.querySelector('.peck-chart')?.scrollIntoView({ block: 'center' }); return null; }");
        output.WriteLine($"shot: {await harness.ScreenshotAsync(deadline, $"peck-report-1b-chart-{when.Replace(' ', '-')}")}");
    }

    private static string[] Strings(JsonElement read, string property) =>
        read.GetProperty(property).EnumerateArray().Select(item => item.GetString()!).ToArray();

    private static Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading the report", ReadReportScript);

    /// <summary>Reads what the report says until <paramref name="wanted"/> accepts it, or the case's time is up.</summary>
    private Task<JsonElement> WaitForReportAsync(E2eHarness harness, Deadline deadline, string phase, Func<JsonElement, bool> wanted) =>
        deadline.BoundAsync(phase, async () =>
        {
            JsonElement last = default;
            for (var attempt = 0; attempt < 100; attempt++)
            {
                last = await harness.Page!.EvaluateAsync<JsonElement>(ReadReportScript);
                if (wanted(last)) return last.Clone();

                await Task.Delay(150);
            }

            output.WriteLine($"{phase}, last read: {last}");
            throw new Xunit.Sdk.XunitException($"{phase}: the report never said it. Last read: {last}");
        });
}
