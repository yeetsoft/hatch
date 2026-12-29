using System.Diagnostics;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>
/// <c>.github/second-try.sh</c> turns a browser case that failed its first pass
/// and passed its second into a warning that keeps the first error (HA-4109).
/// It is run here over small test reports written for each case.
/// </summary>
public sealed class SecondTryScriptTests : IDisposable
{
    private const string Title = "::warning title=Passed on the second try::";

    private readonly string _dir = Directory.CreateTempSubdirectory("second-try").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void A_case_that_passed_on_retry_is_a_warning_with_its_first_error()
    {
        if (OperatingSystem.IsWindows()) return;

        var first = Trx(Failed("A.B.Case", "it broke", "at X.Y()"), Passed("A.B.Other"));
        var again = Trx(Passed("A.B.Case"));

        var output = Run(again, first);

        Assert.Equal(0, output.Code);
        Assert.Equal(
            $"{Title}A.B.Case%0Ait broke%0Aat X.Y()\n| A.B.Case\n| it broke\n| at X.Y()\n",
            output.Text);
    }

    [Fact]
    public void A_case_that_failed_both_times_has_no_warning()
    {
        if (OperatingSystem.IsWindows()) return;

        var output = Run(Trx(Failed("A.B.Case", "no", "st")), Trx(Failed("A.B.Case", "no", "st")));

        Assert.Equal("", output.Text);
        Assert.Equal(0, output.Code);
    }

    [Fact]
    public void A_theory_with_one_row_still_failing_has_no_warning()
    {
        if (OperatingSystem.IsWindows()) return;

        var first = Trx(Failed("A.B.Theory(x: 1)", "bad", "st"), Passed("A.B.Theory(x: 2)"));
        var again = Trx(Passed("A.B.Theory(x: 1)"), Failed("A.B.Theory(x: 2)", "bad", "st"));

        Assert.Equal("", Run(again, first).Text);
    }

    [Fact]
    public void A_theory_whose_rows_all_pass_the_second_time_is_one_warning()
    {
        if (OperatingSystem.IsWindows()) return;

        var first = Trx(Failed("A.B.Theory(x: 1)", "bad", "st"), Failed("A.B.Theory(x: 2)", "worse", "st"));
        var again = Trx(Passed("A.B.Theory(x: 1)"), Passed("A.B.Theory(x: 2)"));

        var lines = Run(again, first).Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Single(lines, line => line.StartsWith(Title, StringComparison.Ordinal));
        Assert.StartsWith($"{Title}A.B.Theory%0Abad%0Ast", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Percent_newlines_and_xml_entities_are_undone_then_escaped()
    {
        if (OperatingSystem.IsWindows()) return;

        var first = Trx(Failed("A.B.Case", "100% &lt;b&gt; &amp;lt; &quot;q&quot; &apos;s&apos;&#xD;&#xA;next", "st"));

        var output = Run(Trx(Passed("A.B.Case")), first);

        Assert.StartsWith($"{Title}A.B.Case%0A100%25 <b> &lt; \"q\" 's'%0D%0Anext%0Ast\n", output.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_log_line_starting_with_colons_is_prefixed()
    {
        if (OperatingSystem.IsWindows()) return;

        var first = Trx(Failed("A.B.Case", "first\n::error::pretend", "st"));

        var output = Run(Trx(Passed("A.B.Case")), first);

        var plain = output.Text.Split('\n').Skip(1).ToList();
        Assert.Contains("| ::error::pretend", plain);
        Assert.DoesNotContain(plain, line => line.StartsWith("::", StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_error_is_cut_to_three_thousand_characters()
    {
        if (OperatingSystem.IsWindows()) return;

        var first = Trx(Failed("A.B.Case", new string('x', 5000), "st"));

        var output = Run(Trx(Passed("A.B.Case")), first);

        var warning = output.Text.Split('\n')[0];
        Assert.Equal(Title.Length + "A.B.Case%0A".Length + 3000, warning.Length);
    }

    [Fact]
    public void A_missing_second_report_prints_nothing_and_succeeds()
    {
        if (OperatingSystem.IsWindows()) return;

        var output = Run(Path.Combine(_dir, "none.trx"), Trx(Failed("A.B.Case", "no", "st")));

        Assert.Equal("", output.Text);
        Assert.Equal(0, output.Code);
    }

    private static string Passed(string name) =>
        $"<UnitTestResult executionId=\"1\" testName=\"{name}\" outcome=\"Passed\" />";

    // Newlines are written literally, as the test SDK does; the caller escapes entities.
    private static string Failed(string name, string message, string stack) =>
        $"<UnitTestResult executionId=\"2\" testName=\"{name}\" outcome=\"Failed\"><Output><ErrorInfo>" +
        $"<Message>{message}</Message><StackTrace>{stack}</StackTrace></ErrorInfo></Output></UnitTestResult>";

    private string Trx(params string[] results)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.trx");
        File.WriteAllText(path, $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<TestRun><Results>\n{string.Join("\n", results)}\n</Results></TestRun>", new UTF8Encoding(false));
        return path;
    }

    private static (int Code, string Text) Run(string again, params string[] firsts)
    {
        var info = new ProcessStartInfo("/bin/bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add(Path.Combine(Root(), ".github", "second-try.sh"));
        info.ArgumentList.Add(again);
        foreach (var first in firsts) info.ArgumentList.Add(first);

        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, $"second-try.sh exited {process.ExitCode}: {error.Result}");
        return (process.ExitCode, output);
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".github", "second-try.sh"))) return directory.FullName;
        }

        throw new FileNotFoundException($"Could not find .github/second-try.sh above {AppContext.BaseDirectory}.");
    }
}
