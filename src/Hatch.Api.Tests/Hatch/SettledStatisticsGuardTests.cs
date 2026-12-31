using System.Text.RegularExpressions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Keeps every <c>VACUUM</c> and <c>ANALYZE</c> the tests send in one place,
/// <see cref="SettledStatistics.SettleAsync"/>. A seed that sends its own misses the rest of the
/// settle step, and what is read or planned after it then costs differently from run to run.
/// </summary>
public partial class SettledStatisticsGuardTests
{
    private static readonly Dictionary<string, string> Exceptions = new()
    {
        [$"{nameof(SettledStatistics)}.cs"] = "the one place that sends them",
        [$"{nameof(SettledStatisticsGuardTests)}.cs"] = "spells the words out to look for them",
    };

    /// <summary>Every test source file is read for the statement. No database is needed.</summary>
    [Fact]
    public void OnlySettledStatisticsSendsVacuumOrAnalyze()
    {
        var project = Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests");

        var offenders = Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(project, path) && !Exceptions.ContainsKey(Path.GetFileName(path)))
            .SelectMany(path => OffendingLines(File.ReadAllText(path))
                .Select(line => (File: Path.GetRelativePath(project, path), Line: line)))
            .OrderBy(offender => offender.File, StringComparer.Ordinal)
            .ThenBy(offender => offender.Line)
            .Select(offender => $"{offender.File}:{offender.Line}")
            .ToList();

        Assert.True(offenders.Count == 0,
            $"call {nameof(SettledStatistics)}.{nameof(SettledStatistics.SettleAsync)} instead of sending " +
            $"VACUUM or ANALYZE:\n{string.Join("\n", offenders)}");
    }

    [Fact]
    public void TheCheck_SeesAStatementInALiteral_AndLeavesOneThatOnlyNamesIt()
    {
        const string caught = """"
            await Run("VACUUM (ANALYZE)");
            await Run($"vacuum {table}");
            await Run("  Analyze");
            await Run(@"VACUUM ""Issues""");
            await Run("""
                ANALYZE
                """);
            """";
        const string left = """"
            // "VACUUM"
            /// <c>"ANALYZE"</c>
            Run(); // then "VACUUM"
            /* "VACUUM"
               "ANALYZE" */
            await Run("EXPLAIN (ANALYZE, BUFFERS) SELECT 1");
            var name = "Analyzer";
            await VacuumAsync();
            """";
        // A quote or a comment mark held inside a literal must not hide what follows it.
        const string after = """"
            var quote = '"'; await Run("VACUUM");
            var url = "http://"; await Run("ANALYZE");
            """";

        Assert.Equal([1, 2, 3, 4, 5], OffendingLines(caught));
        Assert.Empty(OffendingLines(left));
        Assert.Equal([1, 2], OffendingLines(after));
    }

    /// <summary>The line each offending string literal opens on. Comments are read past.</summary>
    private static List<int> OffendingLines(string source) =>
        CommentOrLiteral().Matches(source)
            .Where(token => Statement().IsMatch(token.Value))
            .Select(token => source.AsSpan(0, token.Index).Count('\n') + 1)
            .ToList();

    // One pass from left to right, so whichever opens first wins: a // inside a string is not a
    // comment, and a quote inside a comment is not a string. The char literal is here only so
    // that the quote in '"' does not open a string.
    [GeneratedRegex("""
        //[^\n]*
        | /\*.*?\*/
        | \$*(?<quotes>"{3,}).*?\k<quotes>
        | (?:\$@|@\$|@)"(?:""|[^"])*"
        | \$?"(?:\\.|[^"\\\n])*"
        | '(?:\\.|[^'\\\n])+'
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.Singleline)]
    private static partial Regex CommentOrLiteral();

    // Anchored on the opening quote, so a comment never matches, nor EXPLAIN (ANALYZE ...).
    [GeneratedRegex("""^[$@]*"+\s*(VACUUM|ANALYZE)\b""", RegexOptions.IgnoreCase)]
    private static partial Regex Statement();

    private static bool IsBuildOutput(string project, string path)
    {
        var first = Path.GetRelativePath(project, path).Split(Path.DirectorySeparatorChar)[0];
        return first is "obj" or "bin";
    }
}
