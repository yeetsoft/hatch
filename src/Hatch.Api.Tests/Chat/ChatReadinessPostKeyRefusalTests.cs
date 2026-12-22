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
/// The readiness post (HA-3842) posts to a room at once, so it is an admin's, as a person: the first test
/// needs no database and names the one action with its role, so a route cannot be added open to a key
/// unnoticed; the second asks the real wall.
/// </summary>
public class ChatReadinessPostKeyRefusalTests
{
    [Fact]
    public void PostReadiness_IsTheOnlyAction_AnAdminsOwn_AndAcceptsNoKey()
    {
        var actions = typeof(ChatReadinessPostController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.GetCustomAttributes<HttpMethodAttribute>().Any())
            .ToList();

        var action = Assert.Single(actions);
        Assert.Equal("PostReadiness", action.Name);
        var found = action.GetCustomAttribute<RequireRoleAttribute>() ?? action.DeclaringType!.GetCustomAttribute<RequireRoleAttribute>();
        Assert.True(found is not null, "PostReadiness asks for no role at all");
        Assert.Equal(PersonRole.Admin, found!.Minimum);
        Assert.False(found.AcceptKey);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AKey_IsRefused_AndSoIsAPersonWhoIsNotAnAdmin_AndAnAdminIsLetThrough()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the wall runs on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);
        var path = $"/api/chat/rooms/{host.Ids.ChatRoomOnlyA}/readiness";
        const string json = """{"written":"client","every":1,"timeZone":"Europe/Berlin"}""";

        async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, string label)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            using var response = await deadline.BoundAsync($"{label}: POST {path}", () => client.SendAsync(message));

            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        // An admin's own key: the role is the person's, so only the route's refusal of keys can be what answers.
        using var key = await host.AsKeyAsync(await host.MintKeyAsync("readiness-key", host.Some));
        var (keyStatus, keyBody) = await SendAsync(key, "a key");
        Assert.True(
            keyStatus == HttpStatusCode.Forbidden && keyBody.Contains(RoleDecision.KeyNotAccepted),
            $"a key answered {(int)keyStatus} {keyBody}, expected 403 {RoleDecision.KeyNotAccepted}");

        using var user = await host.AsPersonAsync(host.All);
        var (userStatus, userBody) = await SendAsync(user, "a user");
        Assert.True(
            userStatus == HttpStatusCode.Forbidden && !userBody.Contains(RoleDecision.KeyNotAccepted),
            $"a person who is not an admin answered {(int)userStatus} {userBody}, expected a 403 that is not {RoleDecision.KeyNotAccepted}");

        // The control: the same wall lets an admin through, so the 403s above were the key's and the person's.
        using var admin = await host.AsPersonAsync(host.Some);
        var (adminStatus, adminBody) = await SendAsync(admin, "an admin");
        Assert.True(adminStatus == HttpStatusCode.OK, $"an admin answered {(int)adminStatus} {adminBody}, expected 200");
    }
}
