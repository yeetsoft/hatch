namespace Hatch.Cli.Tests;

/// <summary>
/// Keeps true what stops "Text file busy": a file a test starts is made by
/// <see cref="RunnableFile"/>, never by a write and a chmod in the test host.
/// A line that sets, or reads, an execute bit is named unless its file is on
/// the list below with the reason it is never started. It starts no process and
/// runs on every system.
/// </summary>
public class RunnableFileGuardTests
{
    private const string Instruction =
        "use RunnableFile.Script or RunnableFile.CopyOf for a file that is started, "
        + "or add an entry with a reason to RunnableFileGuardTests.NeverStarted for one that is not";

    private static readonly string[] Tokens = ["UserExecute", "GroupExecute", "OtherExecute", "UnixCreateMode", "\"chmod\""];

    /// <summary>
    /// The files that carry an execute bit and are never started: how many lines
    /// match, and the whole case for leaving them be. A count, since line numbers
    /// move with every edit to a large file; a use added to a listed file fails.
    /// </summary>
    private static readonly Dictionary<string, (int Lines, string Reason)> NeverStarted = new(StringComparer.Ordinal)
    {
        ["DetectTests.cs"] = (1, "FakePath makes empty files for Reach.Find to find; every detector call in the class takes a stand-in probe, so none is started."),
        ["ConfigCommandTests.cs"] = (1, "ShellAndPath makes an empty node for PATH; each caller passes a stand-in detectProbe, so none is started."),
        ["IncrementTests.cs"] = (2, "An empty rtk that SessionHooks.Rtk finds and writes into the session settings; nothing starts it."),
        ["ReachTests.cs"] = (2, "Empty tool files that Reach.Find must find or skip; nothing starts them."),
        ["InstallPwshTests.cs"] = (1, "Reads the bit on the pwsh an installer unpacked, to assert it is set; sets nothing and starts nothing."),
        ["CheckoutTests.cs"] = (2, "A directory, made read-only and back; on a directory the bit means it can be entered, and nothing is started."),
    };

    /// <summary>The 1-based lines of <paramref name="text"/> that set or read an execute bit. CRLF reads as LF.</summary>
    internal static List<(int Line, string Text)> Matches(string text)
    {
        var found = new List<(int, string)>();
        var lines = text.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (Tokens.Any(token => line.Contains(token, StringComparison.Ordinal))) found.Add((i + 1, line.Trim()));
        }

        return found;
    }

    [Fact]
    public void EveryExecuteBitInTheCommandLineTests_IsMadeByRunnableFile_OrIsListedWithAReason()
    {
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (path, name) in TestFiles())
        {
            var matches = Matches(File.ReadAllText(path));
            if (matches.Count == 0) continue;
            seen.Add(name);

            if (NeverStarted.TryGetValue(name, out var entry))
            {
                if (entry.Lines != matches.Count)
                    problems.Add($"{name} holds {matches.Count} such line(s), the list says {entry.Lines}: {Where(name, matches)}");
            }
            else
            {
                problems.Add($"{name} sets or reads an execute bit and is not listed: {Where(name, matches)}");
            }
        }

        foreach (var name in NeverStarted.Keys.Where(name => !seen.Contains(name)).Order())
            problems.Add($"{name} is listed and holds no line that sets or reads an execute bit; remove its entry");

        Assert.True(problems.Count == 0, $"{Instruction}.{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }

    [Fact]
    public void EveryEntryOnTheList_SaysWhyItsFileIsNeverStarted()
    {
        var bare = NeverStarted
            .Where(entry => string.IsNullOrWhiteSpace(entry.Value.Reason) || entry.Value.Lines < 1)
            .Select(entry => entry.Key)
            .Order()
            .ToList();

        Assert.True(bare.Count == 0, $"an entry needs a reason and a count above zero: {string.Join(", ", bare)}");
    }

    /// <summary>
    /// The script this guard exists for, as <c>PassTurnTests.StandIn</c> wrote it before the move:
    /// a write, and a chmod on a file the test host had just made. It is named.
    /// </summary>
    [Fact]
    public void TheOldStandIn_IsNamed()
    {
        const string Old = """
            private static string StandIn(string body)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, $"#!/bin/sh\ncat > \"$0.prompt\"\nls -A | wc -l > \"$0.files\"\npwd > \"$0.where\"\n{body}\n");
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return path;
            }
            """;

        var named = Matches(Old);

        Assert.Single(named);
        Assert.Equal(5, named[0].Line);
        Assert.Contains("SetUnixFileMode", named[0].Text);
    }

    [Fact]
    public void ALineEndingMakesNoDifference()
    {
        var lf = Matches("a\nFile.SetUnixFileMode(p, UnixFileMode.UserExecute);\nb\n");
        var crlf = Matches("a\r\nFile.SetUnixFileMode(p, UnixFileMode.UserExecute);\r\nb\r\n");

        Assert.Equal(lf, crlf);
        Assert.Equal(2, Assert.Single(crlf).Line);
        Assert.Empty(Matches("var x = 1;\nFile.WriteAllText(p, t);\n"));
    }

    private static string Where(string name, List<(int Line, string Text)> matches) =>
        string.Join("; ", matches.Select(match => $"{name}:{match.Line} {match.Text}"));

    /// <summary>Every source file in the command line tests but <c>RunnableFile.cs</c> and this one.</summary>
    private static IEnumerable<(string Path, string Name)> TestFiles()
    {
        var project = Path.Combine(Root(), "src", "Hatch.Cli.Tests");

        foreach (var file in Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(project, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")) continue;

            var name = Path.GetFileName(file);
            if (name is "RunnableFile.cs" or "RunnableFileGuardTests.cs") continue;

            yield return (file, name);
        }
    }

    /// <summary>The repository, found the way the other tests that open a file in it find it.</summary>
    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".github", "ci-scope.sh"))) return directory.FullName;
        }

        throw new FileNotFoundException($"Could not find .github/ci-scope.sh above {AppContext.BaseDirectory}.");
    }
}
