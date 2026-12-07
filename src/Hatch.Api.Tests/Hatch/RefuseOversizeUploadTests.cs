using System.Net;
using System.Net.Http.Headers;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using QuartzLogProvider = Quartz.Logging.LogProvider;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="RefuseOversizeUploadAttribute"/>: an upload cut off for its size
/// is answered with the one sentence, and any other failed read is left to model
/// binding. The filter alone first, then both upload routes on a real server,
/// since the in-memory test server enforces no body limit.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class RefuseOversizeUploadTests(RefuseOversizeUploadFixture fixture) : IClassFixture<RefuseOversizeUploadFixture>
{
    private const int FarOver = 30 * 1024 * 1024;

    [Fact]
    public async Task ABodyCutOffForItsSizeIsAnsweredWithTheSentence_AndGoesNoFurther()
    {
        var (context, ran) = await RunFilterAsync(
            new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));

        var refusal = Assert.IsType<BadRequestObjectResult>(context.Result);
        Assert.Equal(AttachmentLimit.TooLarge, refusal.Value);
        Assert.False(ran);
    }

    [Fact]
    public async Task AnyOtherFailedReadIsLeftToModelBinding()
    {
        var (context, ran) = await RunFilterAsync(new IOException("the connection dropped"));

        Assert.Null(context.Result);
        Assert.True(ran);
    }

    [SkippableTheory]
    [InlineData("/api/attachments")]
    [InlineData("/api/issues/AER-1/attachments")]
    public async Task AFileFarOverTheLimitIsRefusedPlainly_AndNothingIsStored(string route)
    {
        fixture.SkipIfUnavailable();

        var file = new ByteArrayContent(new byte[FarOver]);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var request = new HttpRequestMessage(HttpMethod.Post, route)
        {
            Content = new MultipartFormDataContent { { file, "file", "big.bin" } },
        };

        // So the client hears the refusal before it sends the body: without it
        // the send can fail on the closed connection first.
        request.Headers.ExpectContinue = true;

        using var response = await fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(AttachmentLimit.TooLarge, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await fixture.AttachmentCountAsync());
    }

    [SkippableTheory]
    [InlineData("/api/attachments")]
    [InlineData("/api/issues/AER-1/attachments")]
    public async Task AMalformedFormIsStillABadRequest(string route)
    {
        fixture.SkipIfUnavailable();

        var content = new StringContent("--x\r\nnot a part");
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=x");

        using var response = await fixture.Client.PostAsync(route, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(AttachmentLimit.TooLarge, await response.Content.ReadAsStringAsync());
    }

    private static async Task<(ResourceExecutingContext Context, bool Ran)> RunFilterAsync(Exception thrown)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = HttpMethods.Post;
        http.Request.ContentType = "multipart/form-data; boundary=x";
        http.Request.Body = new ThrowingStream(thrown);

        var context = new ResourceExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(),
            new List<IValueProviderFactory>());

        var ran = false;
        await new RefuseOversizeUploadAttribute().OnResourceExecutionAsync(context, () =>
        {
            ran = true;
            return Task.FromResult(new ResourceExecutedContext(context, context.Filters));
        });

        return (context, ran);
    }

    /// <summary>A request body that fails the first time it is read.</summary>
    private sealed class ThrowingStream(Exception thrown) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw thrown;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(thrown);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(thrown);

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>
/// The scratch databases and the one real host, on a loopback port with the wall
/// off, that the server cases of <see cref="RefuseOversizeUploadTests"/> share.
/// </summary>
public sealed class RefuseOversizeUploadFixture : IAsyncLifetime
{
    private readonly CapturedLogs logs = new();

    private string? hatch;
    private string? quartz;
    private MinimalFactory? factory;

    public HttpClient Client { get; private set; } = null!;

    public void SkipIfUnavailable() => Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

    public async Task<int> AttachmentCountAsync()
    {
        await using var scope = factory!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<HatchContext>().Attachments.CountAsync();
    }

    public async Task InitializeAsync()
    {
        if (!HatchDatabase.Available) return;

        (hatch, quartz) = await MinimalDatabases.CreateAsync();
        await MinimalDatabases.MigrateAsync(hatch);

        // Quartz keeps its logging provider in a static bound to whichever
        // host built a scheduler first - see MinimalStartupTests for why this
        // is cleared on the way in as well as on the way out.
        QuartzLogProvider.SetCurrentLogProvider(null);

        factory = new MinimalFactory(hatch, quartz, logs);
        factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        factory.StartServer();

        var address = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        // The wait for "100 Continue" is a second by default, after which the
        // body is sent anyway; a slow machine is given longer to answer.
        Client = new HttpClient(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(30) })
        {
            BaseAddress = new Uri(address),
        };
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (factory is not null)
        {
            await FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>());
            await factory.DisposeAsync();
        }
        QuartzLogProvider.SetCurrentLogProvider(null);

        if (hatch is not null && quartz is not null) await MinimalDatabases.DropAsync(hatch, quartz);
    }
}
