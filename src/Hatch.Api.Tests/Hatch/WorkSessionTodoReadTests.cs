using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3282: a work session's todo line names its todo to a member of the todo's list, through every route that answers a
/// session, and reads <c>todo: null</c> once the person has left the list.
/// </summary>
/// <remarks>
/// Over HTTP on the real host, because <c>MeWorkSessionsTests</c> call the controller directly and so never pass through
/// <c>ScopeResolutionFilter</c>, which fills in the lists a caller belongs to only for an action wearing <c>TakesLists</c>.
/// Needs Postgres, and is skipped out loud without it. Run it with <c>make test-api-db</c>.
/// </remarks>
[Collection(global::Hatch.Api.Tests.Jobs.QuartzSchedulerCollection.Name)]
public class WorkSessionTodoReadTests
{
    private const int CaseBudgetSeconds = 90;

    /// <summary>Belt and braces over <see cref="Deadline"/>, a little past its own budget.</summary>
    private const int CaseTimeoutMs = (CaseBudgetSeconds + 10) * 1000;

    private const string ListKey = "WST";

    [SkippableTheory(Timeout = CaseTimeoutMs)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATodoLine_NamesItsTodo_ToAMemberOfTheList_AndNoOneElse(bool left)
    {
        Skip.IfNot(
            HatchDatabase.Available,
            $"{HatchDatabase.Variable} is unset - the filters run on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);

        using var person = await host.AsPersonAsync(host.All);
        using var partner = await host.AsPersonAsync(host.None);

        async Task<JsonDocument> SendAsync(HttpClient client, HttpMethod method, string path, object? body, HttpStatusCode expected)
        {
            using var message = new HttpRequestMessage(method, path);
            if (body is not null) message.Content = JsonContent.Create(body);

            using var response = await deadline.BoundAsync($"{method} {path}", () => client.SendAsync(message));
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"{method} {path} answered {(int)response.StatusCode} {text}");
            return JsonDocument.Parse(string.IsNullOrEmpty(text) ? "{}" : text);
        }

        // The person makes a list of their own and clocks in; the todo they make while clocked in is the line.
        (await SendAsync(person, HttpMethod.Post, "/api/lists", new { key = ListKey, name = "Errands" }, HttpStatusCode.Created)).Dispose();
        var clockedIn = await SendAsync(person, HttpMethod.Post, "/api/me/work-sessions/clock-in", new { }, HttpStatusCode.OK);
        var sessionId = clockedIn.RootElement.GetProperty("session").GetProperty("id").GetGuid();
        (await SendAsync(person, HttpMethod.Post, $"/api/lists/{ListKey}/todos", new { title = "Buy stamps" }, HttpStatusCode.Created)).Dispose();

        if (left)
        {
            // Handed to another owner and then taken off, through the owners' own calls, as a person would.
            (await SendAsync(person, HttpMethod.Put, $"/api/lists/{ListKey}/members/{host.None.Id}", new { role = "owner" }, HttpStatusCode.OK)).Dispose();
            (await SendAsync(partner, HttpMethod.Delete, $"/api/lists/{ListKey}/members/{host.All.Id}", null, HttpStatusCode.OK)).Dispose();
        }

        void AssertLine(string route, JsonElement session)
        {
            var line = Assert.Single(session.GetProperty("entries").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "todo_made").ToList());
            var todo = line.GetProperty("todo");
            if (left)
            {
                Assert.True(todo.ValueKind == JsonValueKind.Null, $"{route}: a person who left the list reads the todo as {todo}");
                return;
            }

            Assert.True(todo.ValueKind == JsonValueKind.Object, $"{route}: a member reads the todo as {todo}");
            Assert.Equal($"{ListKey}-1", todo.GetProperty("key").GetString());
            Assert.Equal("Buy stamps", todo.GetProperty("title").GetString());
            Assert.Equal(ListKey, todo.GetProperty("listKey").GetString());
            Assert.Equal("Errands", todo.GetProperty("listName").GetString());
            Assert.Equal(4, todo.EnumerateObject().Count());
        }

        var day = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd");
        using (var list = await SendAsync(person, HttpMethod.Get, $"/api/me/work-sessions?from={day}&to={day}", null, HttpStatusCode.OK))
            AssertLine("list", Assert.Single(list.RootElement.GetProperty("sessions").EnumerateArray()));

        using (var running = await SendAsync(person, HttpMethod.Get, "/api/me/work-sessions/running", null, HttpStatusCode.OK))
            AssertLine("running", running.RootElement.GetProperty("session"));

        using (var one = await SendAsync(person, HttpMethod.Get, $"/api/me/work-sessions/{sessionId}", null, HttpStatusCode.OK))
            AssertLine("by id", one.RootElement.GetProperty("session"));

        // Clocking in with one running answers that one.
        using (var again = await SendAsync(person, HttpMethod.Post, "/api/me/work-sessions/clock-in", new { }, HttpStatusCode.OK))
            AssertLine("clock-in", again.RootElement.GetProperty("session"));

        using (var patched = await SendAsync(person, HttpMethod.Patch, $"/api/me/work-sessions/{sessionId}", new { purpose = "Errands" }, HttpStatusCode.OK))
            AssertLine("patch", patched.RootElement.GetProperty("session"));

        using (var clockedOut = await SendAsync(person, HttpMethod.Post, "/api/me/work-sessions/clock-out", new { }, HttpStatusCode.OK))
            AssertLine("clock-out", clockedOut.RootElement.GetProperty("session"));
    }
}
