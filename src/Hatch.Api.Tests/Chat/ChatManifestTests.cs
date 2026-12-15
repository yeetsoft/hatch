using System.Text.Json;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The Slack app manifest an admin pastes into Slack's own screen. It asks for
/// nine bot scopes and nothing that needs Slack to call Hatch: no redirect and no
/// request URL, and so no address of this install in it. Its one event, a message
/// that mentions the app, comes over the socket, as presses do. Socket mode and
/// interactivity are on, since Hatch reaches Slack and not the other way.
/// </summary>
public class ChatManifestTests
{
    private static readonly string[] Scopes =
        ["chat:write", "channels:read", "groups:read", "users:read", "users:read.email", "im:write", "files:write", "reactions:write", "app_mentions:read"];

    private static string Manifest() =>
        new SlackChatProvider(new StubHttpClientFactory(new StubHttpMessageHandler()), NullLogger<SlackChatProvider>.Instance).Manifest();

    [Fact]
    public void TheManifest_Parses_AsAnIndentedObject()
    {
        var text = Manifest();

        using var document = JsonDocument.Parse(text);

        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        Assert.Contains('\n', text);
    }

    [Fact]
    public void TheManifest_NamesTheAppAndItsBot_Hatch()
    {
        using var document = JsonDocument.Parse(Manifest());
        var root = document.RootElement;

        Assert.Equal("Hatch", root.GetProperty("display_information").GetProperty("name").GetString());
        Assert.Equal("Hatch", root.GetProperty("features").GetProperty("bot_user").GetProperty("display_name").GetString());
    }

    [Fact]
    public void TheManifest_AsksForExactlyTheNineBotScopes()
    {
        using var document = JsonDocument.Parse(Manifest());

        var bot = document.RootElement.GetProperty("oauth_config").GetProperty("scopes").GetProperty("bot")
            .EnumerateArray().Select(s => s.GetString()).ToList();

        Assert.Equal(Scopes.Order(), bot.Order());
        Assert.False(document.RootElement.GetProperty("oauth_config").GetProperty("scopes").TryGetProperty("user", out _));
    }

    [Fact]
    public void TheManifest_HoldsNothingSlackCallsHatchBy()
    {
        using var document = JsonDocument.Parse(Manifest());
        var text = Manifest();

        foreach (var name in new[] { "redirect_urls", "request_url" })
        {
            Assert.DoesNotContain(name, text);
            Assert.False(document.RootElement.TryGetProperty(name, out _), name);
        }

        Assert.DoesNotContain("://", text);
    }

    [Fact]
    public void TheManifest_SubscribesToMentions_Alone()
    {
        using var document = JsonDocument.Parse(Manifest());
        var events = document.RootElement.GetProperty("settings").GetProperty("event_subscriptions");

        Assert.Equal(["app_mention"], events.GetProperty("bot_events").EnumerateArray().Select(e => e.GetString()));
        Assert.False(events.TryGetProperty("request_url", out _));
    }

    [Fact]
    public void TheManifest_TurnsSocketModeAndInteractivityOn_OrgDeployAndTokenRotationOff()
    {
        using var document = JsonDocument.Parse(Manifest());
        var settings = document.RootElement.GetProperty("settings");

        Assert.Equal(JsonValueKind.True, settings.GetProperty("socket_mode_enabled").ValueKind);
        Assert.Equal(JsonValueKind.True, settings.GetProperty("interactivity").GetProperty("is_enabled").ValueKind);
        Assert.Equal(JsonValueKind.False, settings.GetProperty("org_deploy_enabled").ValueKind);
        Assert.Equal(JsonValueKind.False, settings.GetProperty("token_rotation_enabled").ValueKind);
    }

    [Fact]
    public void EachScope_NamesTheMethodThatNeedsIt()
    {
        Assert.Equal(Scopes.Order(), SlackChatProvider.BotScopes.Select(s => s.Scope).Order());
        Assert.All(SlackChatProvider.BotScopes, s => Assert.False(string.IsNullOrWhiteSpace(s.Method)));
    }
}
