using System.Net;
using System.Text.Json;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Drawing cards under pasted links: one <c>chat.unfurl</c> call, with each card under the address
/// Slack sent. Nothing here calls Slack; <see cref="StubHttpMessageHandler"/> answers.
/// </summary>
public class SlackChatProviderUnfurlTests
{
    private const string Token = "xoxb-secret-bot-token";
    private const string One = "https://hatch.example/issues/DEMO-12?tab=1";
    private const string Two = "https://hatch.example/issues/HA-3";

    private static ChatMessageContent Card(string key = "DEMO-12", string title = "The export page will not load") =>
        new($"{key} {title}", null, ["Column: Backlog"], [], TitleLink: new ChatLink(key, $"https://hatch.example/issues/{key}"), TitleType: "bug");

    [Fact]
    public async Task Cards_AreOnePost_ToChatUnfurl_WithTheToken_TheMessage_AndEachCardUnderItsAddress()
    {
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":true}"""));
        var cards = new Dictionary<string, ChatMessageContent> { [One] = Card(), [Two] = Card("HA-3", "A list of runners") };

        await NewProvider(handler, out _).UnfurlAsync(Token, "C1", "1700000000.000100", cards, default);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(("POST", SlackChatProvider.UnfurlEndpoint), (request.Method, request.Url));
        Assert.Equal([$"Bearer {Token}"], handler.AuthorizationHeaders);

        var form = handler.LastForm;
        Assert.Equal("C1", form["channel"]);
        Assert.Equal("1700000000.000100", form["ts"]);

        using var unfurls = JsonDocument.Parse(form["unfurls"]);
        var root = unfurls.RootElement;
        Assert.Equal([One, Two], root.EnumerateObject().Select(p => p.Name));
        foreach (var (address, card) in cards)
        {
            var blocks = root.GetProperty(address).GetProperty("blocks");
            var section = Assert.Single(blocks.EnumerateArray());
            Assert.Equal("section", section.GetProperty("type").GetString());
            Assert.Equal("mrkdwn", section.GetProperty("text").GetProperty("type").GetString());
            Assert.Equal(SlackChatProvider.Format(card, SlackChatProvider.MaxBlockTextLength), section.GetProperty("text").GetProperty("text").GetString());
        }
    }

    [Fact]
    public async Task NoCards_SendNothing()
    {
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":true}"""));

        var outcome = await NewProvider(handler, out _).UnfurlAsync(Token, "C1", "1.5", new Dictionary<string, ChatMessageContent>(), default);

        Assert.Empty(handler.Requests);
        Assert.Equal(ChatUnfurlOutcome.Drawn, outcome);
    }

    [Fact]
    public async Task AnAppWithoutTheScope_IsLoggedByTheCode_AndNothingThrows()
    {
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(HttpStatusCode.OK, """{"ok":false,"error":"missing_scope"}"""));

        await NewProvider(handler, out var log).UnfurlAsync(Token, "C1", "1.5", new Dictionary<string, ChatMessageContent> { [One] = Card() }, default);

        var logged = string.Join("\n", log.Lines);
        Assert.Contains("missing_scope", logged);
        Assert.DoesNotContain(Token, logged);
        Assert.DoesNotContain("The export page", logged);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"ok":true}""", ChatUnfurlOutcome.Drawn)]
    [InlineData(HttpStatusCode.OK, """{"ok":false,"error":"cannot_unfurl_url"}""", ChatUnfurlOutcome.NotShared)]
    [InlineData(HttpStatusCode.OK, """{"ok":false,"error":"missing_scope"}""", ChatUnfurlOutcome.Refused)]
    [InlineData(HttpStatusCode.OK, """{"ok":false,"error":"ratelimited"}""", ChatUnfurlOutcome.Refused)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", ChatUnfurlOutcome.Refused)]
    public async Task WhatSlackAnswered_IsTheOutcome(HttpStatusCode status, string body, ChatUnfurlOutcome expected)
    {
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(status, body));

        var outcome = await NewProvider(handler, out _).UnfurlAsync(
            Token, "C1", "1.5", new Dictionary<string, ChatMessageContent> { [One] = Card() }, default);

        Assert.Equal(expected, outcome);
    }

    private static SlackChatProvider NewProvider(HttpMessageHandler handler, out CapturingLogger log)
    {
        log = new CapturingLogger();

        return new SlackChatProvider(new StubHttpClientFactory(handler), log);
    }

    private sealed class CapturingLogger : ILogger<SlackChatProvider>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }
}
