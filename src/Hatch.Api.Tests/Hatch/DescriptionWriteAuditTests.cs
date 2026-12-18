using System.Text.RegularExpressions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Every line in the API that assigns an issue's description, listed with the
/// reason it may, the way <c>QueryFilterAuditTests</c> lists what opts out of
/// a filter. A new assignment fails the build until somebody writes the
/// sentence; a listed line that changes or goes away fails it too.
/// </summary>
/// <remarks>
/// The description is a person's words, and a key's words go to the
/// Specification. <c>IssueTextWritersTests</c> tries every route that takes a
/// text; this holds the other half, that no new route assigns the field
/// unseen.
/// <para>
/// It reads source, not a single writing method, because a method only binds
/// when the setter is private, which would change production code and break
/// the scan loaders and many tests.
/// </para>
/// <para>
/// What it cannot see: a new route that reuses a listed write (filing through
/// <c>CreateIssueAsync</c>, or staging an edit through <c>StageEditAsync</c>,
/// since the refusal of a key sits in <c>PatchIssue</c>), a tuple assignment,
/// and raw SQL. The route test covers the routes that exist today; a new one
/// needs a line in it.
/// </para>
/// </remarks>
public class DescriptionWriteAuditTests
{
    /// <summary>
    /// <c>File</c> and the trimmed line, how many times it appears, and why it
    /// may stand. The count is exact, and an edited line is a new line.
    /// </summary>
    private static readonly Dictionary<(string File, string Line), (int Count, string Why)> Lines = new()
    {
        [("IssuesController", "Description = description,")] = (1,
            "Filing. A key's text moves to the Specification before it gets here. Board filing (boardWrote) skips "
            + "that, and its one caller that sends a description, the weave, is a person's press only."),
        [("IssuesController", "issue.Description = description;")] = (1,
            "The edit. PatchIssue refuses a key's description before it stages anything, and the bulk edit's "
            + "request has no description to pass."),
        [("ImportController", "Description = keyWrote ? \"\" : description,")] = (1,
            "A key's import stores no description: the words go to the Specification on the same row."),
        [("ListsController", "Description = description,")] = (1,
            "Adding a todo. A todo is given no Specification, and its creator writes its words through this "
            + "field; the query filter TakesLists applies reads no list for a key, so AddTodo's list lookup "
            + "already answers NotFound before a key ever reaches this line, and only a person's text lands here."),
        [("ChatMentionFiler", "Description = filing.Description,")] = (1,
            "Filing from a chat message that mentions the app. The words are the person's who wrote the message, "
            + "named as a person; no key reaches it, since only the listener calls it."),
        [("ChatMentionFiler", "filing = filing with { Description = Under(filing.Description, link) };")] = (1,
            "Adds the thread's address to the same chat filing, before it is saved. Only the listener calls it, "
            + "so no key reaches it."),
        [("ChatMentionFiler", "issue.Description = to;")] = (1,
            "A thread reply from the member who filed, appended as that person's edit. Only the listener calls it, "
            + "so no key reaches it."),
        [("ChatMentionFiler", "filing = filing with { Description = Under(filing.Description, $\"![image](/api/images/{image.Id})\") };")] = (1,
            "Ends the same chat filing with a link to each of the thread's screenshots, before it is saved. Only "
            + "the listener calls it, so no key reaches it."),
        [("IssueAttachmentsController", "issue.Description = to;")] = (1,
            "The person's branch only. A key's link ends the Specification instead."),
        [("QuestionPromoteController", "ambition.Description = to;")] = (1,
            "A person's promotion of a principle onto an ambition with no Specification. A key is refused "
            + "before anything is read."),
        [("IssueTextWriters", "Description = issue.Description,")] = (1,
            "Writes the breakdown row's own copy of the description as filed, not the issue's. The issue's "
            + "description is read, never assigned."),
        [("IssueTextWriters", "Description = description,")] = (1,
            "Writes the breakdown row's own copy of the description a session was handed, not the issue's. "
            + "The issue's description is left as it is."),
        [("IssueTextWriters", "row.Description = description;")] = (1,
            "Refreshes the breakdown row's copy of the description a session was handed. It is a record about "
            + "the issue, and the issue's own description is not touched."),
        [("IssueTextSplit", "issue.Description = keptText;")] = (1,
            "The upgrade moves a key's text out of the description once, and sets the person's last text as the "
            + "history shows it, or empty where no person wrote any. Run in migrate mode only; a person's words "
            + "are kept exactly as stored."),
        [("IssueTextSplit", "Description = keptText,")] = (1,
            "Writes the new breakdown row's own copy of the description the upgrade just set, so the next breakdown "
            + "shows no change. The issue's description is assigned on the line above its row."),
        [("IssueTextSplit", "row.Description = keptText;")] = (1,
            "Follows the issue's new description on an existing breakdown row, with its mark kept. It is the "
            + "row's own copy, and the issue's description is not touched here."),
        [("IssueTextPutBack", "issue.Description = from.Description;")] = (1,
            "HA-2973. A board upgraded before HA-2972 already split this ticket's texts under operator; this "
            + "puts the description back to what the split's own from held, read from the stored event only."),
        [("IssueTextPutBack", "Description = issue.Description,")] = (1,
            "Writes the new breakdown row's own copy of the description the put-back just set, so the next "
            + "breakdown shows no change. The issue's description is assigned on the line above its row."),
        [("IssueTextPutBack", "row.Description = issue.Description;")] = (1,
            "Follows the issue's put-back description on an existing breakdown row. It is the row's own copy, "
            + "and the issue's description is not touched here."),
        [("ScanCandidates", "issue.Description = read.Description;")] = (2,
            "Fills an untracked scan row with the text an answer needs. It is never attached to the context, "
            + "so nothing is saved."),
        [("ScanCandidates", "issue.Description = text?.Description ?? \"\";")] = (1,
            "The same fill for one untracked scan row. Nothing is saved."),
        [("WorkController", "row.Issue.Description = \"\";")] = (1,
            "Blanks an untracked row where the queue was asked for no text. Nothing is saved."),
        [("WorkController", "Description = issueDto.Specification,")] = (1,
            "A reply to an older runner, which reads the brief from the description. It is built for the "
            + "response and is not the stored row."),
    };

    private static readonly Regex Write = new(
        @"\bDescription\s*(?:\?\?|\+)?=(?![=>])|\bSetProperty\(\s*\w+\s*=>\s*\w+\.Description\b",
        RegexOptions.Compiled);

    [Fact]
    public void EveryAssignment_IsListedWithItsReason_AndItsCount()
    {
        var found = Find();

        var unlisted = found.Where(f => !Lines.ContainsKey(f.Key)).ToList();
        Assert.True(
            unlisted.Count == 0,
            "A line assigns an issue's description and DescriptionWriteAuditTests.Lines does not list it: "
            + string.Join("; ", unlisted.SelectMany(u => u.Value.Select(p => $"{u.Key.File}.cs:{p} `{u.Key.Line}`")))
            + ". A key's words belong in the Specification. If a person's press writes it, list the line with "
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
            Assert.True(why.Length > 40, $"{site.File} `{site.Line}` needs a sentence saying why it may write the description");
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
