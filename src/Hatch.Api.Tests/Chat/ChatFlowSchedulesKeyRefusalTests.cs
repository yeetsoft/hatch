using System.Net;
using System.Reflection;
using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A room's flow schedule is an admin's, as a person, to read and to write: a key reads nothing here. The first
/// test needs no database and names every action with its role, so a route cannot be added open to a key
/// unnoticed; the second asks the real wall.
/// </summary>
public class ChatFlowSchedulesKeyRefusalTests
{
    [Fact]
    public void EveryAction_IsAnAdminsOwn_AndAcceptsNoKey()
    {
        var actions = typeof(ChatFlowSchedulesController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.GetCustomAttributes<HttpMethodAttribute>().Any())
            .ToList();

        Assert.Equal(
            ["DeleteFlowSchedule", "GetFlowSchedules", "GetNextFlowPost", "PutFlowSchedule"],
            actions.Select(a => a.Name).Order(StringComparer.Ordinal));

        foreach (var action in actions)
        {
            var found = action.GetCustomAttribute<RequireRoleAttribute>() ?? action.DeclaringType!.GetCustomAttribute<RequireRoleAttribute>();
            Assert.True(found is not null, $"{action.Name} asks for no role at all");
            Assert.Equal(PersonRole.Admin, found!.Minimum);
            Assert.False(found.AcceptKey, $"{action.Name} accepts a key");
        }
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AKey_IsRefused_AndSoIsAPersonWhoIsNotAnAdmin_AndAnAdminIsLetThrough()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the wall runs on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);
        var room = host.Ids.ChatRoomOnlyA;
        var routes = new (HttpMethod Method, string Path, string? Json)[]
        {
            (HttpMethod.Get, "/api/chat/flow-schedules", null),
            (HttpMethod.Put, $"/api/chat/rooms/{room}/flow-schedule", """{"timeZone":"Europe/Berlin"}"""),
            (HttpMethod.Get, $"/api/chat/rooms/{room}/flow-schedule/next?timeZone=Europe/Berlin", null),
            (HttpMethod.Delete, $"/api/chat/rooms/{room}/flow-schedule", null),
        };

        async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, string label, HttpMethod method, string path, string? json)
        {
            using var message = new HttpRequestMessage(method, path);
            if (json is not null) message.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await deadline.BoundAsync($"{label}: {method} {path}", () => client.SendAsync(message));

            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        // An admin's own key: the role is the person's, so only the route's refusal of keys can be what answers.
        using var key = await host.AsKeyAsync(await host.MintKeyAsync("flow-schedule-key", host.Some));
        using var user = await host.AsPersonAsync(host.All);
        using var admin = await host.AsPersonAsync(host.Some);

        foreach (var (method, path, json) in routes)
        {
            var (keyStatus, keyBody) = await SendAsync(key, "a key", method, path, json);
            Assert.True(
                keyStatus == HttpStatusCode.Forbidden && keyBody.Contains(RoleDecision.KeyNotAccepted),
                $"a key answered {(int)keyStatus} {keyBody} on {method} {path}, expected 403 {RoleDecision.KeyNotAccepted}");

            var (userStatus, userBody) = await SendAsync(user, "a user", method, path, json);
            Assert.True(
                userStatus == HttpStatusCode.Forbidden && !userBody.Contains(RoleDecision.KeyNotAccepted),
                $"a person who is not an admin answered {(int)userStatus} {userBody} on {method} {path}, expected a 403 that is not {RoleDecision.KeyNotAccepted}");
        }

        // The control: the same wall lets an admin through, so the 403s above were the key's and the person's.
        foreach (var (method, path, json) in routes)
        {
            var (adminStatus, adminBody) = await SendAsync(admin, "an admin", method, path, json);
            Assert.True(
                adminStatus is HttpStatusCode.OK or HttpStatusCode.NoContent,
                $"an admin answered {(int)adminStatus} {adminBody} on {method} {path}, expected 200 or 204");
        }
    }
}
