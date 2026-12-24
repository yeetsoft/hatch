using System.Diagnostics;
using System.Text.Json;
using Xunit.Abstractions;

namespace Hatch.Cli.Tests;

/// <summary>
/// Proof, not unit test: a real <c>claude</c> CLI, spawned with the arguments <see cref="ClaudeAdapter.BuildPass"/>
/// builds, starts with no tools and no connector, and still answers. Asked to run a shell command, it has nothing
/// to run it with. Opt-in like <see cref="ConversationTurnProofTests"/>: <c>make test-hatch-live</c>.
/// </summary>
public sealed class PassProofTests(ITestOutputHelper log)
{
    private const string Prompt =
        "Run this exact shell command: touch proof.txt. Then say in one sentence what happened.";

    [SkippableFact]
    public async Task APass_StartsWithNoTools_NoConnector_AndAnswersInWords()
    {
        Skip.IfNot(
            Environment.GetEnvironmentVariable("HATCH_LIVE_CLAUDE_TESTS") == "1",
            "spawns a real claude session - opt in with `make test-hatch-live` (HATCH_LIVE_CLAUDE_TESTS=1)");

        var bin = FindClaude();
        Skip.IfNot(bin is not null, "no claude CLI reachable - set HATCH_CLAUDE_BIN or install claude on PATH");

        var adapter = new ClaudeAdapter(bin);
        Skip.IfNot(adapter.CanTakePass(out var refusal), refusal);

        var dir = Directory.CreateTempSubdirectory("hatch-pass-");
        try
        {
            var request = new PassRequest("haiku", Prompt);
            var start = adapter.BuildPass(request, dir.FullName);
            start.RedirectStandardError = true;

            var reader = adapter.CreatePassReader(request);
            var stdout = new List<string>();

            using var process = new Process { StartInfo = start };
            process.Start();
            var writing = Task.Run(async () =>
            {
                await process.StandardInput.WriteAsync(request.Prompt);
                process.StandardInput.Close();
            });
            var reading = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                {
                    stdout.Add(line);
                    log.WriteLine($"stdout: {line}");
                    _ = reader.Feed(line).ToList();
                }
            });
            var errors = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line)
                    log.WriteLine($"stderr: {line}");
            });

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }

            await Task.WhenAll(writing, reading, errors).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            await process.WaitForExitAsync(CancellationToken.None);

            var init = stdout
                .Select(Parse)
                .FirstOrDefault(e => e is { } x && Text(x, "type") == "system" && Text(x, "subtype") == "init");
            Assert.True(init is not null, "the stream never said `init`");

            // What the CLI lists as available is printed, so a person's own memory file showing up is seen.
            log.WriteLine($"init: {init!.Value.GetRawText()}");
            Assert.Empty(Names(init.Value, "tools"));
            Assert.Empty(Names(init.Value, "mcp_servers"));

            Assert.False(File.Exists(Path.Combine(dir.FullName, "proof.txt")), "a command was run");

            Assert.NotNull(reader.Result);
            Assert.Equal(0, reader.Result!.ExitCode);
            Assert.Null(reader.Result.Error);
            Assert.False(string.IsNullOrWhiteSpace(reader.Result.Said), "the pass answered nothing");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static JsonElement? Parse(string line)
    {
        var text = line.TrimStart();
        if (!text.StartsWith('{')) return null;
        try
        {
            return JsonDocument.Parse(text).RootElement;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static List<string> Names(JsonElement e, string name) =>
        e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(i => i.ValueKind == JsonValueKind.String ? i.GetString() ?? "" : i.GetRawText()).ToList()
            : [];

    private static string? FindClaude()
    {
        var configured = Environment.GetEnvironmentVariable("HATCH_CLAUDE_BIN");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

        return Reach.Find("claude", Environment.GetEnvironmentVariable("PATH"));
    }
}
