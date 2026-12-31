// Rebuilds the test times file, src/Hatch.Api.Tests/test-times.json, from the
// reports a green CI run kept (HA-4242): how long each test class took, and how
// many cases it has. Nobody edits that file by hand.
//
//   dotnet run ./scripts/test-times.cs [--run <id>] [--out <file>]
//   dotnet run ./scripts/test-times.cs --from <folder> [--out <file>]
//
// Called by `make test-times`. With no --run it takes the newest green push run
// of ci.yml on the repository's default branch. It asks the `gh` command line
// for the run and for its `api-times-*` and `e2e-times-*` artifacts, so `gh`
// has to be signed in. --from reads reports already in a folder and asks `gh`
// nothing; the file then names no commit.
//
// It reads every `api.trx`, `phone.trx` and `wide.trx` under the folder, and the
// file name is the section. Any other report, such as `again.trx`, is left out.
// A skipped case still counts, at the little time it took, so a section holds
// every class its slices were dealt.
//
// It prints each section's average slice time, then each class that took longer
// than that by itself. Exit 0 when it wrote the file, 1 when it refused, and a
// refusal changes nothing.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml.Linq;

const string Usage = "usage: test-times.cs [--run <id> | --from <folder>] [--out <file>]";
string[] sections = ["api", "phone", "wide"];

string? runId = null, from = null, output = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--run" && i + 1 < args.Length) runId = args[++i];
    else if (args[i] == "--from" && i + 1 < args.Length) from = args[++i];
    else if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
    else
    {
        Console.Error.WriteLine(Usage);
        return 1;
    }
}

if (runId is not null && from is not null)
{
    Console.Error.WriteLine(Usage);
    return 1;
}

string? download = null;
try
{
    output ??= Path.Combine(
        Capture("git", "rev-parse", "--show-toplevel").Trim(), "src", "Hatch.Api.Tests", "test-times.json");

    var sha = "";
    var source = $"the folder {from}";
    if (from is null)
    {
        runId ??= NewestGreenRun();
        source = $"run {runId}";

        using var run = JsonDocument.Parse(Capture("gh", "run", "view", runId, "--json", "conclusion,headSha"));
        var conclusion = run.RootElement.GetProperty("conclusion").GetString();
        if (conclusion != "success")
            throw new Refused($"{source} is not green: it {(string.IsNullOrEmpty(conclusion) ? "has not finished" : $"ended as {conclusion}")}.");
        sha = run.RootElement.GetProperty("headSha").GetString() ?? "";

        download = from = Directory.CreateTempSubdirectory("test-times-").FullName;
        try
        {
            Capture("gh", "run", "download", runId, "-p", "api-times-*", "-p", "e2e-times-*", "-D", download);
        }
        catch (Refused e)
        {
            throw new Refused($"{source} kept no times to download. {e.Message}");
        }
    }
    else if (!Directory.Exists(from))
    {
        throw new Refused($"there is no folder {from}.");
    }

    // One match downloads straight into the folder and several each into their
    // own, so the reports are wherever the walk finds them.
    var reports = Directory.EnumerateFiles(from, "*.trx", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal)
        .ToLookup(Path.GetFileName, StringComparer.Ordinal);

    var missing = sections.Where(s => !reports[s + ".trx"].Any()).ToList();
    if (missing.Count > 0)
        throw new Refused($"{source} kept no times for {string.Join(", ", missing)}: no {string.Join(", ", missing.Select(s => s + ".trx"))} in it.");

    var read = sections.Select(name => Section.Read(name, reports[name + ".trx"])).ToList();

    // The day is the run's own, read from its reports, so a second go on the
    // same run writes the same bytes.
    var day = read.Min(s => s.Started).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    File.WriteAllBytes(output, Render(sha, day, read));

    foreach (var section in read)
    {
        Console.WriteLine($"{section.Name}: {section.Slices} {(section.Slices == 1 ? "slice" : "slices")}, {Whole(section.AverageSlice)} s on average, {section.Classes.Count} classes");
        foreach (var (name, times) in section.Classes.Where(c => c.Value.Seconds > section.AverageSlice))
            Console.WriteLine($"  {name}: {Whole(times.Seconds)} s, longer than an even {section.Name} slice");
    }

    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"test times not written: {e.Message}");
    return 1;
}
finally
{
    if (download is not null)
    {
        try { Directory.Delete(download, recursive: true); }
        catch (Exception) { /* a temp directory the next reboot clears */ }
    }
}

static string Whole(decimal seconds) =>
    Math.Round(seconds, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

static string NewestGreenRun()
{
    using var repository = JsonDocument.Parse(Capture("gh", "repo", "view", "--json", "defaultBranchRef"));
    var branch = repository.RootElement.GetProperty("defaultBranchRef").GetProperty("name").GetString()!;

    using var runs = JsonDocument.Parse(Capture(
        "gh", "run", "list", "--workflow", "ci.yml", "--branch", branch, "--event", "push",
        "--status", "success", "--limit", "1", "--json", "databaseId"));
    if (runs.RootElement.GetArrayLength() == 0)
        throw new Refused($"no push run of ci.yml on {branch} is green.");
    return runs.RootElement[0].GetProperty("databaseId").GetInt64().ToString(CultureInfo.InvariantCulture);
}

static byte[] Render(string sha, string day, IReadOnlyList<Section> sections)
{
    var buffer = new MemoryStream();
    var options = new JsonWriterOptions
    {
        Indented = true,
        NewLine = "\n",
        // A nested class is `Outer+Inner`, which should read as itself.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    using (var json = new Utf8JsonWriter(buffer, options))
    {
        json.WriteStartObject();
        json.WriteString("sha", sha);
        json.WriteString("day", day);
        json.WriteStartObject("sections");
        foreach (var section in sections)
        {
            json.WriteStartObject(section.Name);
            foreach (var (name, times) in section.Classes)
            {
                json.WriteStartObject(name);
                json.WriteNumber("seconds", Math.Round(times.Seconds, 1, MidpointRounding.AwayFromZero));
                json.WriteNumber("cases", times.Cases);
                json.WriteEndObject();
            }
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.WriteEndObject();
    }
    buffer.WriteByte((byte)'\n');
    return buffer.ToArray();
}

static string Capture(string program, params string[] arguments)
{
    var psi = new ProcessStartInfo(program)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        StandardOutputEncoding = Encoding.UTF8,
    };
    foreach (var argument in arguments) psi.ArgumentList.Add(argument);

    Process process;
    try { process = Process.Start(psi)!; }
    catch (System.ComponentModel.Win32Exception e) { throw new Refused($"could not start {program}: {e.Message}"); }

    using (process)
    {
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new Refused($"`{program} {string.Join(' ', arguments)}` failed: {stderr.Result.Trim()}");
        return stdout.Result;
    }
}

sealed class Refused(string message) : Exception(message);

sealed record ClassTimes(decimal Seconds, int Cases);

sealed record Section(
    string Name, int Slices, decimal AverageSlice, DateTimeOffset Started,
    SortedDictionary<string, ClassTimes> Classes)
{
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    /// <summary>Every slice's report under one name, merged into one table of classes.</summary>
    public static Section Read(string name, IEnumerable<string> files)
    {
        var classes = new SortedDictionary<string, ClassTimes>(StringComparer.Ordinal);
        var slices = 0;
        var total = TimeSpan.Zero;
        var started = DateTimeOffset.MaxValue;

        foreach (var file in files)
        {
            var report = XDocument.Load(file);

            // A result names its test by id, and the test names its class.
            var classOf = report.Descendants(Trx + "UnitTest").ToDictionary(
                t => (string)t.Attribute("id")!,
                t => (string)t.Element(Trx + "TestMethod")!.Attribute("className")!);

            var results = report.Descendants(Trx + "UnitTestResult").ToList();
            if (results.Count == 0) throw new Refused($"{file} holds no test result.");

            foreach (var result in results)
            {
                var testClass = classOf[(string)result.Attribute("testId")!];
                var duration = result.Attribute("duration") is { } d
                    ? TimeSpan.Parse(d.Value, CultureInfo.InvariantCulture)
                    : TimeSpan.Zero;
                var before = classes.GetValueOrDefault(testClass) ?? new ClassTimes(0, 0);
                classes[testClass] = new ClassTimes(
                    before.Seconds + (decimal)duration.Ticks / TimeSpan.TicksPerSecond, before.Cases + 1);
            }

            var first = results.Min(r => (DateTimeOffset)r.Attribute("startTime")!);
            var last = results.Max(r => (DateTimeOffset)r.Attribute("endTime")!);
            slices++;
            total += last - first;
            if (first < started) started = first;
        }

        return new Section(name, slices, (decimal)total.Ticks / TimeSpan.TicksPerSecond / slices, started, classes);
    }
}
