using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// Uploading a file in Slack's three calls. Nothing here calls Slack;
/// <see cref="StubHttpMessageHandler"/> answers. The upload address takes the
/// file with no token, so each case checks it is nowhere in a log line or a
/// sentence.
/// </summary>
public class SlackChatProviderUploadTests
{
    private const string Token = "xoxb-1111-secretPart";
    private const string Address = "https://files.slack.com/upload/v1/secret-upload-part";
    private const string FileName = "Hatch progress 2026-11-30.pdf";

    private const string MissingScope =
        "the app lacks the files:write permission; paste the new manifest into the app in Slack and install it again";

    private const string Unreachable = "Slack could not be reached; try again";

    private static readonly byte[] Bytes = Encoding.ASCII.GetBytes("%PDF-1.7 the report");

    private static HttpResponseMessage Ok(string body = """{"ok":true}""") => StubHttpMessageHandler.Json(HttpStatusCode.OK, body);

    private static HttpResponseMessage Named(string url = Address) =>
        Ok(JsonSerializer.Serialize(new { ok = true, upload_url = url, file_id = "F0001" }));

    private static HttpResponseMessage Taken() => new(HttpStatusCode.OK) { Content = new StringContent("OK - 19") };

    private static HttpResponseMessage Refused(string code, HttpStatusCode status = HttpStatusCode.OK) =>
        StubHttpMessageHandler.Json(status, JsonSerializer.Serialize(new { ok = false, error = code }));

    private static HttpResponseMessage Throttle(int seconds)
    {
        var response = StubHttpMessageHandler.Json((HttpStatusCode)429, """{"ok":false,"error":"ratelimited"}""");
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        return response;
    }

    [Fact]
    public async Task AFile_IsThreeCalls_TheAddress_TheBytes_AndTheChannel()
    {
        var handler = new StubHttpMessageHandler(Named(), Taken(), Ok());

        var result = await NewProvider(handler, out var log).UploadFileAsync(Token, "C123", FileName, Bytes, default);

        Assert.Equal((ChatSendOutcome.Sent, "F0001"), (result.Outcome, result.MessageId));
        Assert.Equal(
            [SlackChatProvider.GetUploadUrlEndpoint, Address, SlackChatProvider.CompleteUploadEndpoint],
            handler.Requests.Select(r => r.Url));
        Assert.All(handler.Requests, r => Assert.Equal("POST", r.Method));

        var asked = Form(handler.Requests[0]);
        Assert.Equal(["filename", "length"], asked.Keys.Order());
        Assert.Equal(FileName, asked["filename"]);
        Assert.Equal(Bytes.Length.ToString(), asked["length"]);
        Assert.Equal($"Bearer {Token}", handler.Requests[0].Headers["Authorization"]);

        // The bytes as they are, and no token: the address is the credential.
        Assert.Equal(Encoding.ASCII.GetString(Bytes), handler.Requests[1].Body);
        Assert.False(handler.Requests[1].Headers.ContainsKey("Authorization"));

        var completed = Form(handler.Requests[2]);
        // No thread_ts and no initial_comment.
        Assert.Equal(["channel_id", "files"], completed.Keys.Order());
        Assert.Equal("C123", completed["channel_id"]);
        using var files = JsonDocument.Parse(completed["files"]);
        var file = Assert.Single(files.RootElement.EnumerateArray().ToList());
        Assert.Equal(["id", "title"], file.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("F0001", file.GetProperty("id").GetString());
        Assert.Equal(FileName, file.GetProperty("title").GetString());
        Assert.Equal($"Bearer {Token}", handler.Requests[2].Headers["Authorization"]);

        NothingHoldsASecret(result, log);
    }

    [Theory]
    [InlineData("missing_scope", MissingScope)]
    [InlineData("invalid_auth", "Slack did not accept that token; check it was copied whole")]
    [InlineData("channel_not_found", "that channel could not be found")]
    [InlineData("not_in_channel", "the app has not been invited to that channel; in Slack, add Hatch to it")]
    [InlineData("file_uploads_disabled", "Slack refused: file_uploads_disabled")]
    public async Task ARefusal_OfEitherCall_IsTheRoomsAlone(string code, string sentence)
    {
        foreach (var handler in new[]
        {
            new StubHttpMessageHandler(Refused(code)),
            new StubHttpMessageHandler(Named(), Taken(), Refused(code)),
        })
        {
            var result = await NewProvider(handler, out var log).UploadFileAsync(Token, "C1", FileName, Bytes, default);

            // Never the workspace's: a refused file says nothing about whether messages go.
            Assert.Equal((ChatSendOutcome.RoomRefused, sentence), (result.Outcome, result.Sentence));
            NothingHoldsASecret(result, log);
        }
    }

    [Fact]
    public async Task AMissingScope_AtTheFirstCall_SendsNoBytes()
    {
        var handler = new StubHttpMessageHandler(Refused("missing_scope"));

        await NewProvider(handler, out _).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A429_OnAnyCall_IsThrottled_ForAsLongAsSlackAsked(int call)
    {
        HttpResponseMessage[] answers = [Named(), Taken(), Ok()];
        answers[call] = Throttle(42);
        var handler = new StubHttpMessageHandler(answers);

        var result = await NewProvider(handler, out var log).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(ChatSendOutcome.Throttled, result.Outcome);
        Assert.Equal(TimeSpan.FromSeconds(42), result.RetryAfter);
        Assert.Equal(call + 1, handler.Requests.Count);
        NothingHoldsASecret(result, log);
    }

    [Theory]
    [InlineData("ratelimited")]
    [InlineData("rate_limited")]
    public async Task AThrottleCode_IsThrottled(string code)
    {
        var handler = new StubHttpMessageHandler(Refused(code));

        var result = await NewProvider(handler, out _).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(ChatSendOutcome.Throttled, result.Outcome);
    }

    [Theory]
    [InlineData("service_unavailable", HttpStatusCode.OK)]
    [InlineData("internal_error", HttpStatusCode.OK)]
    [InlineData("something_else", HttpStatusCode.BadGateway)]
    public async Task AFailureOnSlacksSide_IsUnreachable(string code, HttpStatusCode status)
    {
        foreach (var handler in new[]
        {
            new StubHttpMessageHandler(Refused(code, status)),
            new StubHttpMessageHandler(Named(), Taken(), Refused(code, status)),
        })
        {
            var result = await NewProvider(handler, out _).UploadFileAsync(Token, "C1", FileName, Bytes, default);

            Assert.Equal((ChatSendOutcome.Unreachable, Unreachable), (result.Outcome, result.Sentence));
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "<html>bad gateway</html>")]
    [InlineData(HttpStatusCode.InternalServerError, """{"ok":false}""")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task AnAnswerWithNoCodeOfItsOwn_IsUnreachable(HttpStatusCode status, string body)
    {
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(status, body));

        var result = await NewProvider(handler, out _).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(ChatSendOutcome.Unreachable, result.Outcome);
    }

    [Theory]
    [InlineData("""{"ok":true,"file_id":"F1"}""")]
    [InlineData("""{"ok":true,"upload_url":"https://files.slack.com/upload/v1/x"}""")]
    public async Task AnAnswerThatNamesNoUpload_IsUnreachable_AndSendsNothing(string body)
    {
        var handler = new StubHttpMessageHandler(Ok(body));

        var result = await NewProvider(handler, out _).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(ChatSendOutcome.Unreachable, result.Outcome);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, ChatSendOutcome.RoomRefused)]
    [InlineData(HttpStatusCode.NotFound, ChatSendOutcome.RoomRefused)]
    [InlineData(HttpStatusCode.Created, ChatSendOutcome.RoomRefused)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ChatSendOutcome.Unreachable)]
    public async Task OnlyA200_TakesTheBytes_AndNothingIsCompletedWithoutIt(HttpStatusCode status, ChatSendOutcome outcome)
    {
        var handler = new StubHttpMessageHandler(Named(), new HttpResponseMessage(status) { Content = new StringContent(Address) }, Ok());

        var result = await NewProvider(handler, out var log).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(2, handler.Requests.Count);
        NothingHoldsASecret(result, log);
    }

    [Theory]
    [InlineData("http://files.slack.com/upload/v1/secret-upload-part")]
    [InlineData("https://files.example/upload/v1/secret-upload-part")]
    [InlineData("https://notslack.com/upload/secret-upload-part")]
    [InlineData("https://slack.com.example/upload/secret-upload-part")]
    [InlineData("https://files.slack.com@evil.example/secret-upload-part")]
    [InlineData("/upload/v1/secret-upload-part")]
    [InlineData("not an address secret-upload-part")]
    public async Task AnAddressThatIsNotSlacksOverHttps_GetsNothing(string address)
    {
        var handler = new StubHttpMessageHandler(Named(address), Taken(), Ok());

        var result = await NewProvider(handler, out var log).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(ChatSendOutcome.RoomRefused, result.Outcome);
        Assert.Single(handler.Requests);
        NothingHoldsASecret(result, log);
    }

    [Theory]
    [InlineData("https://slack.com/upload/secret-upload-part")]
    [InlineData("https://FILES.SLACK.COM/upload/secret-upload-part")]
    public async Task SlacksOwnAddresses_AreTaken(string address)
    {
        var handler = new StubHttpMessageHandler(Named(address), Taken(), Ok());

        var result = await NewProvider(handler, out _).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal(ChatSendOutcome.Sent, result.Outcome);
    }

    [Theory]
    [InlineData(0, typeof(HttpRequestException))]
    [InlineData(1, typeof(HttpRequestException))]
    [InlineData(1, typeof(TaskCanceledException))]
    [InlineData(2, typeof(TaskCanceledException))]
    public async Task ADeadNetwork_OnAnyCall_IsUnreachable_AndNeverThrows(int call, Type error)
    {
        var handler = new FailingAt(call, (Exception)Activator.CreateInstance(error, $"failed calling {Address} with {Token}")!,
            Named(), Taken(), Ok());

        var result = await NewProvider(handler, out var log).UploadFileAsync(Token, "C1", FileName, Bytes, default);

        Assert.Equal((ChatSendOutcome.Unreachable, Unreachable), (result.Outcome, result.Sentence));
        NothingHoldsASecret(result, log);
    }

    private static Dictionary<string, string> Form(RecordedRequest request) => request.Body
        .Split('&')
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    private static void NothingHoldsASecret(ChatSendResult result, CapturingLogger log)
    {
        foreach (var text in log.Lines.Append(result.Sentence ?? ""))
        {
            Assert.DoesNotContain("secret-upload-part", text);
            Assert.DoesNotContain(Token, text);
        }
    }

    private static SlackChatProvider NewProvider(HttpMessageHandler handler, out CapturingLogger log)
    {
        log = new CapturingLogger();

        return new SlackChatProvider(new StubHttpClientFactory(handler), log);
    }

    /// <summary>Answers in turn, but throws on the call numbered <paramref name="failing"/>.</summary>
    private sealed class FailingAt(int failing, Exception error, params HttpResponseMessage[] answers) : HttpMessageHandler
    {
        private int next;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var call = next++;

            return call == failing ? Task.FromException<HttpResponseMessage>(error) : Task.FromResult(answers[call]);
        }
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
