using System.Text.RegularExpressions;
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
/// <para>A read taken once inside an <c>Assert.</c> call (a count, a text, a
/// value or a state) is a check that does not wait for the page, and it is
/// the reading-it-once-and-hoping habit behind a flaky case. The reads are
/// counted the same way, against the file's number in
/// <c>E2e/ReadCounts.txt</c> (0 where the file is unlisted), and each one past
/// it is a violation naming the <c>Assertions.Expect</c> call to use. A read
/// whose <c>Assert</c> has <c>// Read once: &lt;reason&gt;</c> on the line
/// above it is not counted. Unlike the pause number, this one only goes down:
/// a file with fewer reads than its number fails until the number is lowered,
/// and so does an entry for a file that is gone.</para>
///
/// <para>The rule follows the brackets of each <c>Assert.</c> call, so one that
/// runs over several lines is read whole, and ignores comments and string
/// text. It sees names only: a read behind a test's own helper is not seen.</para>
///
/// <para>Needs no database and no browser - it reads text files from the
/// repository.</para>
/// </summary>
public class BrowserWaitRulesTests
{
    private static bool IsCommentLine(string line) => line.TrimStart().StartsWith("//");

    private static List<string> FindViolations(string fileName, string text, int pauseLimit, int readLimit = 0)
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

        violations.AddRange(FindReadViolations(fileName, text, readLimit));
        return violations;
    }

    // Each read, and the wait that replaces it.
    private static readonly Dictionary<string, string> ReadsAndTheirWaits = new()
    {
        ["CountAsync"] = "ToHaveCountAsync",
        ["InnerTextAsync"] = "ToHaveTextAsync or ToContainTextAsync",
        ["TextContentAsync"] = "ToHaveTextAsync or ToContainTextAsync",
        ["AllInnerTextsAsync"] = "ToHaveTextAsync or ToContainTextAsync",
        ["AllTextContentsAsync"] = "ToHaveTextAsync or ToContainTextAsync",
        ["InputValueAsync"] = "ToHaveValueAsync",
        ["GetAttributeAsync"] = "ToHaveAttributeAsync",
        ["IsVisibleAsync"] = "ToBeVisibleAsync",
        ["IsHiddenAsync"] = "ToBeHiddenAsync",
        ["IsEnabledAsync"] = "ToBeEnabledAsync",
        ["IsDisabledAsync"] = "ToBeDisabledAsync",
        ["IsEditableAsync"] = "ToBeEditableAsync",
        ["IsCheckedAsync"] = "ToBeCheckedAsync",
    };

    private static readonly Regex AssertCall = new(
        @"(?<![A-Za-z0-9_])Assert\s*\.\s*[A-Za-z_]\w*(\s*<[^()]*?>)?\s*\(",
        RegexOptions.Compiled);

    private static readonly Regex ReadCall = new(
        @"\.\s*(?<name>" + string.Join("|", ReadsAndTheirWaits.Keys) + @")\s*\(",
        RegexOptions.Compiled);

    private static List<string> FindReadViolations(string fileName, string text, int readLimit)
    {
        text = text.Replace("\r\n", "\n");
        var lines = text.Split('\n');
        var masked = MaskCommentsAndStrings(text);

        var lineStarts = new List<int> { 0 };
        for (var k = 0; k < text.Length; k++)
        {
            if (text[k] == '\n')
            {
                lineStarts.Add(k + 1);
            }
        }

        int LineOf(int position)
        {
            var at = lineStarts.BinarySearch(position);
            return at >= 0 ? at : ~at - 1;
        }

        // A read inside an Assert inside an Assert is one read: key by position.
        var counted = new SortedDictionary<int, string>();
        var excused = new HashSet<int>();

        foreach (Match assert in AssertCall.Matches(masked))
        {
            var open = assert.Index + assert.Length - 1;
            var depth = 0;
            var close = masked.Length;
            for (var k = open; k < masked.Length; k++)
            {
                if (masked[k] == '(')
                {
                    depth++;
                }
                else if (masked[k] == ')' && --depth == 0)
                {
                    close = k;
                    break;
                }
            }

            var assertLine = LineOf(assert.Index);
            var above = assertLine > 0 ? lines[assertLine - 1].Trim() : "";
            var isExcused = above.StartsWith("// Read once:");

            foreach (Match read in ReadCall.Matches(masked.Substring(open, close - open)))
            {
                var position = open + read.Groups["name"].Index;
                if (isExcused)
                {
                    excused.Add(position);
                }
                else
                {
                    counted[position] = read.Groups["name"].Value;
                }
            }
        }

        foreach (var position in excused)
        {
            counted.Remove(position);
        }

        var violations = new List<string>();
        var seen = 0;
        foreach (var (position, name) in counted)
        {
            seen++;
            if (seen > readLimit)
            {
                violations.Add(
                    $"E2e/{fileName}:{LineOf(position) + 1} reads {name} once inside an Assert, and {fileName} has {counted.Count} such reads against {readLimit} in ReadCounts.txt: " +
                    $"use Assertions.Expect(...) with {ReadsAndTheirWaits[name]} inside deadline.BoundAsync, or add \"// Read once: <reason>\" above the Assert");
            }
        }

        if (counted.Count < readLimit)
        {
            violations.Add(
                counted.Count == 0
                    ? $"E2e/{fileName} has no reads inside an Assert but ReadCounts.txt allows {readLimit}: remove its line from ReadCounts.txt"
                    : $"E2e/{fileName} has {counted.Count} reads inside an Assert but ReadCounts.txt allows {readLimit}: lower it to {counted.Count}");
        }

        return violations;
    }

    private static List<string> FindStaleReadEntries(IEnumerable<string> fileNames, Dictionary<string, int> readCounts)
    {
        var present = fileNames.ToHashSet();
        return readCounts.Keys
            .Where(name => !present.Contains(name))
            .OrderBy(name => name)
            .Select(name => $"ReadCounts.txt lists {name}, which is not a file under E2e/: remove its line")
            .ToList();
    }

    /// <summary>
    /// The same text with comments and the inside of string and character
    /// literals blanked to spaces (line breaks kept, so every offset and line
    /// number is unchanged), so brackets and names are only ever read from code.
    /// </summary>
    private static string MaskCommentsAndStrings(string text)
    {
        var c = text.ToCharArray();
        var i = 0;
        MaskCode(c, ref i, false);
        return new string(c);
    }

    private static void Blank(char[] c, int from, int to)
    {
        for (var k = from; k < to && k < c.Length; k++)
        {
            if (c[k] != '\n' && c[k] != '\r')
            {
                c[k] = ' ';
            }
        }
    }

    // Runs to the end of the text, or, inside an interpolation hole, to its closing brace.
    private static void MaskCode(char[] c, ref int i, bool inHole)
    {
        var depth = 0;
        while (i < c.Length)
        {
            var ch = c[i];
            var next = i + 1 < c.Length ? c[i + 1] : '\0';

            if (ch == '/' && next == '/')
            {
                var start = i;
                while (i < c.Length && c[i] != '\n')
                {
                    i++;
                }

                Blank(c, start, i);
                continue;
            }

            if (ch == '/' && next == '*')
            {
                var start = i;
                i += 2;
                while (i + 1 < c.Length && !(c[i] == '*' && c[i + 1] == '/'))
                {
                    i++;
                }

                i = Math.Min(i + 2, c.Length);
                Blank(c, start, i);
                continue;
            }

            if (ch == '\'')
            {
                var start = ++i;
                while (i < c.Length && c[i] != '\'')
                {
                    if (c[i] == '\\')
                    {
                        i++;
                    }

                    i++;
                }

                Blank(c, start, i);
                i++;
                continue;
            }

            if (ch == '"')
            {
                MaskString(c, ref i);
                continue;
            }

            if (inHole)
            {
                if (ch == '{')
                {
                    depth++;
                }
                else if (ch == '}')
                {
                    if (depth == 0)
                    {
                        return;
                    }

                    depth--;
                }
            }

            i++;
        }
    }

    // Starts on the opening quote and ends just past the closing one.
    private static void MaskString(char[] c, ref int i)
    {
        var interpolated = false;
        var verbatim = false;
        for (var j = i - 1; j >= 0 && (c[j] == '$' || c[j] == '@'); j--)
        {
            interpolated |= c[j] == '$';
            verbatim |= c[j] == '@';
        }

        var quotes = 0;
        while (i + quotes < c.Length && c[i + quotes] == '"')
        {
            quotes++;
        }

        if (!verbatim && quotes >= 3)
        {
            var start = i + quotes;
            var closing = new string('"', quotes);
            var end = new string(c).IndexOf(closing, start, StringComparison.Ordinal);
            if (end < 0)
            {
                end = c.Length;
            }

            Blank(c, start, end);
            i = Math.Min(end + quotes, c.Length);
            return;
        }

        var segment = ++i;
        while (i < c.Length)
        {
            var ch = c[i];
            var next = i + 1 < c.Length ? c[i + 1] : '\0';

            if (!verbatim && ch == '\\')
            {
                i += 2;
            }
            else if (ch == '"')
            {
                if (verbatim && next == '"')
                {
                    i += 2;
                    continue;
                }

                break;
            }
            else if (interpolated && ch == '{' && next == '{')
            {
                i += 2;
            }
            else if (interpolated && ch == '}' && next == '}')
            {
                i += 2;
            }
            else if (interpolated && ch == '{')
            {
                Blank(c, segment, i);
                i++;
                MaskCode(c, ref i, true);
                i++;
                segment = i;
            }
            else
            {
                i++;
            }
        }

        Blank(c, segment, i);
        i++;
    }

    private static Dictionary<string, int> ParseCounts(string text)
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

    // Known failure #351 came of this line: the count is read the moment the window is resized.
    [Fact]
    public void ACountReadOnceInAnAssert_IsAViolation_NamingToHaveCountAsync()
    {
        var text = "Assert.Equal(0, await page.Locator(Another).CountAsync());\n";

        var violations = FindViolations("Example.cs", text, 0, 0);

        Assert.Equal(
            new[] { "E2e/Example.cs:1 reads CountAsync once inside an Assert, and Example.cs has 1 such reads against 0 in ReadCounts.txt: use Assertions.Expect(...) with ToHaveCountAsync inside deadline.BoundAsync, or add \"// Read once: <reason>\" above the Assert" },
            violations);
    }

    [Theory]
    [InlineData("CountAsync", "ToHaveCountAsync")]
    [InlineData("InnerTextAsync", "ToHaveTextAsync or ToContainTextAsync")]
    [InlineData("TextContentAsync", "ToHaveTextAsync or ToContainTextAsync")]
    [InlineData("AllInnerTextsAsync", "ToHaveTextAsync or ToContainTextAsync")]
    [InlineData("AllTextContentsAsync", "ToHaveTextAsync or ToContainTextAsync")]
    [InlineData("InputValueAsync", "ToHaveValueAsync")]
    [InlineData("GetAttributeAsync", "ToHaveAttributeAsync")]
    [InlineData("IsVisibleAsync", "ToBeVisibleAsync")]
    [InlineData("IsHiddenAsync", "ToBeHiddenAsync")]
    [InlineData("IsEnabledAsync", "ToBeEnabledAsync")]
    [InlineData("IsDisabledAsync", "ToBeDisabledAsync")]
    [InlineData("IsEditableAsync", "ToBeEditableAsync")]
    [InlineData("IsCheckedAsync", "ToBeCheckedAsync")]
    public void EachRead_IsAViolation_NamingTheCallToUseInstead(string read, string call)
    {
        var text = $"Assert.True(await page.Locator(X).{read}());\n";

        var violations = FindViolations("Example.cs", text, 0, 0);

        var violation = Assert.Single(violations);
        Assert.StartsWith($"E2e/Example.cs:1 reads {read} once", violation);
        Assert.Contains($"with {call} inside", violation);
    }

    [Fact]
    public void AReadWithinTheFilesNumber_IsNotAViolation()
    {
        var text = "Assert.Equal(1, await page.Locator(X).CountAsync());\nAssert.Equal(2, await page.Locator(Y).CountAsync());\n";

        Assert.Empty(FindViolations("Example.cs", text, 0, 2));
    }

    [Fact]
    public void OnlyTheReadsPastTheNumber_AreViolations_AndTheyNameTheFilesTotal()
    {
        var text = "Assert.Equal(1, await page.Locator(X).CountAsync());\nAssert.True(await page.Locator(Y).IsVisibleAsync());\n";

        var violations = FindViolations("Example.cs", text, 0, 1);

        var violation = Assert.Single(violations);
        Assert.StartsWith("E2e/Example.cs:2 reads IsVisibleAsync once inside an Assert, and Example.cs has 2 such reads against 1 in ReadCounts.txt", violation);
    }

    [Fact]
    public void AReadWhoseAssertHasAReadOnceCommentDirectlyAbove_IsNotCounted()
    {
        var text = "// Read once: the page is closed by now\nAssert.Equal(0, await page.Locator(X).CountAsync());\n";

        Assert.Empty(FindViolations("Example.cs", text, 0, 0));
    }

    [Fact]
    public void AReadOnceCommentTwoLinesAbove_DoesNotExcuseTheRead()
    {
        var text = "// Read once: too far\nvar x = 1;\nAssert.Equal(0, await page.Locator(X).CountAsync());\n";

        Assert.Single(FindViolations("Example.cs", text, 0, 0));
    }

    [Fact]
    public void AFileWithFewerReadsThanItsNumber_IsAViolation_SayingWhatToLowerItTo()
    {
        var text = "Assert.Equal(1, await page.Locator(X).CountAsync());\n";

        var violations = FindViolations("Example.cs", text, 0, 3);

        Assert.Equal(
            new[] { "E2e/Example.cs has 1 reads inside an Assert but ReadCounts.txt allows 3: lower it to 1" },
            violations);
    }

    [Fact]
    public void AFileWithNoReadsAndANumber_IsAViolation_SayingToRemoveTheLine()
    {
        var violations = FindViolations("Example.cs", "var x = 1;\n", 0, 2);

        Assert.Equal(
            new[] { "E2e/Example.cs has no reads inside an Assert but ReadCounts.txt allows 2: remove its line from ReadCounts.txt" },
            violations);
    }

    [Fact]
    public void AnEntryForAFileThatIsGone_IsAViolation()
    {
        var violations = FindStaleReadEntries(
            new[] { "Here.cs" },
            new Dictionary<string, int> { ["Here.cs"] = 1, ["Gone.cs"] = 2 });

        Assert.Equal(
            new[] { "ReadCounts.txt lists Gone.cs, which is not a file under E2e/: remove its line" },
            violations);
    }

    [Fact]
    public void AnAssertThatRunsOverSeveralLines_IsReadWhole_AndTheViolationNamesTheReadsLine()
    {
        var text = "Assert.Equal(\n    [\"First\", \"Second\"],\n    new[]\n    {\n        await Title(page, 0).InputValueAsync(),\n    });\n";

        var violations = FindViolations("Example.cs", text, 0, 0);

        var violation = Assert.Single(violations);
        Assert.StartsWith("E2e/Example.cs:5 reads InputValueAsync once", violation);
    }

    [Fact]
    public void AReadInsideAnAssertInsideAnAssert_IsCountedOnce()
    {
        var text = "Assert.All(items, item => Assert.True(await item.IsVisibleAsync()));\n";

        var violations = FindViolations("Example.cs", text, 0, 1);

        Assert.Empty(violations);
    }

    [Fact]
    public void AReadOutsideAnAssert_AssertionsExpect_AComment_AndAString_AreNotCounted()
    {
        var text = string.Join(
            "\n",
            "var n = await page.Locator(X).CountAsync();",
            "await Assertions.Expect(page.Locator(X)).ToHaveCountAsync(1);",
            "// Assert.Equal(0, await page.Locator(X).CountAsync());",
            "Assert.Equal(\"call .CountAsync() here\", message);",
            "Assert.Equal(@\"a \"\"quoted\"\" (.CountAsync()\", message);",
            "Assert.Equal($\"{n} ({\"x\"}\", message);",
            "Assert.Equal(\"\"\"(.CountAsync()\"\"\", message);",
            "");

        Assert.Empty(FindViolations("Example.cs", text, 0, 0));
    }

    [Fact]
    public void ABracketInAStringOrACharacter_DoesNotEndTheAssertEarly()
    {
        var text = "Assert.Equal(\")\", ')' + \"x\" + (await page.Locator(X).CountAsync()));\n";

        var violation = Assert.Single(FindViolations("Example.cs", text, 0, 0));
        Assert.StartsWith("E2e/Example.cs:1 reads CountAsync once", violation);
    }

    [Fact]
    public async Task TheRealE2eTree_HasNoViolations()
    {
        var root = MinimalDatabases.RepositoryRoot();
        var e2eDir = Path.Combine(root, "src", "Hatch.Api.Tests", "E2e");
        var pauseCounts = ParseCounts(await File.ReadAllTextAsync(Path.Combine(e2eDir, "PauseCounts.txt")));
        var readCounts = ParseCounts(await File.ReadAllTextAsync(Path.Combine(e2eDir, "ReadCounts.txt")));

        var violations = new List<string>();
        var fileNames = new List<string>();
        foreach (var file in Directory.GetFiles(e2eDir, "*.cs").OrderBy(f => f))
        {
            var fileName = Path.GetFileName(file);
            fileNames.Add(fileName);
            var text = await File.ReadAllTextAsync(file);
            var pauseLimit = pauseCounts.TryGetValue(fileName, out var pauses) ? pauses : 0;
            var readLimit = readCounts.TryGetValue(fileName, out var reads) ? reads : 0;
            violations.AddRange(FindViolations(fileName, text, pauseLimit, readLimit));
        }

        violations.AddRange(FindStaleReadEntries(fileNames, readCounts));

        // One to a line and in full: the runner shortens a collection, and the first run
        // against a new file's number needs every message.
        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }
}
