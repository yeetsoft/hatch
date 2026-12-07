using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3088: the tickets in a list's report, on the real host with the wall up and a real Postgres: reading one writes
/// nothing the board reads, and a member scoped out of a ticket's board reads it blank. Skipped out loud without a
/// database; <c>make test-api-db</c> runs it.
/// </summary>
[Collection(global::Hatch.Api.Tests.Jobs.QuartzSchedulerCollection.Name)]
public class ListReportTicketsHostTests
{
    private const int BudgetSeconds = 90;
    private const int TimeoutMs = (BudgetSeconds + 10) * 1000;
    private const string NoDatabase = $"{HatchDatabase.Variable} is unset - this runs on the real host over Postgres. Run `make test-api-db`.";

    /// <summary>What a report must not move: a ticket's read, its trail, the board, the plan and the queue.</summary>
    private static readonly string[] Reads =
    [
        "/api/issues/AAA-1", "/api/issues/AAA-1/events", "/api/board", "/api/plan/AAA-1", "/api/work/queue",
    ];

    /// <summary>The stamps a read puts on itself: the time it was made, which differs between any two reads.</summary>
    private static Regex ReadClock() => new("\"(at|asOf)\":\"[^\"]*\"", RegexOptions.CultureInvariant);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<string> BodyAsync(HttpClient client, string path, Deadline deadline)
    {
        using var response = await deadline.BoundAsync(path, () => client.GetAsync(path));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path} answered {(int)response.StatusCode}: {body}");
        return ReadClock().Replace(body, "\"$1\":\"<read time>\"");
    }

    [SkippableFact(Timeout = TimeoutMs)]
    public async Task AReport_WritesNothing_AndBlanksATicketTheMemberCannotSee()
    {
        Skip.IfNot(HatchDatabase.Available, NoDatabase);

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(BudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        await using var host = await WalledHost.StartAsync(deadline, logs);

        var owner = await host.AddPersonAsync("list owner", PersonRole.User);
        await host.MakeOwnerOfListAsync(owner);

        // Sees A and not B: a member of the list who cannot see the ticket B holds.
        await host.MakeMemberOfListAsync(host.Some);

        using var ownerClient = await host.AsPersonAsync(owner);
        using var narrowClient = await host.AsPersonAsync(host.Some);

        foreach (var key in new[] { "AAA-1", "BBB-1" })
        {
            using var wait = await deadline.BoundAsync("a wait", () => ownerClient.PutAsync($"/api/todos/LLL-1/waits/{key}", Json(new { })));
            Assert.True(wait.StatusCode == HttpStatusCode.OK, $"PUT wait on {key} answered {(int)wait.StatusCode}");
        }

        var report = $"/api/lists/LLL/report?from={DateTime.UtcNow.AddDays(-1):yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(2):yyyy-MM-dd}";

        var before = new Dictionary<string, string>();
        foreach (var path in Reads) before[path] = await BodyAsync(ownerClient, path, deadline);

        using (var own = JsonDocument.Parse(await BodyAsync(ownerClient, report, deadline)))
            Assert.Equal(["AAA-1", "BBB-1"], own.RootElement.GetProperty("sent").EnumerateArray().Select(s => s.GetProperty("key").GetString()));

        var narrowBody = await BodyAsync(narrowClient, report, deadline);
        using (var narrow = JsonDocument.Parse(narrowBody))
        {
            var sent = narrow.RootElement.GetProperty("sent").EnumerateArray().ToList();
            Assert.Equal(["AAA-1", ""], sent.Select(s => s.GetProperty("key").GetString()));
            Assert.Equal("", sent[1].GetProperty("title").GetString());
            Assert.Equal("", sent[1].GetProperty("type").GetString());
            Assert.Equal(["LLL-1"], sent[1].GetProperty("todoKeys").EnumerateArray().Select(k => k.GetString()));
        }

        Assert.DoesNotContain("BBB-1", narrowBody);
        Assert.DoesNotContain(WalledHost.HiddenMarker, narrowBody);

        foreach (var path in Reads)
            Assert.Equal(before[path], await BodyAsync(ownerClient, path, deadline));
    }
}
