using System.Net;
using System.Net.Http.Headers;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Chat;

/// <summary>A thread's file is read from Slack's own address, with the token, and never past the cap.</summary>
public class SlackChatProviderDownloadTests
{
    private const string Token = "xoxb-1111-acmeSecretPart";
    private const string Address = "https://files.slack.com/files-pri/T1-F1/secret-file-part.png";
    private static readonly byte[] Bytes = [1, 2, 3, 4];

    [Fact]
    public async Task SlacksOwnFile_IsReadWithTheToken()
    {
        var handler = new StubHttpMessageHandler(Answer(HttpStatusCode.OK, new ByteArrayContent(Bytes)));

        var result = await NewProvider(handler, out _).DownloadFileAsync(Token, Address, default);

        Assert.Equal(Bytes, result.Bytes);
        Assert.Null(result.Refusal);
        Assert.Equal(("GET", Address), (handler.Requests[0].Method, handler.Requests[0].Url));
        Assert.Equal([$"Bearer {Token}"], handler.AuthorizationHeaders);
    }

    [Theory]
    [InlineData("https://files.example.test/secret-file-part.png")]
    [InlineData("https://slack.com.example.test/secret-file-part.png")]
    [InlineData("http://files.slack.com/secret-file-part.png")]
    [InlineData("secret-file-part.png")]
    public async Task AnAddressThatIsNotSlacks_IsSentNothing(string address)
    {
        var handler = new StubHttpMessageHandler(Answer(HttpStatusCode.OK, new ByteArrayContent(Bytes)));

        var result = await NewProvider(handler, out var log).DownloadFileAsync(Token, address, default);

        Assert.Null(result.Bytes);
        Assert.NotNull(result.Refusal);
        Assert.Empty(handler.Requests);
        NothingHoldsASecret(result, log);
    }

    [Theory]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AnAnswerThatIsNot200_IsRefused(HttpStatusCode status)
    {
        var handler = new StubHttpMessageHandler(Answer(status, new ByteArrayContent(Bytes)));

        var result = await NewProvider(handler, out var log).DownloadFileAsync(Token, Address, default);

        Assert.Null(result.Bytes);
        Assert.NotNull(result.Refusal);
        NothingHoldsASecret(result, log);
    }

    [Fact]
    public async Task ADeclaredLengthOverTheCap_IsRefused_BeforeTheBodyIsRead()
    {
        var content = new ByteArrayContent(Bytes);
        content.Headers.ContentLength = AttachmentLimit.MaxBytes + 1L;

        var result = await NewProvider(new Unbuffered(content), out _).DownloadFileAsync(Token, Address, default);

        Assert.Equal((null, AttachmentLimit.TooLarge), (result.Bytes, result.Refusal));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task ABodyWithNoDeclaredLength_IsCountedAsItArrives(int over, bool taken)
    {
        var content = new StreamContent(new Unseekable(new byte[AttachmentLimit.MaxBytes + over]));
        Assert.Null(content.Headers.ContentLength);

        var result = await NewProvider(new Unbuffered(content), out _).DownloadFileAsync(Token, Address, default);

        Assert.Equal(taken ? null : AttachmentLimit.TooLarge, result.Refusal);
        Assert.Equal(taken ? AttachmentLimit.MaxBytes : null, result.Bytes?.Length);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task ADeadNetwork_IsRefused_AndNeverThrows(Type error)
    {
        var thrown = (Exception)Activator.CreateInstance(error, $"failed calling {Address} with {Token}")!;

        var result = await NewProvider(new Failing(thrown), out var log).DownloadFileAsync(Token, Address, default);

        Assert.Null(result.Bytes);
        NothingHoldsASecret(result, log);
    }

    [Fact]
    public async Task TheCallersCancellation_IsNotSwallowed()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            NewProvider(new Failing(new TaskCanceledException()), out _).DownloadFileAsync(Token, Address, cancelled.Token));
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, HttpContent content)
    {
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return new HttpResponseMessage(status) { Content = content };
    }

    private static void NothingHoldsASecret(ChatFileDownload result, CapturingLogger log)
    {
        foreach (var text in log.Lines.Append(result.Refusal ?? ""))
        {
            Assert.DoesNotContain("secret-file-part", text);
            Assert.DoesNotContain(Token, text);
        }
    }

    private static SlackChatProvider NewProvider(HttpMessageHandler handler, out CapturingLogger log)
    {
        log = new CapturingLogger();

        return new SlackChatProvider(new StubHttpClientFactory(handler), log);
    }

    /// <summary>Answers with a body nothing has read yet, as a real connection does.</summary>
    private sealed class Unbuffered(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    private sealed class Failing(Exception error) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromException<HttpResponseMessage>(error);
    }

    /// <summary>A stream that cannot say how long it is.</summary>
    private sealed class Unseekable(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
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
