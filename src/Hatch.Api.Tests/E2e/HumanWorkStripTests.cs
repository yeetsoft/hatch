using System.Net.Http.Json;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4186: the Ready or Blocked strip on open human work. A blocked ticket that waits on two others, one of them
/// ready human work, draws a red "Blocked" strip with a row for each and a link down to Depends on; a ready ticket
/// draws a purple "Ready" strip; an agent, a done and a local ticket draw none. The strip sits directly above the
/// status bar. At a phone the pill is on its own line and each row is at least 44 pixels tall. On the board a
/// blocked human card's peek leads with the same strip, one size down; an agent card's has none. Both themes.
/// </summary>
public class HumanWorkStripTests(ITestOutputHelper output)
{
    private const int CaseBudgetSeconds = 120;

    /// <summary>A little past <see cref="CaseBudgetSeconds"/>, so it only fires if <see cref="Deadline"/> itself fails to bound something.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string Strip = ".hatch-humanstate";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record Seeded(string Blocked, string WaitedHuman, string WaitedAgent, string Ready, string Agent, string Done, string Local);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheStrip_SaysReadyAndBlocked_AtDesktop()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        await RunAsync(null, "HumanWorkStrip");
    }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public async Task TheStrip_SaysReadyAndBlocked_AtThePhoneProfile()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");
        Skip.If(FrozenMacOs14WebKit.Here, FrozenMacOs14WebKit.SkipReason);

        await RunAsync(DeviceProfile.IPhone14Pro, "HumanWorkStripPhone");
    }

    private async Task RunAsync(DeviceProfile? profile, string name)
    {
        var phone = profile is not null;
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
            var seeded = await deadline.BoundAsync("filing the issues", () => SeedAsync(baseUrl, harness.Services));

            await harness.OpenAsync(deadline, baseUrl, "/", reducedMotion: true);
            await harness.WaitForTopBarAsync(deadline);

            var pills = new Dictionary<string, string>();
            foreach (var theme in new[] { "light", "dark" })
            {
                // 1. Blocked: waits on two tickets, one of them ready human work.
                await OpenIssueAsync(harness, deadline, seeded.Blocked, theme);
                // The rows' cards come from a read of their own, a moment after the issue: the chip is the last of them.
                await harness.WaitForVisibleAsync(deadline, $"{Strip} .hatch-human-chip");
                var blocked = await ReadAsync(harness, deadline);
                output.WriteLine($"{theme} blocked: {blocked}");
                Assert.Equal("Human work: blocked", blocked.GetProperty("label").GetString());
                Assert.True(blocked.GetProperty("directlyBeforeStatusBar").GetBoolean(), "the strip is directly above the status bar");
                var text = blocked.GetProperty("text").GetString()!;
                Assert.Contains("Blocked", text);
                Assert.Contains("Waits on 2 tickets that are not done.", text);
                Assert.Equal(2, blocked.GetProperty("rows").GetInt32());
                Assert.Contains(seeded.WaitedHuman, text);
                Assert.Contains(seeded.WaitedAgent, text);
                Assert.Equal(1, blocked.GetProperty("chips").GetInt32());
                Assert.Equal("#depends-on", blocked.GetProperty("link").GetString());
                Assert.Equal("800", blocked.GetProperty("pillWeight").GetString());
                Assert.Equal("4px", blocked.GetProperty("edge").GetString());
                Assert.False(blocked.GetProperty("overflows").GetBoolean(), "the strip fits the page");
                var blockedPill = blocked.GetProperty("pillBackground").GetString()!;
                Assert.StartsWith("rgb", blockedPill);
                if (phone)
                {
                    Assert.True(blocked.GetProperty("pillOwnLine").GetBoolean(), "the pill is on its own line");
                    Assert.True(blocked.GetProperty("coarse").GetBoolean(), "the profile is a touch screen");
                    foreach (var height in blocked.GetProperty("rowHeights").EnumerateArray())
                        Assert.True(height.GetDouble() >= 44, $"a row is {height.GetDouble()} px tall, under 44");
                }

                await harness.ScreenshotAsync(deadline, $"{theme}-blocked");

                // The link reaches the Depends on section.
                await harness.ClickAsync(deadline, $"{Strip} .hatch-humanstate-link");
                Assert.EndsWith("#depends-on", harness.Page!.Url);
                await deadline.BoundAsync("reading the Depends on section", () => Assertions.Expect(harness.Page!.Locator("#depends-on")).ToHaveCountAsync(1));

                // 2. Ready.
                await OpenIssueAsync(harness, deadline, seeded.Ready, theme);
                var ready = await ReadAsync(harness, deadline);
                output.WriteLine($"{theme} ready: {ready}");
                Assert.Equal("Human work: ready", ready.GetProperty("label").GetString());
                Assert.True(ready.GetProperty("directlyBeforeStatusBar").GetBoolean(), "the strip is directly above the status bar");
                var readyText = ready.GetProperty("text").GetString()!;
                Assert.Contains("Ready", readyText);
                Assert.Contains("A person can do this now. No runner picks it up.", readyText);
                Assert.Contains("It waits on no other ticket.", readyText);
                Assert.Equal(0, ready.GetProperty("rows").GetInt32());
                Assert.Null(ready.GetProperty("link").GetString());
                var readyPill = ready.GetProperty("pillBackground").GetString()!;
                Assert.NotEqual(blockedPill, readyPill);
                pills[theme] = $"{readyPill} / {blockedPill}";
                Assert.False(ready.GetProperty("overflows").GetBoolean(), "the strip fits the page");
                await harness.ScreenshotAsync(deadline, $"{theme}-ready");

                // 3. An agent, a done and a local ticket draw no strip.
                foreach (var other in new[] { seeded.Agent, seeded.Done, seeded.Local })
                {
                    await OpenIssueAsync(harness, deadline, other, theme);
                    await deadline.BoundAsync("reading the strip on a ticket that has none", () => Assertions.Expect(harness.Page!.Locator(Strip)).ToHaveCountAsync(0));
                }

                // 4. The peek of a card, on the board. A phone has no peek: a tap opens the issue page.
                if (phone) continue;

                await harness.GoToAsync(deadline, "/");
                await harness.WaitForFirstColumnAsync(deadline);
                await harness.EvaluateAsync<bool>(deadline, "setting the theme", $"() => {{ document.documentElement.setAttribute('data-theme', '{theme}'); return true; }}");
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{seeded.Blocked}\"]");
                await harness.WaitForVisibleAsync(deadline, $".hatch-peek > {Strip}");
                var peek = await harness.EvaluateAsync<JsonElement>(deadline, "reading the peek", """
                    () => {
                      const peek = document.querySelector('.hatch-peek');
                      const strip = peek.querySelector(':scope > .hatch-humanstate');
                      return {
                        first: peek.firstElementChild === strip,
                        compact: strip.classList.contains('hatch-humanstate--compact'),
                        text: strip.innerText,
                        rows: strip.querySelectorAll('.hatch-progress-row').length,
                        link: !!strip.querySelector('.hatch-humanstate-link'),
                      };
                    }
                    """);
                output.WriteLine($"{theme} peek: {peek}");
                Assert.True(peek.GetProperty("first").GetBoolean(), "the strip leads the peek");
                Assert.True(peek.GetProperty("compact").GetBoolean());
                Assert.Contains("Blocked", peek.GetProperty("text").GetString());
                Assert.Contains("Waits on 2 tickets that are not done.", peek.GetProperty("text").GetString());
                Assert.Equal(2, peek.GetProperty("rows").GetInt32());
                Assert.False(peek.GetProperty("link").GetBoolean(), "the peek has no Depends on section to go to");
                await harness.ScreenshotAsync(deadline, $"{theme}-peek");

                await deadline.BoundAsync("closing the peek", () => harness.Page!.Keyboard.PressAsync("Escape"));
                await harness.Page!.Locator(".hatch-peek").WaitForAsync(new() { State = WaitForSelectorState.Detached });
                await harness.ClickAsync(deadline, $"[data-issue-key=\"{seeded.Agent}\"]");
                await harness.WaitForVisibleAsync(deadline, ".hatch-peek");
                await deadline.BoundAsync("reading the strip in an agent peek", () => Assertions.Expect(harness.Page!.Locator($".hatch-peek {Strip}")).ToHaveCountAsync(0));
            }

            output.WriteLine($"pills (ready / blocked): {string.Join("; ", pills.Select(p => $"{p.Key} {p.Value}"))}");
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

    private static async Task OpenIssueAsync(E2eHarness harness, Deadline deadline, string key, string theme)
    {
        await harness.GoToAsync(deadline, $"/issues/{key}");
        await harness.WaitForVisibleAsync(deadline, ".hatch-status-bar");
        await harness.EvaluateAsync<bool>(deadline, "setting the theme", $"() => {{ document.documentElement.setAttribute('data-theme', '{theme}'); return true; }}");
    }

    private static Task<JsonElement> ReadAsync(E2eHarness harness, Deadline deadline) =>
        harness.EvaluateAsync<JsonElement>(deadline, "reading the strip", """
            () => {
              const strip = document.querySelector('.hatch-humanstate');
              const pill = strip.querySelector('.hatch-humanstate-pill');
              const lead = strip.querySelector('.hatch-humanstate-lead');
              const link = strip.querySelector('.hatch-humanstate-link');
              const rows = [...strip.querySelectorAll('.hatch-progress-row')];
              const pillStyle = getComputedStyle(pill);
              return {
                label: strip.getAttribute('aria-label'),
                text: strip.innerText,
                directlyBeforeStatusBar: !!strip.nextElementSibling && strip.nextElementSibling.classList.contains('hatch-status-bar'),
                pillBackground: pillStyle.backgroundColor,
                pillWeight: pillStyle.fontWeight,
                edge: getComputedStyle(strip).borderLeftWidth,
                pillOwnLine: pill.getBoundingClientRect().bottom <= lead.getBoundingClientRect().top + 1,
                coarse: matchMedia('(pointer: coarse)').matches,
                rows: rows.length,
                rowHeights: rows.map((row) => row.getBoundingClientRect().height),
                chips: strip.querySelectorAll('.hatch-human-chip').length,
                link: link ? link.getAttribute('href') : null,
                overflows: strip.scrollWidth > strip.clientWidth + 1,
              };
            }
            """);

    /// <summary>
    /// A blocked human ticket waiting on a ready human ticket and on an open agent ticket; a ready human ticket; and
    /// an agent, a done and a local one. A column so the board draws them, and a done one for the closed ticket.
    /// </summary>
    private static async Task<Seeded> SeedAsync(string baseUrl, IServiceProvider services)
    {
        int doneId;
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var done = new EfHatchStatus { Name = "done", SortOrder = 20, IsTerminal = true, Color = "#8bc34a" };
            db.Statuses.Add(new EfHatchStatus { Name = "todo", SortOrder = 10, Color = "#e8eaed" });
            db.Statuses.Add(done);
            await db.SaveChangesAsync();
            doneId = done.Id;
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var project = await PostAsync<ProjectCreateRequest, ProjectDto>(http, "/api/projects", new("STR", "E2E"));

        async Task<IssueDto> FileAsync(string title, string? humanWork)
        {
            var issue = await PostAsync<IssueCreateRequest, IssueDto>(
                http, "/api/issues", new(project.Id, "task", title, null, null, null, null));
            if (humanWork is not null)
            {
                using var response = await http.PutAsJsonAsync($"/api/issues/{issue.Key}/human-work", new HumanWorkRequest(humanWork), Web);
                Assert.True(response.IsSuccessStatusCode, $"PUT human-work answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            }

            return issue;
        }

        var waitedHuman = await FileAsync("Call the supplier about the licence", HumanWorkValues.Human);
        var waitedAgent = await FileAsync("Wire the supplier form", null);
        var blocked = await FileAsync("Sign the supplier contract", HumanWorkValues.Human);
        var ready = await FileAsync("Collect the keys from the office", HumanWorkValues.Human);
        var agent = await FileAsync("Tidy the build scripts", null);
        var local = await FileAsync("Summarise the meeting notes", HumanWorkValues.Local);
        var closed = await FileAsync("Post the invitation letters", HumanWorkValues.Human);

        foreach (var waitedOn in new[] { waitedHuman.Key, waitedAgent.Key })
        {
            using var response = await http.PostAsJsonAsync($"/api/issues/{blocked.Key}/dependencies", new { dependsOnKey = waitedOn }, Web);
            Assert.True(response.IsSuccessStatusCode, $"POST dependencies answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var number = int.Parse(closed.Key[(closed.Key.IndexOf('-') + 1)..]);
            var row = await db.Issues.SingleAsync(i => i.ProjectId == project.Id && i.Number == number);
            row.StatusId = doneId;
            row.ClosedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        return new Seeded(blocked.Key, waitedHuman.Key, waitedAgent.Key, ready.Key, agent.Key, closed.Key, local.Key);
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient http, string path, TRequest body)
    {
        using var response = await http.PostAsJsonAsync(path, body, Web);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<TResponse>(text, Web)!;
    }
}
