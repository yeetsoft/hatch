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
/// Anyone who may read the board - a person, or a key - reads the report
/// schedules; only an admin, as a person, sets, removes or previews one. The
/// first test needs no database and names every action with its role, so a
/// route cannot be added open to a key unnoticed; the second asks the real wall.
/// </summary>
[Collection(global::Hatch.Api.Tests.Jobs.QuartzSchedulerCollection.Name)]
public class ChatReportScheduleKeyRefusalTests
{
    /// <summary>Each action, the lowest role it asks for, and whether it accepts a key.</summary>
    private static readonly (string Action, PersonRole Role, bool AcceptsKey)[] Actions =
    [
        ("DeleteReportSchedule", PersonRole.Admin, false),
        ("GetNextPost", PersonRole.Admin, false),
        ("GetReportSchedules", PersonRole.User, true),
        ("PostReport", PersonRole.Admin, false),
        ("PutReportSchedule", PersonRole.Admin, false),
    ];

    [Fact]
    public void EveryAction_AsksForItsRole_AndOnlyTheReadAcceptsAKey()
    {
        var actions = typeof(ChatReportSchedulesController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.GetCustomAttributes<HttpMethodAttribute>().Any())
            .ToList();

        Assert.Equal(Actions.Select(a => a.Action).Order(), actions.Select(a => a.Name).Order());
        foreach (var (name, role, acceptsKey) in Actions)
        {
            var action = actions.Single(a => a.Name == name);
            var found = action.GetCustomAttribute<RequireRoleAttribute>()
                ?? action.DeclaringType!.GetCustomAttribute<RequireRoleAttribute>();

            Assert.True(found is not null, $"{name} asks for no role at all");
            Assert.Equal(role, found!.Minimum);
            Assert.Equal(acceptsKey, found.AcceptKey);
        }
    }

    [Fact]
    public void ChatController_IsStillClosedToAKey_ItsOwnTestHoldsThat()
    {
        // The schedule routes are not in ChatController, so its list of actions and its test are as they were.
        var named = typeof(ChatController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
            .Select(m => m.Name);

        Assert.DoesNotContain(named, n => n.Contains("ReportSchedule") || n == "GetNextPost");
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task AKeyReads_ButIsRefusedEveryWrite_AndThePreview_AndSoIsAPersonWhoIsNotAnAdmin()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset - the wall runs on the real host over Postgres. Run `make test-api-db`.");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(100), () => string.Join(Environment.NewLine, logs.Messages));

        await using var host = await WalledHost.StartAsync(deadline, logs);
        var room = host.Ids.ChatRoomOnlyA;

        var read = (HttpMethod.Get, "/api/chat/report-schedules", (string?)null);
        var closed = new (HttpMethod Method, string Path, string? Json)[]
        {
            (HttpMethod.Put, $"/api/chat/rooms/{room}/report-schedule", """{"every":1,"weekday":"friday","at":"09:00","timeZone":"Europe/Berlin","writtenFor":"client"}"""),
            (HttpMethod.Delete, $"/api/chat/rooms/{room}/report-schedule", null),
            (HttpMethod.Get, $"/api/chat/rooms/{room}/report-schedule/next?every=1&weekday=friday&at=09:00&timeZone=Europe/Berlin", null),
            (HttpMethod.Post, $"/api/chat/rooms/{room}/report", """{"writtenFor":"client","every":1,"timeZone":"Europe/Berlin"}"""),
        };

        async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, string label, (HttpMethod Method, string Path, string? Json) route)
        {
            using var message = new HttpRequestMessage(route.Method, route.Path);
            if (route.Json is not null) message.Content = new StringContent(route.Json, Encoding.UTF8, "application/json");

            using var response = await deadline.BoundAsync($"{label}: {route.Method} {route.Path}", () => client.SendAsync(message));

            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        var failures = new List<string>();

        // An admin's own key: the role is the person's, so only the route's
        // refusal of keys can be what answers on the four.
        using var key = await host.AsKeyAsync(await host.MintKeyAsync("schedule-key", host.Some));
        var (keyRead, keyBody) = await SendAsync(key, "a key", read);
        if (keyRead != HttpStatusCode.OK) failures.Add($"a key reading answered {(int)keyRead} {keyBody}, expected 200");

        foreach (var route in closed)
        {
            var (status, body) = await SendAsync(key, "a key", route);
            if (status != HttpStatusCode.Forbidden || !body.Contains(RoleDecision.KeyNotAccepted))
                failures.Add($"a key: {route.Method} {route.Path} answered {(int)status} {body}, expected 403 {RoleDecision.KeyNotAccepted}");
        }

        // A person who is not an admin reads, and is refused the same four.
        using var user = await host.AsPersonAsync(host.All);
        var (userRead, userBody) = await SendAsync(user, "a user", read);
        if (userRead != HttpStatusCode.OK) failures.Add($"a person who is not an admin reading answered {(int)userRead} {userBody}, expected 200");

        foreach (var route in closed)
        {
            var (status, body) = await SendAsync(user, "a user", route);
            if (status != HttpStatusCode.Forbidden || body.Contains(RoleDecision.KeyNotAccepted))
                failures.Add($"a person who is not an admin: {route.Method} {route.Path} answered {(int)status} {body}, expected a 403 that is not {RoleDecision.KeyNotAccepted}");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

        // The control: the same wall lets an admin through on all four, so the
        // 403s above were the key's and the person's, and not routes nothing can reach.
        using var admin = await host.AsPersonAsync(host.Some);
        var expected = new[] { HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.OK, HttpStatusCode.OK };
        for (var i = 0; i < closed.Length; i++)
        {
            var (status, body) = await SendAsync(admin, "an admin", closed[i]);
            Assert.True(status == expected[i], $"an admin: {closed[i].Method} {closed[i].Path} answered {(int)status} {body}, expected {(int)expected[i]}");
        }
    }
}
