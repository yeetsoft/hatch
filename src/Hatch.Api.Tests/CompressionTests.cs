using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Hatch.Api.Common;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using QuartzLogProvider = Quartz.Logging.LogProvider;

namespace Hatch.Api.Tests;

/// <summary>
/// HA-3217: the API compresses what a client accepts, and what carries a secret
/// or is a file is left exactly as it was.
///
/// <para>One real host over a scratch database holding a seeded board and a
/// scratch web root with a script, a stylesheet, an image and a vector drawing
/// big enough to be worth compressing. The client has no automatic
/// decompression, so the header and the bytes are what a case reads.</para>
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class CompressionTests(CompressionFixture fixture) : IClassFixture<CompressionFixture>
{
    private static async Task<(HttpResponseMessage Response, byte[] Bytes)> GetAsync(HttpClient client, string path, string? acceptEncoding, string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (acceptEncoding is not null) request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        if (ifNoneMatch is not null) request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        var response = await client.SendAsync(request);
        return (response, await response.Content.ReadAsByteArrayAsync());
    }

    private static byte[] Decode(string encoding, byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using Stream decoder = encoding == "br" ? new BrotliStream(input, CompressionMode.Decompress) : new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        decoder.CopyTo(output);
        return output.ToArray();
    }

    [SkippableTheory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task TheBoardIsCompressedAndDecodesToThePlainAnswer(string encoding)
    {
        fixture.SkipIfUnavailable();
        var plain = await GetAsync(fixture.Client, "/api/board", null);
        var packed = await GetAsync(fixture.Client, "/api/board", encoding);

        Assert.Equal(HttpStatusCode.OK, packed.Response.StatusCode);
        Assert.Equal(encoding, Assert.Single(packed.Response.Content.Headers.ContentEncoding));
        Assert.Equal(plain.Bytes, Decode(encoding, packed.Bytes));
        Assert.True(packed.Bytes.Length < plain.Bytes.Length / 5,
            $"{encoding} sent {packed.Bytes.Length} bytes for a plain answer of {plain.Bytes.Length}");
        Assert.Contains("Accept-Encoding", packed.Response.Headers.Vary);
        Assert.True(packed.Response.Headers.Contains("Hatch-Revision"));
        Assert.Equal(plain.Response.Headers.CacheControl?.ToString(), packed.Response.Headers.CacheControl?.ToString());
    }

    /// <summary>What a browser sends names both at the same weight, and the board answer is far smaller under gzip: gzip is the one chosen.</summary>
    [SkippableFact]
    public async Task ABrowsersOwnHeaderGetsGzip()
    {
        fixture.SkipIfUnavailable();
        var packed = await GetAsync(fixture.Client, "/api/board", "gzip, deflate, br, zstd");
        var plain = await GetAsync(fixture.Client, "/api/board", null);

        Assert.Equal("gzip", Assert.Single(packed.Response.Content.Headers.ContentEncoding));
        Assert.True(packed.Bytes.Length < plain.Bytes.Length / 10,
            $"gzip sent {packed.Bytes.Length} bytes for a plain answer of {plain.Bytes.Length}");
    }

    [SkippableFact]
    public async Task AClientThatDoesNotAskGetsThePlainBytes()
    {
        fixture.SkipIfUnavailable();
        var first = await GetAsync(fixture.Client, "/api/board", null);
        var identity = await GetAsync(fixture.Client, "/api/board", "identity");

        foreach (var (response, bytes) in new[] { first, identity })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty(response.Content.Headers.ContentEncoding);
            Assert.True(bytes.Length > 20_000, "the seeded board is big enough to matter");
            Assert.True(response.Headers.Contains("Hatch-Revision"));
        }

        Assert.Equal(first.Bytes, identity.Bytes);
        Assert.Equal("application/json", first.Response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableTheory]
    [InlineData("/assets/big-ABC123.js", "br")]
    [InlineData("/assets/big-ABC123.js", "gzip")]
    [InlineData("/assets/index-ABC123.css", "br")]
    [InlineData("/assets/logo-ABC123.svg", "gzip")]
    [InlineData("/manifest.webmanifest", "br")]
    public async Task TheStaticBundleIsCompressed(string path, string encoding)
    {
        fixture.SkipIfUnavailable();
        var plain = await GetAsync(fixture.Client, path, null);
        var packed = await GetAsync(fixture.Client, path, encoding);

        Assert.Equal(HttpStatusCode.OK, packed.Response.StatusCode);
        Assert.Equal(encoding, Assert.Single(packed.Response.Content.Headers.ContentEncoding));
        Assert.Equal(plain.Bytes, Decode(encoding, packed.Bytes));
        Assert.Contains("Accept-Encoding", packed.Response.Headers.Vary);
        Assert.Equal(plain.Response.Headers.CacheControl?.ToString(), packed.Response.Headers.CacheControl?.ToString());
        Assert.Equal(plain.Response.Content.Headers.ContentType?.MediaType, packed.Response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task AnImageIsNotCompressedAgain()
    {
        fixture.SkipIfUnavailable();
        var plain = await GetAsync(fixture.Client, "/assets/pic-ABC123.png", null);
        var packed = await GetAsync(fixture.Client, "/assets/pic-ABC123.png", "br, gzip");

        Assert.Equal(HttpStatusCode.OK, packed.Response.StatusCode);
        Assert.Empty(packed.Response.Content.Headers.ContentEncoding);
        Assert.Equal(plain.Bytes, packed.Bytes);
    }

    [SkippableFact]
    public async Task TheIndexStillAnswersNotModifiedToItsEtagUnderAcceptEncoding()
    {
        fixture.SkipIfUnavailable();
        var first = await GetAsync(fixture.Client, "/", "gzip");
        var etag = first.Response.Headers.ETag?.ToString();

        Assert.Equal(HttpStatusCode.OK, first.Response.StatusCode);
        Assert.NotNull(etag);
        Assert.Equal("no-cache", first.Response.Headers.CacheControl?.ToString());

        var again = await GetAsync(fixture.Client, "/", "gzip", etag);
        Assert.Equal(HttpStatusCode.NotModified, again.Response.StatusCode);
        Assert.Empty(again.Bytes);
    }

    /// <summary>Each answer that carries a secret, reached over the wire with a client that accepts everything. Some of these answer a refusal on this host and that is fine: none may carry an encoding.</summary>
    [SkippableTheory]
    [InlineData("POST", "/api/runners")]
    [InlineData("POST", "/api/runners/anything/rotate")]
    [InlineData("POST", "/api/hatch/runners")]
    [InlineData("GET", "/api/settings/credentials/claude")]
    [InlineData("GET", "/api/settings/claude-token")]
    [InlineData("POST", "/api/auth/invites")]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("GET", "/api/auth/grants")]
    [InlineData("POST", "/api/auth/redeem")]
    [InlineData("POST", "/api/me/chat/links")]
    [InlineData("POST", "/api/me/chat/links/confirm")]
    [InlineData("GET", "/auth/")]
    [InlineData("GET", "/auth/assets/shell-ABC123.js")]
    [InlineData("GET", "/apps/auth/assets/shell-ABC123.js")]
    public async Task ARouteThatCarriesASecretIsNeverCompressed(string method, string path)
    {
        fixture.SkipIfUnavailable();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "br, gzip");
        if (method == "POST") request.Content = JsonContent.Create(new { name = "a-fresh-runner", code = "x" });

        using var response = await fixture.Client.SendAsync(request);

        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    [SkippableFact]
    public async Task MintingARunnerAnswersItsSecretInPlainBytes()
    {
        fixture.SkipIfUnavailable();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runners") { Content = JsonContent.Create(new CreateRunnerRequest("compression-probe")) };
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "br, gzip");

        using var response = await fixture.Client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        Assert.Empty(response.Content.Headers.ContentEncoding);
        Assert.Contains("hatch_ak_", body);

        using var rotate = new HttpRequestMessage(HttpMethod.Post, "/api/runners/compression-probe/rotate");
        rotate.Headers.TryAddWithoutValidation("Accept-Encoding", "br, gzip");
        using var rotated = await fixture.Client.SendAsync(rotate);
        var rotatedBody = await rotated.Content.ReadAsStringAsync();

        Assert.True(rotated.IsSuccessStatusCode, $"{(int)rotated.StatusCode}: {rotatedBody}");
        Assert.Empty(rotated.Content.Headers.ContentEncoding);
        Assert.Contains("hatch_ak_", rotatedBody);
    }

    /// <summary>
    /// The wire cases above can pass on a refusal. This one cannot: every action
    /// that answers a secret carries the marker on the endpoint the host routes to.
    /// </summary>
    [SkippableTheory]
    [InlineData("RunnersController", "CreateRunner")]
    [InlineData("RunnersController", "RotateRunner")]
    [InlineData("SettingsController", "GetCredential")]
    [InlineData("SettingsController", "GetClaudeToken")]
    [InlineData("AuthController", "CreateInvite")]
    [InlineData("MeChatController", "PostLink")]
    [InlineData("MeChatController", "ConfirmLink")]
    public void EveryActionThatAnswersASecretIsMarked(string controller, string action)
    {
        fixture.SkipIfUnavailable();
        var endpoints = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        var found = endpoints
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is { } d && d.ControllerTypeInfo.Name == controller && d.ActionName == action)
            .ToList();

        Assert.NotEmpty(found);
        Assert.All(found, e => Assert.NotNull(e.Metadata.GetMetadata<NeverCompressedAttribute>()));
    }

    [SkippableFact]
    public async Task AFileAnswerFromAControllerIsNotCompressed()
    {
        fixture.SkipIfUnavailable();
        // The runner download is a File(...) answer under a controller.
        var (response, _) = await GetAsync(fixture.Client, "/api/runner/download/win-x64", "br, gzip");

        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    [SkippableFact]
    public async Task ARefusalReadsAsPlainAsEver()
    {
        fixture.SkipIfUnavailable();
        var plain = await GetAsync(fixture.Client, "/api/no-such-route", null);
        var packed = await GetAsync(fixture.Client, "/api/no-such-route", "br, gzip");

        Assert.Equal(HttpStatusCode.NotFound, packed.Response.StatusCode);
        Assert.Empty(packed.Response.Content.Headers.ContentEncoding);
        Assert.Equal(plain.Bytes, packed.Bytes);
    }
}

/// <summary>The scratch pair, a seeded board and a scratch web root, shared by every case in <see cref="CompressionTests"/>.</summary>
public sealed class CompressionFixture : IAsyncLifetime
{
    private string? hatch;
    private string? quartz;
    private string? webRoot;
    private MinimalFactory? factory;

    public HttpClient Client { get; private set; } = null!;

    public IServiceProvider Services => factory!.Services;

    public void SkipIfUnavailable() => Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

    public async Task InitializeAsync()
    {
        if (!HatchDatabase.Available) return;

        (hatch, quartz) = await MinimalDatabases.CreateAsync();
        await MinimalDatabases.MigrateAsync(hatch);
        webRoot = WriteWebRoot();

        QuartzLogProvider.SetCurrentLogProvider(null);
        // A frozen clock: the board answers some numbers by the hour, and two reads a moment apart
        // must be the same bytes for "decodes to the plain answer" to mean anything.
        var frozen = new FakeTimeProvider(DateTimeOffset.UtcNow);
        factory = new MinimalFactory(hatch, quartz, new CapturedLogs(), webRoot, services: s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(frozen);
        });
        // No automatic decompression: what the header says and the bytes are what a case reads.
        Client = factory.CreateClient();

        await SeedBoardAsync();
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (factory is not null) await factory.DisposeAsync();
        QuartzLogProvider.SetCurrentLogProvider(null);
        if (hatch is not null && quartz is not null) await MinimalDatabases.DropAsync(hatch, quartz);
        if (webRoot is not null)
        {
            try { Directory.Delete(Path.GetDirectoryName(webRoot)!, recursive: true); } catch { /* best effort */ }
        }
    }

    private async Task SeedBoardAsync()
    {
        using var created = await Client.PostAsJsonAsync("/api/projects", new ProjectCreateRequest("CMP", "Compression"));
        var project = await created.Content.ReadFromJsonAsync<ProjectDto>()
            ?? throw new InvalidOperationException("no project came back");

        for (var i = 0; i < 300; i++)
        {
            using var issue = await Client.PostAsJsonAsync("/api/issues", new IssueCreateRequest(
                project.Id, "task", $"Ticket number {i} about something a person would read",
                $"Description {i}: the board draws every card with its title, its status and its people.", null, null, null));
            Assert.True(issue.IsSuccessStatusCode, await issue.Content.ReadAsStringAsync());
        }
    }

    /// <summary>A scratch web root: the board's bundle with a script and a stylesheet worth compressing, a drawing, an image that is already compressed, the manifest, and the sign-in shell.</summary>
    private static string WriteWebRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hatch-compression-{Guid.NewGuid():N}", "wwwroot");
        var board = Path.Combine(root, "apps", "hatch");
        Directory.CreateDirectory(Path.Combine(board, "assets"));

        File.WriteAllText(Path.Combine(board, "index.html"), "<!doctype html><title>the board</title>" + new string('x', 2_000));
        File.WriteAllText(Path.Combine(board, "assets", "big-ABC123.js"), Filler("function card(i){return i+1;}\n", 50_000));
        File.WriteAllText(Path.Combine(board, "assets", "index-ABC123.css"), Filler(".card{margin:0 auto;color:#123456}\n", 50_000));
        File.WriteAllText(Path.Combine(board, "assets", "logo-ABC123.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\">" + Filler("<path d=\"M0 0L10 10\"/>", 50_000) + "</svg>");
        File.WriteAllBytes(Path.Combine(board, "assets", "pic-ABC123.png"), new Random(3217).GetItems((byte[])[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 250, 251, 252, 253, 254, 255], 50_000));
        File.WriteAllText(Path.Combine(board, "manifest.webmanifest"), """{"name":"Hatch","id":"/","start_url":"/","scope":"/","description":"%s"}""".Replace("%s", new string('d', 3_000)));

        var signIn = Path.Combine(root, "apps", "auth");
        Directory.CreateDirectory(Path.Combine(signIn, "assets"));
        File.WriteAllText(Path.Combine(signIn, "index.html"), "the sign-in shell");
        File.WriteAllText(Path.Combine(signIn, "assets", "shell-ABC123.js"), Filler("function signIn(){}\n", 50_000));

        var runner = Path.Combine(root, "hatch-runner", "win-x64");
        Directory.CreateDirectory(runner);
        File.WriteAllText(Path.Combine(runner, "hatch.exe"), "not a real binary");
        return root;
    }

    private static string Filler(string unit, int bytes)
    {
        var text = new StringBuilder(bytes + unit.Length);
        while (text.Length < bytes) text.Append(unit);
        return text.ToString();
    }
}
