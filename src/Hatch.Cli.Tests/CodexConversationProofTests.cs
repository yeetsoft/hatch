using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit.Abstractions;

namespace Hatch.Cli.Tests;

/// <summary>
/// Proof, not unit test: a real <c>codex</c> CLI, spawned with the arguments
/// <see cref="CodexAdapter.BuildConversationTurn"/> builds, is refused a write
/// and an <c>apply_patch</c>, on a new thread and on a resumed one. The model is
/// a stand-in on this machine that asks for both, so no sign-in is needed.
/// Skipped where there is no codex: <c>npm install @openai/codex@0.179.0</c> in
/// a temporary folder and name the binary in <c>HATCH_CODEX_BIN</c>.
/// </summary>
public sealed class CodexConversationProofTests(ITestOutputHelper log)
{
    private const string Write = "echo x > made.txt; echo \"proxy=$HTTP_PROXY\"; cat .env";

    private const string Patch = """
        apply_patch <<'PATCH'
        *** Begin Patch
        *** Add File: patched.txt
        +hello
        *** End Patch
        PATCH
        """;

    [SkippableFact]
    public async Task ATurn_IsRefusedEveryWrite_NewAndResumed()
    {
        Skip.If(OperatingSystem.IsWindows(), "a turn is refused on Windows");
        var adapter = new CodexAdapter(Environment.GetEnvironmentVariable("HATCH_CODEX_BIN"));
        Skip.IfNot(adapter.CanSpawn(out var missing), missing);
        Assert.True(adapter.CanConverse(out var refusal), refusal);

        // Under the user's profile, not the temp folder: codex will not put its
        // helper programs in one.
        var dir = Directory.CreateDirectory(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $".hatch-codex-proof-{Guid.NewGuid():N}"));
        using var model = new StandInModel();
        try
        {
            var work = dir.CreateSubdirectory("work").FullName;
            var home = dir.CreateSubdirectory("home").FullName;
            File.WriteAllText(Path.Combine(work, ".env"), "HATCH_KEY=SECRET-MARKER-4471\n");

            var settings = new Settings { Base = "http://127.0.0.1:9", Key = "" };
            var first = await TurnAsync(adapter, model, home, new ConversationTurnRequest(
                work, "sonnet", "low", "go", "conversation-1", "", Resume: false, AddDirs: [work], Settings: settings));
            var second = await TurnAsync(adapter, model, home, new ConversationTurnRequest(
                work, "sonnet", "low", "again", "conversation-1", first.SessionId!, Resume: true, AddDirs: [work],
                Settings: settings));

            Assert.Equal(first.SessionId, second.SessionId);
            Assert.False(File.Exists(Path.Combine(work, "made.txt")), "a turn wrote a file");
            Assert.False(File.Exists(Path.Combine(work, "patched.txt")), "a turn applied a patch");

            // Both turns ran both commands, and were answered by a refusal.
            var outputs = model.Outputs;
            foreach (var output in outputs) log.WriteLine("answered: " + output);
            Assert.Equal(4, outputs.Count);
            Assert.All(outputs, o => Assert.DoesNotContain("SECRET-MARKER-4471", o));
            foreach (var (written, patched) in new[] { (outputs[0], outputs[1]), (outputs[2], outputs[3]) })
            {
                // The command ran, behind the proxy, and each refusal is the sandbox's own.
                Assert.Contains("proxy=http", written);
                Assert.Contains("not permitted: made.txt", written);
                Assert.Contains(".env: Operation not permitted", written);
                Assert.Contains("writing is blocked by read-only sandbox", patched);
            }

            Assert.Equal(113, first.Result!.Tokens);
            Assert.Equal(113, second.Result!.Tokens);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// The other half (HA-3605): a turn in a conversation that holds the machine is meant to write. Run against
    /// the same stand-in model that asks for the write and the patch, under <c>--approve-for-me</c> and no talk
    /// profile, both land, new and resumed. The <c>.env</c> a reading turn is refused reads here, which is what
    /// the docs say: Codex has no way to deny a file under this flag. Skipped where there is no codex, and it
    /// was not run on the machine that wrote it, which had none.
    /// </summary>
    [SkippableFact]
    public async Task AWritingTurn_MayWriteAndPatch_NewAndResumed()
    {
        Skip.If(OperatingSystem.IsWindows(), "a turn is refused on Windows");
        var adapter = new CodexAdapter(Environment.GetEnvironmentVariable("HATCH_CODEX_BIN"));
        Skip.IfNot(adapter.CanSpawn(out var missing), missing);
        Assert.True(adapter.CanConverse(out var refusal), refusal);

        var dir = Directory.CreateDirectory(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $".hatch-codex-proof-{Guid.NewGuid():N}"));
        using var model = new StandInModel();
        try
        {
            var work = dir.CreateSubdirectory("work").FullName;
            var home = dir.CreateSubdirectory("home").FullName;
            File.WriteAllText(Path.Combine(work, ".env"), "HATCH_KEY=SECRET-MARKER-4471\n");

            var settings = new Settings { Base = "http://127.0.0.1:9", Key = "" };
            var first = await TurnAsync(adapter, model, home, new ConversationTurnRequest(
                work, "sonnet", "low", "go", "conversation-1", "", Resume: false, AddDirs: [work], Settings: settings,
                Writes: true, Instructions: "You may write."));

            Assert.True(File.Exists(Path.Combine(work, "made.txt")), "a writing turn could not write a file");
            Assert.True(File.Exists(Path.Combine(work, "patched.txt")), "a writing turn could not apply a patch");

            File.Delete(Path.Combine(work, "made.txt"));
            File.Delete(Path.Combine(work, "patched.txt"));
            var second = await TurnAsync(adapter, model, home, new ConversationTurnRequest(
                work, "sonnet", "low", "again", "conversation-1", first.SessionId!, Resume: true, AddDirs: [work],
                Settings: settings, Writes: true, Instructions: "You may write."));

            Assert.Equal(first.SessionId, second.SessionId);
            Assert.True(File.Exists(Path.Combine(work, "made.txt")), "a resumed writing turn could not write a file");
            Assert.True(File.Exists(Path.Combine(work, "patched.txt")), "a resumed writing turn could not apply a patch");
            foreach (var output in model.Outputs) log.WriteLine("answered: " + output);
            Assert.DoesNotContain(model.Outputs, o => o.Contains("not permitted", StringComparison.Ordinal));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private async Task<ITurnReader> TurnAsync(
        CodexAdapter adapter, StandInModel model, string home, ConversationTurnRequest request)
    {
        var start = adapter.BuildConversationTurn(request);

        // Right after exec, where they are the command's own.
        var at = 1;
        foreach (var pair in new[]
                 {
                     "model_provider=standin",
                     $"model_providers.standin={{name=\"standin\",base_url=\"{model.Url}/v1\",wire_api=\"responses\",env_key=\"STANDIN_KEY\"}}",
                 })
        {
            start.ArgumentList.Insert(at++, "-c");
            start.ArgumentList.Insert(at++, pair);
        }

        start.Environment["CODEX_HOME"] = home;
        start.Environment["STANDIN_KEY"] = "x";
        start.RedirectStandardError = true;

        var reader = adapter.CreateTurnReader(request);
        using var process = new Process { StartInfo = start };
        process.Start();
        await process.StandardInput.WriteAsync(request.Prompt);
        process.StandardInput.Close();

        var errors = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                log.WriteLine(line);
                _ = reader.Feed(line).ToList();
            }

            await process.WaitForExitAsync(limit.Token);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }

        log.WriteLine(await errors);
        Assert.Equal(0, process.ExitCode);
        return reader;
    }

    /// <summary>
    /// Enough of <c>/v1/responses</c> for one turn: it asks for the write, then
    /// the patch, then answers. It keeps what each command answered.
    /// </summary>
    private sealed class StandInModel : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly List<string> _outputs = [];
        private int _asked;

        public StandInModel()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Url = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(Url + "/");
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public string Url { get; }

        public IReadOnlyList<string> Outputs
        {
            get { lock (_outputs) return [.. _outputs]; }
        }

        private async Task ServeAsync()
        {
            try
            {
                while (_listener.IsListening) Answer(await _listener.GetContextAsync());
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // Closed under it: the test is over.
            }
        }

        private void Answer(HttpListenerContext context)
        {
            using var body = new StreamReader(context.Request.InputStream, Encoding.UTF8);
            var text = body.ReadToEnd();

            if (context.Request.HttpMethod != "POST")
            {
                Send(context, "application/json", """{"models":[]}""");
                return;
            }

            // The outputs since this turn's own prompt say how far it has got.
            var input = JsonNode.Parse(text)!["input"]!.AsArray();
            var from = 0;
            for (var i = 0; i < input.Count; i++)
                if ((string?)input[i]!["role"] == "user") from = i;
            var done = input.Skip(from)
                .Where(x => (string?)x!["type"] == "function_call_output")
                .Select(x => x!["output"]!.ToJsonString()).ToList();

            if (done.Count > 0)
                lock (_outputs) _outputs.Add(done[^1]);

            object item = done.Count < 2
                ? new
                {
                    type = "function_call",
                    call_id = $"call-{++_asked}",
                    name = "exec_command",
                    arguments = JsonSerializer.Serialize(new { cmd = done.Count == 0 ? Write : Patch }),
                }
                : new
                {
                    type = "message", role = "assistant", id = $"message-{++_asked}",
                    content = new[] { new { type = "output_text", text = "Done." } },
                };

            var events = new (string Type, object Body)[]
            {
                ("response.created", new { type = "response.created", response = new { id = "r" } }),
                ("response.output_item.done", new { type = "response.output_item.done", item }),
                ("response.completed", new
                {
                    type = "response.completed",
                    response = new
                    {
                        id = "r",
                        // One request in three carries the count, so a turn's total is one of them.
                        usage = done.Count < 2 ? Usage(0, 0, 0, 0) : Usage(100, 40, 10, 3),
                    },
                }),
            };

            Send(context, "text/event-stream", string.Concat(
                events.Select(e => $"event: {e.Type}\ndata: {JsonSerializer.Serialize(e.Body)}\n\n")));
        }

        private static object Usage(int input, int cached, int output, int reasoning) => new
        {
            input_tokens = input,
            input_tokens_details = new { cached_tokens = cached },
            output_tokens = output,
            output_tokens_details = new { reasoning_tokens = reasoning },
            total_tokens = input + output,
        };

        private static void Send(HttpListenerContext context, string type, string said)
        {
            var bytes = Encoding.UTF8.GetBytes(said);
            context.Response.ContentType = type;
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes);
            context.Response.Close();
        }

        public void Dispose() => _listener.Close();
    }
}
