using System.Text.RegularExpressions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Every line in the API that changes the title of an issue that exists,
/// listed with the reason it may, the way <c>DescriptionWriteAuditTests</c>
/// lists what writes the description. A new line fails the build until
/// somebody writes the sentence, so a route added later cannot slip past the
/// refusal of a key at a locked title; a listed line that changes or goes away
/// fails it too.
/// </summary>
/// <remarks>
/// <c>IssueTitleRefusalTests</c> pins the refusal itself; this holds the other
/// half, that no new route retitles an issue unseen. Filing sets the title
/// of a new issue and is not a write to an issue that exists, so it is not
/// listed.
/// <para>
/// What it cannot see: a new route that reuses a listed write (staging an edit
/// through <c>StageEditAsync</c>, since the refusal of a key sits in
/// <c>PatchIssue</c>), a tuple assignment, a <c>SetProperty</c> split over
/// lines, and raw SQL. The route test covers the routes that exist today; a
/// new one needs a line in it.
/// </para>
/// </remarks>
public class TitleWriteAuditTests
{
    /// <summary>
    /// <c>File</c> and the trimmed line, how many times it appears, and why it
    /// may stand. The count is exact, and an edited line is a new line.
    /// </summary>
    private static readonly Dictionary<(string File, string Line), (int Count, string Why)> Lines = new()
    {
        [("IssuesController", "issue.Retitle(title);")] = (1,
            "The edit. PatchIssue refuses a key's new title at a locked issue before it stages anything, and "
            + "the bulk edit's request has no title to pass."),
        [("IssueSplitWriteController", "target.Retitle(retitled);")] = (1,
            "A cut gives the original the title the person or session sent with it. The call refuses a key's "
            + "title at a locked issue with a 403 before it stages anything; IssueSplitCutTests pins it."),
        [("Entities", "public void Retitle(string to)")] = (1,
            "The one writer of an existing issue's title. Every caller is listed on its own line, and a "
            + "caller that is a key is refused at locked before it gets here."),
        [("IssueWorkLogController", "entry.Title = title;")] = (1,
            "A work-log row's own title, a record about a session. The issue's title is not touched."),
        [("ConversationsController", ".ExecuteUpdateAsync(s => s.SetProperty(c => c.Title, title), ct);")] = (1,
            "A conversation's own title, set by the person's rename. No issue is touched; ConversationsTests pins it."),
        [("ConversationService", ".ExecuteUpdateAsync(s => s.SetProperty(x => x.Title, title), ct);")] = (1,
            "A conversation's own title, set by the first message sent into it, whoever sends it. "
            + "No issue is touched; ConversationsTests and ConversationServiceTests pin it."),
    };

    private static readonly Regex Write = new(
        @"\bRetitle\(|\w\.Title\s*=(?![=>])|\bSetProperty\(\s*\w+\s*=>\s*\w+\.Title\b",
        RegexOptions.Compiled);

    [Fact]
    public void EveryAssignment_IsListedWithItsReason_AndItsCount()
    {
        var found = Find();

        var unlisted = found.Where(f => !Lines.ContainsKey(f.Key)).ToList();
        Assert.True(
            unlisted.Count == 0,
            "A line assigns an issue's title and TitleWriteAuditTests.Lines does not list it: "
            + string.Join("; ", unlisted.SelectMany(u => u.Value.Select(p => $"{u.Key.File}.cs:{p} `{u.Key.Line}`")))
            + ". A key never retitles a locked issue. If a person's press or a new route writes it, list the line with "
            + "the sentence that says why it may, and pin the press in a test.");

        foreach (var (site, (count, _)) in Lines)
            if (found.TryGetValue(site, out var actual))
                Assert.True(actual.Count == count, $"{site.File} holds `{site.Line}` {actual.Count} times and the list says {count}");
    }

    [Fact]
    public void EveryListedLine_IsStillFound()
    {
        var found = Find();

        foreach (var site in Lines.Keys)
            Assert.True(
                found.ContainsKey(site),
                $"{site.File} no longer holds `{site.Line}` - if the line changed, list its new form with its reason; if it went away, take it off the list");
    }

    [Fact]
    public void EveryListedLine_SaysWhy()
    {
        foreach (var (site, (_, why)) in Lines)
            Assert.True(why.Length > 40, $"{site.File} `{site.Line}` needs a sentence saying why it may retitle an issue");
    }

    /// <summary>The file name and trimmed line to the line numbers it appears at, across the API's own source.</summary>
    private static Dictionary<(string File, string Line), List<int>> Find()
    {
        var root = Path.Combine(ApiRoot(), "src", "Hatch.Api");
        var found = new Dictionary<(string File, string Line), List<int>>();

        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"));

        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith("//") || !Write.IsMatch(line)) continue;

                var key = (Path.GetFileNameWithoutExtension(file), line);
                if (!found.TryGetValue(key, out var places)) found[key] = places = [];
                places.Add(i + 1);
            }
        }

        return found;
    }

    private static string ApiRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "src", "Hatch.Api", "Hatch.Api.csproj")))
                return directory.FullName;

        throw new DirectoryNotFoundException($"Could not find src/Hatch.Api above {AppContext.BaseDirectory}.");
    }
}
