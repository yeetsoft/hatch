#:package Npgsql@10.0.0
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true

// Runs the build the trunk is serving against the schema a branch would migrate
// it to, and says which request broke (HA-3516).
//
//   dotnet run ./scripts/old-code-check.cs [--base <rev>]
//
// Called by `make old-code` and the `migration-safety` job in .github/workflows/ci.yml.
// docs/migrations.md says what it proves and how to read a failure. The server
// comes from HATCH_TEST_DATABASE_URL, as the api job's does; two scratch
// databases are made off its name and dropped again. Nothing it names is the
// database `make db` serves the app from.
//
// The order, and why:
//   a. the trunk migrates an empty database          (the trunk's own build)
//   b. the trunk API files a project, an issue, a comment
//   c. the branch migrates that populated database   (its backfills meet rows)
//   d. the trunk API, the old build, reads and writes on the new schema
//   e. the branch API reads what the old build filed
//
// Only a 5xx, a timeout or a dropped connection fails. A 4xx is a refusal, and
// a gate refusing a move is not the schema's doing. Exit 0 when nothing failed,
// 1 when something did.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

const string DatabaseVariable = "HATCH_TEST_DATABASE_URL";

string? baseRev = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--base" && i + 1 < args.Length) baseRev = args[++i];
    else
    {
        Console.Error.WriteLine("usage: old-code-check.cs [--base <rev>]");
        return 1;
    }
}

var configured = Environment.GetEnvironmentVariable(DatabaseVariable)?.Trim();
if (string.IsNullOrEmpty(configured))
{
    Console.Error.WriteLine($"{DatabaseVariable} is unset. `make old-code` sets it; in a shell, point it at a Postgres you do not mind this making two scratch databases in.");
    return 1;
}

var template = new NpgsqlConnectionStringBuilder(ToConnectionString(configured));
var repo = Git(Directory.GetCurrentDirectory(), "rev-parse", "--show-toplevel").Trim();
var work = Path.Combine(Path.GetTempPath(), $"old-code-{Environment.ProcessId}");
var trunkTree = Path.Combine(work, "trunk");
var trunkOut = Path.Combine(work, "trunk-out");
var branchOut = Path.Combine(work, "branch-out");

var hatchName = $"{template.Database}_old{Environment.ProcessId}_hatch";
var quartzName = $"{template.Database}_old{Environment.ProcessId}_quartz";
var hatchDb = Named(template, hatchName).ConnectionString;
var quartzDb = Named(template, quartzName).ConnectionString;

var failures = new List<string>();
var oldApiLog = new List<string>();
var worktreeAdded = false;
var databasesMade = false;

try
{
    // The base: where the branch left the trunk. On a push to the trunk HEAD is
    // the trunk, so the merge base is HEAD itself and the build to run is the
    // one before it - a merge commit's first parent.
    var head = Git(repo, "rev-parse", "HEAD").Trim();
    var baseSha = baseRev is not null
        ? Git(repo, "rev-parse", "--verify", baseRev + "^{commit}").Trim()
        : Git(repo, "merge-base", "HEAD", "origin/main").Trim();
    if (baseRev is null && baseSha == head)
        baseSha = Git(repo, "rev-parse", "--verify", "HEAD^1").Trim();
    Console.WriteLine($"old build: {baseSha[..9]}   new build: {head[..9]}{(Git(repo, "status", "--porcelain").Trim().Length > 0 ? " plus uncommitted edits" : "")}");

    Directory.CreateDirectory(work);

    Step("building the old build");
    Git(repo, "worktree", "add", "--detach", trunkTree, baseSha);
    worktreeAdded = true;
    Publish(trunkTree, trunkOut);

    Step("building the new build");
    Publish(repo, branchOut);

    Step("making scratch databases");
    await MakeDatabasesAsync();
    databasesMade = true;

    // a, b: the trunk on its own. Whatever goes wrong here is not the branch's.
    var seeded = new Seeded();
    try
    {
        Step("old build migrates an empty database");
        await MigrateAsync(trunkOut);

        Step("old build files a project, an issue and a comment");
        await using (var trunk = await ApiProcess.StartAsync(trunkOut, hatchDb, quartzDb, migrate: false))
        {
            var session = new Session("old build", trunk.Client, failures);
            seeded = await session.SeedAsync();
            if (failures.Count > 0) throw new TrunkBroken(string.Join(Environment.NewLine, failures));
        }
    }
    catch (Exception e) when (e is not TrunkBroken)
    {
        throw new TrunkBroken(e.Message);
    }

    // c: the branch's migrations, over the rows the trunk just wrote.
    Step("new build migrates what the old build filed");
    try
    {
        await MigrateAsync(branchOut);
    }
    catch (Exception e)
    {
        failures.Add($"new build, migrate: {e.Message}");
    }

    // d: the old build on the new schema.
    if (failures.Count == 0)
    {
        Step("old build runs on the new schema");
        try
        {
            await using var trunk = await ApiProcess.StartAsync(trunkOut, hatchDb, quartzDb, migrate: false);
            try
            {
                var session = new Session("old build", trunk.Client, failures);
                await session.RunAsync(seeded);
            }
            finally
            {
                oldApiLog = trunk.LastLines(20);
            }
        }
        catch (Exception e)
        {
            failures.Add($"old build, start: {e.Message}");
        }

        // e: the new build reads what the old one wrote.
        Step("new build reads what the old build filed");
        try
        {
            await using var branch = await ApiProcess.StartAsync(branchOut, hatchDb, quartzDb, migrate: false);
            var session = new Session("new build", branch.Client, failures);
            await session.ReadBackAsync(seeded);
        }
        catch (Exception e)
        {
            failures.Add($"new build, start: {e.Message}");
        }
    }
}
catch (TrunkBroken e)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine("The trunk's own build is broken, so the branch was not tried. This is not the branch's fault; the trunk's own checks say what is wrong.");
    Console.Error.WriteLine(e.Message);
    return 1;
}
catch (Exception e)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine($"The check could not run: {e.Message}");
    return 1;
}
finally
{
    if (databasesMade) await DropDatabasesAsync();
    if (worktreeAdded)
    {
        try { Git(repo, "worktree", "remove", "--force", trunkTree); }
        catch (Exception e) { Console.Error.WriteLine($"could not remove the worktree {trunkTree}: {e.Message}"); }
    }
    try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
    catch (Exception) { /* a temp directory the next reboot clears */ }
}

if (failures.Count == 0)
{
    Console.WriteLine();
    Console.WriteLine("ok: the old build served its reads and writes on the new schema, and the new build read what it filed.");
    return 0;
}

Console.Error.WriteLine();
Console.Error.WriteLine($"FAILED: {failures.Count} request(s) the old build could not serve on the new schema, or the new build could not read back:");
foreach (var failure in failures) Console.Error.WriteLine("  " + failure);
if (oldApiLog.Count > 0)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine("The old build's last log lines:");
    foreach (var line in oldApiLog) Console.Error.WriteLine("  " + line);
}
return 1;

// ---- steps ----

static void Step(string what) => Console.WriteLine($"==> {what}");

void Publish(string tree, string output)
{
    // The same flags the image's publish passes (src/Hatch.Api/Dockerfile.api):
    // they keep npm out, and the API starts without the bundles.
    var (code, text) = Run(tree, "dotnet", "publish", "src/Hatch.Api/Hatch.Api.csproj", "-c", "Release", "-o", output,
        "-p:SkipAuthBuild=true", "-p:SkipChromeBuild=true", "-p:SkipPeckBuild=true", "--nologo", "-v", "q");
    if (code != 0)
        throw new InvalidOperationException($"dotnet publish of {tree} failed with exit {code}:{Environment.NewLine}{Tail(text, 30)}");

    // The bundles are not built, so the publish has no wwwroot, and the host
    // reads a missing one as a null web root and stops (Program.cs, the apps
    // path). An empty one is what the image has before the SPAs are copied in.
    Directory.CreateDirectory(Path.Combine(output, "wwwroot"));
}

async Task MigrateAsync(string output)
{
    await using var process = ApiProcess.Launch(output, hatchDb, quartzDb, migrate: true);
    var exited = await process.WaitForExitAsync(TimeSpan.FromMinutes(5));
    if (!exited) throw new InvalidOperationException($"migrate did not finish in 5 minutes:{Environment.NewLine}{Indent(process.LastLines(20))}");
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"migrate exited {process.ExitCode}:{Environment.NewLine}{Indent(process.LastLines(20))}");
}

async Task MakeDatabasesAsync()
{
    await using var maintenance = Maintenance();
    await maintenance.OpenAsync();
    foreach (var name in new[] { hatchName, quartzName })
    {
        // FORCE: a run that was killed may have left one behind.
        await ExecuteAsync(maintenance, $"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)");
        await ExecuteAsync(maintenance, $"CREATE DATABASE {Quote(name)}");
    }

    // The DDL the compose db container runs on its own first boot, read from
    // where it lives rather than copied: everything after its `\c quartz` line,
    // which only psql can execute.
    var pginit = await File.ReadAllTextAsync(Path.Combine(repo, "containers", "hatch-db", "pginit.sql"));
    var afterConnect = pginit.IndexOf("\\c quartz", StringComparison.Ordinal);
    if (afterConnect < 0) throw new InvalidOperationException("containers/hatch-db/pginit.sql has no `\\c quartz` line to split the Quartz DDL from.");
    await using var quartz = new NpgsqlConnection(quartzDb);
    await quartz.OpenAsync();
    await ExecuteAsync(quartz, pginit[(afterConnect + "\\c quartz".Length)..]);
}

async Task DropDatabasesAsync()
{
    try
    {
        NpgsqlConnection.ClearAllPools();
        await using var maintenance = Maintenance();
        await maintenance.OpenAsync();
        foreach (var name in new[] { hatchName, quartzName })
            await ExecuteAsync(maintenance, $"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)");
    }
    catch (Exception e)
    {
        Console.Error.WriteLine($"could not drop {hatchName} and {quartzName}: {e.Message}");
    }
}

NpgsqlConnection Maintenance() =>
    new(new NpgsqlConnectionStringBuilder(Named(template, "postgres").ConnectionString) { CommandTimeout = 60 }.ConnectionString);

static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
{
    await using var command = new NpgsqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}

static NpgsqlConnectionStringBuilder Named(NpgsqlConnectionStringBuilder template, string database) =>
    new(template.ConnectionString) { Database = database };

static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

// A URI turned into what Npgsql wants, or a keyword string left alone: the
// variable is set from a Makefile target (keywords) and a CI service container
// (a URL). The same shape as src/Hatch.Api.Tests/Hatch/HatchDatabase.cs.
static string ToConnectionString(string value)
{
    if (!value.Contains("://")) return value;

    var uri = new Uri(value);
    var credentials = uri.UserInfo.Split(':', 2);
    return string.Join(';',
    [
        $"Host={uri.Host}",
        $"Port={(uri.Port > 0 ? uri.Port : 5432)}",
        $"Database={uri.AbsolutePath.TrimStart('/')}",
        $"Username={Uri.UnescapeDataString(credentials[0])}",
        .. credentials.Length > 1 ? new[] { $"Password={Uri.UnescapeDataString(credentials[1])}" } : [],
    ]);
}

static string Git(string directory, params string[] arguments)
{
    var (code, text) = Run(directory, "git", arguments);
    if (code != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} exited {code}: {text.Trim()}");
    return text;
}

static (int Code, string Output) Run(string directory, string file, params string[] arguments)
{
    var info = new ProcessStartInfo(file)
    {
        WorkingDirectory = directory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var argument in arguments) info.ArgumentList.Add(argument);

    using var process = Process.Start(info)!;
    var output = new StringBuilder();
    process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
    process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    process.WaitForExit();
    return (process.ExitCode, output.ToString());
}

static string Tail(string text, int lines) =>
    string.Join(Environment.NewLine, text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(lines));

static string Indent(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines.Select(l => "  " + l));

// ---- the API as a child process ----

sealed class TrunkBroken(string message) : Exception(message);

sealed record Seeded(string? IssueKey = null, string? Title = null, string? CommentBody = null, int? ProjectId = null);

sealed class ApiProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HttpClient Client { get; private set; } = null!;

    public int ExitCode => _process.ExitCode;

    private ApiProcess(Process process)
    {
        _process = process;
    }

    public static ApiProcess Launch(string output, string hatchDb, string quartzDb, bool migrate, int port = 0)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = output,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.Combine(output, "Hatch.Api.dll"));
        info.Environment["ConnectionStrings__Hatch"] = hatchDb;
        info.Environment["ConnectionStrings__Quartz"] = quartzDb;
        info.Environment["Auth__Enabled"] = "false";
        if (port > 0) info.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        if (migrate) info.Environment["HATCH_MIGRATE"] = "1";

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var api = new ApiProcess(process);
        process.OutputDataReceived += (_, e) => api.Add(e.Data);
        process.ErrorDataReceived += (_, e) => api.Add(e.Data);
        process.Exited += (_, _) => api._exited.TrySetResult();
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return api;
    }

    private void Add(string? line)
    {
        if (line is null) return;
        _log.Enqueue(line);
        while (_log.Count > 200) _log.TryDequeue(out _);
    }

    public List<string> LastLines(int count) => _log.TakeLast(count).ToList();

    public static async Task<ApiProcess> StartAsync(string output, string hatchDb, string quartzDb, bool migrate)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var api = Launch(output, hatchDb, quartzDb, migrate, port);
        api.Client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(60) };

        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            if (api._exited.Task.IsCompleted)
            {
                var lines = api.LastLines(20);
                await api.DisposeAsync();
                throw new InvalidOperationException($"the API exited before it answered /health/ready:{Environment.NewLine}{Tail(lines)}");
            }

            try
            {
                using var response = await api.Client.GetAsync("/health/ready");
                if (response.StatusCode == HttpStatusCode.OK) return api;
            }
            catch (HttpRequestException) { /* not listening yet */ }
            catch (TaskCanceledException) { /* a slow first answer */ }

            if (DateTime.UtcNow > deadline)
            {
                var lines = api.LastLines(20);
                await api.DisposeAsync();
                throw new InvalidOperationException($"the API did not answer /health/ready with 200 in 90 s:{Environment.NewLine}{Tail(lines)}");
            }

            await Task.Delay(500);
        }
    }

    public async Task<bool> WaitForExitAsync(TimeSpan limit)
    {
        var done = await Task.WhenAny(_exited.Task, Task.Delay(limit));
        if (done != _exited.Task) return false;
        // The streams drain after the exit event; this lets the last lines land.
        _process.WaitForExit();
        return true;
    }

    private static string Tail(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines.Select(l => "  " + l));

    public ValueTask DisposeAsync()
    {
        Client?.Dispose();
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            _process.WaitForExit(15000);
        }
        catch (InvalidOperationException) { /* already gone */ }
        _process.Dispose();
        return ValueTask.CompletedTask;
    }
}

// ---- what a person would do ----

sealed class Session(string build, HttpClient client, List<string> failures)
{
    private const string Word = "probe";

    private int? _firstStatus;
    private int? _nextStatus;

    /// <summary>One call. A 5xx, a timeout or a dropped connection is a failure; a 4xx is only logged.</summary>
    private async Task<(int Status, string Body)> CallAsync(string method, string path, object? body = null)
    {
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            var status = (int)response.StatusCode;
            if (status >= 500) Fail(method, path, status.ToString(), text);
            else if (status >= 400) Console.WriteLine($"  {build}: {method} {path} -> {status} (a refusal, not a failure)");
            return (status, text);
        }
        catch (TaskCanceledException)
        {
            Fail(method, path, "timeout", "no answer in 60 s");
            return (0, "");
        }
        catch (HttpRequestException e)
        {
            Fail(method, path, "dropped", e.Message);
            return (0, "");
        }
    }

    private void Fail(string method, string path, string status, string text)
    {
        // Whitespace collapsed first: an exception page is mostly indentation, and the
        // 300 characters should be the message.
        var flat = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        failures.Add($"{build}: {method} {path} -> {status}: {(flat.Length > 300 ? flat[..300] : flat)}");
    }

    private async Task PickColumnsAsync()
    {
        var (status, text) = await CallAsync("GET", "/api/statuses");
        if (status != 200) return;
        // By sort order, and not by name: columns are renamed, added and moved.
        var open = JsonNode.Parse(text)!.AsArray()
            .Where(s => !s!["isTerminal"]!.GetValue<bool>() && !s["isDeferred"]!.GetValue<bool>())
            .OrderBy(s => s!["sortOrder"]!.GetValue<int>())
            .ToList();
        if (open.Count > 0) _firstStatus = open[0]!["id"]!.GetValue<int>();
        if (open.Count > 1) _nextStatus = open[1]!["id"]!.GetValue<int>();
    }

    /// <summary>The old build's first pass: it files what the branch's migrations will have to carry over.</summary>
    public async Task<Seeded> SeedAsync()
    {
        var (projectStatus, projectText) = await CallAsync("POST", "/api/projects", new { key = "OLDCK", name = "Old code check" });
        if (projectStatus != 201 && projectStatus != 200) { Refused("POST /api/projects", projectStatus, projectText); return new Seeded(); }
        var projectId = JsonNode.Parse(projectText)!["id"]!.GetValue<int>();

        var title = $"Old build {Word} issue";
        var (issueStatus, issueText) = await CallAsync("POST", "/api/issues", new { projectId, type = "task", title });
        if (issueStatus != 201 && issueStatus != 200) { Refused("POST /api/issues", issueStatus, issueText); return new Seeded(); }
        var key = JsonNode.Parse(issueText)!["key"]!.GetValue<string>();

        var body = "Filed by the old build before the migration.";
        var (commentStatus, commentText) = await CallAsync("POST", $"/api/issues/{key}/comments", new { body });
        if (commentStatus != 201 && commentStatus != 200) { Refused($"POST /api/issues/{key}/comments", commentStatus, commentText); return new Seeded(); }

        return new Seeded(key, title, body, projectId);
    }

    private void Refused(string call, int status, string text) =>
        failures.Add($"{build}: {call} -> {status}: {(text.Length > 300 ? text[..300] : text)} (the seed pass needs it to file the rows the migration runs over)");

    /// <summary>The old build on the new schema: reads a person makes, then writes.</summary>
    public async Task RunAsync(Seeded seeded)
    {
        if (seeded.IssueKey is null) { failures.Add($"{build}: nothing was seeded"); return; }

        await PickColumnsAsync();
        await ReadsAsync(seeded.IssueKey);

        // Writes: a new comment on the old row, a new issue, and a move.
        await CallAsync("POST", $"/api/issues/{seeded.IssueKey}/comments", new { body = "Written by the old build on the new schema." });

        var (status, text) = await CallAsync("POST", "/api/issues", new { projectId = seeded.ProjectId, type = "task", title = $"Second {Word} issue", statusId = _firstStatus });
        var second = status is 200 or 201 ? JsonNode.Parse(text)?["key"]?.GetValue<string>() : null;

        if (_nextStatus is int next)
            await CallAsync("POST", $"/api/issues/{second ?? seeded.IssueKey}/move", new { statusId = next });

        await ReadsAsync(second ?? seeded.IssueKey);
    }

    private async Task ReadsAsync(string key)
    {
        await CallAsync("GET", "/api/board");
        await CallAsync("GET", $"/api/issues/{key}");
        await CallAsync("GET", $"/api/issues/{key}/comments");
        await CallAsync("GET", $"/api/search?q={Word}");
    }

    /// <summary>The new build, reading what the old one filed: the same reads, and the rows must say what was filed.</summary>
    public async Task ReadBackAsync(Seeded seeded)
    {
        if (seeded.IssueKey is null) return;

        await PickColumnsAsync();
        await ReadsAsync(seeded.IssueKey);

        var (issueStatus, issueText) = await CallAsync("GET", $"/api/issues/{seeded.IssueKey}");
        if (issueStatus == 200)
        {
            var title = JsonNode.Parse(issueText)?["title"]?.GetValue<string>();
            if (title != seeded.Title)
                failures.Add($"{build}: GET /api/issues/{seeded.IssueKey} -> 200 but the title is \"{title}\", not the \"{seeded.Title}\" the old build filed");
        }

        var (commentStatus, commentText) = await CallAsync("GET", $"/api/issues/{seeded.IssueKey}/comments");
        if (commentStatus == 200 && !commentText.Contains(seeded.CommentBody!, StringComparison.Ordinal))
            failures.Add($"{build}: GET /api/issues/{seeded.IssueKey}/comments -> 200 but the comment the old build filed is not in it");
    }
}
