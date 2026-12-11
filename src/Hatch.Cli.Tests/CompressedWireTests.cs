using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>
/// HA-3217: the client asks for brotli and gzip and reads both, over a real
/// socket and the real handler it builds for itself - not a fake wire, which
/// would hand it already-decoded text and prove nothing. The same handler is
/// what the trimmed single-file binary ships with, and decompression is
/// the framework's own streams.
/// </summary>
public sealed class CompressedWireTests
{
    private static readonly string Plain = "[" + string.Join(",", Enumerable.Range(0, 400).Select(i => $"\"ticket number {i} with its text\"")) + "]";

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    [InlineData("")]
    public async Task TheQueueReadsWhateverTheApiAnswersWith(string encoding)
    {
        await using var api = Listener.Start(encoding, Plain);
        var settings = new Settings { Base = api.Base, Key = "hatch_ak_test", HeartbeatSeconds = 0 };
        using var client = new HatchClient(settings);

        var answer = await client.Send(HttpMethod.Get, "/api/work/queue", null, CancellationToken.None);

        Assert.True(answer.Ok);
        Assert.Equal(Plain, answer.Body);
        Assert.Contains("br", api.AcceptEncoding);
        Assert.Contains("gzip", api.AcceptEncoding);
        if (encoding.Length > 0) Assert.True(api.SentBytes < Plain.Length / 4, $"sent {api.SentBytes} of {Plain.Length}");
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task TheBoardsOwnQueueCallDecodesTheEntries(string encoding)
    {
        await using var api = Listener.Start(encoding, "[]");
        var settings = new Settings { Base = api.Base, Key = "hatch_ak_test", HeartbeatSeconds = 0 };
        using var client = new HatchClient(settings);

        var queue = await new Board(client).QueueAsync([], null, 0, CancellationToken.None);

        Assert.Empty(queue);
    }

    [Fact]
    public void AHandlerPassedInIsLeftAsGiven()
    {
        using var handler = new HttpClientHandler();
        var settings = new Settings { Base = "https://hatch.example", Key = "hatch_ak_test", HeartbeatSeconds = 0 };

        using var client = new HatchClient(settings, handler);

        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
    }

    /// <summary>An API on a free port that answers every request in the encoding it was told to, and remembers what the client asked for.</summary>
    private sealed class Listener : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _loop;

        public string Base { get; }
        public string AcceptEncoding { get; private set; } = "";
        public long SentBytes { get; private set; }

        private Listener(string encoding, string body)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Base = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(Base + "/");
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var context = await _listener.GetContextAsync();
                        AcceptEncoding = context.Request.Headers["Accept-Encoding"] ?? "";
                        var bytes = Encode(encoding, body);
                        SentBytes = bytes.Length;
                        context.Response.ContentType = "application/json";
                        if (encoding.Length > 0) context.Response.AddHeader("Content-Encoding", encoding);
                        context.Response.ContentLength64 = bytes.Length;
                        await context.Response.OutputStream.WriteAsync(bytes);
                        context.Response.Close();
                    }
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
            });
        }

        public static Listener Start(string encoding, string body) => new(encoding, body);

        private static byte[] Encode(string encoding, string body)
        {
            var plain = Encoding.UTF8.GetBytes(body);
            if (encoding.Length == 0) return plain;

            using var output = new MemoryStream();
            using (Stream compressor = encoding == "br"
                ? new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true)
                : new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
                compressor.Write(plain);
            return output.ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            await _loop;
        }
    }
}
