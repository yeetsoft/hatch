using System.Net;
using System.Text;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The wall's own answer on the conversation routes (HA-3601): a key is refused on a person's, a person
/// on a runner's. The rest of the rules are in <see cref="ConversationsTests"/>, which calls the
/// controllers; this one asks the real gate, over HTTP.
/// </summary>
public class ConversationsWallTests
{
    [SkippableFact(Timeout = 120_000)]
    public async Task AKey_IsRefusedOnThePersonRoutes_AndAPersonOnTheRunnerRoutes()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the wall runs on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);

        var id = Guid.NewGuid();
        var person = new (HttpMethod Method, string Path, string? Json)[]
        {
            (HttpMethod.Post, "/api/conversations", """{"runner":"x"}"""),
            (HttpMethod.Get, "/api/conversations", null),
            (HttpMethod.Get, $"/api/conversations/{id}", null),
            (HttpMethod.Get, $"/api/conversations/{id}/events", null),
            (HttpMethod.Post, $"/api/conversations/{id}/messages", """{"text":"hi"}"""),
            (HttpMethod.Post, $"/api/conversations/{id}/stop", null),
            (HttpMethod.Patch, $"/api/conversations/{id}", """{"title":"x"}"""),
            (HttpMethod.Delete, $"/api/conversations/{id}", null),
            (HttpMethod.Post, $"/api/conversations/{id}/seen", null),
            (HttpMethod.Get, "/api/conversations/unseen", null),
            (HttpMethod.Get, "/api/conversations/runners", null),
        };
        var runner = new (HttpMethod Method, string Path, string? Json)[]
        {
            (HttpMethod.Get, "/api/conversation-turns/next?where=m", null),
            (HttpMethod.Post, $"/api/conversation-turns/{id}/pieces", """{"pieces":[]}"""),
            (HttpMethod.Post, $"/api/conversation-turns/{id}/end", """{"outcome":"done"}"""),
            (HttpMethod.Get, "/api/conversation-turns/takeover?where=m", null),
            (HttpMethod.Post, $"/api/conversation-turns/takeover/{id}/standing", """{"where":"m"}"""),
            (HttpMethod.Post, $"/api/conversation-turns/takeover/{id}/returned", """{"where":"m"}"""),
        };

        var failures = new List<string>();

        // An admin's own key: the role is the person's, so only the route's refusal of keys can answer.
        using (var key = await host.AsKeyAsync(await host.MintKeyAsync("conversation-key", host.Some)))
            foreach (var (method, path, json) in person)
            {
                using var message = Message(method, path, json);
                using var response = await deadline.BoundAsync($"{method} {path}", () => key.SendAsync(message));
                var body = await response.Content.ReadAsStringAsync();

                if (response.StatusCode != HttpStatusCode.Forbidden || !body.Contains(RoleDecision.KeyNotAccepted))
                    failures.Add($"a key: {method} {path} answered {(int)response.StatusCode} {body}, expected 403 {RoleDecision.KeyNotAccepted}");
            }

        // The same wall lets that admin through to the person's routes, and refuses it a runner's.
        using (var admin = await host.AsPersonAsync(host.Some))
        {
            using var list = await deadline.BoundAsync("list as an admin", () => admin.GetAsync("/api/conversations"));
            if (list.StatusCode != HttpStatusCode.OK) failures.Add($"an admin: GET /api/conversations answered {(int)list.StatusCode}");

            foreach (var (method, path, json) in runner)
            {
                using var message = Message(method, path, json);
                using var response = await deadline.BoundAsync($"{method} {path}", () => admin.SendAsync(message));

                if (response.StatusCode != HttpStatusCode.Forbidden)
                    failures.Add($"a person: {method} {path} answered {(int)response.StatusCode}, expected 403");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static HttpRequestMessage Message(HttpMethod method, string path, string? json)
    {
        var message = new HttpRequestMessage(method, path);
        if (json is not null) message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return message;
    }
}
