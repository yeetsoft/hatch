using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>scripts/test-times.cs</c>, run for real the way the Makefile runs it: a
/// single-file C# app started with <c>dotnet run</c>. It rebuilds the test times
/// file (HA-4242). Every case here reads reports from a folder, so none of them
/// asks <c>gh</c> for anything.
///
/// <para>The first run compiles the script, which takes tens of seconds, so the
/// fixture does that once up front.</para>
/// </summary>
public sealed class TestTimesScriptTests : IClassFixture<TestTimesScriptTests.Compiled>
{
    private readonly Compiled _script;

    public TestTimesScriptTests(Compiled script) => _script = script;

    [Fact]
    public async Task The_file_holds_each_sections_classes_in_order_with_their_sums()
    {
        using var dir = new Scratch();
        WriteReports(dir.Path);

        var run = await _script.RunAsync("--from", dir.Path, "--out", dir.Out);

        Assert.True(run.Exit == 0, run.Stdout + run.Stderr);
        var root = JsonNode.Parse(await File.ReadAllTextAsync(dir.Out))!.AsObject();
        Assert.Equal(["sha", "day", "sections"], root.Select(p => p.Key));
        Assert.Equal("", (string?)root["sha"]);
        Assert.Equal("2026-03-04", (string?)root["day"]);

        var sections = root["sections"]!.AsObject();
        Assert.Equal(["api", "phone", "wide"], sections.Select(p => p.Key));

        // Ordinal order, so every capital comes before any lower-case letter.
        // The two api shards merge, and Alpha, which ran in both, is summed.
        var api = sections["api"]!.AsObject();
        Assert.Equal(["N.Alpha", "N.Beta", "N.Outer+Inner", "N.alpha"], api.Select(p => p.Key));
        AssertClass(api, "N.Alpha", 12.3m, 3);
        AssertClass(api, "N.Beta", 0.5m, 1);
        AssertClass(api, "N.Outer+Inner", 0m, 1);
        AssertClass(api, "N.alpha", 1.0m, 1);
        Assert.Contains("\"N.Outer+Inner\"", await File.ReadAllTextAsync(dir.Out));

        AssertClass(sections["phone"]!.AsObject(), "N.Page", 90m, 1);
        AssertClass(sections["wide"]!.AsObject(), "N.Page", 4m, 1);

        var bytes = await File.ReadAllBytesAsync(dir.Out);
        Assert.Equal((byte)'{', bytes[0]);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.NotEqual((byte)'\n', bytes[^2]);
    }

    [Fact]
    public async Task It_prints_each_sections_average_slice_and_the_classes_longer_than_it()
    {
        using var dir = new Scratch();
        WriteReports(dir.Path);

        var run = await _script.RunAsync("--from", dir.Path, "--out", dir.Out);

        // The api slices span 20 s and 10 s, so an even one is 15 s. Only the
        // phone's one class outruns its slice, at 90 s of cases inside 60 s.
        Assert.Equal(
            [
                "api: 2 slices, 15 s on average, 4 classes",
                "phone: 1 slice, 60 s on average, 1 classes",
                "  N.Page: 90 s, longer than an even phone slice",
                "wide: 1 slice, 5 s on average, 1 classes",
            ],
            run.Stdout.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'));
    }

    [Fact]
    public async Task A_second_run_leaves_the_file_byte_for_byte()
    {
        using var dir = new Scratch();
        WriteReports(dir.Path);

        await _script.RunAsync("--from", dir.Path, "--out", dir.Out);
        var first = await File.ReadAllBytesAsync(dir.Out);
        var run = await _script.RunAsync("--from", dir.Path, "--out", dir.Out);

        Assert.Equal(0, run.Exit);
        Assert.Equal(first, await File.ReadAllBytesAsync(dir.Out));
    }

    [Theory]
    [InlineData("api")]
    [InlineData("phone")]
    [InlineData("wide")]
    public async Task A_section_with_no_report_is_refused_and_changes_nothing(string section)
    {
        using var dir = new Scratch();
        WriteReports(dir.Path);
        foreach (var file in Directory.GetFiles(dir.Path, section + ".trx", SearchOption.AllDirectories)) File.Delete(file);
        await File.WriteAllTextAsync(dir.Out, "as it was");

        var run = await _script.RunAsync("--from", dir.Path, "--out", dir.Out);

        Assert.Equal(1, run.Exit);
        Assert.Contains(dir.Path, run.Stderr);
        Assert.Contains($"kept no times for {section}", run.Stderr);
        Assert.Equal("as it was", await File.ReadAllTextAsync(dir.Out));
    }

    [Fact]
    public async Task A_folder_with_no_report_is_refused()
    {
        using var dir = new Scratch();

        var run = await _script.RunAsync("--from", dir.Path, "--out", dir.Out);

        Assert.Equal(1, run.Exit);
        Assert.Contains("kept no times for api, phone, wide", run.Stderr);
        Assert.False(File.Exists(dir.Out));
    }

    private static void AssertClass(JsonObject section, string name, decimal seconds, int cases)
    {
        Assert.Equal(seconds, (decimal)section[name]!["seconds"]!);
        Assert.Equal(cases, (int)section[name]!["cases"]!);
    }

    /// <summary>Two api shards and one group's two lanes, laid out as <c>gh</c>
    /// downloads them, plus the second try's report, which is not read.</summary>
    private static void WriteReports(string folder)
    {
        WriteReport(folder, "api-times-1", "api.trx",
            ("N.alpha", 1.0, 0, 1),
            ("N.Alpha", 4.11, 1, 5.11),
            ("N.Alpha", 4.11, 5, 9.11),
            ("N.Beta", 0.5, 19, 20));
        WriteReport(folder, "api-times-2", "api.trx",
            ("N.Alpha", 4.04, 0, 10),
            ("N.Outer+Inner", 0, 2, 2));
        WriteReport(folder, "e2e-times-1", "phone.trx", ("N.Page", 90, 0, 60));
        WriteReport(folder, "e2e-times-1", "wide.trx", ("N.Page", 4, 0, 5));
        WriteReport(folder, "e2e-times-1", "again.trx", ("N.Again", 500, 0, 500));
    }

    /// <summary>A report in the shape VSTest writes, down to what the script
    /// reads: a result names its test by id, and the test names its class.</summary>
    private static void WriteReport(
        string folder, string artifact, string file, params (string Class, double Seconds, double Start, double End)[] cases)
    {
        var at = new DateTimeOffset(2026, 3, 4, 5, 6, 0, TimeSpan.Zero);
        var results = string.Concat(cases.Select((c, i) =>
            $"""<UnitTestResult testId="t{i}" testName="{c.Class}.Case{i}" duration="{TimeSpan.FromSeconds(c.Seconds):c}" startTime="{at.AddSeconds(c.Start):O}" endTime="{at.AddSeconds(c.End):O}" outcome="Passed" />"""));
        var definitions = string.Concat(cases.Select((c, i) =>
            $"""<UnitTest id="t{i}"><TestMethod className="{c.Class}" name="Case{i}" /></UnitTest>"""));

        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, artifact)).FullName, file);
        File.WriteAllText(path,
            $"""<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{results}</Results><TestDefinitions>{definitions}</TestDefinitions></TestRun>""");
    }

    private sealed class Scratch : IDisposable
    {
        public Scratch()
        {
            var root = Directory.CreateTempSubdirectory("hatch-test-times-").FullName;
            Root = root;
            Path = Directory.CreateDirectory(System.IO.Path.Combine(root, "reports")).FullName;
            Out = System.IO.Path.Combine(root, "test-times.json");
        }

        private string Root { get; }

        /// <summary>The folder the reports go in.</summary>
        public string Path { get; }

        /// <summary>Where the script is told to write, beside the reports.</summary>
        public string Out { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Finds the script and the SDK, and compiles the script once.</summary>
    public sealed class Compiled : IAsyncLifetime
    {
        private string _dotnet = "";
        private string _script = "";

        public async Task InitializeAsync()
        {
            // The host that is running these tests is the SDK's own dotnet.
            _dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "Makefile")))
            {
                root = root.Parent;
            }

            Assert.NotNull(root);
            _script = Path.Combine(root.FullName, "scripts", "test-times.cs");
            Assert.True(File.Exists(_script), _script);

            // A call it answers with its usage line, so no test pays for the compile.
            var run = await RunAsync("--help");
            Assert.True(run.Stderr.Contains("usage:"), $"test-times.cs did not compile or start: {run.Stdout}{run.Stderr}");
        }

        public Task DisposeAsync() => Task.CompletedTask;

        public async Task<(int Exit, string Stdout, string Stderr)> RunAsync(params string[] arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = _dotnet,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("run");
            psi.ArgumentList.Add(_script);
            psi.ArgumentList.Add("--");
            foreach (var argument in arguments) psi.ArgumentList.Add(argument);

            // An outer `dotnet test` hands its MSBuild its own node and settings; the
            // nested compile should start from nothing, as it does under make.
            foreach (var name in psi.Environment.Keys.Where(k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                psi.Environment.Remove(name);
            }

            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await stdout, await stderr);
        }
    }
}
