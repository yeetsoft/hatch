using System.Reflection;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A path added later cannot forget to send back the todos that waited on a ticket (HA-3064): every method in the API that
/// lands an issue - stamps a closing time from a column, or ticks a column terminal or deferred - calls
/// <c>TodoReturns.</c>, or is on the short list below with the sentence saying why it need not.
/// </summary>
/// <remarks>
/// Read from the source, method by method, the way <see cref="QueryFilterAuditTests"/> reads it, so a new controller is held to the
/// rule without anybody remembering it. A stale entry fails too: a method that no longer writes a closing time, or that now makes
/// the call, is taken off the list.
/// </remarks>
public class TodoReturnsAuditTests
{
    /// <summary><c>File.Method</c> to why it writes a landing time or flag and sends nothing back.</summary>
    private static readonly Dictionary<string, string> NeedNot = new()
    {
        ["WorkController.PushbackWork"] =
            "It carries an issue left, from the merge column back to review. Nothing lands, so no todo has anything to hear.",
        ["WorkController.EmptiedWork"] =
            "It carries an issue left, from the merge column back to review. Nothing lands, so no todo has anything to hear.",
        ["ImportController.AddAsync"] =
            "It makes new rows from a plan, and a todo cannot wait on a ticket that did not exist a moment ago.",
        ["TodosController.PutTodoState"] =
            "It moves a todo between its own list's columns, and a todo is nothing a todo waits on.",
    };

    private static readonly Regex Lands = new(
        @"ClosedAt\s*=\s*Columns\.ClosedAt\(|\.(IsTerminal|IsDeferred)\s*=[^=]", RegexOptions.Compiled);

    private static readonly Regex Calls = new(@"\bTodoReturns\.", RegexOptions.Compiled);

    /// <summary>A line that opens a method: modifiers, a return type, a name, an open parenthesis. As in <see cref="QueryFilterAuditTests"/>.</summary>
    private static readonly Regex Method = new(
        @"^\s+(?:(?:public|private|internal|protected|static|async|override|sealed|virtual|unsafe)\s+)+[^=;]*?\b(\w+)\s*(?:<[^>]*>)?\s*\(",
        RegexOptions.Compiled);

    [Fact]
    public void EveryMethodThatLandsAnIssue_SendsBackItsTodos_OrSaysWhyItNeedNot()
    {
        var landing = LandingMethods();

        var forgot = landing.Where(m => !Calls.IsMatch(m.Value) && !NeedNot.ContainsKey(m.Key)).Select(m => m.Key).Order().ToList();
        Assert.True(
            forgot.Count == 0,
            "These methods land an issue - they stamp a closing time from a column or tick a column terminal or deferred - and do not call "
            + "TodoReturns: " + string.Join(", ", forgot) + ". A todo that waits on the ticket would never hear of it. Call "
            + "TodoReturns.StageAsync before the save, or add the method to TodoReturnsAuditTests.NeedNot with the sentence saying why not.");
    }

    [Fact]
    public void EveryMethodOnTheShortList_StillLandsAnIssue_AndStillSendsNothingBack()
    {
        var landing = LandingMethods();

        foreach (var (site, why) in NeedNot)
        {
            Assert.True(why.Length > 40, $"{site} needs a sentence saying why it need not send todos back");
            Assert.True(landing.ContainsKey(site), $"{site} is on the short list and writes no landing any more - take it off");
            Assert.False(Calls.IsMatch(landing[site]), $"{site} is on the short list and now calls TodoReturns - take it off");
        }
    }

    [Fact]
    public void TheAuditCanSee_TheMethodsItIsAboutToHold()
    {
        var landing = LandingMethods();

        foreach (var known in new[]
                 {
                     "IssuesController.StageEditAsync", "IssuesController.MoveIssue", "WorkController.HopWork", "WorkController.VerdictWork",
                     "WorkController.MergeOnceAsync", "WorkController.LandedWork", "StatusesController.PatchStatus",
                     "IssueRemandController.Remand", "IssueChangeDecisionController.PostDecision",
                 })
            Assert.True(landing.ContainsKey(known) && Calls.IsMatch(landing[known]), $"{known} should land an issue and call TodoReturns - has the audit lost sight of it?");
    }

    /// <summary>
    /// It happens while Peck is off: the helper takes nothing but the context, and none of the routes that land a ticket is Peck's.
    /// </summary>
    [Fact]
    public void SendingBack_NeedsNoPeckSetting_AndNoLandingRouteWearsRequirePeck()
    {
        foreach (var method in typeof(TodoReturns).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            Assert.DoesNotContain(
                method.GetParameters(), p => p.ParameterType.Name.Contains("Settings", StringComparison.Ordinal));

        foreach (var controller in new[]
                 {
                     typeof(IssuesController), typeof(WorkController), typeof(StatusesController),
                     typeof(IssueRemandController), typeof(IssueChangeDecisionController),
                 })
        {
            Assert.Null(controller.GetCustomAttribute<RequirePeckAttribute>());
            Assert.DoesNotContain(
                controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
                m => m.GetCustomAttribute<RequirePeckAttribute>() is not null);
        }
    }

    /// <summary><c>File.Method</c> to the text of every method that lands an issue, from the line that opens it to the line that opens the next.</summary>
    private static Dictionary<string, string> LandingMethods()
    {
        var found = new Dictionary<string, string>();

        foreach (var file in ApiSources())
        {
            var lines = File.ReadAllLines(file);
            var opens = new List<(int Line, string Name)>();
            for (var i = 0; i < lines.Length; i++)
                if (!lines[i].TrimStart().StartsWith("//") && Method.Match(lines[i]) is { Success: true } m)
                    opens.Add((i, m.Groups[1].Value));

            for (var n = 0; n < opens.Count; n++)
            {
                var end = n + 1 < opens.Count ? opens[n + 1].Line : lines.Length;
                var text = string.Join(
                    Environment.NewLine, lines[opens[n].Line..end].Where(l => !l.TrimStart().StartsWith("//") && !l.TrimStart().StartsWith("///")));
                if (!Lands.IsMatch(text)) continue;

                var key = $"{Path.GetFileNameWithoutExtension(file)}.{opens[n].Name}";
                found[key] = found.GetValueOrDefault(key) + text;
            }
        }

        return found;
    }

    private static IEnumerable<string> ApiSources() =>
        Directory.EnumerateFiles(Path.Combine(ApiRoot(), "src", "Hatch.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"));

    private static string ApiRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "src", "Hatch.Api", "Hatch.Api.csproj")))
                return directory.FullName;

        throw new DirectoryNotFoundException($"Could not find src/Hatch.Api above {AppContext.BaseDirectory}.");
    }
}
