using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The Slack app manifest an admin pastes into Slack's own screen. It asks once
/// for every bot scope Hatch uses or will use, and for nothing that needs Slack
/// to call Hatch: no redirect and no request URL. Its events and its slash
/// command come over the socket, as presses do. Socket mode and interactivity are
/// on, since Hatch reaches Slack and not the other way. The one thing of this
/// install in it is its domain, for link cards, and only where it has one.
/// </summary>
public class ChatManifestTests
{
    private static readonly string[] Scopes =
    [
        "chat:write", "channels:read", "groups:read", "users:read", "users:read.email", "im:write", "files:write",
        "reactions:write", "app_mentions:read", "channels:history", "groups:history", "channels:join",
        "chat:write.public", "im:history", "im:read", "mpim:history", "mpim:read", "mpim:write", "files:read",
        "reactions:read", "emoji:read", "chat:write.customize", "links:read", "links:write", "commands",
        "usergroups:read",
    ];

    private static readonly string[] Events =
        ["app_mention", "message.channels", "message.groups", "message.im", "message.mpim", "reaction_added", "member_joined_channel"];

    private static string Manifest(string publicUrl = "", string? appName = null) =>
        new SlackChatProvider(
            new StubHttpClientFactory(new StubHttpMessageHandler()), NullLogger<SlackChatProvider>.Instance,
            links: new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = publicUrl }))).Manifest(appName);

    private static List<string?> BotEvents(JsonElement root) =>
        root.GetProperty("settings").GetProperty("event_subscriptions").GetProperty("bot_events")
            .EnumerateArray().Select(e => e.GetString()).ToList();

    [Fact]
    public void TheManifest_Parses_AsAnIndentedObject()
    {
        var text = Manifest();

        using var document = JsonDocument.Parse(text);

        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        Assert.Contains('\n', text);
    }

    [Fact]
    public void ANamedApp_NamesItsBotTheSame_AndKeepsTheSlashCommand()
    {
        using var document = JsonDocument.Parse(Manifest(appName: "Lantern Bot"));
        var root = document.RootElement;

        Assert.Equal("Lantern Bot", root.GetProperty("display_information").GetProperty("name").GetString());
        Assert.Equal("Lantern Bot", root.GetProperty("features").GetProperty("bot_user").GetProperty("display_name").GetString());
        Assert.Equal("/hatch", root.GetProperty("features").GetProperty("slash_commands")[0].GetProperty("command").GetString());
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
    public void TheManifest_AsksForExactlyTheseBotScopes()
    {
        using var document = JsonDocument.Parse(Manifest());

        var bot = document.RootElement.GetProperty("oauth_config").GetProperty("scopes").GetProperty("bot")
            .EnumerateArray().Select(s => s.GetString()).ToList();

        Assert.Equal(Scopes.Order(), bot.Order());
        Assert.False(document.RootElement.GetProperty("oauth_config").GetProperty("scopes").TryGetProperty("user", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://hatch.example")]
    public void TheManifest_HoldsNothingSlackCallsHatchBy(string publicUrl)
    {
        var text = Manifest(publicUrl);
        using var document = JsonDocument.Parse(text);

        foreach (var name in new[] { "redirect_urls", "request_url" })
        {
            Assert.DoesNotContain(name, text);
            Assert.False(document.RootElement.TryGetProperty(name, out _), name);
        }

        Assert.DoesNotContain("://", text);
    }

    [Fact]
    public void TheManifest_SubscribesToTheEventsOverTheSocket()
    {
        using var document = JsonDocument.Parse(Manifest());

        Assert.Equal(Events, BotEvents(document.RootElement));
        Assert.False(document.RootElement.GetProperty("settings").GetProperty("event_subscriptions").TryGetProperty("request_url", out _));
    }

    [Fact]
    public void TheManifest_GivesTheAppAMessagesTabAPersonCanTypeIn()
    {
        using var document = JsonDocument.Parse(Manifest());
        var home = document.RootElement.GetProperty("features").GetProperty("app_home");

        Assert.Equal(JsonValueKind.True, home.GetProperty("messages_tab_enabled").ValueKind);
        Assert.Equal(JsonValueKind.False, home.GetProperty("messages_tab_read_only_enabled").ValueKind);
    }

    [Fact]
    public void TheManifest_OffersTheHatchCommand_WithNoAddress()
    {
        using var document = JsonDocument.Parse(Manifest());
        var command = Assert.Single(document.RootElement.GetProperty("features").GetProperty("slash_commands").EnumerateArray());

        Assert.Equal("/hatch", command.GetProperty("command").GetString());
        Assert.False(string.IsNullOrWhiteSpace(command.GetProperty("description").GetString()));
        Assert.False(command.TryGetProperty("url", out _));
    }

    [Theory]
    [InlineData("https://hatch.example", "hatch.example")]
    [InlineData("https://hatch.example:8443/x", "hatch.example")]
    [InlineData("https://hatch.example./", "hatch.example")]
    public void WhereTheInstallHasADomain_TheManifestAsksForItsLinkCards(string publicUrl, string domain)
    {
        using var document = JsonDocument.Parse(Manifest(publicUrl));
        var domains = document.RootElement.GetProperty("features").GetProperty("unfurl_domains");

        Assert.Equal([domain], domains.EnumerateArray().Select(d => d.GetString()));
        Assert.Equal([.. Events, "link_shared"], BotEvents(document.RootElement));
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://localhost:8080")]
    [InlineData("http://localhost.")]
    [InlineData("http://192.0.2.1")]
    [InlineData("http://[2001:db8::1]:8080")]
    [InlineData("not a url")]
    public void WhereTheInstallHasNoDomain_TheManifestAsksForNoLinkCards(string publicUrl)
    {
        using var document = JsonDocument.Parse(Manifest(publicUrl));

        Assert.False(document.RootElement.GetProperty("features").TryGetProperty("unfurl_domains", out _));
        Assert.Equal(Events, BotEvents(document.RootElement));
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
