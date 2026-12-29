using Hatch.Api.Tests.Hatch;

namespace Hatch.Api.Tests;

/// <summary>
/// A test under <c>E2e/</c> can wait on the browser the wrong way: a raw
/// <c>WaitForURLAsync</c> can miss a <c>pushState</c>, and a bare
/// <c>Task.Delay</c>/<c>WaitForTimeoutAsync</c> is a guess at how long
/// something takes rather than a wait on the real thing. This reads the
/// files directly under <c>E2e/</c> and fails the build on either, so the
/// rule sits beside the tests it watches rather than relying on review.
///
/// <para>A <c>WaitForURLAsync</c> call is always a violation. A pause is
/// allowed up to the count already recorded for its file in
/// <c>E2e/PauseCounts.txt</c> (0 where the file is unlisted); every pause
/// past that budget is a violation unless the line directly above it reads
/// <c>// Pause: &lt;reason&gt;</c>, which excuses it from the budget
/// entirely.</para>
///
/// <para>Needs no database and no browser - it reads text files from the
/// repository.</para>
/// </summary>
public class BrowserWaitRulesTests
{
    private static bool IsCommentLine(string line) => line.TrimStart().StartsWith("//");

    private static List<string> FindViolations(string fileName, string text, int pauseLimit)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var violations = new List<string>();
        var pauseCount = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var isComment = IsCommentLine(line);

            if (!isComment && line.Contains("WaitForURLAsync"))
            {
                violations.Add($"E2e/{fileName}:{i + 1} calls WaitForURLAsync, which can miss a pushState: use E2eHarness.WaitForAddressAsync");
            }

            if (!isComment && (line.Contains("Task.Delay") || line.Contains("WaitForTimeoutAsync")))
            {
                var above = i > 0 ? lines[i - 1].Trim() : "";
                if (above.StartsWith("// Pause:"))
                {
                    continue;
                }

                if (pauseCount >= pauseLimit)
                {
                    violations.Add($"E2e/{fileName}:{i + 1} is an uncommented pause and {fileName} already has {pauseLimit} in PauseCounts.txt: add \"// Pause: <reason>\" above it, or wait on the real thing with E2eHarness instead");
                }

                pauseCount++;
            }
        }

        return violations;
    }

    private static Dictionary<string, int> ParsePauseCounts(string text)
    {
        var counts = new Dictionary<string, int>();
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var parts = trimmed.Split(' ');
            counts[parts[0]] = int.Parse(parts[1]);
        }

        return counts;
    }

    [Fact]
    public void AWaitForURLAsyncCall_IsAViolation_NamingWaitForAddressAsync()
    {
        var violations = FindViolations("Example.cs", "await page.WaitForURLAsync(\"**/x\");\n", 0);

        Assert.Equal(
            new[] { "E2e/Example.cs:1 calls WaitForURLAsync, which can miss a pushState: use E2eHarness.WaitForAddressAsync" },
            violations);
    }

    [Fact]
    public void APausePastItsFilesLimit_WithNoCommentAbove_IsAViolation()
    {
        var text = "await Task.Delay(100);\nawait Task.Delay(200);\n";

        var violations = FindViolations("Example.cs", text, 1);

        Assert.Equal(
            new[] { "E2e/Example.cs:2 is an uncommented pause and Example.cs already has 1 in PauseCounts.txt: add \"// Pause: <reason>\" above it, or wait on the real thing with E2eHarness instead" },
            violations);
    }

    [Fact]
    public void TheSamePause_WithAPauseCommentDirectlyAbove_IsNotAViolation_EvenPastTheLimit()
    {
        var text = "await Task.Delay(100);\n// Pause: waiting for the toast to settle\nawait Task.Delay(200);\n";

        var violations = FindViolations("Example.cs", text, 1);

        Assert.Empty(violations);
    }

    [Fact]
    public void ACommentThatMerelyNamesWaitForURLAsync_IsNotAViolation()
    {
        var text = "// never call WaitForURLAsync here, it can miss a pushState\n";

        var violations = FindViolations("Example.cs", text, 0);

        Assert.Empty(violations);
    }

    [Fact]
    public async Task TheRealE2eTree_HasNoViolations()
    {
        var root = MinimalDatabases.RepositoryRoot();
        var e2eDir = Path.Combine(root, "src", "Hatch.Api.Tests", "E2e");
        var pauseCounts = ParsePauseCounts(await File.ReadAllTextAsync(Path.Combine(e2eDir, "PauseCounts.txt")));

        var violations = new List<string>();
        foreach (var file in Directory.GetFiles(e2eDir, "*.cs").OrderBy(f => f))
        {
            var fileName = Path.GetFileName(file);
            var text = await File.ReadAllTextAsync(file);
            var limit = pauseCounts.TryGetValue(fileName, out var recorded) ? recorded : 0;
            violations.AddRange(FindViolations(fileName, text, limit));
        }

        Assert.Empty(violations);
    }
}
