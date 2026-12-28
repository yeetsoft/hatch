using System.Net;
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
        [
            "app_mention", "message.channels", "message.groups", "message.im", "message.mpim", "reaction_added", "member_joined_channel",
            "channel_created", "channel_unarchive", "channel_left", "member_left_channel",
        ];

    private static SlackChatProvider Provider(string publicUrl = "", params HttpResponseMessage[] replies) =>
        new(new StubHttpClientFactory(new StubHttpMessageHandler(replies)), NullLogger<SlackChatProvider>.Instance,
            links: new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = publicUrl })));

    private static string Manifest(string publicUrl = "") => Provider(publicUrl).Manifest();

    private static Task<ChatManifestChanges> ChangesFor(IEnumerable<string>? granted, string publicUrl = "")
    {
        var reply = StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":true,"team_id":"T1"}""");
        if (granted is not null) reply.Headers.Add("x-oauth-scopes", string.Join(",", granted));

        return Provider(publicUrl, reply).ReadManifestChangesAsync("xoxb-1-made-up", default);
    }

    /// <summary>One addition's lines, read back as the list or object they are part of.</summary>
    private static JsonElement Read(ChatManifestChanges changes, string path, char open, char close)
    {
        var lines = changes.Additions!.Single(a => a.Path == path).Lines;
        using var document = JsonDocument.Parse($"{open}{lines}{close}");
        return document.RootElement.Clone();
    }

    private static List<string?> Items(ChatManifestChanges changes, string path) =>
        Read(changes, path, '[', ']').EnumerateArray().Select(e => e.GetString()).ToList();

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
    public void TheManifest_NamesTheAppAndItsBot_Quacker_AndTheCommandHatch()
    {
        using var document = JsonDocument.Parse(Manifest());
        var root = document.RootElement;

        Assert.Equal("Quacker", root.GetProperty("display_information").GetProperty("name").GetString());
        Assert.Equal("Quacker", root.GetProperty("features").GetProperty("bot_user").GetProperty("display_name").GetString());
        Assert.Equal("/hatch", root.GetProperty("features").GetProperty("slash_commands")[0].GetProperty("command").GetString());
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

    [Fact]
    public void TheCommandsHint_NamesMineAndSearch()
    {
        using var document = JsonDocument.Parse(Manifest());
        var command = Assert.Single(document.RootElement.GetProperty("features").GetProperty("slash_commands").EnumerateArray());
        var hint = command.GetProperty("usage_hint").GetString();

        Assert.Contains("mine", hint);
        Assert.Contains("search", hint);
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
    public async Task AnAppWithEveryScope_LacksNothing()
    {
        var changes = await ChangesFor(Scopes, "https://hatch.example");

        Assert.Null(changes.Refusal);
        Assert.Empty(changes.Additions!);
    }

    [Fact]
    public async Task AnAppLackingAFewScopes_IsGivenThoseLinesAndTheirEvents()
    {
        string[] lacking = ["reactions:read", "commands"];

        var changes = await ChangesFor(Scopes.Except(lacking), "https://hatch.example");

        Assert.Equal(["oauth_config.scopes.bot", "settings.event_subscriptions.bot_events", "features"],
            changes.Additions!.Select(a => a.Path));
        Assert.Equal(["reactions:read", "commands"], Items(changes, "oauth_config.scopes.bot").OrderByDescending(s => s));
        Assert.Equal(["reaction_added"], Items(changes, "settings.event_subscriptions.bot_events"));
        var feature = Assert.Single(Read(changes, "features", '{', '}').EnumerateObject());
        Assert.Equal("slash_commands", feature.Name);
    }

    [Fact]
    public async Task AScopeTheAppHasBeyondHatchs_ChangesNothing()
    {
        var changes = await ChangesFor([.. Scopes, "admin.made:up"]);

        Assert.Empty(changes.Additions!);
    }

    /// <summary>
    /// Every event, feature and setting the manifest holds has a scope to stand for it: one added
    /// without would be left out of an upgrade.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("https://hatch.example")]
    public async Task AnAppWithNoScopes_IsGivenEverythingTheManifestHoldsBeyondItsIdentity(string publicUrl)
    {
        using var document = JsonDocument.Parse(Manifest(publicUrl));
        var root = document.RootElement;

        var changes = await ChangesFor([], publicUrl);

        Assert.Equal(Scopes.Order(), Items(changes, "oauth_config.scopes.bot").Order());
        Assert.Equal(BotEvents(root), Items(changes, "settings.event_subscriptions.bot_events"));

        var features = Read(changes, "features", '{', '}');
        Assert.Equal(
            root.GetProperty("features").EnumerateObject().Select(p => p.Name).Where(n => n != "bot_user").Order(),
            features.EnumerateObject().Select(p => p.Name).Order());
        Assert.All(features.EnumerateObject(), p =>
            Assert.True(JsonElement.DeepEquals(root.GetProperty("features").GetProperty(p.Name), p.Value), p.Name));

        var settings = Read(changes, "settings", '{', '}');
        Assert.Equal(
            root.GetProperty("settings").EnumerateObject().Select(p => p.Name)
                .Except(["event_subscriptions", "org_deploy_enabled", "token_rotation_enabled"]).Order(),
            settings.EnumerateObject().Select(p => p.Name).Order());
        Assert.All(settings.EnumerateObject(), p =>
            Assert.True(JsonElement.DeepEquals(root.GetProperty("settings").GetProperty(p.Name), p.Value), p.Name));

        foreach (var addition in changes.Additions!)
        foreach (var never in new[] { "display_information", "bot_user", "background_color", "org_deploy_enabled", "token_rotation_enabled" })
            Assert.DoesNotContain(never, addition.Lines);
    }

    [Fact]
    public async Task AReplyThatDoesNotSayTheScopes_IsARefusal()
    {
        var changes = await ChangesFor(null);

        Assert.Null(changes.Additions);
        Assert.Equal("Slack did not say which permissions the app has", changes.Refusal);
    }

    [Fact]
    public async Task ARefusedToken_IsASentence_WithNoTokenInIt()
    {
        var provider = Provider(replies: StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":false,"error":"token_revoked"}"""));

        var changes = await provider.ReadManifestChangesAsync("xoxb-1-made-up", default);

        Assert.Null(changes.Additions);
        Assert.StartsWith("That token has been revoked", changes.Refusal);
        Assert.DoesNotContain("made-up", changes.Refusal);
    }

    [Fact]
    public void EachScope_NamesTheMethodThatNeedsIt()
    {
        Assert.Equal(Scopes.Order(), SlackChatProvider.BotScopes.Select(s => s.Scope).Order());
        Assert.All(SlackChatProvider.BotScopes, s => Assert.False(string.IsNullOrWhiteSpace(s.Method)));
    }
}
