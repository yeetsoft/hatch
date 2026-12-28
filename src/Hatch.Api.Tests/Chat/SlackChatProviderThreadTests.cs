using System.Net;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The two calls that read the thread a mention is in and link back to it, against a stub that answers
/// as Slack does. No message's text and no token is in a sentence or a log line.
/// </summary>
public class SlackChatProviderThreadTests
{
    private const string Token = "xoxb-1234-secret-value";

    // ---- conversations.replies ----

    [Fact]
    public async Task AThread_IsAskedForUpToTheMention_InAPostBody()
    {
        var handler = Stub(Ok("""{"ok":true,"messages":[]}"""));

        var read = await Read(handler);

        Assert.Null(read.Parent);
        Assert.Null(read.Refusal);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://slack.com/api/conversations.replies", request.Url);
        Assert.Equal(new Dictionary<string, string>
        {
            ["channel"] = "C1", ["ts"] = "1.1", ["latest"] = "1.9", ["inclusive"] = "false", ["limit"] = "200",
        }, handler.LastForm);
        Assert.Equal($"Bearer {Token}", Assert.Single(handler.AuthorizationHeaders));
    }

    [Fact]
    public async Task EveryPageIsRead_AndARepeatedFirstMessageIsKeptOnce()
    {
        var handler = Stub(
            Ok("""{"ok":true,"messages":[{"ts":"1.1","user":"U1","text":"first"},{"ts":"1.2","user":"U2","text":"two"}],"response_metadata":{"next_cursor":"page2"}}"""),
            Ok("""{"ok":true,"messages":[{"ts":"1.1","user":"U1","text":"first"},{"ts":"1.3","user":"U3","text":"three"}],"response_metadata":{"next_cursor":""}}"""));

        var read = await Read(handler);

        Assert.Equal("first", read.Parent!.Text);
        Assert.Equal(["two", "three"], read.Replies.Select(r => r.Text));
        Assert.Equal(["U2", "U3"], read.Replies.Select(r => r.AuthorId));
        Assert.Equal("page2", handler.LastForm["cursor"]);
    }

    [Fact]
    public async Task AThreadOfManyPages_StopsAtFive()
    {
        var pages = Enumerable.Range(1, 6)
            .Select(i => Ok($$$"""{"ok":true,"messages":[],"response_metadata":{"next_cursor":"page{{{i}}}"}}"""))
            .ToArray();
        var handler = Stub(pages);

        await Read(handler);

        Assert.Equal(5, handler.Requests.Count);
    }

    [Theory]
    [InlineData("\"user\":\"U2\"", true)]
    [InlineData("\"user\":\"U2\",\"subtype\":\"file_share\"", true)]
    [InlineData("\"user\":\"U2\",\"subtype\":\"thread_broadcast\"", true)]
    [InlineData("\"user\":\"U2\",\"subtype\":\"me_message\"", true)]
    [InlineData("\"user\":\"U2\",\"bot_id\":\"B1\"", false)]
    [InlineData("\"subtype\":\"bot_message\"", false)]
    [InlineData("\"user\":\"U2\",\"subtype\":\"channel_join\"", false)]
    [InlineData("\"subtype\":\"tombstone\"", false)]
    public async Task OnlyWhatPeopleReplied_IsKept(string fields, bool kept)
    {
        var handler = Stub(Ok($$"""{"ok":true,"messages":[{"ts":"1.2",{{fields}},"text":"two"}]}"""));

        var read = await Read(handler);

        Assert.Equal(kept ? 1 : 0, read.Replies.Count);
    }

    [Fact]
    public async Task TheFirstMessage_IsKeptWhoeverWroteIt_AndADeletedOneIsEmpty()
    {
        var bot = await Read(Stub(Ok("""{"ok":true,"messages":[{"ts":"1.1","bot_id":"B1","subtype":"bot_message","text":"deploy failed"}]}""")));
        var gone = await Read(Stub(Ok("""{"ok":true,"messages":[{"ts":"1.1","subtype":"tombstone","text":"This message was deleted."}]}""")));

        Assert.Equal("deploy failed", bot.Parent!.Text);
        Assert.Equal("", bot.Parent.AuthorId);
        Assert.Equal("", gone.Parent!.Text);
    }

    [Theory]
    [InlineData("UBOT", "ask @U2 & <b>", new[] { "U2" })]
    [InlineData(null, "@UBOT ask @U2 & <b>", new[] { "UBOT", "U2" })]
    public async Task MarkupIsUndone_AndOnlyTheAppsMentionGoes(string? app, string plain, string[] members)
    {
        var handler = Stub(Ok("""{"ok":true,"messages":[{"ts":"1.1","user":"U1","text":"<@UBOT> ask <@U2> &amp; &lt;b&gt;"}]}"""));

        var read = await NewProvider(handler, out _).ReadThreadAsync(Token, "C1", "1.1", "1.9", app, default);

        Assert.Equal(plain, read.Parent!.Text);
        Assert.Equal(members, read.Parent.Members);
    }

    [Fact]
    public async Task FilesAreListed_AndOneWithNothingToReadIsSkipped()
    {
        var handler = Stub(Ok("""
            {"ok":true,"messages":[{"ts":"1.1","user":"U1","subtype":"file_share","text":"","files":[
              {"id":"F1","name":"shot.png","mimetype":"image/png","url_private":"https://files.example.test/a","url_private_download":"https://files.example.test/a/download"},
              {"id":"F2","url_private":"https://files.example.test/b"},
              {"id":"F3","name":"gone.png"},
              {"name":"noid.png","url_private":"https://files.example.test/c"}]}]}
            """));

        var read = await Read(handler);

        Assert.Equal(
        [
            new ChatThreadFile("F1", "shot.png", "image/png", "https://files.example.test/a/download"),
            new ChatThreadFile("F2", "F2", null, "https://files.example.test/b"),
        ], read.Parent!.Files);
    }

    [Fact]
    public async Task AMissingScope_IsASentence()
    {
        var handler = Stub(Ok("""{"ok":false,"error":"missing_scope"}"""));

        var read = await NewProvider(handler, out var logs).ReadThreadAsync(Token, "C1", "1.1", "1.9", null, default);

        Assert.Null(read.Parent);
        Assert.Empty(read.Replies);
        Assert.Contains("permission", read.Refusal);
        Assert.DoesNotContain("xoxb", read.Refusal);
        Assert.DoesNotContain(logs.Messages, line => line.Contains("secret-value"));
    }

    [Fact]
    public void AThreadPostPrintsWithoutItsTextOrFiles()
    {
        var post = new ChatThreadPost("U1", "a private thought", [], [new ChatThreadFile("F1", "secret.png", null, "u")]);

        var text = post.ToString();

        Assert.DoesNotContain("private", text);
        Assert.DoesNotContain("secret", text);
        Assert.Contains("U1", text);
    }

    // ---- conversations.replies, one message ----

    [Fact]
    public async Task AMessage_IsAskedForByItsOwnTs_InAPostBody()
    {
        var handler = Stub(Ok("""{"ok":true,"messages":[{"ts":"1.1","user":"U1","text":"hi"}]}"""));

        var read = await ReadMessage(handler);

        Assert.Equal("hi", read.Text);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://slack.com/api/conversations.replies", request.Url);
        Assert.Equal(new Dictionary<string, string>
        {
            ["channel"] = "C1", ["ts"] = "1.1", ["oldest"] = "1.1", ["latest"] = "1.1", ["inclusive"] = "true", ["limit"] = "1",
        }, handler.LastForm);
    }

    [Fact]
    public async Task AMessage_CarriesItsOwnThread_OrItsOwnTsWhereItHasNone()
    {
        var inThread = await ReadMessage(Stub(Ok("""{"ok":true,"messages":[{"ts":"1.1","thread_ts":"0.9","user":"U1","text":"hi"}]}""")));
        var alone = await ReadMessage(Stub(Ok("""{"ok":true,"messages":[{"ts":"1.1","user":"U1","text":"hi"}]}""")));

        Assert.Equal("0.9", inThread.ThreadId);
        Assert.Equal("1.1", alone.ThreadId);
    }

    [Fact]
    public async Task TheReactionsAreNamed()
    {
        var handler = Stub(Ok("""
            {"ok":true,"messages":[{"ts":"1.1","user":"U1","text":"hi","reactions":[{"name":"ticket","count":1},{"name":"white_check_mark","count":2}]}]}
            """));

        var read = await ReadMessage(handler);

        Assert.Equal(["ticket", "white_check_mark"], read.Reactions);
    }

    [Fact]
    public async Task AMessageMissingFromTheAnswer_IsRefused()
    {
        var handler = Stub(Ok("""{"ok":true,"messages":[{"ts":"9.9","user":"U1","text":"other"}]}"""));

        var read = await ReadMessage(handler);

        Assert.NotNull(read.Refusal);
    }

    [Fact]
    public async Task AMissingScope_OnAMessageRead_IsASentence()
    {
        var handler = Stub(Ok("""{"ok":false,"error":"missing_scope"}"""));

        var read = await NewProvider(handler, out var logs).ReadMessageAsync(Token, "C1", "1.1", null, default);

        Assert.Contains("permission", read.Refusal);
        Assert.DoesNotContain("xoxb", read.Refusal);
        Assert.DoesNotContain(logs.Messages, line => line.Contains("secret-value"));
    }

    // ---- chat.getPermalink ----

    [Fact]
    public async Task APermalink_IsAskedForByChannelAndMessage()
    {
        var handler = Stub(Ok("""{"ok":true,"permalink":"https://chat.example.test/archives/C1/p11"}"""));

        var found = await NewProvider(handler, out _).GetPermalinkAsync(Token, "C1", "1.1", default);

        Assert.Equal("https://chat.example.test/archives/C1/p11", found.Url);
        Assert.Null(found.Refusal);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://slack.com/api/chat.getPermalink", request.Url);
        Assert.Equal(new Dictionary<string, string> { ["channel"] = "C1", ["message_ts"] = "1.1" }, handler.LastForm);
    }

    [Fact]
    public async Task ARefusedPermalink_HasNoAddress()
    {
        var handler = Stub(Ok("""{"ok":false,"error":"message_not_found"}"""));

        var found = await NewProvider(handler, out _).GetPermalinkAsync(Token, "C1", "1.1", default);

        Assert.Null(found.Url);
        Assert.NotNull(found.Refusal);
    }

    // ---- helpers ----

    private static Task<ChatThreadRead> Read(StubHttpMessageHandler handler) =>
        NewProvider(handler, out _).ReadThreadAsync(Token, "C1", "1.1", "1.9", "UBOT", default);

    private static Task<ChatMessageRead> ReadMessage(StubHttpMessageHandler handler) =>
        NewProvider(handler, out _).ReadMessageAsync(Token, "C1", "1.1", null, default);

    private static StubHttpMessageHandler Stub(params HttpResponseMessage[] responses) => new(responses);

    private static HttpResponseMessage Ok(string json) => StubHttpMessageHandler.Json(HttpStatusCode.OK, json);

    private static SlackChatProvider NewProvider(HttpMessageHandler handler, out CapturedLogs logs)
    {
        logs = new CapturedLogs();

        return new SlackChatProvider(new StubHttpClientFactory(handler), new LoggerFactory([logs]).CreateLogger<SlackChatProvider>());
    }
}
