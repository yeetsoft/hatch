using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// Turns an HTML page into a PNG with the Chromium the Playwright browsers cache
/// already holds, so a design session can look at the mockup it wrote.
/// </summary>
/// <remarks>
/// <para>No key and no board, like <see cref="ReadmeCommand"/>: it answers before
/// anything is read. It never writes into the checkout - with no <c>--out</c> the
/// picture goes under the system temporary directory in a folder of its own, the
/// way <see cref="AttachmentCommands"/> saves a file.</para>
///
/// <para>A plain render is the browser's own <c>--screenshot</c> flag. That flag
/// has no full-page form, so <c>--full-page</c> drives the same browser over its
/// DevTools socket instead. The binary is published trimmed, so every message is
/// written with <see cref="Utf8JsonWriter"/> and read with <see cref="JsonDocument"/>.</para>
/// </remarks>
/// <param name="say">Where the path, or a refusal, is said.</param>
/// <param name="env">The environment the browser cache is found from.</param>
/// <param name="temp">The system temporary directory; <see cref="Path.GetTempPath"/> when null. How a test keeps from writing into the real one.</param>
/// <param name="os"><c>windows</c>, <c>macos</c> or <c>linux</c>; the host's when null.</param>
public sealed class RenderCommand(Terminal say, Func<string, string?> env, string? temp = null, string? os = null)
{
    public const int DefaultWidth = 1280;
    public const int DefaultHeight = 800;
    public const int MaxSide = 16384;

    private static readonly TimeSpan BrowserLimit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(30);

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static readonly string[] RenderUsage =
    [
        "usage: hatch render <file.html | url> [--out <png>] [--width <px>] [--height <px>] [--full-page]",
        "",
        "  Render a page to a PNG with the Chromium in the Playwright browsers cache, and",
        "  print the path of the picture on one line.",
        "",
        "  <file.html | url>  a file on this machine, or an address beginning http://,",
        "                     https:// or file:",
        "  --out <png>        save the picture there. A directory that exists means inside",
        "                     it, named for the page. Without --out the picture goes under",
        "                     the system temporary directory, never in the checkout.",
        "  --width <px>       the picture's width, 1 to 16384. 1280 without it.",
        "  --height <px>      the picture's height, 1 to 16384. 800 without it.",
        "  --full-page        make the picture as tall as the page, up to 16384.",
        "",
        "  Needs no board and no key. Where no Chromium is found it says so and exits 1;",
        "  `hatch install playwright-browsers` puts one on this machine.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(say, RenderUsage);
        if (Parse(args) is not { } given) return 1;

        var source = given.Source;
        string url;
        if (IsUrl(source))
        {
            url = source;
        }
        else if (File.Exists(source))
        {
            url = new Uri(Path.GetFullPath(source)).AbsoluteUri;
        }
        else
        {
            say.Complain($"hatch: {source} is not a file");
            return 1;
        }

        var hostOs = os ?? Detect.CurrentOs();
        var browser = Chromium.Find(hostOs, env);
        if (browser is null)
        {
            say.Complain("hatch: no Chromium found in the Playwright browsers cache - run hatch install playwright-browsers in a checkout.");
            return 1;
        }

        var tempRoot = temp ?? Path.GetTempPath();
        var name = PictureName(source);
        var destination = Path.GetFullPath(given.Out is null
            ? Path.Combine(tempRoot, "hatch-renders", Guid.NewGuid().ToString(), name)
            : Directory.Exists(given.Out) ? Path.Combine(given.Out, name) : given.Out);

        var folder = Path.GetDirectoryName(destination)!;
        var madeFolder = !Directory.Exists(folder);
        var profile = Path.Combine(tempRoot, "hatch-render-profile-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);

            var error = given.FullPage
                ? await FullPageAsync(browser, profile, url, given.Width, given.Height, destination, ct)
                : await PlainAsync(browser, profile, url, given.Width, given.Height, destination, ct);
            error ??= CheckPicture(destination);

            if (error is not null)
            {
                Discard(destination, folder, madeFolder);
                say.Complain($"hatch: {error}");
                return 1;
            }

            say.Line(destination);
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Discard(destination, folder, madeFolder);
            say.Complain($"hatch: {e.Message}");
            return 1;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Discard(destination, folder, madeFolder);
            throw;
        }
        finally
        {
            try { if (Directory.Exists(profile)) Directory.Delete(profile, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The address the browser is given for <paramref name="source"/>: an
    /// <c>http:</c>, <c>https:</c> or <c>file:</c> address as given, anything else
    /// as the file it names. <c>Uri.TryCreate</c> cannot decide that - <c>C:\x.html</c>
    /// parses as an address.
    /// </summary>
    public static bool IsUrl(string source) =>
        source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || source.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture's file name: the page file's stem, or <c>page</c> for an address or a stem with nothing usable in it.</summary>
    public static string PictureName(string source)
    {
        var stem = IsUrl(source) ? "" : Path.GetFileNameWithoutExtension(source.Replace('\\', '/'));
        stem = string.Concat(stem.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        return (stem is "" or "." or ".." ? "page" : stem) + ".png";
    }

    private async Task<string?> PlainAsync(string browser, string profile, string url, int width, int height, string destination, CancellationToken ct)
    {
        using var process = Start(browser, profile, url, width, height, destination, debugging: false);
        if (process is null) return "the browser would not start";

        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(BrowserLimit);
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return $"the browser took more than {BrowserLimit.TotalSeconds:0} seconds";
            }

            return null;
        }
        finally
        {
            Stop(process);
        }
    }

    private async Task<string?> FullPageAsync(string browser, string profile, string url, int width, int height, string destination, CancellationToken ct)
    {
        using var process = Start(browser, profile, url: "about:blank", width, height, destination, debugging: true);
        if (process is null) return "the browser would not start";

        try
        {
            process.BeginOutputReadLine();

            var socketUrl = await DevToolsAddressAsync(process, ct);
            if (socketUrl is null) return "the browser did not say where to reach it";

            using var overall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            overall.CancelAfter(BrowserLimit);
            try
            {
                using var socket = new ClientWebSocket();
                await socket.ConnectAsync(new Uri(socketUrl), overall.Token);
                var session = new DevTools(socket, overall.Token);

                var target = await session.CallAsync("Target.createTarget", null, w => w.WriteString("url", "about:blank"));
                var targetId = target.GetProperty("targetId").GetString();
                var attached = await session.CallAsync("Target.attachToTarget", null, w =>
                {
                    w.WriteString("targetId", targetId);
                    w.WriteBoolean("flatten", true);
                });
                var sessionId = attached.GetProperty("sessionId").GetString();

                await session.CallAsync("Page.enable", sessionId, null);
                await session.CallAsync("Emulation.setDeviceMetricsOverride", sessionId, w =>
                {
                    w.WriteNumber("width", width);
                    w.WriteNumber("height", height);
                    w.WriteNumber("deviceScaleFactor", 1);
                    w.WriteBoolean("mobile", false);
                });

                session.Forget();
                var navigated = await session.CallAsync("Page.navigate", sessionId, w => w.WriteString("url", url));
                if (navigated.TryGetProperty("errorText", out var errorText))
                    return $"the page did not load: {errorText.GetString()}";

                using (var loading = CancellationTokenSource.CreateLinkedTokenSource(overall.Token))
                {
                    loading.CancelAfter(LoadLimit);
                    try
                    {
                        await session.WaitForEventAsync("Page.loadEventFired", loading.Token);
                    }
                    catch (OperationCanceledException) when (!overall.IsCancellationRequested)
                    {
                        return $"the page took more than {LoadLimit.TotalSeconds:0} seconds to load";
                    }
                }

                var metrics = await session.CallAsync("Page.getLayoutMetrics", sessionId, null);
                var content = metrics.GetProperty("cssContentSize").GetProperty("height").GetDouble();
                var tall = (int)Math.Clamp(Math.Ceiling(content), 1, MaxSide);

                var shot = await session.CallAsync("Page.captureScreenshot", sessionId, w =>
                {
                    w.WriteString("format", "png");
                    w.WriteBoolean("captureBeyondViewport", true);
                    w.WriteStartObject("clip");
                    w.WriteNumber("x", 0);
                    w.WriteNumber("y", 0);
                    w.WriteNumber("width", width);
                    w.WriteNumber("height", tall);
                    w.WriteNumber("scale", 1);
                    w.WriteEndObject();
                });

                await File.WriteAllBytesAsync(destination, Convert.FromBase64String(shot.GetProperty("data").GetString() ?? ""), ct);
                await session.SendOnlyAsync("Browser.close");
                return null;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return $"the browser took more than {BrowserLimit.TotalSeconds:0} seconds";
            }
            catch (Exception e) when (e is WebSocketException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or DevToolsException)
            {
                return $"the browser could not take the picture: {e.Message}";
            }
        }
        finally
        {
            Stop(process);
        }
    }

    private static async Task<string?> DevToolsAddressAsync(Process process, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(StartLimit);
        const string marker = "DevTools listening on ";
        try
        {
            while (await process.StandardError.ReadLineAsync(limit.Token) is { } line)
            {
                var at = line.IndexOf(marker, StringComparison.Ordinal);
                if (at < 0) continue;

                // Whatever is left on standard error is read and dropped, or the
                // browser stops once the pipe fills.
                _ = Task.Run(async () =>
                {
                    try { await process.StandardError.ReadToEndAsync(); }
                    catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { }
                }, CancellationToken.None);
                return line[(at + marker.Length)..].Trim();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }

        return null;
    }

    private static Process? Start(string browser, string profile, string url, int width, int height, string destination, bool debugging)
    {
        var info = new ProcessStartInfo(browser)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in BrowserArguments(profile, url, width, height, debugging ? null : destination, OperatingSystem.IsLinux() && Environment.IsPrivilegedProcess))
            info.ArgumentList.Add(argument);

        try
        {
            return Process.Start(info);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// The browser's argument list, one string per argument. A destination means
    /// the browser's own <c>--screenshot</c>; none means it is left running with a
    /// DevTools port for <c>--full-page</c>. <paramref name="privileged"/> adds
    /// <c>--no-sandbox</c>, which a browser running as root (a container) needs.
    /// <c>--use-mock-keychain</c> stops macOS asking for the login keychain
    /// password; it is ignored elsewhere.
    /// </summary>
    public static string[] BrowserArguments(string profile, string url, int width, int height, string? destination, bool privileged)
    {
        var arguments = new List<string> { "--headless", "--use-mock-keychain", "--disable-gpu", "--hide-scrollbars", $"--window-size={width},{height}" };
        arguments.Add(destination is null ? "--remote-debugging-port=0" : $"--screenshot={destination}");
        arguments.Add($"--user-data-dir={profile}");
        if (privileged) arguments.Add("--no-sandbox");
        arguments.Add(url);
        return [.. arguments];
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited && !process.WaitForExit(TimeSpan.FromSeconds(3))) process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }

    private static string? CheckPicture(string path)
    {
        if (!File.Exists(path)) return "the browser exited without writing a picture";

        var head = new byte[PngSignature.Length];
        using var stream = File.OpenRead(path);
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return read == head.Length && head.AsSpan().SequenceEqual(PngSignature)
            ? null
            : "what the browser wrote is not a PNG";
    }

    private static void Discard(string file, string folder, bool madeFolder)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
            if (madeFolder && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record Given(string Source, string? Out, int Width, int Height, bool FullPage);

    /// <summary>
    /// One positional argument and the flags, each at most once, refusing an
    /// unknown flag, a flag with no value, a flag said twice, a size that is not
    /// a whole number from 1 to 16384, or the wrong number of positional
    /// arguments. Null means the refusal is printed.
    /// </summary>
    private Given? Parse(string[] args)
    {
        var positional = new List<string>();
        var values = new Dictionary<string, string>();
        var fullPage = false;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg is "--out" or "--width" or "--height")
            {
                if (i + 1 >= args.Length || args[i + 1].Trim().Length == 0)
                {
                    Usage.Refuse(say, $"{arg} needs a value", RenderUsage);
                    return null;
                }

                if (!values.TryAdd(arg, args[++i]))
                {
                    Usage.Refuse(say, $"{arg} is said twice", RenderUsage);
                    return null;
                }
            }
            else if (arg == "--full-page")
            {
                if (fullPage)
                {
                    Usage.Refuse(say, "--full-page is said twice", RenderUsage);
                    return null;
                }

                fullPage = true;
            }
            else if (arg.StartsWith('-') && arg.Length > 1)
            {
                Usage.Refuse(say, $"render does not take {arg}", RenderUsage);
                return null;
            }
            else
            {
                positional.Add(arg);
            }
        }

        if (positional.Count != 1 || positional[0].Length == 0)
        {
            Usage.Refuse(say, "render takes <file.html | url>", RenderUsage);
            return null;
        }

        var width = DefaultWidth;
        var height = DefaultHeight;
        foreach (var (flag, text) in values.Where(v => v.Key is "--width" or "--height"))
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size is < 1 or > MaxSide)
            {
                Usage.Refuse(say, $"{flag} takes a whole number of pixels from 1 to {MaxSide}", RenderUsage);
                return null;
            }

            if (flag == "--width") width = size;
            else height = size;
        }

        values.TryGetValue("--out", out var output);
        return new Given(positional[0], output, width, height, fullPage);
    }

    private sealed class DevToolsException(string message) : Exception(message);

    /// <summary>One DevTools conversation: numbered calls out, answers and events back.</summary>
    private sealed class DevTools(ClientWebSocket socket, CancellationToken ct)
    {
        private int _next;
        private readonly HashSet<string> _seen = [];

        public async Task<JsonElement> CallAsync(string method, string? sessionId, Action<Utf8JsonWriter>? parameters)
        {
            var id = await SendAsync(method, sessionId, parameters);
            while (true)
            {
                using var message = await ReadAsync();
                var root = message.RootElement;
                if (root.TryGetProperty("id", out var answered) && answered.GetInt32() == id)
                {
                    if (root.TryGetProperty("error", out var error))
                        throw new DevToolsException($"{method}: {(error.TryGetProperty("message", out var m) ? m.GetString() : "refused")}");

                    // The document is disposed with the message; hand back a copy.
                    return root.TryGetProperty("result", out var result) ? result.Clone() : default;
                }

                Note(root);
            }
        }

        /// <summary>Drops the events heard so far, so an earlier page's load is not taken for this one's.</summary>
        public void Forget() => _seen.Clear();

        public async Task SendOnlyAsync(string method)
        {
            try { await SendAsync(method, null, null); }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
        }

        public async Task WaitForEventAsync(string method, CancellationToken limit)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit);
            while (!_seen.Contains(method))
            {
                using var message = await ReadAsync(linked.Token);
                Note(message.RootElement);
            }
        }

        private void Note(JsonElement root)
        {
            if (root.TryGetProperty("method", out var method) && method.GetString() is { } name) _seen.Add(name);
        }

        private async Task<int> SendAsync(string method, string? sessionId, Action<Utf8JsonWriter>? parameters)
        {
            var id = ++_next;
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", id);
                writer.WriteString("method", method);
                if (parameters is not null)
                {
                    writer.WriteStartObject("params");
                    parameters(writer);
                    writer.WriteEndObject();
                }

                if (sessionId is not null) writer.WriteString("sessionId", sessionId);
                writer.WriteEndObject();
            }

            await socket.SendAsync(buffer.ToArray(), WebSocketMessageType.Text, endOfMessage: true, ct);
            return id;
        }

        private Task<JsonDocument> ReadAsync() => ReadAsync(ct);

        private async Task<JsonDocument> ReadAsync(CancellationToken token)
        {
            using var whole = new MemoryStream();
            var chunk = new byte[64 * 1024];
            while (true)
            {
                var got = await socket.ReceiveAsync(chunk, token);
                if (got.MessageType == WebSocketMessageType.Close) throw new DevToolsException("the browser closed the connection");

                whole.Write(chunk, 0, got.Count);
                if (got.EndOfMessage) break;
            }

            return JsonDocument.Parse(whole.ToArray());
        }
    }
}
