using System.Reflection;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="Dispatch"/> itself - the first tests against it directly rather
/// than through <see cref="WorkController"/>, which
/// <see cref="WorkControllerTests"/> already covers byte for byte for a
/// project without the repo-sourced setting on (that suite's own assertions,
/// unchanged, are the evidence for that case; nothing here repeats them).
///
/// These are about the one thing HA-807 adds: a repo-sourced project's
/// candidate list - the resolved <c>.hatch/playbooks.yaml</c> copy's rows laid
/// beside the board-wide table rows - and the five sentences
/// <see cref="Dispatch.Blocked"/> folds every move of such a project with
/// when that resolution is not a clean, matchable copy.
/// </summary>
public class DispatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 18, 12, 0, 0, TimeSpan.Zero);

    // ---- Matching: the file's own layer beside the board-wide one ----

    [Fact]
    public async Task MatchAsync_ARepoSourcedProjectsTransitionTheFileCovers_GetsTheFilesRow()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, model: "fable")]);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Equal("fable", playbook.Model);
    }

    [Fact]
    public async Task MatchAsync_AFileRowsQuietLimitSeconds_IsOnTheMatchedPlaybook()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, quietLimitSeconds: 1500)]);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Equal(1500, playbook.QuietLimitSeconds);
    }

    [Fact]
    public async Task MatchAsync_AFileRowWithNoQuietLimitSeconds_LeavesItNullOnTheMatchedPlaybook()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress)]);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Null(playbook.QuietLimitSeconds);
    }

    [Fact]
    public async Task MatchAsync_AFileRowsMaxRunSeconds_IsOnTheMatchedPlaybook()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, maxRunSeconds: 3600)]);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Equal(3600, playbook.MaxRunSeconds);
    }

    [Fact]
    public async Task MatchAsync_AFileRowWithNoMaxRunSeconds_LeavesItNullOnTheMatchedPlaybook()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress)]);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Null(playbook.MaxRunSeconds);
    }

    [Fact]
    public async Task MatchAsync_AFileRowAndAMoreSpecificBoardWideRow_TheFileRowWinsRegardless()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, model: "fable")]);
        await h.AddPlaybookAsync(h.Todo, h.InProgress, types: "story", shape: "leaf", model: "sonnet");

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        // The board-wide row names the type and the shape - strictly more
        // specific than the file row, which names neither - and still loses:
        // the file's own layer beats the board-wide one before specificity is
        // ever weighed.
        Assert.NotNull(playbook);
        Assert.Equal("fable", playbook.Model);
    }

    [Fact]
    public async Task MatchAsync_AMoveTheFileHasNoRowFor_FallsThroughToTheBoardWideRow()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, model: "fable")]);
        await h.AddPlaybookAsync(h.InProgress, h.Review, model: "sonnet");

        var playbook = (await h.Dispatch.MatchAsync(h.InProgress, h.Review, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Equal("sonnet", playbook.Model);
    }

    [Fact]
    public async Task MatchAsync_TwoFileRowsTiedOnSpecificity_TheEarlierPositionWins()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows:
        [
            FileRow(h.Todo, h.InProgress, model: "fable"),
            FileRow(h.Todo, h.InProgress, model: "opus"),
        ]);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.NotNull(playbook);
        Assert.Equal("fable", playbook.Model);
    }

    [Fact]
    public async Task MatchAsync_ATableRowNamingTheRepoSourcedProject_IsNeverLoadedAsACandidate()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        await h.AddRepositoryAsync(baseBranch: "main");
        // No PlaybookFiles row at all - this project's own resolution folds
        // every move, but that is not what this test is about: it is about
        // whether its own table row, bypassing the setting's own refusal to
        // create one, is ever loaded as a candidate for Match at all.
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet", projectId: h.ProjectId);

        var playbook = (await h.Dispatch.MatchAsync(h.Todo, h.InProgress, "story", false, h.ProjectId, default))?.Playbook;

        Assert.Null(playbook);
    }

    // ---- Tiers: a project's level orders the walk (HA-2355) ----

    [Fact]
    public async Task ScanAsync_WalksEmergencyThenAnExpeditedProjectThenTheRestThenWhatIsPaused()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var fast = await h.AddProjectAsync("FST");
        var held = await h.AddProjectAsync("HLD");
        (await h.Db.Projects.SingleAsync(p => p.Id == fast)).Priority = global::Hatch.Contracts.ProjectPriorities.Expedited;
        (await h.Db.Projects.SingleAsync(p => p.Id == held)).Priority = global::Hatch.Contracts.ProjectPriorities.Paused;
        await h.Db.SaveChangesAsync();

        var pausedProjectsRow = await h.FileAsync("story", "in the paused project", h.Todo, projectId: held);
        var normalProjectsExpedited = await h.FileAsync("story", "expedited, normal project", h.Todo);
        var expeditedProjectsNormal = await h.FileAsync("story", "normal, expedited project", h.Todo, projectId: fast);
        var emergency = await h.FileAsync("bug", "emergency, normal project", h.Todo);
        normalProjectsExpedited.Priority = global::Hatch.Contracts.PriorityLevels.Expedited;
        emergency.Priority = global::Hatch.Contracts.PriorityLevels.Emergency;
        await h.Db.SaveChangesAsync();

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(
            new[] { emergency, expeditedProjectsNormal, normalProjectsExpedited, pausedProjectsRow }.Select(i => i.Id),
            scan.Rows.Select(r => r.Issue.Id));
        Assert.Contains("ranks emergency", RowFor(scan, expeditedProjectsNormal).Blocked);
        // The emergency is the first clear row, so it is the one both below it name.
        Assert.Contains("ranks emergency", RowFor(scan, normalProjectsExpedited).Blocked);
        Assert.Equal(global::Hatch.Contracts.ProjectPriorities.Paused, RowFor(scan, pausedProjectsRow).ProjectLevel);
        Assert.StartsWith("project HLD is paused", RowFor(scan, pausedProjectsRow).Blocked);
    }

    // ---- Folding: a bad resolution folds every move ----

    [Fact]
    public async Task ScanAsync_ARepoSourcedProjectBoundToNoRepository_FoldsEveryMoveAndLeavesATableSourcedProjectAlone()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        // No ProjectRepositories row at all - the setting was turned on, and
        // the one repository it was bound to was removed afterward.
        var inTodo = await h.FileAsync("story", "in todo", h.Todo);
        var inProgress = await h.FileAsync("story", "in progress", h.InProgress);

        var otherProjectId = await h.AddProjectAsync("OPS");
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var otherIssue = await h.FileAsync("story", "a table-sourced project's own issue", h.Todo, projectId: otherProjectId);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var expected = $"{h.ProjectKey} is repo-sourced but is bound to no repository - bind one on the Projects page";
        Assert.Equal(expected, RowFor(scan, inTodo).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, inTodo).BlockedKind);
        Assert.Equal(expected, RowFor(scan, inProgress).Blocked);

        // The other project names no setting at all, and reads its board-wide
        // playbook exactly as it always has.
        Assert.Null(RowFor(scan, otherIssue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ABaseBranchNamingNoRowAndMoreThanOneTrunkOnTheRepository_FoldsEveryMove()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(); // no base branch set
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress)]);
        await h.PlaybookFileAsync(repo, "trunk2", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress)]);

        var inTodo = await h.FileAsync("story", "in todo", h.Todo);
        var inProgress = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var expected = $"{h.ProjectKey} names no base branch and more than one .hatch/playbooks.yaml trunk exists " +
                       $"for {repo.Canonical} - set the base branch on the Projects page";
        Assert.Equal(expected, RowFor(scan, inTodo).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, inTodo).BlockedKind);
        Assert.Equal(expected, RowFor(scan, inProgress).Blocked);
    }

    [Fact]
    public async Task ScanAsync_NoRunnerHasEverReadTheFile_FoldsEveryMove()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        // No PlaybookFiles row at all for this canonical and trunk.

        var inTodo = await h.FileAsync("story", "in todo", h.Todo);
        var inProgress = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var expected = $"no runner has read .hatch/playbooks.yaml on main of {repo.Remote} yet";
        Assert.Equal(expected, RowFor(scan, inTodo).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, inTodo).BlockedKind);
        Assert.Equal(expected, RowFor(scan, inProgress).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnAbsentFile_FoldsEveryMove()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        var file = await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.AbsentState, sha: new string('c', 40));

        var inTodo = await h.FileAsync("story", "in todo", h.Todo);
        var inProgress = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var expected = $".hatch/playbooks.yaml is missing on main at {file.Sha}";
        Assert.Equal(expected, RowFor(scan, inTodo).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, inTodo).BlockedKind);
        Assert.Equal(expected, RowFor(scan, inProgress).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnInvalidFile_FoldsEveryMoveWithItsOwnProblem()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.InvalidState, problem: "entry 1: \"from\" is not a column");

        var inTodo = await h.FileAsync("story", "in todo", h.Todo);
        var inProgress = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var expected = "entry 1: \"from\" is not a column - fix it on the trunk";
        Assert.Equal(expected, RowFor(scan, inTodo).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, inTodo).BlockedKind);
        Assert.Equal(expected, RowFor(scan, inProgress).Blocked);
    }

    // ---- A good copy is not itself a fold ----

    [Fact]
    public async Task ScanAsync_AnEmptyPlaybooksList_FallsThroughToTheBoardWideRowRatherThanFolding()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: []);
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");

        var issue = await h.FileAsync("story", "in todo", h.Todo);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AGoodCopyWithNoRowAndNoBoardWideRowEither_NamesTheFileInTheFallback()
    {
        var h = await NewAsync();
        await h.SetRepoSourcedAsync();
        var repo = await h.AddRepositoryAsync(baseBranch: "main");
        // The file speaks for a different transition than the one the issue
        // needs, and nothing board-wide speaks for this one either.
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress)]);

        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(
            "no playbook covers \"in progress\" to \"review\" for a story - add one to .hatch/playbooks.yaml on main, or a board-wide one on the Playbooks page",
            RowFor(scan, issue).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, issue).BlockedKind);
    }

    // ---- Tags: a project's required tags against the runner's declared ones ----

    private const string TagSentence = "AER-1 is worked only by a runner advertising";

    [Theory]
    [InlineData(new string[0], "macos and xcode", "none")]
    [InlineData(new[] { "linux" }, "macos and xcode", "linux")]
    [InlineData(new[] { "macos" }, "macos and xcode", "macos")]
    [InlineData(new[] { "xcode", "linux" }, "macos and xcode", "xcode and linux")]
    public async Task ScanAsync_AnImplementationRowWhoseProjectRequiresTagsTheCallerLacks_FoldsWithTheTagSentence(
        string[] has, string required, string advertised)
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(has));

        var row = RowFor(scan, issue);
        Assert.Equal($"{TagSentence} {required} - this runner advertises {advertised}", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
        Assert.Null(row.WaitsOn);
    }

    [Theory]
    [InlineData("macos,xcode")]
    [InlineData("xcode,macos,linux")]
    public async Task ScanAsync_AnImplementationRowWhoseRequiredTagsTheCallerHas_IsClear(string declared)
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of(declared.Split(',')));

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ThreeRequiredTags_ReadAsACommaListWithAnAnd()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("a", "b", "c");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));

        Assert.Equal($"{TagSentence} a, b and c - this runner advertises none", RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AProjectRequiringNothing_IsClearForADeclarationOfNone()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_TheMoveIntoImplementation_IsTagGated()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["macos", "xcode"]));

        Assert.Equal(
            $"{TagSentence} macos and xcode - this runner advertises none", RowFor(folded, issue).Blocked);
        Assert.Null(RowFor(clear, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_APlaybookRowOutOfTheFirstColumn_IsTagGated()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddPlaybookAsync(h.Inbox, h.Todo);
        var issue = await h.FileAsync("story", "in inbox", h.Inbox);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["macos", "xcode"]));
        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Unjudged);

        Assert.Equal(
            $"{TagSentence} macos and xcode - this runner advertises none", RowFor(folded, issue).Blocked);
        Assert.Null(RowFor(clear, issue).Blocked);
        Assert.Null(RowFor(unjudged, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnExpressHopInATagRequiringProject_IsTagGated()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["macos", "xcode"]));
        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Unjudged);

        Assert.Equal(
            $"{TagSentence} macos and xcode - this runner advertises none", RowFor(folded, issue).Blocked);
        Assert.True(RowFor(clear, issue).Hop);
        Assert.Null(RowFor(clear, issue).Blocked);
        Assert.Null(RowFor(unjudged, issue).Blocked);
    }

    // ---- A stopgap with no cause is not carried by express ----

    [Fact]
    public async Task ScanAsync_AnExpressStopgapWithNoCause_IsNotAHop_AndWaitsOnAPerson()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "buys time", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.MarkStopgapAsync(issue);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.False(RowFor(scan, issue).Hop);
        Assert.Null(RowFor(scan, issue).HopKind);
        Assert.Equal("a stopgap with no cause issue - a person approves the plan", RowFor(scan, issue).Blocked);
        Assert.Equal(Stopgap.Sentence, RowFor(scan, issue).Blocked);
        Assert.Equal(BlockedKinds.Person, RowFor(scan, issue).BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AnExpressStopgapWithACause_IsCarriedAsBefore()
    {
        var h = await NewAsync();
        var cause = await h.FileAsync("story", "the real fix", h.Review);
        var issue = await h.FileAsync("story", "buys time", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.MarkStopgapAsync(issue, cause);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.True(RowFor(scan, issue).Hop);
        Assert.Equal(HopKinds.Express, RowFor(scan, issue).HopKind);
        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AClearedStopgap_IsCarriedAsBefore()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "buys time", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.MarkStopgapAsync(issue);
        issue.Stopgap = null;
        await h.Db.SaveChangesAsync();

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Express, RowFor(scan, issue).HopKind);
        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnUnmarkedExpressIssue_IsCarriedAsBefore()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ordinary", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Express, RowFor(scan, issue).HopKind);
        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AStopgapWithNoCauseBelowExpress_SaysNothingAboutTheStopgap()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "buys time", h.Todo);
        await h.TickExpressSkipsAsync(h.Todo);
        await h.MarkStopgapAsync(issue);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, issue).HopKind);
        Assert.NotEqual(Stopgap.Sentence, RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AStopgapWithNoCauseInAColumnThatDoesNotSkip_SaysNothingAboutTheStopgap()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "buys time", h.Todo);
        await h.ExpressAsync(issue);
        await h.MarkStopgapAsync(issue);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.NotEqual(Stopgap.Sentence, RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AStoryUnderARunningEpic_StillHopsByTheUnderArm_WhateverItsStopgap()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "running", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        await h.ExpressAsync(story);
        await h.MarkStopgapAsync(story);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Under, RowFor(scan, story).HopKind);
        Assert.Null(RowFor(scan, story).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AStopgapWhoseExpressLevelWasPassedOver_AddsNoPassedOverSentence()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickExpressSkipsAsync(h.Todo);

        async Task<EfHatchIssue> TaskUnder()
        {
            var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
            await h.SetLevelAsync(epic, PreApprovalLevels.Express, Guid.NewGuid());
            var story = await h.FileAsync("story", "S", h.InProgress, parentId: epic.Id);
            return await h.FileAsync("task", "T", h.Todo, parentId: story.Id);
        }

        var plain = await TaskUnder();
        var stopgap = await TaskUnder();
        await h.MarkStopgapAsync(stopgap);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Contains("not honoured in AER", RowFor(scan, plain).Blocked);
        Assert.Null(RowFor(scan, stopgap).HopKind);
        Assert.DoesNotContain("not honoured", RowFor(scan, stopgap).Blocked ?? "");
        Assert.NotEqual(Stopgap.Sentence, RowFor(scan, stopgap).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnEpicUnderARunningAmbition_IsCarriedByTheEpicHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var ambition = await h.FileAsync("ambition", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: ambition.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.True(RowFor(scan, epic).Hop);
        Assert.Equal(HopKinds.Epic, RowFor(scan, epic).HopKind);
        Assert.Null(RowFor(scan, epic).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnEpicUnderAnAmbitionLeftOfTheImplementationColumn_IsFoldedAsItsParentNotRunning()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var ambition = await h.FileAsync("ambition", "not started", h.Todo);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: ambition.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, epic).HopKind);
        Assert.Equal("its parent epic is not running, so nothing pulls it in", RowFor(scan, epic).Blocked);
    }

    // ---- A work ticket is run by its shape: an epic with children, a story with none ----

    [Fact]
    public async Task ScanAsync_ATopLevelWorkTicketWithChildren_IsCarriedByTheEpicHop()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var work = await h.FileAsync("work", "W", h.Todo);
        await h.FileAsync("story", "under W", h.Todo, parentId: work.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Epic, RowFor(scan, work).HopKind);
        Assert.Equal(h.InProgress, RowFor(scan, work).To?.Id);
        Assert.Null(RowFor(scan, work).Blocked);
    }

    [Theory]
    [InlineData("work", true, HopKinds.Epic)]
    [InlineData("work", false, HopKinds.Under)]
    [InlineData("story", false, HopKinds.Under)]
    [InlineData("bug", false, HopKinds.Under)]
    public async Task ScanAsync_AChildOfARunningWorkTicket_HopsByItsShape(string type, bool hasChildren, string expected)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);
        var work = await h.FileAsync("work", "running", h.InProgress);
        var child = await h.FileAsync(type, "C", h.Todo, parentId: work.Id);
        if (hasChildren) await h.FileAsync("story", "under C", h.Todo, parentId: child.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(expected, RowFor(scan, child).HopKind);
        Assert.Null(RowFor(scan, child).Blocked);
    }

    [Theory]
    [InlineData("work")]
    [InlineData("story")]
    public async Task ScanAsync_AChildlessWorkTicketUnderAParentNotRunning_ReadsAsAStoryDoes(string type)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var parent = await h.FileAsync("work", "not started", h.Todo);
        var child = await h.FileAsync(type, "C", h.Todo, parentId: parent.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, child).HopKind);
        Assert.Equal("its parent has not reached the implementation column, so nothing pulls it forward yet", RowFor(scan, child).Blocked);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("work")]
    public async Task ScanAsync_AParentUnderAWorkTicketNotRunning_IsFoldedAsItsParentNotRunning(string type)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var parent = await h.FileAsync("work", "not started", h.Todo);
        var child = await h.FileAsync(type, "C", h.Todo, parentId: parent.Id);
        await h.FileAsync("story", "under C", h.Todo, parentId: child.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, child).HopKind);
        Assert.Equal("its parent is not running, so nothing pulls it in", RowFor(scan, child).Blocked);
    }

    [Theory]
    [InlineData("work")]
    [InlineData("story")]
    public async Task ScanAsync_AChildlessWorkTicketUnderARunningParentAcrossAProjectLine_IsHeldAsAStoryIs(string type)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickExpressSkipsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "E", h.InProgress, projectId: other);
        await h.SetLevelAsync(epic, PreApprovalLevels.Express, Guid.NewGuid());
        var child = await h.FileAsync(type, "C", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, child).HopKind);
        Assert.StartsWith("OTH-1 is in progress, but the person who", RowFor(scan, child).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AStoryUnderARunningWorkTicket_InTheFeederColumn_IsAnalysedNotPulled()
    {
        var h = await NewAsync();
        await h.TickParentPullsAsync(h.Todo);
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var work = await h.FileAsync("work", "running", h.InProgress);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: work.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.False(RowFor(scan, story).Hop);
        Assert.Null(RowFor(scan, story).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AWorkTicketInProgressWithEveryChildClosedOrDeferred_IsSentToReview()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.AddPlaybookAsync(h.InProgress, h.Review, shape: EfHatchPlaybook.ParentShape);
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        h.Db.Statuses.Add(shelved);
        await h.Db.SaveChangesAsync();
        var work = await h.FileAsync("work", "W", h.InProgress);
        await h.FileAsync("story", "shipped", h.Done, parentId: work.Id);
        await h.FileAsync("story", "shelved", shelved.Id, parentId: work.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(h.Review, RowFor(scan, work).To?.Id);
        Assert.False(RowFor(scan, work).Hop);
        Assert.Null(RowFor(scan, work).Blocked);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedWorkTicketInReviewWithEveryChildClosedOrDeferred_IsClosedByTheBoard()
    {
        var h = await NewAsync();
        var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
        h.Db.Statuses.Add(shelved);
        await h.Db.SaveChangesAsync();
        var work = await h.FileAsync("work", "W", h.Review);
        await h.PreApprovedAsync(work);
        await h.FileAsync("story", "shipped", h.Done, parentId: work.Id);
        await h.FileAsync("story", "shelved", shelved.Id, parentId: work.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Close, RowFor(scan, work).HopKind);
    }

    [Fact]
    public async Task ScanAsync_WorkTicketsThreeLevelsDeep_AreEachRunByTheirShape()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);
        var top = await h.FileAsync("work", "top", h.InProgress);
        var middle = await h.FileAsync("work", "middle", h.Todo, parentId: top.Id);
        var bottom = await h.FileAsync("work", "bottom", h.Todo, parentId: middle.Id);

        var before = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Epic, RowFor(before, middle).HopKind);
        Assert.Null(RowFor(before, bottom).HopKind);
        Assert.Equal("its parent has not reached the implementation column, so nothing pulls it forward yet", RowFor(before, bottom).Blocked);

        middle.StatusId = h.InProgress;
        await h.Db.SaveChangesAsync();

        var after = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Under, RowFor(after, bottom).HopKind);
        Assert.Equal("its only child is not done - a work ticket is verified once its children are", RowFor(after, middle).Blocked);
        Assert.Equal("its only child is not done - a work ticket is verified once its children are", RowFor(after, top).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnEpicHopInATagRequiringProject_IsTagGated()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.TickWipAsync(h.InProgress, h.Review);
        var running = await h.FileAsync("epic", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["macos", "xcode"]));
        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Unjudged);

        Assert.Equal(
            $"{IssueKey.Format(h.ProjectKey, epic.Number)} is worked only by a runner advertising macos and xcode - this runner advertises none",
            RowFor(folded, epic).Blocked);
        Assert.True(RowFor(clear, epic).Hop);
        Assert.Equal(HopKinds.Epic, RowFor(clear, epic).HopKind);
        Assert.Null(RowFor(clear, epic).Blocked);
        Assert.Null(RowFor(unjudged, epic).Blocked);
    }

    [Fact]
    public async Task ScanAsync_NoDeclarationOrAnUnjudgedOne_FoldsNothingOnTags()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var none = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Unjudged);

        Assert.Null(RowFor(none, issue).Blocked);
        Assert.Null(RowFor(unjudged, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AReviewRowWithAConflict_FoldsOnTags()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "in review", h.Review);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Conflicted);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));

        var row = RowFor(scan, issue);
        Assert.Equal($"{TagSentence} macos and xcode - this runner advertises none", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AReviewRowNobodyHasChecked_IsFoldedByTheReviewJudgeNotTheTags()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        var issue = await h.FileAsync("story", "in review", h.Review);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));

        Assert.Equal("no runner has checked its branch against the trunk yet", RowFor(scan, issue).Blocked);
    }

    // ---- A contribution's branch: held for a person unless the project says runners work it ----

    [Fact]
    public async Task ScanAsync_AConflictedContribution_IsHeldForAPersonWhileTheSettingIsOff()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Review, h.Review);
        var issue = await h.FileAsync("story", "from outside", h.Review);
        await h.AddContributionAsync(issue, "https://example.com/o/r/pull/9");
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Conflicted);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal(ReviewWork.ContributionHeld, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AContributionWithAFailedBuild_IsHeldForAPersonWhileTheSettingIsOff()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Review, h.Review);
        var issue = await h.FileAsync("story", "from outside", h.Review);
        await h.AddContributionAsync(issue, "https://example.com/o/r/pull/9");
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(issue, BuildVerdicts.Failed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal(ReviewWork.ContributionHeld, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AContributionsConflictAndFailedBuild_AreDispatchedWhileTheSettingIsOn()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Review, h.Review);
        await h.RunnersWorkContributionsAsync();
        var conflicted = await h.FileAsync("story", "conflicts", h.Review);
        await h.AddContributionAsync(conflicted, "https://example.com/o/r/pull/9");
        await h.AddMergeCheckAsync(conflicted, MergeVerdicts.Conflicted);
        var failing = await h.FileAsync("story", "fails", h.Review);
        await h.AddContributionAsync(failing, "https://example.com/o/r/pull/10");
        await h.AddMergeCheckAsync(failing, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(failing, BuildVerdicts.Failed);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, conflicted).Blocked);
        Assert.Equal(WorkKinds.Conflicts, RowFor(scan, conflicted).Kind);
        Assert.Null(RowFor(scan, failing).Blocked);
        Assert.Equal(WorkKinds.Build, RowFor(scan, failing).Kind);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedContributionsConflictAndFailedBuild_AreDispatchedWhileTheSettingIsOff()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Review, h.Review);
        var conflicted = await h.FileAsync("story", "conflicts", h.Review);
        await h.AddContributionAsync(conflicted, "https://example.com/o/r/pull/9", preApproved: true);
        await h.AddMergeCheckAsync(conflicted, MergeVerdicts.Conflicted);
        var failing = await h.FileAsync("story", "fails", h.Review);
        await h.AddContributionAsync(failing, "https://example.com/o/r/pull/10", preApproved: true);
        await h.AddMergeCheckAsync(failing, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(failing, BuildVerdicts.Failed);
        var plain = await h.FileAsync("story", "plain", h.Review);
        await h.AddContributionAsync(plain, "https://example.com/o/r/pull/11");
        await h.AddMergeCheckAsync(plain, MergeVerdicts.Conflicted);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, conflicted).Blocked);
        Assert.Equal(WorkKinds.Conflicts, RowFor(scan, conflicted).Kind);
        Assert.Null(RowFor(scan, failing).Blocked);
        Assert.Equal(WorkKinds.Build, RowFor(scan, failing).Kind);
        Assert.Equal(ReviewWork.ContributionHeld, RowFor(scan, plain).Blocked);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedContributionWhoseIssueRecordsAReplacement_IsWorkedAsAReplacementIs()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Review, h.Review);
        var issue = await h.FileAsync("story", "replaced", h.Review);
        issue.PullRequestUrl = "https://example.com/o/r/pull/12";
        await h.Db.SaveChangesAsync();
        await h.AddContributionAsync(issue, "https://example.com/o/r/pull/9", preApproved: true);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Conflicted);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Null(row.Blocked);
        Assert.Equal(WorkKinds.Conflicts, row.Kind);
    }

    [Fact]
    public async Task ScanAsync_AContributionRecordWithNoPullRequest_IsDispatchedWhateverTheSetting()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Review, h.Review);
        var conflicted = await h.FileAsync("story", "conflicts", h.Review);
        await h.AddContributionAsync(conflicted, null);
        await h.AddMergeCheckAsync(conflicted, MergeVerdicts.Conflicted);

        var off = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        await h.RunnersWorkContributionsAsync();
        var on = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(off, conflicted).Blocked);
        Assert.Null(RowFor(on, conflicted).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ACleanPassingContribution_IsFoldedByTheJudgesOwnSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "from outside", h.Review);
        await h.AddContributionAsync(issue, "https://example.com/o/r/pull/9");
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(issue, BuildVerdicts.Passed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal("its branch merges cleanly with main and its build passes - nothing for an agent to do; it waits for an owner or approver to approve it", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ACleanPassingExpressIssue_SaysExpressDoesNotCarryItPastReview()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "express, clean and green", h.Review);
        await h.ExpressAsync(issue);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(issue, BuildVerdicts.Passed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal(
            "its branch merges cleanly with main and its build passes - nothing for an agent to do; express does not carry it past review, so it waits for an owner or approver to approve it",
            row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ANoCodeIssueInReview_WaitsOnAPerson()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "nothing to ship", h.Review);
        issue.NoCode = "nothing to change";
        await h.Db.SaveChangesAsync();

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ACleanPassingPreApprovedIssueThatReachesTheFold_KeepsTheBareSentence()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "pre-approved, no pull request", h.Review);
        await h.PreApprovedAsync(issue);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(issue, BuildVerdicts.Passed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal("its branch merges cleanly with main and its build passes - nothing for an agent to do", row.Blocked);
    }

    // ---- A review dead end: pre-approved, clean, and no hop to carry it (HA-2663) ----

    private const string DeadEndSentence =
        "its branch merges cleanly with main and its build passes, but it is pre-approved with no pull request recorded, " +
        "so nothing carries it past review - record its pull request with `hatch pr {0} <url>`";

    private const string PlainSentence = "its branch merges cleanly with main and its build passes - nothing for an agent to do";

    /// <summary>
    /// The shape HA-2636 stood in: an epic and a story running, the story holding
    /// the pull request, and a pre-approved task in review whose own branch is
    /// clean and green with no pull request recorded on it.
    /// </summary>
    private static async Task<(EfHatchIssue Epic, EfHatchIssue Story, EfHatchIssue Task)> DeadEndShapeAsync(
        Harness h, bool mergeColumn = true)
    {
        if (mergeColumn)
        {
            h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
            await h.Db.SaveChangesAsync();
        }

        await h.TickWipAsync(h.InProgress, h.Review);
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var story = await h.FileAsync("story", "S", h.InProgress, parentId: epic.Id);
        story.PullRequestUrl = "https://example.com/o/r/pull/1";
        await h.Db.SaveChangesAsync();
        var task = await h.FileAsync("task", "T", h.Review, parentId: story.Id);
        await h.PreApprovedAsync(task);
        await h.AddMergeCheckAsync(task, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(task, BuildVerdicts.Passed);
        return (epic, story, task);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedReviewTaskWithNoPullRequest_IsADeadEndAndDeadlocksItsFamily()
    {
        var h = await NewAsync();
        var (epic, story, task) = await DeadEndShapeAsync(h);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        var key = IssueKey.Format(h.ProjectKey, task.Number);
        var row = RowFor(scan, task);
        Assert.True(row.Deadlocked);
        Assert.Equal("deadlocked - " + string.Format(DeadEndSentence, key), row.Blocked);
        Assert.Contains($"hatch pr {key} <url>", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
        Assert.Null(row.WaitsOn);
        Assert.False(row.Hop);

        Assert.NotNull(RowFor(scan, story).WaitsOn);
        Assert.True(RowFor(scan, story).Deadlocked);
        Assert.NotNull(RowFor(scan, epic).WaitsOn);
        Assert.True(RowFor(scan, epic).Deadlocked);
    }

    [Fact]
    public async Task ScanAsync_ADeadEndRow_IsNotMarkedWithoutAskingForDeadlocks()
    {
        var h = await NewAsync();
        var (_, _, task) = await DeadEndShapeAsync(h);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), task);

        Assert.False(row.Deadlocked);
        Assert.Equal(string.Format(DeadEndSentence, IssueKey.Format(h.ProjectKey, task.Number)), row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_ADeadEndTaskWithNoBuildVerdict_SaysTheSameThing()
    {
        var h = await NewAsync();
        var (_, _, task) = await DeadEndShapeAsync(h);
        h.Db.BuildChecks.RemoveRange(h.Db.BuildChecks.Where(b => b.IssueId == task.Id));
        await h.Db.SaveChangesAsync();

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), task);

        Assert.Equal(
            "its branch merges cleanly with main, but it is pre-approved with no pull request recorded, " +
            $"so nothing carries it past review - record its pull request with `hatch pr {IssueKey.Format(h.ProjectKey, task.Number)} <url>`",
            row.Blocked);
    }

    // ---- A review row whose branch is already in the trunk (HA-3367) ----

    [Fact]
    public async Task ScanAsync_APreApprovedReviewTaskWhoseBranchIsAlreadyInTheTrunk_IsADeadEndWithTheWayOut()
    {
        var h = await NewAsync();
        var (_, _, task) = await DeadEndShapeAsync(h);
        task.PullRequestUrl = "https://example.com/o/r/pull/2";
        h.Db.MergeChecks.RemoveRange(h.Db.MergeChecks.Where(m => m.IssueId == task.Id));
        h.Db.BuildChecks.RemoveRange(h.Db.BuildChecks.Where(b => b.IssueId == task.Id));
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(task, MergeVerdicts.None, inTrunkBranch: "aer-1-record-it");
        var key = IssueKey.Format(h.ProjectKey, task.Number);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        var row = RowFor(scan, task);
        Assert.True(row.Deadlocked);
        Assert.Equal(
            "deadlocked - everything on its branch `aer-1-record-it` is already in main - declare it finished with no code " +
            $"(`hatch pr {key} --clear`, then `hatch pr {key} --none \"why\"`)",
            row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedReviewTaskWithNoBranchOnOrigin_StillSaysSoAndIsNotADeadEnd()
    {
        var h = await NewAsync();
        var (_, _, task) = await DeadEndShapeAsync(h);
        task.PullRequestUrl = "https://example.com/o/r/pull/2";
        h.Db.MergeChecks.RemoveRange(h.Db.MergeChecks.Where(m => m.IssueId == task.Id));
        h.Db.BuildChecks.RemoveRange(h.Db.BuildChecks.Where(b => b.IssueId == task.Id));
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(task, MergeVerdicts.None);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        var row = RowFor(scan, task);
        Assert.False(row.Deadlocked);
        Assert.Equal("no branch on origin is named for it", row.Blocked);
    }

    [Fact]
    public void ReviewJudge_MarksAnInTrunkBranchADeadEnd_WhateverThePreApprovalOrCarry()
    {
        var (canonical, _) = RemoteIdentity.Canonical("https://example.com/o/r");
        var inTrunk = new EfHatchMergeCheck
        {
            IssueId = 1, Remote = "https://example.com/o/r", Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
            Verdict = MergeVerdicts.None, Branch = "aer-1-thing", BranchSha = new string('b', 40),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
        var without = new EfHatchMergeCheck
        {
            IssueId = 1, Remote = "https://example.com/o/r", Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
            Verdict = MergeVerdicts.None, CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };

        foreach (var level in new[] { PreApprovalLevels.None, PreApprovalLevels.PreApproved })
        {
            var said = ReviewWork.Judge(null, [], [inTrunk], [], null, level, null);
            Assert.True(said.DeadEnd);
            Assert.Equal(
                "everything on its branch `aer-1-thing` is already in main - declare it finished with no code " +
                "(`hatch pr <key> --clear`, then `hatch pr <key> --none \"why\"`)",
                said.Fold);

            var plain = ReviewWork.Judge(null, [], [without], [], "ar-7-x", level, null);
            Assert.False(plain.DeadEnd);
            Assert.Equal("its recorded branch `ar-7-x` is not on origin", plain.Fold);
        }
    }

    // ---- The approver mark (HA-2664): a mark on the review judge's answer, never a reading of its words ----

    private static (IReadOnlyList<EfHatchMergeCheck> Merges, IReadOnlyList<EfHatchBuildCheck> Builds) CleanAndGreen(bool withBuild)
    {
        var (canonical, _) = RemoteIdentity.Canonical("https://example.com/o/r");
        var merge = new EfHatchMergeCheck
        {
            IssueId = 1, Remote = "https://example.com/o/r", Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40),
            Verdict = MergeVerdicts.Clean, Branch = "aer-1-thing", BranchSha = new string('b', 40),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
        var build = new EfHatchBuildCheck
        {
            IssueId = 1, Remote = "https://example.com/o/r", Canonical = canonical!, Branch = "aer-1-thing", Sha = new string('b', 40),
            ShaSince = Now, Verdict = BuildVerdicts.Passed, CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };
        return ([merge], withBuild ? [build] : []);
    }

    [Theory]
    [InlineData(PreApprovalLevels.None, true, true)]
    [InlineData(PreApprovalLevels.Express, true, true)]
    [InlineData(PreApprovalLevels.PreApproved, true, false)]
    [InlineData(PreApprovalLevels.None, false, true)]
    [InlineData(PreApprovalLevels.Express, false, true)]
    [InlineData(PreApprovalLevels.PreApproved, false, false)]
    public void ReviewJudge_MarksACleanIdleRowBelowPreApproved_AsWaitingOnAnApprover(int level, bool withBuild, bool marked)
    {
        var (merges, builds) = CleanAndGreen(withBuild);

        var judged = ReviewWork.Judge(null, [], merges, builds, preApproval: level);

        Assert.Equal(marked, judged.WaitsOnApprover);
        Assert.NotNull(judged.Fold);
        Assert.False(judged.DeadEnd);
        Assert.Equal(marked, judged.Fold!.Contains("owner or approver"));
    }

    [Fact]
    public void ReviewJudge_NeverMarksADeadEnd_OrAnyOtherFold_OrWork()
    {
        var (merges, builds) = CleanAndGreen(withBuild: true);

        var deadEnd = ReviewWork.Judge(
            null, [], merges, builds, preApproval: PreApprovalLevels.PreApproved,
            carry: new ReviewWork.Carry("AER-1", HasPullRequest: false, HasChildren: false, MergeColumnAfterReview: true));
        Assert.True(deadEnd.DeadEnd);
        Assert.False(deadEnd.WaitsOnApprover);

        var noCheck = ReviewWork.Judge(null, [], [], [], preApproval: PreApprovalLevels.None);
        Assert.NotNull(noCheck.Fold);
        Assert.False(noCheck.WaitsOnApprover);

        var noCode = ReviewWork.Judge("declared", [], merges, builds, preApproval: PreApprovalLevels.None);
        Assert.False(noCode.WaitsOnApprover);

        var failed = builds.Select(b => { b.Verdict = BuildVerdicts.Failed; return b; }).ToList();
        var work = ReviewWork.Judge(null, [], merges, failed, preApproval: PreApprovalLevels.None);
        Assert.Null(work.Fold);
        Assert.False(work.WaitsOnApprover);
    }

    [Fact]
    public async Task ScanAsync_AReviewRowWaitingOnAnApprover_IsMarked_WithItsSentenceAndKindUnchanged()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "T", h.Review);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(issue, BuildVerdicts.Passed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.True(row.WaitsOnApprover);
        Assert.Equal(
            PlainSentence + "; it waits for an owner or approver to approve it", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.False(row.DeadEnd);
    }

    // ---- Which blocked reasons count as stuck ----

    private static Task<Scan> ScanAllAsync(Harness h) =>
        h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

    [Fact]
    public async Task ScanAsync_AReviewRowWaitingOnAnApprover_IsStuck_AndSoIsOneThatIsPreApproved()
    {
        var h = await NewAsync();
        var waiting = await h.FileAsync("task", "waiting", h.Review);
        await h.AddMergeCheckAsync(waiting, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(waiting, BuildVerdicts.Passed);
        var approved = await h.FileAsync("task", "approved", h.Review);
        await h.PreApprovedAsync(approved);
        await h.AddMergeCheckAsync(approved, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(approved, BuildVerdicts.Passed);

        var scan = await ScanAllAsync(h);

        Assert.True(RowFor(scan, waiting).Stuck);
        Assert.True(RowFor(scan, approved).Stuck);
    }

    [Fact]
    public async Task ScanAsync_AnUnansweredQuestion_IsStuck()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var asked = await h.FileAsync("story", "asked", h.Todo);
        await QuestionAsync(h, asked, QuestionLevels.HoldName);

        var row = RowFor(await ScanAllAsync(h), asked);

        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.True(row.Stuck);
    }

    [Fact]
    public async Task ScanAsync_ADependency_APausedProject_AnAssignedTicket_AndAClearRow_AreNotStuck()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var held = await h.AddProjectAsync("HLD");
        (await h.Db.Projects.SingleAsync(p => p.Id == held)).Priority = global::Hatch.Contracts.ProjectPriorities.Paused;
        var blocker = await h.FileAsync("story", "blocker", h.Todo, rank: 1);
        var dependent = await h.FileAsync("story", "dependent", h.Todo, rank: 2);
        await h.DependsAsync(dependent, blocker);
        var paused = await h.FileAsync("story", "paused", h.Todo, projectId: held);
        var assigned = await h.FileAsync("story", "assigned", h.Todo, rank: 3);
        assigned.AssigneePersonId = h.Actors.AddPerson("Ada").Id;
        await h.Db.SaveChangesAsync();

        var scan = await ScanAllAsync(h);

        Assert.NotNull(RowFor(scan, dependent).Blocked);
        Assert.False(RowFor(scan, dependent).Stuck);
        Assert.StartsWith("project HLD is paused", RowFor(scan, paused).Blocked);
        Assert.False(RowFor(scan, paused).Stuck);
        Assert.StartsWith("assigned to Ada", RowFor(scan, assigned).Blocked);
        Assert.False(RowFor(scan, assigned).Stuck);
        Assert.Null(RowFor(scan, blocker).Blocked);
        Assert.False(RowFor(scan, blocker).Stuck);
    }

    [Fact]
    public void BlockedWithKind_TheFoldsNoQueueRowReaches_CarryTheirStuckMark()
    {
        static Blocking Fold(EfHatchStatus from) =>
            Dispatch.BlockedWithKind(
                null!, from, null, null, 0, 0, null, null, default!, default!, default!, null, null, default!,
                null!, null!, null, null!, null, null!);

        Assert.False(Fold(new EfHatchStatus { Name = "done", SortOrder = 10, IsTerminal = true }).Stuck);
        Assert.False(Fold(new EfHatchStatus { Name = "shelved", SortOrder = 20, IsDeferred = true }).Stuck);
        Assert.True(Fold(new EfHatchStatus { Name = "last", SortOrder = 30 }).Stuck);
    }

    [Theory]
    [InlineData(WorkKinds.Hold, MergeReasons.Closed, true)]
    [InlineData(WorkKinds.Hold, MergeReasons.Draft, true)]
    [InlineData(WorkKinds.Hold, MergeReasons.ChecksMissing, true)]
    [InlineData(WorkKinds.Hold, MergeReasons.TrunkBuild, false)]
    [InlineData(WorkKinds.Hold, MergeReasons.TrunkFailing, false)]
    [InlineData(WorkKinds.Pushback, MergeReasons.Conflict, false)]
    public void MergesRowBlocking_AHoldIsStuckUnlessItIsForTheTrunk(string kind, string reason, bool stuck)
    {
        var blocking = Dispatch.MergesRowBlocking(
            new MergeWork.Judgement(kind, "the sentence", reason), null, null,
            new EfHatchProject { Key = "P", Name = "P", CreatedAt = Now }, Now);

        Assert.Equal(stuck, blocking.Stuck);
        Assert.Equal(BlockedKinds.Other, blocking.Kind);
    }

    [Fact]
    public void MergesRowBlocking_TheHeadOfTheTrain_IsStuckOnlyWhenNoRunnerDrivesIt()
    {
        var project = new EfHatchProject { Key = "P", Name = "P", CreatedAt = Now };
        var judgement = new MergeWork.Judgement(WorkKinds.Merge, "ready to merge", MergeReasons.Ready);

        var undriven = Dispatch.MergesRowBlocking(judgement, null, null, project, Now);
        var driven = Dispatch.MergesRowBlocking(judgement, null, ("runner", Now), project, Now);

        Assert.True(undriven.Stuck);
        Assert.False(driven.Stuck);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedReviewRow_IsNotMarkedAsWaitingOnAnApprover()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("task", "T", h.Review);
        await h.PreApprovedAsync(issue);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(issue, BuildVerdicts.Passed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.False(row.WaitsOnApprover);
        Assert.Equal(PlainSentence, row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_NoOtherRow_IsMarkedAsWaitingOnAnApprover()
    {
        var h = await NewAsync();
        await h.FileAsync("task", "in progress", h.InProgress);
        await h.FileAsync("task", "to do", h.Todo);
        var noChecks = await h.FileAsync("task", "no check yet", h.Review);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.NotEmpty(scan.Rows);
        Assert.All(scan.Rows, r => Assert.False(r.WaitsOnApprover));
        Assert.NotNull(RowFor(scan, noChecks).Blocked);
    }

    [Fact]
    public async Task ScanAsync_TheSameTaskWithAPullRequestRecorded_IsCarriedByTheApproveHop()
    {
        var h = await NewAsync();
        var (epic, story, task) = await DeadEndShapeAsync(h);
        task.PullRequestUrl = "https://example.com/o/r/pull/2";
        await h.Db.SaveChangesAsync();

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        Assert.Equal(HopKinds.Approve, RowFor(scan, task).HopKind);
        Assert.Null(RowFor(scan, task).Blocked);
        Assert.False(RowFor(scan, task).Deadlocked);
        Assert.False(RowFor(scan, story).Deadlocked);
        Assert.False(RowFor(scan, epic).Deadlocked);
    }

    [Fact]
    public async Task ScanAsync_TheSameTaskWithANoCodeDeclaration_IsCarriedByTheCloseHop()
    {
        var h = await NewAsync();
        var (epic, story, task) = await DeadEndShapeAsync(h);
        task.NoCode = "nothing to change";
        await h.Db.SaveChangesAsync();

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        Assert.Equal(HopKinds.Close, RowFor(scan, task).HopKind);
        Assert.Null(RowFor(scan, task).Blocked);
        Assert.False(RowFor(scan, story).Deadlocked);
        Assert.False(RowFor(scan, epic).Deadlocked);
    }

    [Theory]
    [InlineData(PreApprovalLevels.Express, "; express does not carry it past review, so it waits for an owner or approver to approve it")]
    [InlineData(PreApprovalLevels.None, "; it waits for an owner or approver to approve it")]
    public async Task ScanAsync_TheSameTaskBelowPreApproved_StillWaitsForAnOwnerOrApprover(int level, string tail)
    {
        var h = await NewAsync();
        var (_, _, task) = await DeadEndShapeAsync(h);
        task.PreApproval = level;
        await h.Db.SaveChangesAsync();

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true), task);

        Assert.Equal(PlainSentence + tail, row.Blocked);
        Assert.False(row.Deadlocked);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedParentInReviewWithNoPullRequest_IsCarriedByTheCloseHopOnceItsChildrenAreDone()
    {
        var h = await NewAsync();
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "S", h.Review);
        await h.PreApprovedAsync(story);
        await h.FileAsync("task", "done", h.Done, parentId: story.Id);
        await h.AddMergeCheckAsync(story, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(story, BuildVerdicts.Passed);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        Assert.Equal(HopKinds.Close, RowFor(scan, story).HopKind);
        Assert.Null(RowFor(scan, story).Blocked);
        Assert.False(RowFor(scan, story).Deadlocked);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedParentInReviewWithOpenChildren_KeepsThePlainSentence()
    {
        var h = await NewAsync();
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
        var story = await h.FileAsync("story", "S", h.Review);
        await h.PreApprovedAsync(story);
        await h.FileAsync("task", "still open", h.Todo, parentId: story.Id);
        await h.AddMergeCheckAsync(story, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(story, BuildVerdicts.Passed);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), story);

        Assert.Equal(PlainSentence, row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedIssueWithAPullRequestTheMergeJudgeHolds_KeepsThePlainSentence()
    {
        var h = await NewAsync();
        var (_, _, task) = await DeadEndShapeAsync(h);
        task.PullRequestUrl = "https://example.com/o/r/pull/2";
        task.PullRequestClosedAt = Now;
        await h.Db.SaveChangesAsync();

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        Assert.Null(RowFor(scan, task).HopKind);
        Assert.Equal(PlainSentence, RowFor(scan, task).Blocked);
        Assert.False(RowFor(scan, task).Deadlocked);
    }

    [Fact]
    public async Task ScanAsync_TheSameTaskOnABoardWithNoMergeColumn_KeepsThePlainSentence()
    {
        var h = await NewAsync();
        var (epic, story, task) = await DeadEndShapeAsync(h, mergeColumn: false);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, markDeadlocks: true);

        Assert.Equal(PlainSentence, RowFor(scan, task).Blocked);
        Assert.False(RowFor(scan, task).Deadlocked);
        Assert.False(RowFor(scan, story).Deadlocked);
        Assert.False(RowFor(scan, epic).Deadlocked);
    }

    [Fact]
    public async Task ScanAsync_ACleanIssueWithNoBuildVerdict_AlsoSaysItWaitsOnAnApprover()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "clean, no build verdict", h.Review);
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), issue);

        Assert.Equal(
            "its branch merges cleanly with main - nothing for an agent to do; it waits for an owner or approver to approve it",
            row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_ARepositoryTheCallerLacksAndTagsItLacks_NamesTheRepositoryFirst()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddRepositoryAsync();
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.From(["https://example.com/other"], false, false), false, default,
            tags: TagDeclaration.Of([]));

        Assert.Equal(
            "bound to https://example.com/o/r, and this runner has no checkout of it", RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ATagFoldedRow_HidesNoDeadlockRing()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("macos", "xcode");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var p = await h.FileAsync("story", "p", h.InProgress);
        var c = await h.FileAsync("task", "c", h.Todo, parentId: p.Id);
        var x = await h.FileAsync("story", "x", h.Todo);
        await h.DependsAsync(c, x);
        await h.DependsAsync(x, p);

        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Unjudged);
        var judged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Of([]));

        foreach (var scan in new[] { unjudged, judged })
            foreach (var issue in new[] { p, c, x })
                Assert.True(RowFor(scan, issue).Deadlocked);

        Assert.StartsWith("deadlocked - ", RowFor(judged, p).Blocked);
        Assert.Contains("is worked only by a runner advertising", RowFor(judged, p).Blocked);
    }

    // ---- Tags: a column's own required tags, beside the project/ancestor/own union ----

    [Fact]
    public async Task ScanAsync_TheMoveOutOfATaggedColumn_IsTagGated()
    {
        var h = await NewAsync();
        await h.TagColumnAsync(h.Todo, "macos", "xcode");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));

        var row = RowFor(scan, issue);
        Assert.Equal(
            $"{key} in todo is worked only by a runner advertising macos and xcode - this runner advertises none",
            row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AHopOutOfATaggedColumn_IsTagGated()
    {
        var h = await NewAsync();
        await h.TagColumnAsync(h.Todo, "gpu");
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["gpu"]));

        Assert.Equal(
            $"{key} in todo is worked only by a runner advertising gpu - this runner advertises none",
            RowFor(folded, issue).Blocked);
        Assert.True(RowFor(clear, issue).Hop);
        Assert.Null(RowFor(clear, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ATagFoldedRowWithTheTagOnTheColumnItself_HidesNoDeadlockRing()
    {
        var h = await NewAsync();
        await h.TagColumnAsync(h.Todo, "macos", "xcode");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var p = await h.FileAsync("story", "p", h.InProgress);
        var c = await h.FileAsync("task", "c", h.Todo, parentId: p.Id);
        var x = await h.FileAsync("story", "x", h.Todo);
        await h.DependsAsync(c, x);
        await h.DependsAsync(x, p);

        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Unjudged);
        var judged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Of([]));

        foreach (var scan in new[] { unjudged, judged })
            foreach (var issue in new[] { p, c, x })
                Assert.True(RowFor(scan, issue).Deadlocked);

        Assert.StartsWith("deadlocked - ", RowFor(judged, c).Blocked);
        Assert.Contains("in todo is worked only by a runner advertising", RowFor(judged, c).Blocked);
    }

    // ---- Omitted runners: a ticket kept off a runner, its own or an ancestor's say-so ----

    private static async Task OmitAsync(Harness h, EfHatchIssue issue, string runner, string by, string? reason = "no toolchain")
    {
        h.Db.Add(new EfHatchIssueRunnerOmission
        {
            IssueId = issue.Id, RunnerName = runner, By = by, At = Now.AddMinutes(-3), Reason = reason,
        });
        await h.Db.SaveChangesAsync();
    }

    private static RunnerAsking Asking(string name) => new(name, Now.AddMinutes(-5));

    [Fact]
    public async Task ScanAsync_AnIssueWithItsOwnOmission_FoldsForThatRunnerOnlyAndSaysItRecusedItself()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);
        await OmitAsync(h, issue, "gpu-1", by: "gpu-1");

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: Asking("gpu-1"));
        var other = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: Asking("gpu-2"));
        var unnamed = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal($"{key} is not worked by gpu-1 - it recused itself 3 minutes ago (no toolchain)", RowFor(folded, issue).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(folded, issue).BlockedKind);
        Assert.Null(RowFor(other, issue).Blocked);
        Assert.Null(RowFor(unnamed, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnIssueUnderAnOmittingGrandparent_FoldsNamingTheGrandparentAndWhoOmittedIt()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var epic = await h.FileAsync("epic", "e", h.Todo);
        var story = await h.FileAsync("story", "s", h.InProgress, parentId: epic.Id);
        var task = await h.FileAsync("task", "t", h.Todo, parentId: story.Id);
        var key = IssueKey.Format(h.ProjectKey, task.Number);
        var epicKey = IssueKey.Format(h.ProjectKey, epic.Number);
        await OmitAsync(h, epic, "gpu-1", by: "operator");

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: Asking("gpu-1"));
        var other = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: Asking("gpu-2"));

        Assert.Equal(
            $"{key} is not worked by gpu-1 - operator omitted it on {epicKey} 3 minutes ago (no toolchain)",
            RowFor(folded, task).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(folded, task).BlockedKind);
        Assert.Null(RowFor(other, task).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AHopOmittedForTheRunner_StillFoldsForIt()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        await OmitAsync(h, issue, "gpu-1", by: "operator", reason: null);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: Asking("gpu-1"));
        var other = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: Asking("gpu-2"));

        Assert.Equal($"{key} is not worked by gpu-1 - operator omitted it 3 minutes ago", RowFor(folded, issue).Blocked);
        Assert.False(RowFor(folded, issue).Hop);
        Assert.True(RowFor(other, issue).Hop);
        Assert.Null(RowFor(other, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnIssueTagGatedAndOmittedForTheRunner_ReadsTheTagSentence()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);
        await h.TagAsync(issue, "gpu");
        var key = IssueKey.Format(h.ProjectKey, issue.Number);
        await OmitAsync(h, issue, "gpu-1", by: "operator");

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of([]), asking: Asking("gpu-1"));

        Assert.Equal(
            $"{key} is worked only by a runner advertising gpu - this runner advertises none",
            RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnOmissionFoldedRowOnAChild_HidesNoDeadlockRing()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var p = await h.FileAsync("story", "p", h.InProgress);
        var c = await h.FileAsync("task", "c", h.Todo, parentId: p.Id);
        var x = await h.FileAsync("story", "x", h.Todo);
        await h.DependsAsync(c, x);
        await h.DependsAsync(x, p);
        await OmitAsync(h, c, "gpu-1", by: "operator");

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, asking: Asking("gpu-1"));

        foreach (var issue in new[] { p, c, x })
            Assert.True(RowFor(scan, issue).Deadlocked);

        Assert.StartsWith("deadlocked - ", RowFor(scan, c).Blocked);
        Assert.Contains("is not worked by gpu-1", RowFor(scan, c).Blocked);
    }

    // ---- Dangerous: a runner that refuses it is never handed a flagged issue's code ----

    private static async Task FlagAsync(Harness h, EfHatchIssue issue, string reason = "load-tests the API")
    {
        issue.Dangerous = reason;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ScanAsync_AFlaggedImplementationRow_FoldsForARunnerThatRefusesDangerousWork()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);
        await FlagAsync(h, issue);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of([], refusesDangerous: true));

        var row = RowFor(scan, issue);
        Assert.Equal($"{key} is flagged dangerous (load-tests the API) - this runner refuses dangerous work", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
        Assert.Null(row.WaitsOn);
    }

    [Fact]
    public async Task ScanAsync_ATaskUnderAFlaggedStory_FoldsOnTheStorysReason()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var story = await h.FileAsync("story", "s", h.Todo);
        await FlagAsync(h, story);
        var task = await h.FileAsync("task", "t", h.InProgress, parentId: story.Id);
        var key = IssueKey.Format(h.ProjectKey, task.Number);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of([], refusesDangerous: true));

        Assert.Equal(
            $"{key} is flagged dangerous (load-tests the API) - this runner refuses dangerous work",
            RowFor(scan, task).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AFlaggedImplementationRow_IsClearForARunnerThatDoesNotRefuseItAndForAnUnjudgedScan()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress);
        await FlagAsync(h, issue);

        foreach (var tags in new[] { TagDeclaration.Of([]), TagDeclaration.Unjudged })
        {
            var scan = await h.Dispatch.ScanAsync(
                new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: tags);

            Assert.Null(RowFor(scan, issue).Blocked);
        }
    }

    [Fact]
    public async Task ScanAsync_AFlaggedStoryInTodo_TheMoveIntoImplementation_IsNotDangerFolded()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);
        await FlagAsync(h, issue);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of([], refusesDangerous: true));

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AFlaggedHop_IsNotDangerFolded()
    {
        var h = await NewAsync();
        await h.TagColumnAsync(h.Todo, "gpu");
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await FlagAsync(h, issue);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of(["gpu"], refusesDangerous: true));

        var row = RowFor(scan, issue);
        Assert.True(row.Hop);
        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_ADangerFoldedRow_HidesNoDeadlockRing()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var p = await h.FileAsync("story", "p", h.InProgress);
        await FlagAsync(h, p);
        var c = await h.FileAsync("task", "c", h.Todo, parentId: p.Id);
        var x = await h.FileAsync("story", "x", h.Todo);
        await h.DependsAsync(c, x);
        await h.DependsAsync(x, p);

        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Unjudged);
        var judged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Of([], refusesDangerous: true));

        foreach (var scan in new[] { unjudged, judged })
            foreach (var issue in new[] { p, c, x })
                Assert.True(RowFor(scan, issue).Deadlocked);

        Assert.StartsWith("deadlocked - ", RowFor(judged, p).Blocked);
        Assert.Contains("is flagged dangerous", RowFor(judged, p).Blocked);
    }

    // ---- Dangerous: the reason an issue carries, or the nearest ancestor's ----

    [Fact]
    public async Task EffectiveDangerous_ATaskUnderAFlaggedStory_ReadsTheStorysReasonAndKey_AndTheStoryItsOwnWithNoKey()
    {
        var h = await NewAsync();
        var story = await h.FileAsync("story", "s", h.Todo);
        story.Dangerous = "load-tests the API";
        await h.Db.SaveChangesAsync();
        var task = await h.FileAsync("task", "t", h.Todo, parentId: story.Id);

        var tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        Assert.Equal(("load-tests the API", IssueKey.Format(h.ProjectKey, story.Number)), tree.EffectiveDangerous(task.Id));
        Assert.Equal(("load-tests the API", (string?)null), tree.EffectiveDangerous(story.Id));
    }

    // ---- Omitted runners: the union of the ancestors' rows, the root-most winning ----

    [Fact]
    public async Task EffectiveOmittedRunners_ATwoLevelsDownTask_ReadsTheEpicsOmission_AndTheRootMostWinsOverItsOwn()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.Todo);
        var story = await h.FileAsync("story", "s", h.Todo, parentId: epic.Id);
        var task = await h.FileAsync("task", "t", h.Todo, parentId: story.Id);
        var epicKey = IssueKey.Format(h.ProjectKey, epic.Number);
        h.Db.Add(new EfHatchIssueRunnerOmission { IssueId = epic.Id, RunnerName = "gpu-1", By = "operator", At = Now });
        await h.Db.SaveChangesAsync();

        var tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        var effective = Assert.Single(tree.EffectiveOmittedRunners(task.Id));
        Assert.Equal("gpu-1", effective.Runner);
        Assert.Equal(epicKey, effective.FromKey);
        Assert.Empty(tree.OwnOmittedRunners(task.Id));

        h.Db.Add(new EfHatchIssueRunnerOmission { IssueId = task.Id, RunnerName = "gpu-1", By = "operator", At = Now });
        await h.Db.SaveChangesAsync();

        tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        var still = Assert.Single(tree.EffectiveOmittedRunners(task.Id));
        Assert.Equal("gpu-1", still.Runner);
        Assert.Equal(epicKey, still.FromKey);
        var own = Assert.Single(tree.OwnOmittedRunners(task.Id));
        Assert.Null(own.FromKey);
    }

    // ---- Tags: the union an ancestor and the issue's own add to the project's ----

    [Fact]
    public async Task ScanAsync_AStoryUnderATaggedEpicInAProjectRequiringNothing_FoldsOnTheAncestorsTagAndIsClearWhenDeclared()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.Todo);
        await h.TagAsync(epic, "gpu");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress, parentId: epic.Id);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        Assert.Equal(
            $"{key} is worked only by a runner advertising gpu - this runner advertises none",
            RowFor(folded, issue).Blocked);

        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["gpu"]));
        Assert.Null(RowFor(clear, issue).Blocked);
    }

    [Theory]
    [InlineData(new object[] { new[] { "gpu", "macos" } })]
    [InlineData(new object[] { new[] { "linux", "macos" } })]
    [InlineData(new object[] { new[] { "linux", "gpu" } })]
    public async Task ScanAsync_ATaskUnderATaggedEpicInAProjectRequiringATag_FoldsListingProjectThenAncestorThenOwn(
        string[] has)
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("linux");
        var epic = await h.FileAsync("epic", "e", h.Todo);
        await h.TagAsync(epic, "gpu");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("task", "in progress", h.InProgress, parentId: epic.Id);
        await h.TagAsync(issue, "macos");
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(has));

        Assert.StartsWith($"{key} is worked only by a runner advertising linux, gpu and macos", RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ATaskUnderATaggedEpicInAProjectRequiringATag_IsClearWithAllThreeDeclared()
    {
        var h = await NewAsync();
        await h.RequireTagsAsync("linux");
        var epic = await h.FileAsync("epic", "e", h.Todo);
        await h.TagAsync(epic, "gpu");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("task", "in progress", h.InProgress, parentId: epic.Id);
        await h.TagAsync(issue, "macos");

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            tags: TagDeclaration.Of(["linux", "gpu", "macos", "extra"]));

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_TheMoveIntoImplementation_IsTagGatedByAnAncestorsTagEither()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.InProgress);
        await h.TagAsync(epic, "gpu");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo, parentId: epic.Id);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["gpu"]));

        Assert.Equal(
            $"{key} is worked only by a runner advertising gpu - this runner advertises none",
            RowFor(folded, issue).Blocked);
        Assert.Null(RowFor(clear, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AHopInATagRequiringAncestor_IsTagGatedForATaglessCaller()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.InProgress);
        await h.TagAsync(epic, "gpu");
        var issue = await h.FileAsync("story", "carried across", h.Todo, parentId: epic.Id);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);

        var folded = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of([]));
        var clear = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Of(["gpu"]));

        Assert.Equal(
            $"{key} is worked only by a runner advertising gpu - this runner advertises none",
            RowFor(folded, issue).Blocked);
        Assert.True(RowFor(clear, issue).Hop);
        Assert.Null(RowFor(clear, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ATagFoldedRowWithTheTagOnAnAncestor_HidesNoDeadlockRing()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.Todo);
        await h.TagAsync(epic, "gpu");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var p = await h.FileAsync("story", "p", h.InProgress, parentId: epic.Id);
        var c = await h.FileAsync("task", "c", h.Todo, parentId: p.Id);
        var x = await h.FileAsync("story", "x", h.Todo);
        await h.DependsAsync(c, x);
        await h.DependsAsync(x, p);

        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Unjudged);
        var judged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, tags: TagDeclaration.Of([]));

        foreach (var scan in new[] { unjudged, judged })
            foreach (var issue in new[] { p, c, x })
                Assert.True(RowFor(scan, issue).Deadlocked);

        Assert.StartsWith("deadlocked - ", RowFor(judged, p).Blocked);
        Assert.Contains("is worked only by a runner advertising", RowFor(judged, p).Blocked);
    }

    [Fact]
    public async Task ScanAsync_NoDeclarationOrAnUnjudgedOne_FoldsNothingOnAnAncestorsTagEither()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "e", h.Todo);
        await h.TagAsync(epic, "gpu");
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var issue = await h.FileAsync("story", "in progress", h.InProgress, parentId: epic.Id);

        var none = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var unjudged = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, tags: TagDeclaration.Unjudged);

        Assert.Null(RowFor(none, issue).Blocked);
        Assert.Null(RowFor(unjudged, issue).Blocked);
    }

    // ---- Projects: a runner's own project binding ----

    [Fact]
    public async Task ScanAsync_AnIssueInTheBoundProject_IsClear()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, projects: [h.ProjectKey]);

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Theory]
    [InlineData(new[] { "FIL" }, "FIL")]
    [InlineData(new[] { "FIL", "OPS" }, "FIL and OPS")]
    public async Task ScanAsync_AnIssueOutsideTheBoundProjects_FoldsWithTheProjectSentence(
        string[] bound, string list)
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        foreach (var project in bound)
            if (project != h.ProjectKey) await h.AddProjectAsync(project);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, projects: bound);

        var row = RowFor(scan, issue);
        Assert.Equal($"{key} is in project {h.ProjectKey} - this runner is bound to {list}", row.Blocked);
        Assert.Equal(BlockedKinds.Other, row.BlockedKind);
        Assert.Null(row.WaitsOn);
    }

    [Fact]
    public async Task ScanAsync_NoProjectsOrAnEmptyList_FoldsNothingOnProjects()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var issue = await h.FileAsync("story", "in todo", h.Todo);

        var none = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var empty = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, projects: []);

        Assert.Null(RowFor(none, issue).Blocked);
        Assert.Null(RowFor(empty, issue).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnUnknownProjectKey_RefusesTheScan()
    {
        var h = await NewAsync();

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, projects: ["NOPE"]);

        Assert.Contains("NOPE", scan.Failure);
    }

    [Fact]
    public async Task ScanAsync_AProjectFoldedRow_HidesNoDeadlockRing()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await h.AddPlaybookAsync(h.InProgress, h.Review);
        var p = await h.FileAsync("story", "p", h.InProgress);
        var c = await h.FileAsync("task", "c", h.Todo, parentId: p.Id);
        var x = await h.FileAsync("story", "x", h.Todo);
        await h.DependsAsync(c, x);
        await h.DependsAsync(x, p);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default,
            markDeadlocks: true, projects: ["FIL"]);

        foreach (var issue in new[] { p, c, x })
            Assert.True(RowFor(scan, issue).Deadlocked);

        Assert.StartsWith("deadlocked - ", RowFor(scan, p).Blocked);
        Assert.Contains("is in project", RowFor(scan, p).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnAncestorOutsideTheBoundProjects_FoldsEveryRowAndClearsNone()
    {
        var h = await NewAsync();
        var filId = await h.AddProjectAsync("FIL");
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        var epic = await h.FileAsync("epic", "e", h.Todo, projectId: filId);
        var story = await h.FileAsync("story", "s", h.Todo, projectId: filId, parentId: epic.Id);
        var task = await h.FileAsync("task", "t", h.Todo, projectId: filId, parentId: story.Id);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, IssueKey.Format("FIL", epic.Number), null, RepositoryDeclaration.Undeclared, false, default,
            projects: [h.ProjectKey]);

        Assert.Null(scan.Failure);
        Assert.NotEmpty(scan.Rows);
        Assert.All(scan.Rows, row => Assert.NotNull(row.Blocked));
    }

    [Fact]
    public async Task ScanAsync_AMergeColumnRowOutsideTheBoundProjects_KeepsTheMergeSentence()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        var merges = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync("story", "merging", merges.Id);
        issue.PullRequestUrl = "https://example.com/pr/1";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);

        var unbound = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var bound = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, projects: ["FIL"]);

        var sentence = RowFor(bound, issue).Blocked;
        Assert.DoesNotContain("bound to", sentence);
        Assert.DoesNotContain("is in project", sentence);
        Assert.Equal(RowFor(unbound, issue).Blocked, sentence);
    }

    [Fact]
    public async Task ScanAsync_AHopOnAnIssueOutsideTheBoundProjects_IsFoldedByTheProjectSentence()
    {
        var h = await NewAsync();
        await h.AddProjectAsync("FIL");
        var issue = await h.FileAsync("story", "carried across", h.Todo);
        await h.ExpressAsync(issue);
        await h.TickExpressSkipsAsync(h.Todo);
        var key = IssueKey.Format(h.ProjectKey, issue.Number);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, projects: ["FIL"]);

        var row = RowFor(scan, issue);
        Assert.Equal($"{key} is in project {h.ProjectKey} - this runner is bound to FIL", row.Blocked);
    }

    // ---- The trunk fix goes first (HA-3324) ----

    [Fact]
    public async Task ScanAsync_TheIssueFixingTheTrunk_IsWalkedFirstAmongItsPriority_ButNotAheadOfAHigherOne()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var first = await h.FileAsync("story", "first by rank", h.Todo, rank: 1024);
        var second = await h.FileAsync("story", "second by rank", h.Todo, rank: 2048);
        var fix = await h.FileAsync("bug", "fixes the trunk", h.Todo, rank: 3072);
        var expedited = await h.FileAsync("story", "expedited, last by rank", h.Todo, rank: 4096);
        expedited.Priority = PriorityLevels.Expedited;
        await h.Db.SaveChangesAsync();
        var trunk = await h.FixesTrunkAsync(fix);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        // The expedited issue still goes first; the fix issue leads the normal ones.
        Assert.Equal(new[] { expedited, fix, first, second }.Select(i => i.Id), scan.Rows.Select(r => r.Issue.Id));
        // Nothing about the priority changed: the fix issue still reads normal.
        Assert.Equal(PriorityLevels.Normal, RowFor(scan, fix).EffectivePriority);
        Assert.Null((await h.Db.Issues.SingleAsync(i => i.Id == fix.Id)).Priority);

        // The trunk passes: the mark is cleared and the rank decides again at the next read.
        trunk.FixIssueId = null;
        await h.Db.SaveChangesAsync();
        var after = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(new[] { expedited, first, second, fix }.Select(i => i.Id), after.Rows.Select(r => r.Issue.Id));
    }

    [Fact]
    public async Task ScanAsync_SeveralIssuesFixingTrunks_AreWalkedByRankAmongThemselves()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var plain = await h.FileAsync("story", "not a fix", h.Todo, rank: 1024);
        var laterFix = await h.FileAsync("bug", "fixes another trunk", h.Todo, rank: 3072);
        var earlierFix = await h.FileAsync("bug", "fixes the trunk", h.Todo, rank: 2048);
        await h.FixesTrunkAsync(laterFix, "release");
        await h.FixesTrunkAsync(earlierFix);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(new[] { earlierFix, laterFix, plain }.Select(i => i.Id), scan.Rows.Select(r => r.Issue.Id));
    }

    [Fact]
    public async Task ScanAsync_AFixIssueInAnotherColumn_DoesNotMoveARowInThisOne()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var one = await h.FileAsync("story", "one", h.Todo, rank: 1024);
        var two = await h.FileAsync("story", "two", h.Todo, rank: 2048);
        var fixElsewhere = await h.FileAsync("bug", "fix, in the inbox", h.Inbox, rank: 4096);
        await h.FixesTrunkAsync(fixElsewhere);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(new[] { one, two }.Select(i => i.Id), scan.Rows.Where(r => r.Issue.StatusId == h.Todo).Select(r => r.Issue.Id));
    }

    private static async Task<(Harness H, EfHatchIssue Plain, EfHatchIssue Fix)> TwoMergeRowsAsync(string plainVerdict, string fixVerdict)
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var plain = await h.FileAsync("story", "first by rank", merges.Id, rank: 1);
        plain.PullRequestUrl = "https://example.com/o/r/pull/1";
        var fix = await h.FileAsync("bug", "fixes the trunk", merges.Id, rank: 2);
        fix.PullRequestUrl = "https://example.com/o/r/pull/2";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(plain, plainVerdict);
        await h.AddMergeCheckAsync(fix, fixVerdict);
        await h.FixesTrunkAsync(fix);
        return (h, plain, fix);
    }

    [Fact]
    public async Task TrainHeadsAsync_TheIssueFixingTheTrunk_IsTheHeadAheadOfAnEarlierRankedRow()
    {
        var (h, _, fix) = await TwoMergeRowsAsync(MergeVerdicts.Clean, MergeVerdicts.Clean);

        var head = Assert.Single(await h.Dispatch.TrainHeadsAsync(Now, default));

        Assert.Equal(IssueKey.Format(h.ProjectKey, fix.Number), head.Key);
    }

    [Fact]
    public async Task TrainHeadsAsync_AHeldFixIssue_IsNotTheHead()
    {
        var (h, plain, _) = await TwoMergeRowsAsync(MergeVerdicts.Clean, MergeVerdicts.None);

        var head = Assert.Single(await h.Dispatch.TrainHeadsAsync(Now, default));

        Assert.Equal(IssueKey.Format(h.ProjectKey, plain.Number), head.Key);
    }

    [Fact]
    public async Task TrainHeadsAsync_ARowTheTrainBroughtCurrent_KeepsTheHeadOverTheFixIssue()
    {
        var (h, plain, _) = await TwoMergeRowsAsync(MergeVerdicts.Clean, MergeVerdicts.Clean);
        plain.BroughtCurrentAt = Now;
        plain.BroughtCurrentTrunkSha = new string('a', 40);
        await h.Db.SaveChangesAsync();

        var head = Assert.Single(await h.Dispatch.TrainHeadsAsync(Now, default));

        Assert.Equal(IssueKey.Format(h.ProjectKey, plain.Number), head.Key);
    }

    [Fact]
    public async Task TrainHeadsAsync_WhenTheTrunkPasses_TheRankDecidesTheHeadAgain()
    {
        var (h, plain, fix) = await TwoMergeRowsAsync(MergeVerdicts.Clean, MergeVerdicts.Clean);
        (await h.Db.TrunkBuilds.SingleAsync()).FixIssueId = null;
        await h.Db.SaveChangesAsync();

        var head = Assert.Single(await h.Dispatch.TrainHeadsAsync(Now, default));

        Assert.Equal(IssueKey.Format(h.ProjectKey, plain.Number), head.Key);
        Assert.NotEqual(IssueKey.Format(h.ProjectKey, fix.Number), head.Key);
    }

    [Fact]
    public void Train_PutsTheFixIssueFirstWithinItsLevel_AndNeverAcrossOne()
    {
        var project = new EfHatchProject { Id = 1, Key = "AER", Name = "Hatch", CreatedAt = Now };
        EfHatchIssue Row(long id, long rank) => new()
        {
            Id = id, ProjectId = 1, Project = project, Number = (int)id, Type = "story", Title = $"row {id}",
            StatusId = 1, Rank = rank, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
        };

        var plain = Row(1, 100);
        var fix = Row(2, 200);
        var otherFix = Row(3, 300);
        var higher = Row(4, 400);
        var rows = new[] { plain, fix, otherFix, higher }.Select(MergesRow.Of).ToList();
        var judged = rows.ToDictionary(r => r.Id, _ => new MergeWork.Judgement(WorkKinds.Merge, "ready"));
        var effective = rows.ToDictionary(r => r.Id, r => (r.Id == 4 ? PriorityLevels.Expedited : PriorityLevels.Normal, (string?)null));
        var none = new Dictionary<long, IReadOnlyList<EfHatchMergeCheck>>();
        var noMoves = new Dictionary<long, DateTimeOffset>();

        var slots = Dispatch.Train(rows, judged, effective, none, noMoves, new HashSet<long> { 2, 3 });

        // The higher level first, then the fix issues by rank, then the rest.
        Assert.Equal(new long[] { 4, 2, 3, 1 }, slots.OrderBy(s => s.Value.Position).Select(s => s.Key));
        Assert.True(slots[4].IsHead);

        // With no fix set, the order is level, rank, id as ever.
        var plainSlots = Dispatch.Train(rows, judged, effective, none, noMoves, new HashSet<long>());
        Assert.Equal(new long[] { 4, 1, 2, 3 }, plainSlots.OrderBy(s => s.Value.Position).Select(s => s.Key));
    }

    // ---- The merge train's own head, read on its own (HA-2092) ----

    [Fact]
    public async Task TrainHeadsAsync_NamesTheEligibleHeadBehindAHeldRowAheadOfIt()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var held = await h.FileAsync("story", "stuck", merges.Id, rank: 1);
        held.PullRequestUrl = "https://example.com/o/r/pull/1";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(held, MergeVerdicts.None);

        var eligible = await h.FileAsync("story", "ready", merges.Id, rank: 2);
        eligible.PullRequestUrl = "https://example.com/o/r/pull/2";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(eligible, MergeVerdicts.Clean);

        var heads = await h.Dispatch.TrainHeadsAsync(Now, default);

        var head = Assert.Single(heads);
        Assert.Equal(IssueKey.Format(h.ProjectKey, eligible.Number), head.Key);
        Assert.Equal(WorkKinds.Update, head.Kind);
    }

    [Fact]
    public async Task TrainHeadsAsync_AProjectWithNoMergesColumnConfigured_IsEmpty()
    {
        var h = await NewAsync();

        Assert.Empty(await h.Dispatch.TrainHeadsAsync(Now, default));
    }

    [Fact]
    public async Task TrainHeadsAsync_AMergesColumnWithOnlyHeldRows_IsEmpty()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var held = await h.FileAsync("story", "stuck", merges.Id);
        held.PullRequestUrl = "https://example.com/o/r/pull/1";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(held, MergeVerdicts.None);

        Assert.Empty(await h.Dispatch.TrainHeadsAsync(Now, default));
    }

    // ---- The whole train, read once (HA-3416) ----

    [Fact]
    public async Task ReadTrainsAsync_ListsEveryProjectsRowsAndRides_AndTrainHeadsAsyncAnswersAsBefore()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var held = await h.FileAsync("story", "stuck", merges.Id, rank: 1);
        held.PullRequestUrl = "https://example.com/o/r/pull/1";
        var head = await h.FileAsync("story", "ready", merges.Id, rank: 2);
        head.PullRequestUrl = "https://example.com/o/r/pull/2";
        head.OnePullRequest = true;
        var pushed = await h.FileAsync("story", "conflicted", merges.Id, rank: 3);
        pushed.PullRequestUrl = "https://example.com/o/r/pull/3";
        await h.Db.SaveChangesAsync();

        // A task that shares the head's pull request: it has none of its own and rides the story's.
        var rides = await h.FileAsync("task", "rides its story", merges.Id, rank: 4, parentId: head.Id);
        await h.AddMergeCheckAsync(held, MergeVerdicts.None);
        await h.AddMergeCheckAsync(head, MergeVerdicts.Clean);
        await h.AddMergeCheckAsync(pushed, MergeVerdicts.Conflicted);

        var quiet = await h.AddProjectAsync("QUI");

        var heads = await h.Dispatch.TrainHeadsAsync(Now, default);

        var only = Assert.Single(heads);
        Assert.Equal(IssueKey.Format(h.ProjectKey, head.Number), only.Key);
        Assert.Equal(WorkKinds.Update, only.Kind);
        Assert.Equal(2, only.Behind);

        var read = await h.Dispatch.ReadTrainsAsync(Now, default);

        Assert.Equal(2, read.Trains.Count);
        var train = read.Trains.Single(t => t.Project.Id == h.ProjectId);
        Assert.Equal([held.Id, head.Id, pushed.Id], train.Rows.Select(r => r.Issue.Id));
        Assert.Equal([1, 2, 3], train.Rows.Select(r => r.Slot.Position));
        Assert.Equal([false, true, false], train.Rows.Select(r => r.Slot.IsHead));
        Assert.Equal([MergeReasons.NoBranch, MergeReasons.BehindTrunk, MergeReasons.Conflict], train.Rows.Select(r => r.Judgement.Reason));
        Assert.Equal([WorkKinds.Hold, WorkKinds.Update, WorkKinds.Pushback], train.Rows.Select(r => r.Judgement.Kind));
        Assert.All(train.Rows, r => Assert.False(r.FixesTrunk));
        Assert.All(train.Rows, r => Assert.False(r.PreApproved));

        // The ride is the task, with its story's key and no place; it is not a row.
        var ride = Assert.Single(train.Rides);
        Assert.Equal(rides.Id, ride.IssueId);
        Assert.Equal(IssueKey.Format(h.ProjectKey, head.Number), ride.StoryKey);
        Assert.DoesNotContain(train.Rows, r => r.Issue.Id == rides.Id);

        Assert.True(read.Verdicts.ContainsKey(head.Id));
        Assert.False(read.Verdicts.ContainsKey(rides.Id));

        // A project the caller sees with nothing in its merges column is there, with nothing in it.
        var idle = read.Trains.Single(t => t.Project.Id == quiet);
        Assert.Empty(idle.Rows);
        Assert.Empty(idle.Rides);
    }

    [Fact]
    public async Task ReadTrainsAsync_WithNoMergesColumn_ListsEachProjectEmpty()
    {
        var h = await NewAsync();

        var read = await h.Dispatch.ReadTrainsAsync(Now, default);

        var train = Assert.Single(read.Trains);
        Assert.Equal(h.ProjectId, train.Project.Id);
        Assert.Empty(train.Rows);
        Assert.Empty(train.Rides);
    }

    // ---- The merge train waits for the fix to a failing trunk (HA-3327) ----

    [Fact]
    public async Task TrainHeadsAsync_ARowBehindAFailingTrunk_IsSteppedOverAndTheFixIssueBecomesTheHead()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var waiting = await h.FileAsync("story", "waiting", merges.Id, rank: 1);
        waiting.PullRequestUrl = "https://example.com/o/r/pull/1";
        var fix = await h.FileAsync("bug", "the fix", merges.Id, rank: 2);
        fix.PullRequestUrl = "https://example.com/o/r/pull/2";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(waiting, MergeVerdicts.Clean);
        await h.AddMergeCheckAsync(fix, MergeVerdicts.Clean);
        await h.AddFailingTrunkAsync(fix, "api");

        var heads = await h.Dispatch.TrainHeadsAsync(Now, default);

        var head = Assert.Single(heads);
        Assert.Equal(IssueKey.Format(h.ProjectKey, fix.Number), head.Key);
        Assert.Equal(WorkKinds.Update, head.Kind);
    }

    [Fact]
    public async Task TrainHeadsAsync_AMergesColumnOfRowsHeldByAFailingTrunk_HasNoHead()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var waiting = await h.FileAsync("story", "waiting", merges.Id);
        waiting.PullRequestUrl = "https://example.com/o/r/pull/1";
        var fix = await h.FileAsync("bug", "the fix", h.Todo);
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(waiting, MergeVerdicts.Clean);
        await h.AddFailingTrunkAsync(fix, "api");

        Assert.Empty(await h.Dispatch.TrainHeadsAsync(Now, default));
    }

    [Fact]
    public async Task TrainHeadsAsync_WhenTheTrunkPasses_TheHeldRowIsTheHeadAgain()
    {
        var h = await NewAsync();
        var merges = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(merges);
        await h.Db.SaveChangesAsync();

        var waiting = await h.FileAsync("story", "waiting", merges.Id);
        waiting.PullRequestUrl = "https://example.com/o/r/pull/1";
        var fix = await h.FileAsync("bug", "the fix", h.Todo);
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(waiting, MergeVerdicts.Clean);
        var trunk = await h.AddFailingTrunkAsync(fix, "api");

        trunk.Verdict = BuildVerdicts.Passed;
        trunk.Failing = null;
        await h.Db.SaveChangesAsync();

        var head = Assert.Single(await h.Dispatch.TrainHeadsAsync(Now, default));
        Assert.Equal(IssueKey.Format(h.ProjectKey, waiting.Number), head.Key);
        Assert.Equal(WorkKinds.Update, head.Kind);
    }

    // ---- The approve hop yields to the check (HA-1592) ----

    [Fact]
    public async Task ScanAsync_APreApprovedIssueWithACheckRowCoveringTheMove_IsNotAnApproveHop()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "ready, and a check also covers it", h.Review);
        var approved = new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
        h.Db.Add(approved);
        await h.Db.SaveChangesAsync();
        await h.SetCheckApprovesMergeAsync();
        await h.AddPlaybookAsync(h.Review, approved.Id, types: "story", isCheck: true);
        await h.PreApprovedAsync(issue);
        issue.PullRequestUrl = "https://example.com/o/r/pull/1";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(issue, MergeVerdicts.Clean);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var row = RowFor(scan, issue);
        Assert.False(row.Hop);
        Assert.Null(row.HopKind);
        Assert.Null(row.Blocked);
        Assert.Equal(approved.Id, row.To!.Id);
    }

    // ---- Deadlocks: the rows no pass will ever clear on its own ----

    private static readonly EfHatchStatus DeadlockStatus = new() { Name = "todo", SortOrder = 10 };

    private static ScanRow DRow(long id, IReadOnlyList<long>? waitsOn = null, bool anyOf = false, bool deadEnd = false) =>
        new(
            new EfHatchIssue
            {
                Id = id, ProjectId = 1, Number = (int)id, Type = "task", Title = "t", Description = "",
                StatusId = DeadlockStatus.Id, Rank = id, CreatedBy = "operator", CreatedAt = Now, UpdatedAt = Now,
            },
            DeadlockStatus, null, null, null, "normal", false,
            WaitsOn: waitsOn, AnyOf: anyOf, DeadEnd: deadEnd);

    [Fact]
    public void Find_ATwoRing_MarksExactlyTheRing()
    {
        var rows = new[] { DRow(1, [2]), DRow(2, [1]) };

        Assert.Equal(new HashSet<long> { 1, 2 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_AThreeRing_MarksExactlyTheRing()
    {
        var rows = new[] { DRow(1, [2]), DRow(2, [3]), DRow(3, [1]) };

        Assert.Equal(new HashSet<long> { 1, 2, 3 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_ARowWaitingOnARingAndOneTwoHopsBehind_BothAreMarked()
    {
        var rows = new[] { DRow(1, [2]), DRow(2, [1]), DRow(3, [1]), DRow(4, [3]) };

        Assert.Equal(new HashSet<long> { 1, 2, 3, 4 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_AChainEndingInARowThatWaitsOnNothing_NothingIsMarked()
    {
        var rows = new[] { DRow(1, []), DRow(2, [1]), DRow(3, [2]) };

        Assert.Empty(Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_AChainEndingInAnIdAbsentFromTheRows_NothingIsMarked()
    {
        var rows = new[] { DRow(1, [99]), DRow(2, [1]) };

        Assert.Empty(Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_ADeadEndRowThatWaitsOnNothing_IsMarkedAndSoIsEveryRowWaitingOnItThroughAChain()
    {
        var rows = new[] { DRow(1, [], deadEnd: true), DRow(2, [1]), DRow(3, [2]), DRow(4, []) };

        Assert.Equal(new HashSet<long> { 1, 2, 3 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_ARowThatAcceptsAnyOfItsWaitedOn_IsClearWhileOneOfThemIsMovable()
    {
        var rows = new[] { DRow(1, [], deadEnd: true), DRow(2, []), DRow(3, [1, 2], anyOf: true) };

        Assert.Equal(new HashSet<long> { 1 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_ARingPlusARowAlsoWaitingOnAClearRow_TheAllOfStillMarksIt()
    {
        var rows = new[] { DRow(1, [2]), DRow(2, [1]), DRow(3, [1, 4]), DRow(4, []) };

        Assert.Equal(new HashSet<long> { 1, 2, 3 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_AnyOfWithOneMovableHolder_IsNotMarked()
    {
        // 2 waits on 1 or 3, any one is enough - 1 is clear, so 2 is movable
        // even though 3 is stuck forever in its own ring with 4.
        var rows = new[] { DRow(1, []), DRow(2, [1, 3], anyOf: true), DRow(3, [4]), DRow(4, [3]) };

        Assert.Equal(new HashSet<long> { 3, 4 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_AnyOfWithEveryHolderInARing_IsMarked()
    {
        var rows = new[] { DRow(1, [2]), DRow(2, [1]), DRow(3, [1, 2], anyOf: true) };

        Assert.Equal(new HashSet<long> { 1, 2, 3 }, Deadlocks.Find(rows));
    }

    [Fact]
    public void Find_AnyOfOverAnEmptyList_IsMovable()
    {
        var rows = new[] { DRow(1, [], anyOf: true) };

        Assert.Empty(Deadlocks.Find(rows));
    }

    // ---- MatchWeave: the leftmost from-column covering epic ----

    private static EfHatchPlaybook WeaveRow(int id, int fromSort, string types = "", int? projectId = null) => new()
    {
        Id = id,
        FromStatusId = fromSort,
        FromStatus = new EfHatchStatus { Name = $"c{fromSort}", SortOrder = fromSort },
        ToStatusId = fromSort + 1,
        Types = types,
        Shape = EfHatchPlaybook.AnyShape,
        Prompt = "do the thing",
        Model = "sonnet",
        Effort = "high",
        ProjectId = projectId,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Fact]
    public void MatchWeave_PicksTheLeftmostFromColumnCoveringEpic()
    {
        var rows = new List<EfHatchPlaybook> { WeaveRow(1, 30, "epic"), WeaveRow(2, 10, "epic"), WeaveRow(3, 20, "epic") };

        Assert.Equal(2, Dispatch.MatchWeave(rows, 1)!.Id);
    }

    [Fact]
    public void MatchWeave_IgnoresARowThatDoesNotCoverEpic()
    {
        var rows = new List<EfHatchPlaybook> { WeaveRow(1, 10, "task,bug"), WeaveRow(2, 20, "epic") };

        Assert.Equal(2, Dispatch.MatchWeave(rows, 1)!.Id);
    }

    [Fact]
    public void MatchWeave_TakesEmptyTypesAsCovering()
    {
        var rows = new List<EfHatchPlaybook> { WeaveRow(1, 10), WeaveRow(2, 20, "epic") };

        Assert.Equal(1, Dispatch.MatchWeave(rows, 1)!.Id);
    }

    [Fact]
    public void MatchWeave_PrefersTheProjectRowOverTheBoardRowForTheSameColumn()
    {
        var rows = new List<EfHatchPlaybook> { WeaveRow(1, 10, "epic"), WeaveRow(2, 10, "epic", projectId: 7) };

        Assert.Equal(2, Dispatch.MatchWeave(rows, 7)!.Id);
    }

    [Fact]
    public void MatchWeave_IgnoresAProjectRowForAnotherProject()
    {
        var rows = new List<EfHatchPlaybook> { WeaveRow(1, 10, "epic", projectId: 8), WeaveRow(2, 20, "epic") };

        Assert.Equal(2, Dispatch.MatchWeave(rows, 7)!.Id);
    }

    [Fact]
    public void MatchWeave_NothingCoveringEpic_IsNull()
    {
        var rows = new List<EfHatchPlaybook> { WeaveRow(1, 10, "task"), WeaveRow(2, 20, "bug,story") };

        Assert.Null(Dispatch.MatchWeave(rows, 1));
        Assert.Null(Dispatch.MatchWeave([], 1));
    }

    [Fact]
    public void MatchWeave_OnAStockShapedSet_ReturnsTheBreakdownRow()
    {
        var rows = new List<EfHatchPlaybook>
        {
            WeaveRow(1, 20, "epic"),
            WeaveRow(2, 20),
            WeaveRow(3, 30),
            WeaveRow(4, 30, "task,bug"),
            WeaveRow(5, 10, "epic"),
        };

        Assert.Equal(5, Dispatch.MatchWeave(rows, 1)!.Id);
    }

    // ---- A row that answers questions is never matched ----

    private static EfHatchPlaybook AnsweringRow(int id, string types, bool answers, int fromSort = 30) => new()
    {
        Id = id,
        FromStatusId = fromSort,
        FromStatus = new EfHatchStatus { Name = $"c{fromSort}", SortOrder = fromSort },
        ToStatusId = fromSort,
        Types = types,
        Shape = EfHatchPlaybook.AnyShape,
        Prompt = "do the thing",
        Model = "sonnet",
        Effort = "high",
        AnswersQuestions = answers,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Fact]
    public void Match_ReturnsTheBrainstormRow_ForABrainstormInBreakdownMovingToTheRowsToColumn()
    {
        // Breakdown is 20 and the review column 40, as the stock row seeds them: the row is not a self-edge.
        const int breakdown = 20, review = 40;
        var brainstorm = new EfHatchPlaybook
        {
            Id = 1,
            FromStatusId = breakdown,
            FromStatus = new EfHatchStatus { Name = "Breakdown", SortOrder = breakdown },
            ToStatusId = review,
            Types = "brainstorm",
            Shape = EfHatchPlaybook.AnyShape,
            Prompt = "file ideas",
            Model = "fable",
            Effort = "max",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        var epicBreakdown = new EfHatchPlaybook
        {
            Id = 2,
            FromStatusId = breakdown,
            FromStatus = brainstorm.FromStatus,
            ToStatusId = review,
            Types = "epic",
            Shape = EfHatchPlaybook.AnyShape,
            Prompt = "break it down",
            Model = "fable",
            Effort = "max",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        var rows = new List<EfHatchPlaybook> { epicBreakdown, brainstorm };

        Assert.Same(brainstorm, Dispatch.Match(rows, breakdown, review, "brainstorm", isParent: false, projectId: 1));
        Assert.Same(brainstorm, Dispatch.Match(rows, breakdown, review, "brainstorm", isParent: true, projectId: 1));
        Assert.Same(epicBreakdown, Dispatch.Match(rows, breakdown, review, "epic", isParent: true, projectId: 1));
        Assert.Null(Dispatch.Match([epicBreakdown], breakdown, review, "brainstorm", isParent: false, projectId: 1));
    }

    [Fact]
    public void Match_ReturnsThePassRowForAnAmbition_WhenAFlaggedRowSitsOnTheSameEdge()
    {
        // The flagged row is filed first, so only the flag keeps it from winning the tie on id.
        var rows = new List<EfHatchPlaybook> { AnsweringRow(1, "ambition", answers: true), AnsweringRow(2, "ambition", answers: false) };

        Assert.Equal(2, Dispatch.Match(rows, 30, 30, "ambition", isParent: false, projectId: 1)!.Id);
    }

    [Theory]
    [InlineData("ambition")]
    [InlineData("")]
    public void Match_ReturnsNothing_WhenOnlyAFlaggedRowCoversTheType(string types)
    {
        var rows = new List<EfHatchPlaybook> { AnsweringRow(1, types, answers: true) };

        Assert.Null(Dispatch.Match(rows, 30, 30, "ambition", isParent: false, projectId: 1));
    }

    [Theory]
    [InlineData("reflection")]
    [InlineData("")]
    public void MatchReflection_SkipsAFlaggedRow(string types)
    {
        var flagged = AnsweringRow(1, types, answers: true);

        Assert.Null(Dispatch.MatchReflection([flagged], 1));
        Assert.Equal(2, Dispatch.MatchReflection([flagged, AnsweringRow(2, "reflection", answers: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("")]
    public void MatchWeave_SkipsAFlaggedRow(string types)
    {
        // Leftmost column, so only the flag keeps it from being picked.
        var flagged = AnsweringRow(1, types, answers: true, fromSort: 10);

        Assert.Null(Dispatch.MatchWeave([flagged], 1));
        Assert.Equal(2, Dispatch.MatchWeave([flagged, AnsweringRow(2, "epic", answers: false, fromSort: 20)], 1)!.Id);
    }

    // ---- A row that works out changes is never matched ----

    private static EfHatchPlaybook WorksOutChangesRow(int id, string types, bool worksOutChanges, int fromSort = 30) => new()
    {
        Id = id,
        FromStatusId = fromSort,
        FromStatus = new EfHatchStatus { Name = $"c{fromSort}", SortOrder = fromSort },
        ToStatusId = fromSort,
        Types = types,
        Shape = EfHatchPlaybook.AnyShape,
        Prompt = "do the thing",
        Model = "sonnet",
        Effort = "high",
        WorksOutChanges = worksOutChanges,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Theory]
    [InlineData("ambition")]
    [InlineData("")]
    public void Match_ReturnsNothing_WhenOnlyAWorksOutChangesRowCoversTheType(string types)
    {
        var rows = new List<EfHatchPlaybook> { WorksOutChangesRow(1, types, worksOutChanges: true) };

        Assert.Null(Dispatch.Match(rows, 30, 30, "ambition", isParent: false, projectId: 1));
    }

    [Theory]
    [InlineData("reflection")]
    [InlineData("")]
    public void MatchReflection_SkipsAWorksOutChangesRow(string types)
    {
        var flagged = WorksOutChangesRow(1, types, worksOutChanges: true);

        Assert.Null(Dispatch.MatchReflection([flagged], 1));
        Assert.Equal(2, Dispatch.MatchReflection([flagged, WorksOutChangesRow(2, "reflection", worksOutChanges: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("")]
    public void MatchWeave_SkipsAWorksOutChangesRow(string types)
    {
        // Leftmost column, so only the flag keeps it from being picked.
        var flagged = WorksOutChangesRow(1, types, worksOutChanges: true, fromSort: 10);

        Assert.Null(Dispatch.MatchWeave([flagged], 1));
        Assert.Equal(2, Dispatch.MatchWeave([flagged, WorksOutChangesRow(2, "epic", worksOutChanges: false, fromSort: 20)], 1)!.Id);
    }

    // ---- A row that shapes an ambition is never matched ----

    private static EfHatchPlaybook ShapesAmbitionRow(int id, string types, bool shapesAmbition, int fromSort = 30, int? toSort = null, int? projectId = null) => new()
    {
        Id = id,
        FromStatusId = fromSort,
        FromStatus = new EfHatchStatus { Name = $"c{fromSort}", SortOrder = fromSort },
        ToStatusId = toSort ?? fromSort,
        ProjectId = projectId,
        Types = types,
        Shape = EfHatchPlaybook.AnyShape,
        Prompt = "do the thing",
        Model = "sonnet",
        Effort = "high",
        ShapesAmbition = shapesAmbition,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Theory]
    [InlineData("ambition")]
    [InlineData("")]
    public void Match_ReturnsNothing_WhenOnlyAShapesAmbitionRowCoversTheType(string types)
    {
        var rows = new List<EfHatchPlaybook> { ShapesAmbitionRow(1, types, shapesAmbition: true) };

        Assert.Null(Dispatch.Match(rows, 30, 30, "ambition", isParent: false, projectId: 1));
    }

    [Theory]
    [InlineData("reflection")]
    [InlineData("")]
    public void MatchReflection_SkipsAShapesAmbitionRow(string types)
    {
        var flagged = ShapesAmbitionRow(1, types, shapesAmbition: true);

        Assert.Null(Dispatch.MatchReflection([flagged], 1));
        Assert.Equal(2, Dispatch.MatchReflection([flagged, ShapesAmbitionRow(2, "reflection", shapesAmbition: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("")]
    public void MatchWeave_SkipsAShapesAmbitionRow(string types)
    {
        // Leftmost column, so only the flag keeps it from being picked.
        var flagged = ShapesAmbitionRow(1, types, shapesAmbition: true, fromSort: 10);

        Assert.Null(Dispatch.MatchWeave([flagged], 1));
        Assert.Equal(2, Dispatch.MatchWeave([flagged, ShapesAmbitionRow(2, "epic", shapesAmbition: false, fromSort: 20)], 1)!.Id);
    }

    // ---- A brainstorm or a reflection runs from the breakdown column to review ----

    [Fact]
    public void Match_FindsTheReviewEdgeRowForABrainstorm_OnlyWhereItsTypesNameIt()
    {
        var rows = new List<EfHatchPlaybook>
        {
            DesignsRow(1, "brainstorm", designs: false, fromSort: 10, toSort: 40),
            DesignsRow(2, "story", designs: false, fromSort: 10, toSort: 20),
        };

        var row = Dispatch.Match(rows, 10, 40, "brainstorm", isParent: false, projectId: 1);
        Assert.Equal(1, row!.Id);
        Assert.True(Dispatch.RunsToReview(row, "brainstorm"));
        Assert.False(Dispatch.RunsToReview(row, "reflection"));
        Assert.False(Dispatch.RunsToReview(null, "brainstorm"));

        // A row with empty types matches a brainstorm on that edge but is not one it runs on.
        var open = Dispatch.Match([DesignsRow(3, "", designs: false, fromSort: 10, toSort: 40)], 10, 40, "brainstorm", isParent: false, projectId: 1);
        Assert.Equal(3, open!.Id);
        Assert.False(Dispatch.RunsToReview(open, "brainstorm"));

        Assert.Equal(2, Dispatch.Match(rows, 10, 20, "story", isParent: false, projectId: 1)!.Id);
        Assert.Null(Dispatch.Match(rows, 10, 20, "brainstorm", isParent: false, projectId: 1));
    }

    [Fact]
    public void Match_FindsTheReviewEdgeRowForAScreening_OnlyWhereItsTypesNameIt()
    {
        var rows = new List<EfHatchPlaybook>
        {
            DesignsRow(1, "screening", designs: false, fromSort: 10, toSort: 40),
            DesignsRow(2, "brainstorm", designs: false, fromSort: 10, toSort: 40),
        };

        var row = Dispatch.Match(rows, 10, 40, "screening", isParent: false, projectId: 1);
        Assert.Equal(1, row!.Id);
        Assert.True(Dispatch.RunsToReview(row, "screening"));
        Assert.False(Dispatch.RunsToReview(row, "brainstorm"));
        Assert.False(Dispatch.RunsToReview(null, "screening"));

        // A row with empty types matches a screening on that edge but is not one it runs on.
        var open = Dispatch.Match([DesignsRow(3, "", designs: false, fromSort: 10, toSort: 40)], 10, 40, "screening", isParent: false, projectId: 1);
        Assert.Equal(3, open!.Id);
        Assert.False(Dispatch.RunsToReview(open, "screening"));

        Assert.Null(Dispatch.Match(rows, 10, 20, "screening", isParent: false, projectId: 1));
    }

    [Fact]
    public void Match_FindsTheReviewEdgeRowForAShaping_OnlyWhereItsTypesNameIt()
    {
        var rows = new List<EfHatchPlaybook>
        {
            DesignsRow(1, "shaping", designs: false, fromSort: 10, toSort: 40),
            DesignsRow(2, "screening", designs: false, fromSort: 10, toSort: 40),
        };

        var row = Dispatch.Match(rows, 10, 40, "shaping", isParent: false, projectId: 1);
        Assert.Equal(1, row!.Id);
        Assert.True(Dispatch.RunsToReview(row, "shaping"));
        Assert.False(Dispatch.RunsToReview(row, "screening"));

        var open = Dispatch.Match([DesignsRow(3, "", designs: false, fromSort: 10, toSort: 40)], 10, 40, "shaping", isParent: false, projectId: 1);
        Assert.False(Dispatch.RunsToReview(open, "shaping"));
    }

    [Fact]
    public void MatchAreaShaping_TakesTheRowThatCoversAShaping_TheProjectsOwnFirst_AndNeverTheAmbitionShapingRow()
    {
        var ambition = DesignsRow(1, "", designs: false, fromSort: 10, toSort: 40);
        ambition.ShapesAmbition = true;
        var global = DesignsRow(2, "shaping", designs: false, fromSort: 10, toSort: 40);
        var own = DesignsRow(3, "shaping", designs: false, fromSort: 10, toSort: 40, projectId: 1);
        var other = DesignsRow(4, "screening", designs: false, fromSort: 10, toSort: 40, projectId: 1);

        Assert.Equal(3, Dispatch.MatchAreaShaping([ambition, global, own, other], 1)!.Id);
        Assert.Equal(2, Dispatch.MatchAreaShaping([ambition, global, own, other], 2)!.Id);
        Assert.Null(Dispatch.MatchAreaShaping([ambition, other], 1));
    }

    // ---- A row that designs is never matched by the ordinary matches ----

    private static EfHatchPlaybook DesignsRow(int id, string types, bool designs, int fromSort = 30, int? toSort = null, int? projectId = null, string shape = EfHatchPlaybook.AnyShape) => new()
    {
        Id = id,
        FromStatusId = fromSort,
        FromStatus = new EfHatchStatus { Name = $"c{fromSort}", SortOrder = fromSort },
        ToStatusId = toSort ?? fromSort,
        ProjectId = projectId,
        Types = types,
        Shape = shape,
        Prompt = "do the thing",
        Model = "sonnet",
        Effort = "high",
        Designs = designs,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    [Theory]
    [InlineData("")]
    [InlineData("story")]
    public void Match_SkipsADesigningRow_WhateverItsTypesSay(string types)
    {
        var rows = new List<EfHatchPlaybook> { DesignsRow(1, types, designs: true, fromSort: 30, toSort: 40) };

        Assert.Null(Dispatch.Match(rows, 30, 40, "story", isParent: false, projectId: 1));
        rows.Add(DesignsRow(2, "story", designs: false, fromSort: 30, toSort: 40));
        Assert.Equal(2, Dispatch.Match(rows, 30, 40, "story", isParent: false, projectId: 1)!.Id);
    }

    [Theory]
    [InlineData("reflection")]
    [InlineData("")]
    public void MatchReflection_SkipsADesigningRow(string types)
    {
        var flagged = DesignsRow(1, types, designs: true);

        Assert.Null(Dispatch.MatchReflection([flagged], 1));
        Assert.Equal(2, Dispatch.MatchReflection([flagged, DesignsRow(2, "reflection", designs: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("")]
    public void MatchWeave_SkipsADesigningRow(string types)
    {
        // Leftmost column, so only the flag keeps it from being picked.
        var flagged = DesignsRow(1, types, designs: true, fromSort: 10);

        Assert.Null(Dispatch.MatchWeave([flagged], 1));
        Assert.Equal(2, Dispatch.MatchWeave([flagged, DesignsRow(2, "epic", designs: false, fromSort: 20)], 1)!.Id);
    }

    // ---- A row that splits is never matched by the ordinary matches ----

    private static EfHatchPlaybook SplitsRow(int id, string types, bool splits, int fromSort = 30, int? toSort = null, int? projectId = null, string shape = EfHatchPlaybook.AnyShape)
    {
        var row = DesignsRow(id, types, designs: false, fromSort, toSort, projectId, shape);
        row.Splits = splits;
        return row;
    }

    [Theory]
    [InlineData("")]
    [InlineData("story")]
    public void Match_SkipsASplittingRow_WhateverItsTypesSay(string types)
    {
        var rows = new List<EfHatchPlaybook> { SplitsRow(1, types, splits: true, fromSort: 30, toSort: 40, shape: EfHatchPlaybook.LeafShape) };

        Assert.Null(Dispatch.Match(rows, 30, 40, "story", isParent: false, projectId: 1));
        rows.Add(SplitsRow(2, "story", splits: false, fromSort: 30, toSort: 40));
        Assert.Equal(2, Dispatch.Match(rows, 30, 40, "story", isParent: false, projectId: 1)!.Id);
    }

    [Theory]
    [InlineData("reflection")]
    [InlineData("")]
    public void MatchReflection_SkipsASplittingRow(string types)
    {
        var flagged = SplitsRow(1, types, splits: true);

        Assert.Null(Dispatch.MatchReflection([flagged], 1));
        Assert.Equal(2, Dispatch.MatchReflection([flagged, SplitsRow(2, "reflection", splits: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("brainstorm")]
    [InlineData("")]
    public void MatchBrainstorm_SkipsASplittingRow(string types)
    {
        var flagged = SplitsRow(1, types, splits: true);

        Assert.Null(Dispatch.MatchBrainstorm([flagged], 1));
        Assert.Equal(2, Dispatch.MatchBrainstorm([flagged, SplitsRow(2, "brainstorm", splits: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("screening")]
    [InlineData("")]
    public void MatchScreening_SkipsASplittingRow(string types)
    {
        var flagged = SplitsRow(1, types, splits: true);

        Assert.Null(Dispatch.MatchScreening([flagged], 1));
        Assert.Equal(2, Dispatch.MatchScreening([flagged, SplitsRow(2, "screening", splits: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("shaping")]
    [InlineData("")]
    public void MatchAreaShaping_SkipsASplittingRow(string types)
    {
        var flagged = SplitsRow(1, types, splits: true);

        Assert.Null(Dispatch.MatchAreaShaping([flagged], 1));
        Assert.Equal(2, Dispatch.MatchAreaShaping([flagged, SplitsRow(2, "shaping", splits: false)], 1)!.Id);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("")]
    public void MatchWeave_SkipsASplittingRow(string types)
    {
        // Leftmost column, so only the flag keeps it from being picked.
        var flagged = SplitsRow(1, types, splits: true, fromSort: 10);

        Assert.Null(Dispatch.MatchWeave([flagged], 1));
        Assert.Equal(2, Dispatch.MatchWeave([flagged, SplitsRow(2, "epic", splits: false, fromSort: 20)], 1)!.Id);
    }

    // ---- A ticket marked for design is matched to the row that designs it ----

    [Theory]
    [InlineData("ambition")]
    [InlineData("epic")]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public void MatchDesigning_CoversEveryType_WithItsTypesLeftEmpty(string type)
    {
        var rows = new List<EfHatchPlaybook> { DesignsRow(1, "", designs: true, fromSort: 30, toSort: 40) };

        Assert.Equal(1, Dispatch.MatchDesigning(rows, 30, 40, type, isParent: false, projectId: 1)!.Id);
    }

    [Fact]
    public void MatchDesigning_ReturnsNothing_OnAnotherEdgeOrForAnUnflaggedRow()
    {
        var flagged = DesignsRow(1, "", designs: true, fromSort: 30, toSort: 40);
        var plain = DesignsRow(2, "", designs: false, fromSort: 30, toSort: 40);

        Assert.Null(Dispatch.MatchDesigning([flagged], 20, 40, "story", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchDesigning([flagged], 30, 50, "story", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchDesigning([plain], 30, 40, "story", isParent: false, projectId: 1));
    }

    [Fact]
    public void MatchDesigning_RanksTheProjectsRowFirst_ThenSpecificity_ThenTheOlderRow()
    {
        var board = DesignsRow(1, "", designs: true, fromSort: 30, toSort: 40);
        var project = DesignsRow(5, "", designs: true, fromSort: 30, toSort: 40, projectId: 1);
        var other = DesignsRow(3, "", designs: true, fromSort: 30, toSort: 40, projectId: 2);
        var specific = DesignsRow(4, "story", designs: true, fromSort: 30, toSort: 40);
        var later = DesignsRow(6, "", designs: true, fromSort: 30, toSort: 40);

        Assert.Equal(5, Dispatch.MatchDesigning([board, project, other], 30, 40, "story", isParent: false, projectId: 1)!.Id);
        Assert.Equal(4, Dispatch.MatchDesigning([board, specific], 30, 40, "story", isParent: false, projectId: 1)!.Id);
        Assert.Equal(1, Dispatch.MatchDesigning([later, board], 30, 40, "story", isParent: false, projectId: 1)!.Id);
    }

    // ---- A ticket marked to be split is matched to the row that splits ----

    [Fact]
    public void MatchSplitting_ReadsTheFlagAndTheType_AndNeverTheColumns()
    {
        var splits = DesignsRow(1, "", designs: false, fromSort: 30, toSort: 40);
        splits.Splits = true;
        var plain = DesignsRow(2, "", designs: false, fromSort: 10, toSort: 20);

        Assert.Equal(1, Dispatch.MatchSplitting([plain, splits], "story", projectId: 1)!.Id);
        Assert.Null(Dispatch.MatchSplitting([plain], "story", projectId: 1));
    }

    [Fact]
    public void MatchSplitting_RanksTheProjectsRowFirst_ThenSpecificity_ThenTheOlderRow()
    {
        EfHatchPlaybook Row(long id, string types = "", int? projectId = null)
        {
            var row = DesignsRow((int)id, types, designs: false, fromSort: 30, toSort: 40, projectId: projectId);
            row.Splits = true;
            return row;
        }

        var board = Row(1);

        Assert.Equal(5, Dispatch.MatchSplitting([board, Row(5, projectId: 1), Row(3, projectId: 2)], "story", projectId: 1)!.Id);
        Assert.Equal(4, Dispatch.MatchSplitting([board, Row(4, "story")], "story", projectId: 1)!.Id);
        Assert.Equal(1, Dispatch.MatchSplitting([Row(6), board], "story", projectId: 1)!.Id);
    }

    // ---- StalledFold: SL-418's one shared held/stall rule ----

    [Fact]
    public void StalledFold_Held_IsFoldedOnItsOwnSentence()
    {
        var fold = Dispatch.StalledFold(held: true, stalledAt: null, stalledWhy: null, letGo: 0, resumeSeconds: 900, resumeLimit: 3, now: Now);

        Assert.NotNull(fold);
        Assert.StartsWith("held -", fold.Sentence);
        Assert.Equal(BlockedKinds.Person, fold.Kind);
    }

    [Fact]
    public void StalledFold_HeldAndStalled_StillReadsAsHeld()
    {
        var fold = Dispatch.StalledFold(held: true, stalledAt: Now, stalledWhy: "left a half-finished merge", letGo: 0, resumeSeconds: 900, resumeLimit: 3, now: Now);

        Assert.NotNull(fold);
        Assert.StartsWith("held -", fold.Sentence);
        Assert.Equal(BlockedKinds.Person, fold.Kind);
    }

    [Fact]
    public void StalledFold_AResumeSecondsOfZero_NeverResumesUnattended()
    {
        var fold = Dispatch.StalledFold(held: false, stalledAt: Now, stalledWhy: null, letGo: 0, resumeSeconds: 0, resumeLimit: 3, now: Now.AddDays(1));

        Assert.NotNull(fold);
        Assert.Contains("never resumes a marked ticket unattended", fold.Sentence);
        Assert.Equal(BlockedKinds.Person, fold.Kind);
    }

    [Fact]
    public void StalledFold_InsideTheResumeWindow_IsFoldedAsOther()
    {
        var fold = Dispatch.StalledFold(held: false, stalledAt: Now, stalledWhy: null, letGo: 0, resumeSeconds: 900, resumeLimit: 3, now: Now.AddMinutes(5));

        Assert.NotNull(fold);
        Assert.Contains("resumes itself after", fold.Sentence);
        Assert.Equal(BlockedKinds.Other, fold.Kind);
    }

    [Fact]
    public void StalledFold_PastTheWindowAtTheResumeLimit_IsHeldForAPerson()
    {
        var fold = Dispatch.StalledFold(held: false, stalledAt: Now, stalledWhy: null, letGo: 3, resumeSeconds: 900, resumeLimit: 3, now: Now.AddMinutes(20));

        Assert.NotNull(fold);
        Assert.Contains("held for a person now", fold.Sentence);
        Assert.Equal(BlockedKinds.Person, fold.Kind);
    }

    [Fact]
    public void StalledFold_PastTheWindowUnderTheResumeLimit_IsNull()
    {
        Assert.Null(Dispatch.StalledFold(held: false, stalledAt: Now, stalledWhy: null, letGo: 2, resumeSeconds: 900, resumeLimit: 3, now: Now.AddMinutes(20)));
    }

    [Fact]
    public void StalledFold_NeitherHeldNorStalled_IsNull()
    {
        Assert.Null(Dispatch.StalledFold(held: false, stalledAt: null, stalledWhy: null, letGo: 0, resumeSeconds: 900, resumeLimit: 3, now: Now));
    }

    // ---- A project line: nothing inherited crosses it, and no hop is carried over it ----

    // The one hold for a parent in progress across a line that may not pull the child (HA-2482).
    private static string PullSentence(string parentKey, string projectKey = "AER") =>
        $"{parentKey} is in progress, but the person who started it has no say in {projectKey}, so a person moves it";

    private const string ParentNotStartedSentence = "its parent has not reached the implementation column, so nothing pulls it forward yet";

    [Fact]
    public async Task PriorityTree_AParentInAnotherProject_HandsDownNoPreApprovalAndNoPriority()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        epic.Priority = global::Hatch.Contracts.PriorityLevels.Expedited;
        await h.PreApprovedAsync(epic);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        var sibling = await h.FileAsync("story", "same project", h.Todo, projectId: other, parentId: epic.Id);

        var tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        Assert.Equal((PreApprovalLevels.None, (string?)null), tree.EffectivePreApproval(story.Id));
        Assert.Equal((PriorityLevels.Normal, (string?)null), tree.Effective(story.Id));
        Assert.Equal(PreApprovalLevels.PreApproved, tree.EffectivePreApproval(sibling.Id).Level);
        Assert.Equal(global::Hatch.Contracts.PriorityLevels.Expedited, tree.Effective(sibling.Id).Level);
    }

    [Fact]
    public async Task PriorityTree_AChainThatLeavesAndComesBack_PassesOverTheMiddleRow()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var top = await h.FileAsync("epic", "top", h.Todo);
        await h.PreApprovedAsync(top);
        var middle = await h.FileAsync("epic", "middle", h.Todo, projectId: other, parentId: top.Id);
        await h.ExpressAsync(middle);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: middle.Id);

        var tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        Assert.Equal(
            (PreApprovalLevels.PreApproved, (string?)IssueKey.Format(h.ProjectKey, top.Number)),
            tree.EffectivePreApproval(story.Id));
    }

    // ---- A level crosses a project line on its setter's authority (HA-2466) ----

    /// <summary>
    /// An epic in project OTH carrying <paramref name="level"/> set by <paramref name="setter"/>, and a
    /// story under it in the harness's own project, AER.
    /// </summary>
    private static async Task<(EfHatchIssue Epic, EfHatchIssue Story, string EpicKey)> CrossAsync(
        Harness h, int level, Guid? setter, int otherProject)
    {
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: otherProject);
        await h.SetLevelAsync(epic, level, setter);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        return (epic, story, IssueKey.Format("OTH", epic.Number));
    }

    [Theory]
    [InlineData(ProjectMemberRole.Approver)]
    [InlineData(ProjectMemberRole.Owner)]
    public async Task PriorityTree_APreApprovalSetByAnApproverOfTheChildsProject_CrossesTheLine(string role)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, role);
        var (_, story, epicKey) = await CrossAsync(h, PreApprovalLevels.PreApproved, ada.Id, other);

        var tree = await h.TreeAsync();

        Assert.Equal((PreApprovalLevels.PreApproved, (string?)epicKey), tree.EffectivePreApproval(story.Id));
        Assert.Null(tree.PassedOver(story.Id).PreApproval);
    }

    public enum Stranger { NoRole, RoleOnlyInTheOtherProject, Deleted, ScopeNone, ScopeSomeWithoutTheProject, Unrecorded }

    [Theory]
    [InlineData(Stranger.NoRole)]
    [InlineData(Stranger.RoleOnlyInTheOtherProject)]
    [InlineData(Stranger.Deleted)]
    [InlineData(Stranger.ScopeNone)]
    [InlineData(Stranger.ScopeSomeWithoutTheProject)]
    [InlineData(Stranger.Unrecorded)]
    public async Task PriorityTree_APreApprovalWhoseSetterHasNoSayInTheChildsProject_IsPassedOver(Stranger kind)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var third = await h.AddProjectAsync("THR");
        var setter = kind == Stranger.Deleted ? Guid.NewGuid() : h.Actors.AddPerson("Ada").Id;
        switch (kind)
        {
            case Stranger.RoleOnlyInTheOtherProject:
                await h.MemberAsync(other, setter, ProjectMemberRole.Owner);
                break;
            case Stranger.Deleted:
                // The membership row lingers; the person is gone from the directory.
                await h.MemberAsync(h.ProjectId, setter, ProjectMemberRole.Owner);
                break;
            case Stranger.ScopeNone:
                await h.MemberAsync(h.ProjectId, setter, ProjectMemberRole.Owner);
                await h.SetScopeAsync(setter, PersonScopeMode.None);
                break;
            case Stranger.ScopeSomeWithoutTheProject:
                await h.MemberAsync(h.ProjectId, setter, ProjectMemberRole.Owner);
                await h.SetScopeAsync(setter, PersonScopeMode.Some, third);
                break;
        }

        var (_, story, epicKey) = await CrossAsync(h, PreApprovalLevels.PreApproved, kind == Stranger.Unrecorded ? null : setter, other);

        var tree = await h.TreeAsync();

        Assert.Equal((PreApprovalLevels.None, (string?)null), tree.EffectivePreApproval(story.Id));
        Assert.Equal(new PassedOverLevel(PreApprovalLevels.PreApproved, epicKey), tree.PassedOver(story.Id).PreApproval);
    }

    [Fact]
    public async Task PriorityTree_AnApproverWhoseScopeNamesTheProject_CrossesTheLine()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);
        await h.SetScopeAsync(ada.Id, PersonScopeMode.Some, h.ProjectId);
        var (_, story, _) = await CrossAsync(h, PreApprovalLevels.PreApproved, ada.Id, other);

        Assert.Equal(PreApprovalLevels.PreApproved, (await h.TreeAsync()).EffectivePreApproval(story.Id).Level);
    }

    [Fact]
    public async Task PriorityTree_TheJudgementIsLive_TakingTheRoleAwayOrNarrowingTheScopeChangesTheNextRead()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);
        var (epic, story, epicKey) = await CrossAsync(h, PreApprovalLevels.PreApproved, ada.Id, other);
        Assert.Equal(PreApprovalLevels.PreApproved, (await h.TreeAsync()).EffectivePreApproval(story.Id).Level);

        h.Db.ProjectMembers.RemoveRange(await h.Db.ProjectMembers.ToListAsync());
        await h.Db.SaveChangesAsync();

        var after = await h.TreeAsync();
        Assert.Equal(PreApprovalLevels.None, after.EffectivePreApproval(story.Id).Level);
        Assert.Equal(epicKey, after.PassedOver(story.Id).PreApproval!.Value.Key);
        // Nothing was copied onto the descendant, and the epic's own row is untouched.
        Assert.Null((await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == story.Id)).PreApproval);
        Assert.Equal(PreApprovalLevels.PreApproved, (await h.Db.Issues.AsNoTracking().SingleAsync(i => i.Id == epic.Id)).PreApproval);

        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);
        Assert.Equal(PreApprovalLevels.PreApproved, (await h.TreeAsync()).EffectivePreApproval(story.Id).Level);

        await h.SetScopeAsync(ada.Id, PersonScopeMode.None);
        Assert.Equal(PreApprovalLevels.None, (await h.TreeAsync()).EffectivePreApproval(story.Id).Level);
    }

    [Fact]
    public async Task PriorityTree_ExpressNeedsASetterWhoMayMoveIntoTheColumnThatFeedsImplementation()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        // The column feeding implementation ("in progress") is "todo": make it protected,
        // so moving into it takes an approver, as CanMoveIntoAsync reads it.
        (await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo)).IsProtected = true;
        await h.Db.SaveChangesAsync();
        var plain = h.Actors.AddPerson("Plain");
        var approver = h.Actors.AddPerson("Approver");
        await h.MemberAsync(h.ProjectId, approver.Id, ProjectMemberRole.Approver);

        var (_, byPlain, _) = await CrossAsync(h, PreApprovalLevels.Express, plain.Id, other);
        var (_, byApprover, _) = await CrossAsync(h, PreApprovalLevels.Express, approver.Id, other);

        var tree = await h.TreeAsync();
        Assert.Equal(PreApprovalLevels.None, tree.EffectivePreApproval(byPlain.Id).Level);
        Assert.NotNull(tree.PassedOver(byPlain.Id).PreApproval);
        Assert.Equal(PreApprovalLevels.Express, tree.EffectivePreApproval(byApprover.Id).Level);
    }

    [Fact]
    public async Task PriorityTree_ExpressFromAnyLivePerson_CrossesWhereNoColumnIsProtected()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var plain = h.Actors.AddPerson("Plain");
        var (_, story, _) = await CrossAsync(h, PreApprovalLevels.Express, plain.Id, other);

        Assert.Equal(PreApprovalLevels.Express, (await h.TreeAsync()).EffectivePreApproval(story.Id).Level);
    }

    [Fact]
    public async Task PriorityTree_APriorityCrossesFromALivePerson_AndNotFromADeletedOneOrNoOne()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var live = h.Actors.AddPerson("Ada");

        async Task<(EfHatchIssue Story, string Key)> At(Guid? setter)
        {
            var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
            await h.SetLevelAsync(epic, null, setter, priority: PriorityLevels.Expedited);
            return (await h.FileAsync("story", "S", h.Todo, parentId: epic.Id), IssueKey.Format("OTH", epic.Number));
        }

        var (byLive, liveKey) = await At(live.Id);
        var (byDeleted, deletedKey) = await At(Guid.NewGuid());
        var (byNobody, nobodyKey) = await At(null);

        var tree = await h.TreeAsync();
        Assert.Equal((PriorityLevels.Expedited, (string?)liveKey), tree.Effective(byLive.Id));
        Assert.Null(tree.PassedOver(byLive.Id).Priority);
        Assert.Equal((PriorityLevels.Normal, (string?)null), tree.Effective(byDeleted.Id));
        Assert.Equal(new PassedOverLevel(PriorityLevels.Expedited, deletedKey), tree.PassedOver(byDeleted.Id).Priority);
        Assert.Equal((PriorityLevels.Normal, (string?)null), tree.Effective(byNobody.Id));
        Assert.Equal(nobodyKey, tree.PassedOver(byNobody.Id).Priority!.Value.Key);
    }

    [Fact]
    public async Task PriorityTree_AKeylessPauseMadeBySplitting_CrossesAProjectLine_AndNoOtherKeylessPauseDoes()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");

        async Task<(EfHatchIssue Story, string Key)> Paused(bool bySplit, int level = PriorityLevels.Paused)
        {
            var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
            await h.SetLevelAsync(epic, null, null, priority: level);
            epic.PrioritySetBySplit = bySplit;
            await h.Db.SaveChangesAsync();
            return (await h.FileAsync("story", "S", h.Todo, parentId: epic.Id), IssueKey.Format("OTH", epic.Number));
        }

        var (marked, _) = await Paused(true);
        var (unmarked, unmarkedKey) = await Paused(false);
        // The mark is for a pause: a keyless raise that carries it by some mistake still stops at the line.
        var (raised, raisedKey) = await Paused(true, PriorityLevels.Expedited);

        var tree = await h.TreeAsync();
        Assert.Equal(PriorityLevels.Paused, tree.Effective(marked.Id).Level);
        Assert.True(tree.IsParked(marked.Id));
        Assert.Null(tree.PassedOver(marked.Id).Priority);
        Assert.Equal(PriorityLevels.Normal, tree.Effective(unmarked.Id).Level);
        Assert.Equal(unmarkedKey, tree.PassedOver(unmarked.Id).Priority!.Value.Key);
        Assert.Equal(PriorityLevels.Normal, tree.Effective(raised.Id).Level);
        Assert.Equal(raisedKey, tree.PassedOver(raised.Id).Priority!.Value.Key);
    }

    // ---- PriorityTree.PreApprovalSetter: the row EffectivePreApproval settled on, never a different one (HA-2481) ----

    [Fact]
    public async Task PriorityTree_PreApprovalSetter_OwnRow_IsItsOwnSetter()
    {
        var h = await NewAsync();
        var setter = h.Actors.AddPerson("Ada");
        var issue = await h.FileAsync("story", "S", h.Todo);
        await h.SetLevelAsync(issue, PreApprovalLevels.Express, setter.Id);

        var tree = await h.TreeAsync();
        Assert.Equal(setter.Id, tree.PreApprovalSetter(issue.Id));
    }

    [Fact]
    public async Task PriorityTree_PreApprovalSetter_InheritedFromAnAncestor_IsTheAncestorsSetter_NotTheDescendants()
    {
        var h = await NewAsync();
        var setter = h.Actors.AddPerson("Ada");
        var epic = await h.FileAsync("epic", "E", h.Todo);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, setter.Id);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var tree = await h.TreeAsync();
        Assert.Equal(setter.Id, tree.PreApprovalSetter(story.Id));
    }

    [Fact]
    public async Task PriorityTree_PreApprovalSetter_NoLevelAnywhere_IsNull()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "S", h.Todo);

        var tree = await h.TreeAsync();
        Assert.Null(tree.PreApprovalSetter(issue.Id));
    }

    [Fact]
    public async Task PriorityTree_PreApprovalSetter_LevelWithNoSetterRecorded_IsNull()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync("story", "S", h.Todo);
        await h.SetLevelAsync(issue, PreApprovalLevels.Express, null);

        var tree = await h.TreeAsync();
        Assert.Equal(PreApprovalLevels.Express, tree.EffectivePreApproval(issue.Id).Level);
        Assert.Null(tree.PreApprovalSetter(issue.Id));
    }

    [Fact]
    public async Task PriorityTree_InsideOneProject_NoTestIsMade_ASetterWithNoRoleAtAllIsHonoured()
    {
        var h = await NewAsync();
        var nobody = Guid.NewGuid();
        var epic = await h.FileAsync("epic", "E", h.Todo);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, nobody, priority: PriorityLevels.Expedited);
        var recorded = await h.FileAsync("story", "recorded", h.Todo, parentId: epic.Id);
        var unrecordedEpic = await h.FileAsync("epic", "E2", h.Todo);
        await h.SetLevelAsync(unrecordedEpic, PreApprovalLevels.PreApproved, null);
        var unrecorded = await h.FileAsync("story", "unrecorded", h.Todo, parentId: unrecordedEpic.Id);

        var tree = await h.TreeAsync();

        Assert.Equal(PreApprovalLevels.PreApproved, tree.EffectivePreApproval(recorded.Id).Level);
        Assert.Equal(PriorityLevels.Expedited, tree.Effective(recorded.Id).Level);
        Assert.Equal(PreApprovalLevels.PreApproved, tree.EffectivePreApproval(unrecorded.Id).Level);
        Assert.Null(tree.PassedOver(recorded.Id).PreApproval);
    }

    [Fact]
    public async Task PriorityTree_APassedOverLevel_LetsTheWalkCarryOnUp()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Owner);
        var top = await h.FileAsync("epic", "top", h.Todo);
        await h.SetLevelAsync(top, PreApprovalLevels.PreApproved, null);
        var middle = await h.FileAsync("epic", "middle", h.Todo, projectId: other, parentId: top.Id);
        await h.SetLevelAsync(middle, PreApprovalLevels.Express, null);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: middle.Id);

        var tree = await h.TreeAsync();

        Assert.Equal((PreApprovalLevels.PreApproved, (string?)IssueKey.Format(h.ProjectKey, top.Number)), tree.EffectivePreApproval(story.Id));
        Assert.Equal(IssueKey.Format("OTH", middle.Number), tree.PassedOver(story.Id).PreApproval!.Value.Key);
    }

    /// <summary>HA-2984: a real Normal passed over at a project line is skipped, not reported - unlike any other level.</summary>
    [Fact]
    public async Task PriorityTree_ARealNormalPassedOverAtAProjectLine_IsSkippedRatherThanReported()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var top = await h.FileAsync("epic", "top", h.Todo);
        await h.SetLevelAsync(top, null, null, priority: PriorityLevels.Expedited);
        var middle = await h.FileAsync("epic", "middle", h.Todo, projectId: other, parentId: top.Id);
        await h.SetLevelAsync(middle, null, null, priority: PriorityLevels.Normal);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: middle.Id);

        var tree = await h.TreeAsync();

        Assert.Equal((PriorityLevels.Expedited, (string?)IssueKey.Format(h.ProjectKey, top.Number)), tree.Effective(story.Id));
        Assert.Null(tree.PassedOver(story.Id).Priority);
    }

    [Fact]
    public async Task PriorityTree_AndProjectAccess_AgreeOnWhoMayApproveAndWhoMayMoveIntoAProtectedColumn()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        (await h.Db.Statuses.SingleAsync(s => s.Id == h.Todo)).IsProtected = true;
        await h.Db.SaveChangesAsync();
        var protectedColumn = await h.Db.Statuses.AsNoTracking().SingleAsync(s => s.Id == h.Todo);

        foreach (var role in new string?[] { ProjectMemberRole.Owner, ProjectMemberRole.Approver, null })
        {
            var person = h.Actors.AddPerson($"p-{role ?? "none"}");
            if (role is not null) await h.MemberAsync(h.ProjectId, person.Id, role);
            h.Actors.Me = person;
            var access = new ProjectAccess(h.Db, h.Actors);

            var (_, preApproved, _) = await CrossAsync(h, PreApprovalLevels.PreApproved, person.Id, other);
            var (_, express, _) = await CrossAsync(h, PreApprovalLevels.Express, person.Id, other);
            var tree = await h.TreeAsync();

            Assert.Equal(
                await access.CanApproveAsync(h.ProjectId, default),
                tree.EffectivePreApproval(preApproved.Id).Level == PreApprovalLevels.PreApproved);
            Assert.Equal(
                await access.CanMoveIntoAsync(h.ProjectId, protectedColumn, default),
                tree.EffectivePreApproval(express.Id).Level == PreApprovalLevels.Express);
        }
    }

    // The three arms that read a level get no check of their own: a level the walk
    // does not honour is not a level, and carries nothing.

    [Fact]
    public async Task ScanAsync_TheExpressHop_FiresOnAnHonouredLevelAcrossTheLine_AndNotOnAPassedOverOne()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickExpressSkipsAsync(h.Todo);
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);

        // task -> story (AER) -> epic (OTH): the task's own parent is in its project, so the
        // other-project hold does not apply and the level is what decides.
        async Task<EfHatchIssue> TaskUnder(Guid? setter)
        {
            var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
            await h.SetLevelAsync(epic, PreApprovalLevels.Express, setter);
            var story = await h.FileAsync("story", "S", h.InProgress, parentId: epic.Id);
            return await h.FileAsync("task", "T", h.Todo, parentId: story.Id);
        }

        var honoured = await TaskUnder(ada.Id);
        var passed = await TaskUnder(Guid.NewGuid());

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Express, RowFor(scan, honoured).HopKind);
        Assert.Null(RowFor(scan, passed).HopKind);
        Assert.StartsWith("express on OTH-", RowFor(scan, passed).Blocked);
        Assert.Contains("not honoured in AER", RowFor(scan, passed).Blocked);
        Assert.Equal(BlockedKinds.Person, RowFor(scan, passed).BlockedKind);
    }

    private static async Task<(EfHatchIssue Epic, EfHatchIssue Story)> ReviewStoryUnderOtherEpicAsync(Harness h, int other, Guid? setter)
    {
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, setter);
        var story = await h.FileAsync("story", "in review", h.Review, parentId: epic.Id);
        story.PullRequestUrl = "https://example.com/o/r/pull/1";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(story, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(story, BuildVerdicts.Passed);
        return (epic, story);
    }

    [Fact]
    public async Task ScanAsync_TheApproveHop_CarriesAnHonouredLevelAcrossTheLine_AndNothingElse()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);
        var (_, honoured) = await ReviewStoryUnderOtherEpicAsync(h, other, ada.Id);
        var (_, passed) = await ReviewStoryUnderOtherEpicAsync(h, other, Guid.NewGuid());

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Approve, RowFor(scan, honoured).HopKind);
        Assert.Null(RowFor(scan, passed).HopKind);
    }

    [Fact]
    public async Task ScanAsync_TheCloseHop_CarriesAnHonouredLevelAcrossTheLine_AndNothingElse()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);

        async Task<EfHatchIssue> Closable(Guid? setter)
        {
            var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
            await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, setter);
            var story = await h.FileAsync("story", "ready to close", h.Review, parentId: epic.Id);
            await h.FileAsync("task", "the only child", h.Done, parentId: story.Id);
            return story;
        }

        var honoured = await Closable(ada.Id);
        var passed = await Closable(null);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(HopKinds.Close, RowFor(scan, honoured).HopKind);
        Assert.Null(RowFor(scan, passed).HopKind);
    }

    // ---- A parent link with a hidden side (HA-2468): the dispatcher reads the whole tree ----

    /// <summary>A scan as a key whose owner can see only <paramref name="projects"/> would run it.</summary>
    private static Task<Scan> ScanAsAsync(Harness h, params int[] projects) =>
        new Dispatch(ScopeSeed.Request(h.Options, ScopeSeed.Only(projects)), h.Actors, TestClaims.With(), new FakeTimeProvider(Now))
            .ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

    [Fact]
    public async Task ScanAsync_AKeyWhoseOwnerSeesOneProject_IsDispatchedTheLevelOfAHiddenAncestor_AndClosesTheSameHop()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);

        // A story in AER under a pre-approved epic in OTH, whose only child is done: an honoured level that closes.
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.SetLevelAsync(epic, PreApprovalLevels.PreApproved, ada.Id);
        var story = await h.FileAsync("story", "ready to close", h.Review, parentId: epic.Id);
        await h.FileAsync("task", "the only child", h.Done, parentId: story.Id);

        var whole = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var narrow = await ScanAsAsync(h, h.ProjectId);

        Assert.Equal(HopKinds.Close, RowFor(whole, story).HopKind);
        Assert.Equal(HopKinds.Close, RowFor(narrow, story).HopKind);
        Assert.Equal(RowFor(whole, story).Blocked, RowFor(narrow, story).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AKeyWhoseOwnerSeesOneProject_RanksAHiddenAncestorsPriorityExactlyAsAnUnboundedKeyDoes()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);

        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var plain = await h.FileAsync("story", "plain", h.Todo);
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.SetLevelAsync(epic, null, ada.Id, priority: PriorityLevels.Emergency);
        var under = await h.FileAsync("story", "under the emergency", h.Todo, rank: 2048, parentId: epic.Id);

        var whole = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var narrow = await ScanAsAsync(h, h.ProjectId);

        Assert.Equal(PriorityLevels.Emergency, RowFor(whole, under).EffectivePriority);
        Assert.Equal(PriorityLevels.Emergency, RowFor(narrow, under).EffectivePriority);
        // The same order for what the key can see: the hidden epic is the only row it lacks.
        Assert.Equal(whole.Rows.Select(r => r.Issue.Id).Where(id => id != epic.Id), narrow.Rows.Select(r => r.Issue.Id));

        // What the key is not told is the hidden epic as a row of its own: it is no candidate for
        // this key, so no sentence of the key's scan names it.
        Assert.DoesNotContain(narrow.Rows, r => r.Issue.Id == epic.Id);
        Assert.DoesNotContain(narrow.Rows, r => r.Blocked is { } b && b.Contains("OTH-"));
    }

    /// <summary>HA-2984 AC2: a story at a real Normal under an Expedited epic is ordered as normal, not expedited.</summary>
    [Fact]
    public async Task ScanAsync_AStoryAtARealNormalUnderAnExpeditedEpic_IsOrderedAsNormal()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var epic = await h.FileAsync("epic", "E", h.Todo);
        epic.Priority = PriorityLevels.Expedited;
        var inheriting = await h.FileAsync("story", "inheriting", h.Todo, rank: 1024, parentId: epic.Id);
        var atNormal = await h.FileAsync("story", "at a real normal", h.Todo, rank: 2048, parentId: epic.Id);
        atNormal.Priority = PriorityLevels.Normal;
        await h.Db.SaveChangesAsync();

        var whole = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(PriorityLevels.Expedited, RowFor(whole, inheriting).EffectivePriority);
        Assert.Equal(PriorityLevels.Normal, RowFor(whole, atNormal).EffectivePriority);
    }

    [Fact]
    public async Task ScanAsync_AKeyWhoseOwnerSeesOneProject_NeverClosesAParentOverAChildItCannotSee()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        await h.MemberAsync(h.ProjectId, ada.Id, ProjectMemberRole.Approver);

        // Both parents are pre-approved and in review with a done child in their own project; one also
        // has a child in OTH that is not done - which the key cannot see.
        var closable = await h.FileAsync("story", "all done", h.Review);
        await h.SetLevelAsync(closable, PreApprovalLevels.PreApproved, ada.Id);
        await h.FileAsync("task", "done", h.Done, parentId: closable.Id);
        var hidden = await h.FileAsync("story", "a child elsewhere", h.Review);
        await h.SetLevelAsync(hidden, PreApprovalLevels.PreApproved, ada.Id);
        await h.FileAsync("task", "done", h.Done, parentId: hidden.Id);
        await h.FileAsync("task", "not done, hidden", h.Todo, projectId: other, parentId: hidden.Id);

        var whole = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        var narrow = await ScanAsAsync(h, h.ProjectId);

        Assert.Equal(HopKinds.Close, RowFor(whole, closable).HopKind);
        Assert.Equal(HopKinds.Close, RowFor(narrow, closable).HopKind);
        Assert.Null(RowFor(whole, hidden).HopKind);
        Assert.Null(RowFor(narrow, hidden).HopKind);
        Assert.Equal(RowFor(whole, hidden).Blocked, RowFor(narrow, hidden).Blocked);
        Assert.DoesNotContain(narrow.Rows, r => r.Issue.ProjectId == other);
    }

    [Fact]
    public async Task ScanAsync_AReviewChildUnderAnEpicPreApprovedByAStranger_IsNotApprovedMergedOrClosed_UntilAnApproverSetsTheLevelOnTheChild()
    {
        // The epic's own first check: a child in one project stands in review with a clean
        // branch under a pre-approved epic in another, whose level a person with no rights
        // in the child's project set. The loop does not carry it. An approver of the child's
        // project sets the level on the child, and the next pass does.
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
        var stranger = h.Actors.AddPerson("Stranger");
        await h.MemberAsync(other, stranger.Id, ProjectMemberRole.Owner);
        var (epic, child) = await ReviewStoryUnderOtherEpicAsync(h, other, stranger.Id);
        var epicKey = IssueKey.Format("OTH", epic.Number);

        var first = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), child);

        Assert.False(first.Hop);
        Assert.Null(first.HopKind);
        Assert.Equal($"pre-approved on {epicKey}, not honoured in AER - its setter has no say there, so a person moves it", first.Blocked);
        Assert.Equal(BlockedKinds.Person, first.BlockedKind);

        var approver = h.Actors.AddPerson("Approver");
        await h.MemberAsync(h.ProjectId, approver.Id, ProjectMemberRole.Approver);
        await h.SetLevelAsync(child, PreApprovalLevels.PreApproved, approver.Id);

        var second = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), child);

        Assert.Equal(HopKinds.Approve, second.HopKind);
        Assert.Null(second.Blocked);
    }

    [Fact]
    public async Task PriorityTree_AParentInAnotherProject_StillHandsDownTagsADangerousReasonAndOmissions()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.TagAsync(epic, "macos");
        epic.Dangerous = "load test";
        h.Db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission { IssueId = epic.Id, RunnerName = "runner-a", By = "operator", At = Now });
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        await h.Db.SaveChangesAsync();

        var tree = await PriorityTree.ForAsync(h.Db, new StubActorDirectory(), default);

        Assert.Contains("macos", tree.EffectiveRunnerTags(story.Id).All);
        Assert.Equal("load test", tree.EffectiveDangerous(story.Id).Reason);
        Assert.Contains(tree.EffectiveOmittedRunners(story.Id), o => o.Runner == "runner-a");
    }

    [Fact]
    public async Task ScanAsync_AnExpressEpicInAnotherProject_CarriesNothingUnderIt()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickExpressSkipsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.ExpressAsync(epic);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, story).HopKind);
        Assert.Equal(
            $"express on {IssueKey.Format("OTH", epic.Number)}, not honoured in AER - its setter has no say there, so a person moves it",
            RowFor(scan, story).Blocked);
        Assert.Equal(BlockedKinds.Person, RowFor(scan, story).BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ARunningEpicInAnotherProjectWithNoStarter_DoesNotCarryItsStoryUnder()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickExpressSkipsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "E", h.InProgress, projectId: other);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, story).HopKind);
        Assert.Equal(PullSentence(IssueKey.Format("OTH", epic.Number)), RowFor(scan, story).Blocked);
        Assert.Equal(BlockedKinds.Person, RowFor(scan, story).BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ARunningEpicInAnotherProjectWithNoStarter_DoesNotCarryASubEpicOrPullAChild()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.TickParentPullsAsync(h.Todo);
        var running = await h.FileAsync("epic", "running", h.InProgress, projectId: other);
        var sub = await h.FileAsync("epic", "sub", h.Todo, parentId: running.Id);
        await h.FileAsync("story", "under sub", h.Todo, parentId: sub.Id);
        var task = await h.FileAsync("task", "T", h.Todo, parentId: running.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, sub).HopKind);
        Assert.Equal(PullSentence(IssueKey.Format("OTH", running.Number)), RowFor(scan, sub).Blocked);
        Assert.Null(RowFor(scan, task).HopKind);
        Assert.Equal(PullSentence(IssueKey.Format("OTH", running.Number)), RowFor(scan, task).Blocked);
    }

    // ---- A pull crosses a project line on the starter's say (HA-2482) ----

    public enum Hop { Epic, Under, Parent }

    /// <summary>
    /// A parent running in project OTH, started by <paramref name="starter"/>, and a child in the
    /// harness's own project AER standing in To Do for <paramref name="hop"/> to carry: a sub-epic with a
    /// story under it, a story under an express-skipping column, or a task under a pulling one.
    /// </summary>
    private static async Task<(EfHatchIssue Parent, EfHatchIssue Child)> RunningAcrossTheLineAsync(
        Harness h, Hop hop, int other, Guid? starter)
    {
        // A task is pulled by a running story: a story under a running epic is analysed, not carried.
        var parent = await h.FileAsync(hop == Hop.Parent ? "story" : "epic", "running", h.InProgress, projectId: other);
        parent.StartedBy = starter;
        await h.Db.SaveChangesAsync();

        switch (hop)
        {
            case Hop.Epic:
                await h.TickWipAsync(h.InProgress, h.Review);
                var sub = await h.FileAsync("epic", "sub", h.Todo, parentId: parent.Id);
                await h.FileAsync("story", "under sub", h.Todo, parentId: sub.Id);
                return (parent, sub);
            case Hop.Under:
                await h.TickWipAsync(h.InProgress, h.Review);
                await h.TickExpressSkipsAsync(h.Todo);
                return (parent, await h.FileAsync("story", "S", h.Todo, parentId: parent.Id));
            default:
                await h.TickParentPullsAsync(h.Todo);
                return (parent, await h.FileAsync("task", "T", h.Todo, parentId: parent.Id));
        }
    }

    private static string KindOf(Hop hop) => hop switch { Hop.Epic => HopKinds.Epic, Hop.Under => HopKinds.Under, _ => HopKinds.Parent };

    /// <summary>One of the ways of having no say in AER, as a starter id - or null where nobody was recorded.</summary>
    private static async Task<Guid?> StarterAsync(Harness h, Stranger kind, int other, int third)
    {
        if (kind == Stranger.Unrecorded) return null;

        var person = kind == Stranger.Deleted ? Guid.NewGuid() : h.Actors.AddPerson("Ada").Id;
        switch (kind)
        {
            case Stranger.RoleOnlyInTheOtherProject:
                await h.MemberAsync(other, person, ProjectMemberRole.Owner);
                break;
            case Stranger.Deleted:
                await h.MemberAsync(h.ProjectId, person, ProjectMemberRole.Owner);
                break;
            case Stranger.ScopeNone:
                await h.SetScopeAsync(person, PersonScopeMode.None);
                break;
            case Stranger.ScopeSomeWithoutTheProject:
                await h.SetScopeAsync(person, PersonScopeMode.Some, third);
                break;
        }

        return person;
    }

    [Theory]
    [InlineData(Hop.Epic, Stranger.Deleted)]
    [InlineData(Hop.Epic, Stranger.ScopeNone)]
    [InlineData(Hop.Epic, Stranger.Unrecorded)]
    [InlineData(Hop.Under, Stranger.Deleted)]
    [InlineData(Hop.Under, Stranger.ScopeSomeWithoutTheProject)]
    [InlineData(Hop.Under, Stranger.Unrecorded)]
    [InlineData(Hop.Parent, Stranger.ScopeNone)]
    [InlineData(Hop.Parent, Stranger.ScopeSomeWithoutTheProject)]
    [InlineData(Hop.Parent, Stranger.Unrecorded)]
    [InlineData(Hop.Parent, Stranger.Deleted)]
    public async Task ScanAsync_AParentAcrossTheLineWhoseStarterHasNoSay_CarriesNothingAndGivesTheSentence(Hop hop, Stranger kind)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var third = await h.AddProjectAsync("THR");
        var starter = await StarterAsync(h, kind, other, third);
        var (parent, child) = await RunningAcrossTheLineAsync(h, hop, other, starter);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), child);

        Assert.False(row.Hop);
        Assert.Null(row.HopKind);
        Assert.Equal(PullSentence(IssueKey.Format("OTH", parent.Number)), row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Theory]
    [InlineData(Hop.Epic)]
    [InlineData(Hop.Under)]
    [InlineData(Hop.Parent)]
    public async Task ScanAsync_AParentAcrossTheLineWhoseStarterHasTheProjectInScope_CarriesTheChildAsInsideOneProject(Hop hop)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        var (_, child) = await RunningAcrossTheLineAsync(h, hop, other, ada.Id);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), child);

        Assert.True(row.Hop);
        Assert.Equal(KindOf(hop), row.HopKind);
        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_APullAcrossTheLine_StopsWhenTheStartersScopeIsTakenAwayAndResumesWhenItIsGivenBack()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        var (parent, child) = await RunningAcrossTheLineAsync(h, Hop.Parent, other, ada.Id);

        async Task<ScanRow> ScanAsync() =>
            RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), child);

        Assert.Equal(HopKinds.Parent, (await ScanAsync()).HopKind);

        await h.SetScopeAsync(ada.Id, PersonScopeMode.None);
        var withheld = await ScanAsync();
        Assert.Null(withheld.HopKind);
        Assert.Equal(PullSentence(IssueKey.Format("OTH", parent.Number)), withheld.Blocked);

        h.Db.PersonScopes.RemoveRange(await h.Db.PersonScopes.ToListAsync());
        await h.Db.SaveChangesAsync();
        Assert.Equal(HopKinds.Parent, (await ScanAsync()).HopKind);
    }

    [Fact]
    public async Task MayPull_IntoAProtectedColumn_NeedsTheStarterToOwnOrApproveTheChildsProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        var bea = h.Actors.AddPerson("Bea");
        var cal = h.Actors.AddPerson("Cal");
        await h.MemberAsync(h.ProjectId, bea.Id, ProjectMemberRole.Approver);
        await h.MemberAsync(h.ProjectId, cal.Id, ProjectMemberRole.Owner);
        await h.MemberAsync(other, ada.Id, ProjectMemberRole.Owner);
        var statuses = await h.Db.Statuses.AsNoTracking().ToListAsync();
        var plain = statuses.First(s => s.Id == h.InProgress);
        var protectedColumn = new EfHatchStatus { Id = 99, Name = "gated", SortOrder = 35, IsProtected = true };

        var authority = (await h.TreeAsync()).Authority;

        Assert.True(authority.MayPull(ada.Id, h.ProjectId, plain));
        Assert.False(authority.MayPull(ada.Id, h.ProjectId, protectedColumn));
        Assert.True(authority.MayPull(bea.Id, h.ProjectId, protectedColumn));
        Assert.True(authority.MayPull(cal.Id, h.ProjectId, protectedColumn));
        Assert.False(authority.MayPull(null, h.ProjectId, plain));
    }

    [Fact]
    public async Task ScanAsync_AParentAcrossTheLineThatHasNotStarted_FallsThroughToTheOrdinaryHold()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.TickParentPullsAsync(h.Todo);
        var epic = await h.FileAsync("epic", "waiting", h.Todo, projectId: other);
        var task = await h.FileAsync("task", "T", h.Todo, parentId: epic.Id);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), task);

        Assert.Null(row.HopKind);
        Assert.Equal(ParentNotStartedSentence, row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Theory]
    [InlineData(Hop.Epic, false)]
    [InlineData(Hop.Epic, true)]
    [InlineData(Hop.Under, false)]
    [InlineData(Hop.Under, true)]
    [InlineData(Hop.Parent, false)]
    [InlineData(Hop.Parent, true)]
    public async Task ScanAsync_InsideOneProject_AParentStartedByNobodyOrByAPersonWithNoRole_PullsAsBefore(Hop hop, bool roleless)
    {
        var h = await NewAsync();
        var starter = roleless ? h.Actors.AddPerson("Ada").Id : (Guid?)null;
        var (_, child) = await RunningAcrossTheLineAsync(h, hop, h.ProjectId, starter);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), child);

        Assert.Equal(KindOf(hop), row.HopKind);
        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task ToDtosAsync_PullPassedOver_NamesTheParentOfAWithheldChildAndIsNullOtherwise()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var ada = h.Actors.AddPerson("Ada");
        var (parent, held) = await RunningAcrossTheLineAsync(h, Hop.Parent, other, null);
        var inside = await h.FileAsync("task", "same project", h.Todo);
        var honouredParent = await h.FileAsync("epic", "also running", h.InProgress, projectId: other);
        honouredParent.StartedBy = ada.Id;
        var honoured = await h.FileAsync("task", "honoured", h.Todo, parentId: honouredParent.Id);
        var notStarted = await h.FileAsync("epic", "waiting", h.Todo, projectId: other);
        var early = await h.FileAsync("task", "early", h.Todo, parentId: notStarted.Id);
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();

        var rows = await h.Db.Issues.ToListAsync();
        var dtos = await IssueProjection.ToDtosAsync(h.Db, h.Actors, rows, TestClaims.With(), Now, default);

        Assert.Equal(IssueKey.Format("OTH", parent.Number), dtos[held.Id].PullPassedOver);
        Assert.Null(dtos[inside.Id].PullPassedOver);
        Assert.Null(dtos[honoured.Id].PullPassedOver);
        Assert.Null(dtos[early.Id].PullPassedOver);
        Assert.Null(dtos[parent.Id].PullPassedOver);

        var tree = await h.TreeAsync();
        Assert.Equal(IssueKey.Format("OTH", parent.Number), tree.PullPassedOver(held.Id));
        Assert.Null(tree.PullPassedOver(inside.Id));
        Assert.Null(tree.PullPassedOver(honoured.Id));
        Assert.Null(tree.PullPassedOver(early.Id));
        Assert.Null(tree.PullPassedOver(parent.Id));

        var board = new BoardController(h.Db, h.Actors, TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon());
        var cards = (await board.GetBoard(default)).Value!.Issues;
        Assert.Equal(dtos[held.Id].PullPassedOver, cards.Single(c => c.Key == dtos[held.Id].Key).PullPassedOver);
    }

    [Theory]
    [InlineData(PreApprovalLevels.PreApproved, PreApprovalLevels.PreApprovedName)]
    [InlineData(PreApprovalLevels.Express, PreApprovalLevels.ExpressName)]
    public async Task ToDtosAsync_PreApprovalPassedOverLevel_NamesTheLevelPassedOverAndIsNullOtherwise(int level, string name)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var (_, story, _) = await CrossAsync(h, level, null, other);
        var untouched = await h.FileAsync("task", "plain", h.Todo);

        var rows = await h.Db.Issues.ToListAsync();
        var dtos = await IssueProjection.ToDtosAsync(h.Db, h.Actors, rows, TestClaims.With(), Now, default);

        Assert.Equal(name, dtos[story.Id].PreApprovalPassedOverLevel);
        Assert.Null(dtos[untouched.Id].PreApprovalPassedOverLevel);

        var board = new BoardController(h.Db, h.Actors, TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon());
        var cards = (await board.GetBoard(default)).Value!.Issues;
        Assert.Equal(name, cards.Single(c => c.Key == dtos[story.Id].Key).PreApprovalPassedOverLevel);
    }

    [Theory]
    [InlineData(PriorityLevels.Expedited, PriorityLevels.ExpeditedName)]
    [InlineData(PriorityLevels.Low, PriorityLevels.LowName)]
    public async Task ToDtosAsync_PriorityPassedOverLevel_NamesTheLevelPassedOverAndIsNullOtherwise(int level, string name)
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var epic = await h.FileAsync("epic", "E", h.Todo, projectId: other);
        await h.SetLevelAsync(epic, null, null, level);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        var untouched = await h.FileAsync("task", "plain", h.Todo);

        var rows = await h.Db.Issues.ToListAsync();
        var dtos = await IssueProjection.ToDtosAsync(h.Db, h.Actors, rows, TestClaims.With(), Now, default);

        Assert.Equal(name, dtos[story.Id].PriorityPassedOverLevel);
        Assert.Null(dtos[untouched.Id].PriorityPassedOverLevel);

        var board = new BoardController(h.Db, h.Actors, TestClaims.With(), new FakeTimeProvider(Now), TestClaims.DoneHorizon());
        var cards = (await board.GetBoard(default)).Value!.Issues;
        Assert.Equal(name, cards.Single(c => c.Key == dtos[story.Id].Key).PriorityPassedOverLevel);
    }

    [Fact]
    public async Task FamilyGate_ReadForStructureOnly_AnswersLeafnessAsTheFullGateDoes_AndRefusesWhatItDidNotRead()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        var openStory = await h.FileAsync("story", "open", h.InProgress, parentId: epic.Id);
        var doneStory = await h.FileAsync("story", "done", h.Done, parentId: epic.Id);
        var openTask = await h.FileAsync("task", "open", h.Todo, parentId: openStory.Id);
        var doneTask = await h.FileAsync("task", "done", h.Done, parentId: doneStory.Id);
        var loose = await h.FileAsync("task", "loose", h.Review);
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);
        await h.FileAsync("epic", "under the ambition", h.InProgress, parentId: ambition.Id);
        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();

        var full = await FamilyGate.ForAsync(h.Db, h.Actors, statuses, default);
        var structure = await FamilyGate.ForAsync(h.Db, h.Actors, statuses, default, structureOnly: true);

        foreach (var issue in await h.Db.Issues.ToListAsync())
            Assert.Equal(full.IsLeaf(issue.Id, issue.Type, statuses), structure.IsLeaf(issue.Id, issue.Type, statuses));

        Assert.False(structure.IsLeaf(epic.Id, "epic", statuses));
        Assert.True(structure.IsLeaf(loose.Id, "task", statuses));
        Assert.Equal(full.OpenChildren(epic.Id), structure.OpenChildren(epic.Id));

        // An empty set is not an answer: the two members that needed what was not read refuse.
        Assert.Throws<InvalidOperationException>(() => structure.IsChangelogTask(openTask.Id));
        Assert.Throws<InvalidOperationException>(() => structure.PassFold(ambition.Id, null, statuses, Now, null));
        Assert.Throws<InvalidOperationException>(() => structure.IdlePass(ambition.Id, null, statuses));
        Assert.False(full.IsChangelogTask(openTask.Id));
        Assert.Null(full.PassFold(ambition.Id, 2, statuses, Now, null));
        Assert.Null(full.IdlePass(ambition.Id, 2, statuses));
        Assert.NotNull(doneTask);
    }

    [Fact]
    public async Task MatcherAsync_AnswersAsMatchAsyncDoes_ForARepoSourcedAndAnOrdinaryProject()
    {
        var h = await NewAsync();
        var sourced = await h.AddProjectAsync("SRC");
        var elsewhere = await h.AddProjectAsync("ELS");
        await h.SetRepoSourcedAsync(projectId: sourced);
        var repo = await h.AddRepositoryAsync(baseBranch: "main", projectId: sourced);
        await h.PlaybookFileAsync(repo, "main", EfHatchPlaybookFile.ParsedState, rows: [FileRow(h.Todo, h.InProgress, model: "fable")]);

        // The board's own rows: one for every project, one that names a type, one for the ordinary
        // project alone, and one that names the repo-sourced project, which its file shuts out.
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        await h.AddPlaybookAsync(h.Todo, h.InProgress, types: "story", model: "haiku");
        await h.AddPlaybookAsync(h.Todo, h.InProgress, types: "task", projectId: h.ProjectId, model: "opus");
        await h.AddPlaybookAsync(h.Todo, h.InProgress, types: "bug", projectId: sourced, model: "table-row-of-a-sourced-project");

        var matcher = await h.Dispatch.MatcherAsync(h.Todo, h.InProgress, [h.ProjectId, sourced, elsewhere, 9999], default);

        var seen = new HashSet<string?>();
        foreach (var project in new[] { h.ProjectId, sourced, elsewhere, 9999 })
        foreach (var type in new[] { "task", "story", "bug", "epic" })
        foreach (var isParent in new[] { false, true })
        {
            var one = await h.Dispatch.MatchAsync(h.Todo, h.InProgress, type, isParent, project, default);
            var many = matcher.Match(type, isParent, project);

            Assert.Equal(one?.Playbook?.Id, many.Playbook?.Id);
            Assert.Equal(one?.Playbook?.Model, many.Playbook?.Model);
            Assert.Equal(one?.Source, many.Source);
            Assert.Equal(one?.File, many.File);
            seen.Add(many.Playbook?.Model);
        }

        // Every layer was exercised, so equal answers are not equally empty ones.
        Assert.Contains("fable", seen);
        Assert.Contains("sonnet", seen);
        Assert.Contains("haiku", seen);
        Assert.Contains("opus", seen);
        Assert.DoesNotContain("table-row-of-a-sourced-project", seen);

        // A project it was not read for is refused, not judged against another's rows.
        Assert.Throws<InvalidOperationException>(() => matcher.Match("task", false, 123456));
    }

    [Fact]
    public async Task BoardHealthTrail_IssuesFrom_IsTheRowsADirectReadReturns_ForAnUnscopedAndAScopedCaller()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var epic = await h.FileAsync("epic", "E", h.InProgress, rank: 1000);
        var withUrl = await h.FileAsync("task", "has a url", h.Review, rank: 3000, parentId: epic.Id);
        withUrl.PullRequestUrl = "https://example.com/o/r/pull/1";
        var blank = await h.FileAsync("task", "blank url", h.Review, rank: 2000, parentId: epic.Id);
        blank.PullRequestUrl = "  ";
        var elsewhere = await h.FileAsync("story", "in the other project", h.Todo, rank: 500, projectId: other, parentId: epic.Id);
        elsewhere.NoCode = "nothing to ship";
        await h.ExpressAsync(withUrl);

        var tree = await PriorityTree.ForAsync(h.Db, h.Actors, default, ignoreFilters: true);

        foreach (var db in new[] { h.Db, ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId)) })
        {
            var direct = (await BoardHealthTrail.IssuesAsync(db, default)).OrderBy(i => i.Row.Id).ToList();
            var fromTree = BoardHealthTrail.IssuesFrom(tree, db).OrderBy(i => i.Row.Id).ToList();

            Assert.Equal(direct, fromTree);
        }

        // The scoped caller's rows really are fewer, and the one with a blank url has none.
        var scoped = BoardHealthTrail.IssuesFrom(tree, ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId)));
        Assert.DoesNotContain(scoped, i => i.Row.Id == elsewhere.Id);
        Assert.True(scoped.Single(i => i.Row.Id == withUrl.Id).HasPullRequest);
        Assert.False(scoped.Single(i => i.Row.Id == blank.Id).HasPullRequest);
        Assert.Equal(PreApprovalLevels.Express, scoped.Single(i => i.Row.Id == withUrl.Id).OwnPreApproval);

        // The house's rows, for the normals, are every project's.
        Assert.Equal(4, BoardHealthTrail.RowsFrom(tree).Count);
    }

    [Fact]
    public async Task ScanAsync_AChildInAnotherProjectThatIsNotDone_HoldsTheEpicOutOfCloseWhoeverAsks()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        var epic = await h.FileAsync("epic", "E", h.Review);
        await h.PreApprovedAsync(epic);
        await h.FileAsync("story", "open, elsewhere", h.InProgress, projectId: other, parentId: epic.Id);
        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();

        var everyone = await FamilyGate.ForAsync(h.Db, new StubActorDirectory(), statuses, default);
        var scoped = await FamilyGate.ForAsync(ScopeSeed.Request(h.Options, ScopeSeed.Only(h.ProjectId)), new StubActorDirectory(), statuses, default);

        Assert.NotNull(everyone.EpicFold(epic.Id, statuses));
        Assert.Equal(everyone.EpicFold(epic.Id, statuses), scoped.EpicFold(epic.Id, statuses));
        Assert.Single(scoped.EpicOpenChildren(epic.Id, statuses));

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        Assert.NotEqual(HopKinds.Close, RowFor(scan, epic).HopKind);
    }

    [Fact]
    public async Task ScanAsync_AStoryFiledUnderAnEpicInAnotherProject_IsMatchedAndPausedByItsOwnProject()
    {
        var h = await NewAsync();
        var other = await h.AddProjectAsync("OTH");
        await h.AddPlaybookAsync(h.Todo, h.InProgress, projectId: h.ProjectId, model: "sonnet");
        var epic = await h.FileAsync("epic", "E", h.InProgress, projectId: other);
        var story = await h.FileAsync("story", "S", h.InProgress, parentId: epic.Id);
        await h.AddPlaybookAsync(h.InProgress, h.Review, projectId: h.ProjectId);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var row = RowFor(scan, story);
        Assert.Null(row.Blocked);
        Assert.Equal(h.Review, row.To!.Id);
    }

    // ---- An ambition's pass ----

    private static async Task<(Harness H, EfHatchIssue Ambition)> PassAsync(int? limit, int openEpics, int closedEpics = 0, int deferredEpics = 0)
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition");
        var ambition = await h.FileAsync("ambition", "A", h.InProgress, wipLimit: limit);
        for (var i = 0; i < openEpics; i++) await h.FileAsync("epic", $"open {i}", h.Todo, parentId: ambition.Id);
        for (var i = 0; i < closedEpics; i++) await h.FileAsync("epic", $"closed {i}", h.Done, parentId: ambition.Id);
        if (deferredEpics > 0)
        {
            var shelved = new EfHatchStatus { Name = "shelved", SortOrder = 50, IsDeferred = true };
            h.Db.Statuses.Add(shelved);
            await h.Db.SaveChangesAsync();
            for (var i = 0; i < deferredEpics; i++) await h.FileAsync("epic", $"shelved {i}", shelved.Id, parentId: ambition.Id);
        }

        return (h, ambition);
    }

    [Theory]
    [InlineData(2, 1, 0, 0)]
    [InlineData(null, 0, 0, 0)]
    [InlineData(2, 1, 0, 1)]
    [InlineData(1, 0, 3, 0)]
    public async Task ScanAsync_AnAmbitionWithRoom_IsDispatchedToItsPassRow(int? limit, int openEpics, int closedEpics, int deferredEpics)
    {
        var (h, ambition) = await PassAsync(limit, openEpics, closedEpics, deferredEpics);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var row = RowFor(scan, ambition);
        Assert.Null(row.Blocked);
        Assert.Equal(h.InProgress, row.To!.Id);
        Assert.Equal(row.From.Id, row.To!.Id);
        Assert.False(row.Hop);
        Assert.Null(row.HopKind);
        Assert.Equal(WorkKinds.Advance, row.Kind);
    }

    [Theory]
    [InlineData(null, 1, 0, "1 of its epics is open, and it runs 1 at once - the next pass runs when one closes")]
    [InlineData(2, 2, 0, "2 of its epics are open, and it runs 2 at once - the next pass runs when one closes")]
    [InlineData(2, 2, 1, "2 of its epics are open, and it runs 2 at once - the next pass runs when one closes")]
    public async Task ScanAsync_AnAmbitionAtItsLimit_IsFoldedWithTheCountAndTheLimit(int? limit, int openEpics, int deferredEpics, string sentence)
    {
        var (h, ambition) = await PassAsync(limit, openEpics, deferredEpics: deferredEpics);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var row = RowFor(scan, ambition);
        Assert.Equal(sentence, row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
        Assert.Equal(openEpics, row.WaitsOn?.Count ?? 0);
        Assert.Equal(row.From.Id, row.To!.Id);
        Assert.False(row.Hop);
        Assert.Equal(WorkKinds.Advance, row.Kind);
    }

    // ---- An ambition's draft is matched to the row that shapes it ----

    [Theory]
    [InlineData("ambition")]
    [InlineData("")]
    public void MatchShaping_MatchesAnAmbitionOnItsOwnEdge(string types)
    {
        var rows = new List<EfHatchPlaybook> { ShapesAmbitionRow(1, types, shapesAmbition: true, fromSort: 30, toSort: 40) };

        Assert.Equal(1, Dispatch.MatchShaping(rows, 30, 40, "ambition", isParent: false, projectId: 1)!.Id);
    }

    [Theory]
    [InlineData("epic")]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public void MatchShaping_NeverMatchesAnotherType_EvenWithItsTypesLeftEmpty(string type)
    {
        var rows = new List<EfHatchPlaybook> { ShapesAmbitionRow(1, "", shapesAmbition: true, fromSort: 30, toSort: 40) };

        Assert.Null(Dispatch.MatchShaping(rows, 30, 40, type, isParent: false, projectId: 1));
    }

    [Fact]
    public void MatchShaping_ReturnsNothing_OnAnotherEdgeOrForAnUnflaggedRow()
    {
        var flagged = ShapesAmbitionRow(1, "ambition", shapesAmbition: true, fromSort: 30, toSort: 40);
        var plain = ShapesAmbitionRow(2, "ambition", shapesAmbition: false, fromSort: 30, toSort: 40);

        Assert.Null(Dispatch.MatchShaping([flagged], 20, 40, "ambition", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchShaping([flagged], 30, 50, "ambition", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchShaping([plain], 30, 40, "ambition", isParent: false, projectId: 1));
    }

    [Fact]
    public void MatchShaping_PrefersTheProjectsRowToTheBoards()
    {
        var board = ShapesAmbitionRow(1, "ambition", shapesAmbition: true, fromSort: 30, toSort: 40);
        var project = ShapesAmbitionRow(2, "ambition", shapesAmbition: true, fromSort: 30, toSort: 40, projectId: 1);
        var other = ShapesAmbitionRow(3, "ambition", shapesAmbition: true, fromSort: 30, toSort: 40, projectId: 2);

        Assert.Equal(2, Dispatch.MatchShaping([board, project, other], 30, 40, "ambition", isParent: false, projectId: 1)!.Id);
        Assert.Equal(1, Dispatch.MatchShaping([board, other], 30, 40, "ambition", isParent: false, projectId: 1)!.Id);
    }

    [Fact]
    public void Match_SkipsTheShapingRowOnTheSameEdge()
    {
        var rows = new List<EfHatchPlaybook>
        {
            ShapesAmbitionRow(1, "ambition", shapesAmbition: true, fromSort: 30, toSort: 40),
            ShapesAmbitionRow(2, "epic", shapesAmbition: false, fromSort: 30, toSort: 40),
        };

        Assert.Equal(2, Dispatch.Match(rows, 30, 40, "epic", isParent: false, projectId: 1)!.Id);
        Assert.Null(Dispatch.Match(rows, 30, 40, "ambition", isParent: false, projectId: 1));
    }

    private const string Waits = "waits for a person to start it - move it into \"in progress\"";

    /// <summary>
    /// A board whose shaping row runs from inbox to todo, an ordinary row for epics on the same
    /// edge, and the pass row. The implementation column is in progress.
    /// </summary>
    private static async Task<Harness> ShapingAsync(bool flaggedRow = true)
    {
        var (h, _) = await PassAsync(null, 0);
        if (flaggedRow) await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "ambition", model: "opus", shapes: true);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "epic", model: "haiku");
        return h;
    }

    [Fact]
    public async Task ScanAsync_ADraftInTheFromColumn_IsAimedAtTheShapingRowAndIsClear()
    {
        var h = await ShapingAsync();
        var draft = await h.FileAsync("ambition", "D", h.Inbox);

        var row = await PassRowForAsync(h, draft);

        Assert.Null(row.Blocked);
        Assert.Equal("opus", row.Model);
        Assert.Equal(h.Inbox, row.From.Id);
        Assert.Equal(h.Todo, row.To!.Id);
        Assert.False(row.Hop);
        Assert.Equal(WorkKinds.Advance, row.Kind);
    }

    [Fact]
    public async Task ScanAsync_ADraftInTheToColumn_NamesNoPlaybookAndWaitsForAPerson()
    {
        var h = await ShapingAsync();
        var draft = await h.FileAsync("ambition", "D", h.Todo);

        var row = await PassRowForAsync(h, draft);

        Assert.Equal(Waits, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();
        Assert.False(Dispatch.PassStands(draft, statuses.Single(s => s.Id == h.Todo), Columns.Implementation(statuses)));
    }

    [Fact]
    public async Task ScanAsync_AnAmbitionInTheImplementationColumn_IsThePassesAsToday()
    {
        var h = await ShapingAsync();
        var ambition = await h.FileAsync("ambition", "A", h.InProgress);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.Equal("sonnet", row.Model);
        Assert.Equal(h.InProgress, row.To!.Id);
        Assert.Equal(row.From.Id, row.To!.Id);
    }

    [Fact]
    public async Task ScanAsync_AnEpicOnTheSameEdge_GetsItsOwnRowAndNeverTheFlaggedOne()
    {
        var h = await ShapingAsync();
        var epic = await h.FileAsync("epic", "E", h.Inbox);

        var row = await PassRowForAsync(h, epic);

        Assert.Null(row.Blocked);
        Assert.Equal("haiku", row.Model);
    }

    [Fact]
    public async Task ScanAsync_ADraftOnABoardWithNoFlaggedRow_WaitsForAPersonNotForAPlaybook()
    {
        var h = await ShapingAsync(flaggedRow: false);
        var draft = await h.FileAsync("ambition", "D", h.Inbox);

        var row = await PassRowForAsync(h, draft);

        Assert.Equal(Waits, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_EveryOtherTypeWithNoRow_KeepsTheNoPlaybookSentence()
    {
        var h = await ShapingAsync();
        var story = await h.FileAsync("story", "S", h.Inbox);

        var row = await PassRowForAsync(h, story);

        Assert.StartsWith("no playbook covers", row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnOpenQuestionOnADraft_FoldsItAsItFoldsAnyIssue()
    {
        var h = await ShapingAsync();
        var draft = await h.FileAsync("ambition", "D", h.Inbox);
        await QuestionAsync(h, draft, QuestionLevels.HoldName);

        var row = await PassRowForAsync(h, draft);

        Assert.Equal("1 unanswered question - it is waiting on a person, not on an agent", row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_ADraftPutBackInTheFromColumn_IsAimedAtTheShapingRowAgain()
    {
        var h = await ShapingAsync();
        var draft = await h.FileAsync("ambition", "D", h.Todo);
        Assert.Equal(Waits, (await PassRowForAsync(h, draft)).Blocked);

        draft.StatusId = h.Inbox;
        await h.Db.SaveChangesAsync();

        var row = await PassRowForAsync(h, draft);
        Assert.Null(row.Blocked);
        Assert.Equal("opus", row.Model);
    }

    [Fact]
    public async Task ScanAsync_ADraftInTheColumnBeforeImplementation_IsNotCoveredByAnUnflaggedRowWithNoTypes()
    {
        var h = await ShapingAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "haiku");
        var draft = await h.FileAsync("ambition", "D", h.Todo);

        var row = await PassRowForAsync(h, draft);

        Assert.Equal(Waits, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.False(row.Hop);
    }

    [Fact]
    public async Task ScanAsync_ADraftOnAnEdgeWithOnlyAnUnflaggedRowWithNoTypes_WaitsInsteadOfBeingAimedAtIt()
    {
        var h = await ShapingAsync(flaggedRow: false);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, model: "haiku");
        var draft = await h.FileAsync("ambition", "D", h.Inbox);

        var row = await PassRowForAsync(h, draft);

        Assert.Equal(Waits, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("task")]
    [InlineData("bug")]
    public async Task ScanAsync_AnOrdinaryTypeOnTheSameMove_IsStillCoveredByTheRowWithNoTypes(string type)
    {
        var h = await ShapingAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "haiku");
        var issue = await h.FileAsync(type, "I", h.Todo);

        var row = await PassRowForAsync(h, issue);

        Assert.Null(row.Blocked);
        Assert.Equal("haiku", row.Model);
        Assert.Equal(h.InProgress, row.To!.Id);
    }

    [Fact]
    public async Task ScanAsync_APreApprovedDraftThatHopsIntoTheColumnBeforeImplementation_ThenWaitsForAPerson()
    {
        var h = await ShapingAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "haiku");
        await h.TickExpressSkipsAsync(h.Inbox);
        var draft = await h.FileAsync("ambition", "D", h.Inbox);
        await h.PreApprovedAsync(draft);

        var carried = await PassRowForAsync(h, draft);
        Assert.Null(carried.Blocked);
        Assert.True(carried.Hop);
        Assert.Equal(h.Todo, carried.To!.Id);

        draft.StatusId = h.Todo;
        await h.Db.SaveChangesAsync();

        var waiting = await PassRowForAsync(h, draft);
        Assert.Equal(Waits, waiting.Blocked);
        Assert.Equal(BlockedKinds.Person, waiting.BlockedKind);
        Assert.False(waiting.Hop);
    }

    [Fact]
    public async Task DraftRow_KeepsTheMatchForEveryTypeButADraft()
    {
        var h = await ShapingAsync();
        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();
        var todo = statuses.Single(s => s.Id == h.Todo);
        var generic = ShapesAmbitionRow(7, "", shapesAmbition: false, fromSort: h.Todo, toSort: h.InProgress);
        var shaping = ShapesAmbitionRow(8, "ambition", shapesAmbition: true, fromSort: h.Todo, toSort: h.InProgress);

        foreach (var type in new[] { "epic", "story", "task", "bug" })
        {
            var issue = await h.FileAsync(type, "I", h.Todo);
            Assert.Same(generic, Dispatch.DraftRow(generic, [generic], issue, todo, h.InProgress, statuses, isParent: false));
        }

        var draft = await h.FileAsync("ambition", "D", h.Todo);
        Assert.Null(Dispatch.DraftRow(generic, [generic], draft, todo, h.InProgress, statuses, isParent: false));
        Assert.Same(shaping, Dispatch.DraftRow(generic, [generic, shaping], draft, todo, h.InProgress, statuses, isParent: false));
    }

    // ---- A marked issue is designed before it is broken down ----

    private const string NoDesignRow = "AER-{0} is marked for design, and no row designs here - add one on the Playbooks page, or untick Design";

    /// <summary>
    /// A board whose design row and ordinary row share the todo to in-progress edge, so the
    /// design column is todo. The implementation column is in progress.
    /// </summary>
    private static async Task<Harness> DesigningAsync(bool designRow = true)
    {
        var (h, _) = await PassAsync(null, 0);
        if (designRow) await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "opus", designs: true);
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "haiku");
        return h;
    }

    [Fact]
    public async Task ScanAsync_AMarkedIssueInTheDesignColumn_IsAimedAtTheDesigningRow_AnUnmarkedOneAtTheOrdinaryRow_AndADesignedOneAtTheOrdinaryRowAgain()
    {
        var h = await DesigningAsync();
        var marked = await h.FileAsync("story", "marked", h.Todo);
        var plain = await h.FileAsync("story", "plain", h.Todo);
        var designed = await h.FileAsync("story", "designed", h.Todo);
        await h.MarkForDesignAsync(marked);
        await h.MarkForDesignAsync(designed, designed: true);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, marked).Blocked);
        Assert.Equal("opus", RowFor(scan, marked).Model);
        Assert.Equal(DesignStages.Designing, RowFor(scan, marked).Design);
        Assert.False(RowFor(scan, marked).Hop);
        Assert.Equal("haiku", RowFor(scan, plain).Model);
        Assert.Null(RowFor(scan, plain).Design);
        Assert.Equal("haiku", RowFor(scan, designed).Model);
        Assert.Equal(DesignStages.Designed, RowFor(scan, designed).Design);
    }

    [Fact]
    public async Task ScanAsync_AMarkedIssueInADraftColumn_KeepsTheOrdinaryRowAndDoesNotFold()
    {
        var h = await DesigningAsync();
        await h.AddPlaybookAsync(h.Inbox, h.Todo, model: "sonnet");
        var story = await h.FileAsync("story", "early", h.Inbox);
        await h.MarkForDesignAsync(story);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), story);

        Assert.Null(row.Blocked);
        Assert.Equal("sonnet", row.Model);
        Assert.Null(row.Design);
    }

    [Fact]
    public async Task ScanAsync_AMarkedSubEpicWithChildrenInTheDesignColumn_IsCarriedByNoHop()
    {
        var h = await DesigningAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        var ambition = await h.FileAsync("ambition", "running above it", h.InProgress);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: ambition.Id);
        await h.FileAsync("story", "under E", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
        Assert.Equal(HopKinds.Epic, RowFor(scan, epic).HopKind);

        await h.MarkForDesignAsync(epic);
        scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        var row = RowFor(scan, epic);
        Assert.False(row.Hop);
        Assert.Null(row.HopKind);
        Assert.Null(row.Blocked);
        Assert.Equal("opus", row.Model);
    }

    [Fact]
    public async Task ScanAsync_AMarkedIssueOnABoardWithNoDesigningRow_FoldsWithTheSentence_ButAnUnmarkedOneDoesNot()
    {
        var h = await DesigningAsync(designRow: false);
        var marked = await h.FileAsync("story", "marked", h.Todo);
        var plain = await h.FileAsync("story", "plain", h.Todo);
        await h.MarkForDesignAsync(marked);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal(string.Format(NoDesignRow, marked.Number), RowFor(scan, marked).Blocked);
        Assert.Equal(BlockedKinds.Other, RowFor(scan, marked).BlockedKind);
        Assert.Null(RowFor(scan, marked).Design);
        Assert.Null(RowFor(scan, plain).Blocked);

        await h.MarkForDesignAsync(marked, designed: true);
        scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, marked).Blocked);
        Assert.Equal(DesignStages.Designed, RowFor(scan, marked).Design);
    }

    [Fact]
    public async Task ScanAsync_AMarkedAmbitionInTheDesignColumn_IsDesignedFirstAndShapedAfter()
    {
        var (h, _) = await PassAsync(null, 0);
        await h.AddPlaybookAsync(h.Todo, h.InProgress, types: "ambition", model: "sonnet", shapes: true);
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "opus", designs: true);
        var draft = await h.FileAsync("ambition", "D", h.Todo);
        await h.MarkForDesignAsync(draft);

        var designing = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), draft);
        Assert.Equal("opus", designing.Model);
        Assert.Equal(DesignStages.Designing, designing.Design);

        await h.MarkForDesignAsync(draft, designed: true);
        var shaping = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), draft);
        Assert.Equal("sonnet", shaping.Model);
        Assert.Equal(DesignStages.Designed, shaping.Design);
    }

    [Fact]
    public async Task DesignRow_KeepsTheMatchForAnythingButAMarkedUndesignedIssueInTheDesignColumn()
    {
        var h = await DesigningAsync();
        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();
        var todo = statuses.Single(s => s.Id == h.Todo);
        var inbox = statuses.Single(s => s.Id == h.Inbox);
        var generic = ShapesAmbitionRow(7, "", shapesAmbition: false, fromSort: h.Todo, toSort: h.InProgress);
        var designing = DesignsRow(8, "", designs: true, fromSort: h.Todo, toSort: h.InProgress);
        var rows = new List<EfHatchPlaybook> { generic, designing };
        var column = Dispatch.DesigningColumn(rows, statuses, 1);
        Assert.Equal(h.Todo, column!.Id);

        var plain = await h.FileAsync("story", "P", h.Todo);
        var marked = await h.FileAsync("story", "M", h.Todo);
        var designed = await h.FileAsync("story", "Done", h.Todo);
        await h.MarkForDesignAsync(marked);
        await h.MarkForDesignAsync(designed, designed: true);

        Assert.Same(generic, Dispatch.DesignRow(generic, rows, plain, todo, h.InProgress, statuses, false, column));
        Assert.Same(generic, Dispatch.DesignRow(generic, rows, designed, todo, h.InProgress, statuses, false, column));
        Assert.Same(generic, Dispatch.DesignRow(generic, rows, marked, inbox, h.InProgress, statuses, false, column));
        Assert.Same(generic, Dispatch.DesignRow(generic, rows, marked, todo, h.InProgress, statuses, false, null));
        Assert.Same(designing, Dispatch.DesignRow(generic, rows, marked, todo, h.InProgress, statuses, false, column));
    }

    [Fact]
    public async Task DesigningColumn_IsNullWhereNoRowDesigns()
    {
        var h = await DesigningAsync(designRow: false);
        var statuses = await h.Db.Statuses.OrderBy(s => s.SortOrder).ToListAsync();

        Assert.Null(await h.Dispatch.DesigningColumnAsync(await h.Db.Projects.SingleAsync(), statuses, default));

        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "opus", designs: true);

        Assert.Equal(h.Todo, (await h.Dispatch.DesigningColumnAsync(await h.Db.Projects.SingleAsync(), statuses, default))!.Id);
    }

    // ---- An ambition's pass runs once on the same room ----

    private const string Settled = "a pass ran on it 2 hours ago and nothing has opened room since - the next runs when an epic under it closes or a person changes it";
    private const string Complete = "every capability holds, so a pass has nothing left to do - a person closes it";
    private const string BudgetSpentFold = "its budget is spent - a person raises it or clears it before the next pass";

    /// <summary>A capability on the ambition, written straight to the table, with an optional newest verdict.</summary>
    private static async Task<EfHatchCapability> CapabilityAsync(Harness h, EfHatchIssue ambition, int position, string? verdict = null)
    {
        var capability = new EfHatchCapability
        {
            IssueId = ambition.Id,
            Position = position,
            Statement = $"capability {position}",
            HowToTell = "look",
            CreatedBy = "operator",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        h.Db.Capabilities.Add(capability);
        await h.Db.SaveChangesAsync();

        if (verdict is not null) await VerdictAsync(h, capability, verdict);

        return capability;
    }

    private static async Task VerdictAsync(Harness h, EfHatchCapability capability, string verdict, DateTimeOffset? at = null)
    {
        h.Db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
        {
            CapabilityId = capability.Id,
            Verdict = verdict,
            LookedAt = "the page",
            Sha = "abc1234",
            Author = "hatch-agent",
            CreatedAt = at ?? Now,
        });

        await h.Db.SaveChangesAsync();
    }

    /// <summary>
    /// A pass's work log row, written straight to the table: the ambition's playbook from the implementation column to itself.
    /// Where it <paramref name="didSomething"/> it also asked a question on the ambition, since answered, so it does not read as idle.
    /// </summary>
    private static async Task PassRowAsync(
        Harness h, EfHatchIssue ambition, string? outcome = ClaimOutcomes.Worked, TimeSpan? ago = null,
        string type = "ambition", int? from = null, int? to = null, long? questionId = null, long? changeEventId = null,
        bool didSomething = true)
    {
        var ended = Now - (ago ?? TimeSpan.FromHours(2));
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = Guid.NewGuid().ToString("N"), StartedAt = ended.AddMinutes(-10), EndedAt = ended, DurationMs = 600_000, CreatedAt = ended,
            IssueType = type, PlaybookFromStatusId = from ?? h.InProgress, PlaybookToStatusId = to ?? h.InProgress, Outcome = outcome,
            QuestionId = questionId, ChangeEventId = changeEventId,
        });
        await h.Db.SaveChangesAsync();

        if (didSomething && questionId is null && changeEventId is null)
            await QuestionAsync(h, ambition, QuestionLevels.HoldName, answered: true, ago: Now - ended.AddMinutes(-5));
    }

    private static async Task<long> EventAsync(Harness h, EfHatchIssue issue, string kind, string? payload = null, TimeSpan? ago = null)
    {
        var written = new EfHatchIssueEvent { IssueId = issue.Id, Actor = "operator", Kind = kind, Payload = payload, At = Now - (ago ?? TimeSpan.FromHours(1)) };
        h.Db.IssueEvents.Add(written);
        await h.Db.SaveChangesAsync();
        return written.Id;
    }

    private static string MovedTo(int toId) => $$"""{"to":"x","from":"y","toId":{{toId}},"fromId":1}""";

    private static async Task<ScanRow> PassRowForAsync(Harness h, EfHatchIssue ambition) =>
        RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), ambition);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ScanAsync_AnAmbitionWithRoomAndAPassThatRan_IsFoldedUntilRoomOpens(int openEpics)
    {
        var (h, ambition) = await PassAsync(2, openEpics);
        await PassRowAsync(h, ambition);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(Settled, row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
        Assert.Equal(openEpics, row.WaitsOn?.Count ?? 0);
    }

    [Theory]
    [InlineData("child-done")]
    [InlineData("child-deferred")]
    [InlineData("limit")]
    [InlineData("moved")]
    [InlineData(EfHatchIssueEvent.BudgetChanged)]
    [InlineData(EfHatchIssueEvent.CapabilityAdded)]
    [InlineData(EfHatchIssueEvent.CapabilityEdited)]
    [InlineData(EfHatchIssueEvent.CapabilityRemoved)]
    public async Task ScanAsync_AnythingThatOpensRoomAfterThePass_ClearsTheFold(string what)
    {
        var (h, ambition) = await PassAsync(2, 1);
        var epic = await h.Db.Issues.SingleAsync(i => i.ParentId == ambition.Id);
        var shelved = new EfHatchStatus { Name = "parked", SortOrder = 60, IsDeferred = true };
        h.Db.Statuses.Add(shelved);
        await h.Db.SaveChangesAsync();
        await PassRowAsync(h, ambition);

        switch (what)
        {
            case "child-done": await EventAsync(h, epic, EfHatchIssueEvent.StatusChanged, MovedTo(h.Done)); break;
            case "child-deferred": await EventAsync(h, epic, EfHatchIssueEvent.StatusChanged, MovedTo(shelved.Id)); break;
            case "limit": await EventAsync(h, ambition, EfHatchIssueEvent.WipLimitChanged); break;
            case "moved": await EventAsync(h, ambition, EfHatchIssueEvent.StatusChanged, MovedTo(h.Review)); break;
            default: await EventAsync(h, ambition, what); break;
        }

        Assert.Null((await PassRowForAsync(h, ambition)).Blocked);
    }

    [Theory]
    [InlineData(EfHatchIssueEvent.CapabilityJudged)]
    [InlineData(EfHatchIssueEvent.ChangeOutcomeRecorded)]
    [InlineData(EfHatchIssueEvent.ChangeDecided)]
    [InlineData(EfHatchIssueEvent.Commented)]
    [InlineData(EfHatchIssueEvent.Created)]
    public async Task ScanAsync_APassesOwnWrites_DoNotClearTheFold(string kind)
    {
        var (h, ambition) = await PassAsync(2, 1);
        var epic = await h.Db.Issues.SingleAsync(i => i.ParentId == ambition.Id);
        await PassRowAsync(h, ambition);
        await EventAsync(h, ambition, kind);
        await EventAsync(h, epic, kind);

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AChildMovedToAColumnThatIsNotClosedOrDeferred_DoesNotClearTheFold()
    {
        var (h, ambition) = await PassAsync(2, 1);
        var epic = await h.Db.Issues.SingleAsync(i => i.ParentId == ambition.Id);
        await PassRowAsync(h, ambition);
        await EventAsync(h, epic, EfHatchIssueEvent.StatusChanged, MovedTo(h.Review));
        await EventAsync(h, epic, EfHatchIssueEvent.StatusChanged, """{"to":"Done","from":"To Do"}""");

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnEventOlderThanThePass_DoesNotClearTheFold()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition);
        await EventAsync(h, ambition, EfHatchIssueEvent.WipLimitChanged, ago: TimeSpan.FromHours(3));
        await EventAsync(h, ambition, EfHatchIssueEvent.StatusChanged, MovedTo(h.InProgress), ago: TimeSpan.FromHours(5));

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnotherAmbitionsEvents_DoNotClearThisOnesFold()
    {
        var (h, ambition) = await PassAsync(2, 1);
        var other = await h.FileAsync("ambition", "B", h.InProgress);
        await PassRowAsync(h, ambition);
        await EventAsync(h, other, EfHatchIssueEvent.WipLimitChanged);

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Theory]
    [InlineData(ClaimOutcomes.Dropped)]
    [InlineData(null)]
    public async Task ScanAsync_APassThatDidNotWork_DoesNotFoldTheAmbition(string? outcome)
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition, outcome);

        Assert.Null((await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnAmbitionThatNeverHadAPass_IsClear()
    {
        var (h, ambition) = await PassAsync(2, 0);

        Assert.Null((await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ARowForAnotherTypeOrAnotherMove_IsNotAPass()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition, type: "epic");
        await PassRowAsync(h, ambition, from: h.Todo, to: h.InProgress);

        Assert.Null((await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_APassFoldsOnTheNewestWorkedRow_NotAnOlderOne()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition, ago: TimeSpan.FromHours(5));
        await PassRowAsync(h, ambition);
        await PassRowAsync(h, ambition, ClaimOutcomes.Dropped, ago: TimeSpan.FromMinutes(5));
        await EventAsync(h, ambition, EfHatchIssueEvent.WipLimitChanged, ago: TimeSpan.FromHours(3));

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    // ---- A settled pass folds on why a finished ambition waits (HA-3166) ----

    [Fact]
    public async Task ScanAsync_EveryCapabilityHoldsAsItsNewestVerdict_FoldsAsComplete()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition);
        var capability = await CapabilityAsync(h, ambition, 1);
        await VerdictAsync(h, capability, EfHatchCapabilityVerdict.DoesNotHold, at: Now.AddHours(-3));
        await VerdictAsync(h, capability, EfHatchCapabilityVerdict.Holds);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(Complete, row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
        Assert.Equal(1, row.WaitsOn?.Count ?? 0);
    }

    [Fact]
    public async Task ScanAsync_ABudgetSpentAndEveryCapabilityHolds_FoldsOnTheBudgetFirst()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition);
        await CapabilityAsync(h, ambition, 1, EfHatchCapabilityVerdict.Holds);
        await SpendBudgetAsync(h, ambition);

        Assert.Equal(BudgetSpentFold, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ABudgetSpentWithNoCapabilities_FoldsOnTheBudget()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition);
        await SpendBudgetAsync(h, ambition);

        Assert.Equal(BudgetSpentFold, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_ACapabilityThatDoesNotHoldWithBudgetLeft_KeepsTodaysSentence()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition);
        await CapabilityAsync(h, ambition, 1, EfHatchCapabilityVerdict.DoesNotHold);

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AFullRoomWithEveryCapabilityHolding_KeepsTheRoomSentence()
    {
        var (h, ambition) = await PassAsync(1, 1);
        await PassRowAsync(h, ambition);
        await CapabilityAsync(h, ambition, 1, EfHatchCapabilityVerdict.Holds);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal("1 of its epics is open, and it runs 1 at once - the next pass runs when one closes", row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_EveryCapabilityHoldsWithNoSettledPass_IsNotFolded()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await CapabilityAsync(h, ambition, 1, EfHatchCapabilityVerdict.Holds);

        Assert.Null((await PassRowForAsync(h, ambition)).Blocked);
    }

    [Theory]
    [InlineData(0, "less than a minute ago")]
    [InlineData(61, "1 minute ago")]
    [InlineData(59 * 60, "59 minutes ago")]
    [InlineData(60 * 60, "1 hour ago")]
    [InlineData(23 * 3600, "23 hours ago")]
    [InlineData(24 * 3600, "1 day ago")]
    [InlineData(3 * 24 * 3600, "3 days ago")]
    public void Ago_SaysHowLongAgoInTheLargestWholeUnit(int seconds, string expected) =>
        Assert.Equal(expected, Dispatch.Ago(TimeSpan.FromSeconds(seconds)));

    // ---- A pass that did nothing is a person's (HA-3167) ----

    private const string Idle = "its last pass, 2 hours ago, could neither carve an epic nor find every capability holding";
    private const string IdleNoRow = Idle + " - no row shapes ambitions here, so a person reshapes it";

    /// <summary>The pass of <see cref="PassRowAsync"/>'s default runs from here to ten minutes later.</summary>
    private static readonly DateTimeOffset PassStarted = Now.AddHours(-2).AddMinutes(-10);

    private static async Task CreatedAtAsync(Harness h, EfHatchIssue issue, DateTimeOffset at)
    {
        issue.CreatedAt = at;
        await h.Db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ScanAsync_APassThatDidNothing_IsAHopBackToTheShapingColumn(int openEpics)
    {
        var (h, ambition) = await PassAsync(2, openEpics);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "ambition", shapes: true);
        await PassRowAsync(h, ambition, didSomething: false);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.True(row.Hop);
        Assert.Equal(HopKinds.SendBack, row.HopKind);
        Assert.Equal(h.Inbox, row.To!.Id);
        Assert.Null(row.WaitsOn);
    }

    [Fact]
    public async Task ScanAsync_APassThatDidNothingWithAProtectedShapingColumn_StaysHeldForAPerson()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "ambition", shapes: true);
        await PassRowAsync(h, ambition, didSomething: false);
        var inbox = await h.Db.Statuses.SingleAsync(s => s.Id == h.Inbox);
        inbox.IsProtected = true;
        await h.Db.SaveChangesAsync();

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal($"{Idle} - move it back to \"{inbox.Name}\" to be shaped again", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.False(row.Hop);
        Assert.Null(row.HopKind);
    }

    [Fact]
    public async Task ScanAsync_APassThatDidNothingWithAShapingColumnAtTheImplementationColumn_StaysHeldForAPerson()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await h.AddPlaybookAsync(h.Review, h.Done, types: "ambition", shapes: true);
        await PassRowAsync(h, ambition, didSomething: false);

        var row = await PassRowForAsync(h, ambition);

        Assert.False(row.Hop);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.Contains("to be shaped again", row.Blocked);
        Assert.DoesNotContain("the board sends it back", row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_APassThatDidNothingInAFullRoom_IsNotAHop()
    {
        var (h, ambition) = await PassAsync(1, 1);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "ambition", shapes: true);
        await PassRowAsync(h, ambition, didSomething: false);

        var row = await PassRowForAsync(h, ambition);

        Assert.False(row.Hop);
        Assert.Equal("1 of its epics is open, and it runs 1 at once - the next pass runs when one closes", row.Blocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ScanAsync_AFinishedAmbitionWhosePassDidNothing_IsNotSentBack(bool spent)
    {
        var (h, ambition) = await PassAsync(2, 1);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "ambition", shapes: true);
        await PassRowAsync(h, ambition, didSomething: false);
        if (spent) await SpendBudgetAsync(h, ambition);
        else await CapabilityAsync(h, ambition, 1, EfHatchCapabilityVerdict.Holds);

        var row = await PassRowForAsync(h, ambition);

        Assert.False(row.Hop);
        Assert.Equal(spent ? BudgetSpentFold : Complete, row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnAmbitionSentBack_IsNotSentBackAgainUntilAPassHasRunAgain()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await h.AddPlaybookAsync(h.Inbox, h.Todo, types: "ambition", shapes: true);
        await PassRowAsync(h, ambition, didSomething: false);

        Assert.Equal(HopKinds.SendBack, (await PassRowForAsync(h, ambition)).HopKind);

        // The board carries it back and a person starts it again: the hop's own
        // event is newer than the pass, so that pass no longer stands.
        await EventAsync(h, ambition, EfHatchIssueEvent.StatusChanged, MovedTo(h.Inbox), ago: TimeSpan.FromMinutes(30));
        await EventAsync(h, ambition, EfHatchIssueEvent.StatusChanged, MovedTo(h.InProgress), ago: TimeSpan.FromMinutes(10));

        var row = await PassRowForAsync(h, ambition);

        Assert.NotEqual(HopKinds.SendBack, row.HopKind);
    }

    [Fact]
    public async Task ScanAsync_APassThatDidNothingWhereNoRowShapesAmbitions_SaysAPersonReshapesIt()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition, didSomething: false);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(IdleNoRow, row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(10)]
    public async Task ScanAsync_APassThatFiledAnEpic_KeepsTheSettledSentence(int minutesIn)
    {
        var (h, ambition) = await PassAsync(2, 1);
        var epic = await h.Db.Issues.SingleAsync(i => i.ParentId == ambition.Id);
        await CreatedAtAsync(h, epic, PassStarted.AddMinutes(minutesIn));
        await PassRowAsync(h, ambition, didSomething: false);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(Settled, row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScanAsync_APassThatAskedAQuestion_KeepsTheSettledSentence(bool onTheEpic)
    {
        var (h, ambition) = await PassAsync(2, 1);
        var epic = await h.Db.Issues.SingleAsync(i => i.ParentId == ambition.Id);
        await PassRowAsync(h, ambition, didSomething: false);
        await QuestionAsync(h, onTheEpic ? epic : ambition, QuestionLevels.HoldName, answered: true, ago: Now - PassStarted.AddMinutes(5));

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_WorkOutsideThePassOrTwoLevelsDown_LeavesItIdle()
    {
        var (h, ambition) = await PassAsync(3, 2);
        var epics = await h.Db.Issues.Where(i => i.ParentId == ambition.Id).OrderBy(i => i.Id).ToListAsync();
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epics[0].Id);
        await CreatedAtAsync(h, epics[0], PassStarted.AddMinutes(-1));
        await CreatedAtAsync(h, epics[1], PassStarted.AddMinutes(11));
        await PassRowAsync(h, ambition, didSomething: false);
        await QuestionAsync(h, story, QuestionLevels.HoldName, answered: true, ago: Now - PassStarted.AddMinutes(5));
        await QuestionAsync(h, ambition, QuestionLevels.HoldName, answered: true, ago: Now - PassStarted.AddMinutes(-1));
        await QuestionAsync(h, epics[0], QuestionLevels.HoldName, answered: true, ago: Now - PassStarted.AddMinutes(11));

        Assert.Equal(IdleNoRow, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AnOlderPassThatFiled_DoesNotSpeakForTheNewestOne()
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition, ago: TimeSpan.FromHours(5));
        await PassRowAsync(h, ambition, didSomething: false);

        Assert.Equal(IdleNoRow, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Theory]
    [InlineData(true, BudgetSpentFold)]
    [InlineData(false, Complete)]
    public async Task ScanAsync_AFinishedAmbitionWhosePassDidNothing_KeepsItsOwnSentence(bool spent, string sentence)
    {
        var (h, ambition) = await PassAsync(2, 1);
        await PassRowAsync(h, ambition, didSomething: false);
        if (spent) await SpendBudgetAsync(h, ambition);
        else await CapabilityAsync(h, ambition, 1, EfHatchCapabilityVerdict.Holds);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(sentence, row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AFullRoomWhosePassDidNothing_KeepsTheFullRoomSentence()
    {
        var (h, ambition) = await PassAsync(1, 1);
        await PassRowAsync(h, ambition, didSomething: false);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal("1 of its epics is open, and it runs 1 at once - the next pass runs when one closes", row.Blocked);
        Assert.Equal(BlockedKinds.Family, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AnIdleAmbitionWithAQuestionBeneathIt_StillAnswersIt()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        await PassRowAsync(h, ambition, didSomething: false);
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.Equal(question.Id, row.Answering!.QuestionId);
    }

    [Fact]
    public async Task ScanAsync_AnEpicInTheImplementationColumnWithOpenStories_KeepsTheEpicFold()
    {
        var h = await NewAsync();
        await h.TickWipAsync(h.InProgress, h.Review);
        await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition");
        var epic = await h.FileAsync("epic", "E", h.InProgress);
        await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Equal("its only child is not done - an epic is verified once its stories are", RowFor(scan, epic).Blocked);
        Assert.NotEqual(RowFor(scan, epic).From.Id, RowFor(scan, epic).To?.Id);
    }

    // ---- An ambition aimed at a question ----

    /// <summary>
    /// An ambition with room standing in the implementation column, the board's flagged
    /// row, and an epic with a story beneath it, in a ladder the questions are put on.
    /// </summary>
    private static async Task<(Harness H, EfHatchIssue Ambition, EfHatchIssue Epic, EfHatchIssue Story)> AnswerAsync(bool flaggedRow = true)
    {
        var (h, ambition) = await PassAsync(5, 0);
        if (flaggedRow) await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition", answers: true);
        var epic = await h.FileAsync("epic", "E", h.Todo, parentId: ambition.Id);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        return (h, ambition, epic, story);
    }

    /// <summary>A question, written straight to the table, and optionally answered by a person.</summary>
    private static async Task<EfHatchComment> QuestionAsync(
        Harness h, EfHatchIssue issue, string? level, bool answered = false, TimeSpan? ago = null, string body = "Which way should it go?\nThe second line.")
    {
        var question = new EfHatchComment
        {
            IssueId = issue.Id, Author = "agent", Body = body, Kind = EfHatchComment.Question,
            Level = level, CreatedAt = Now - (ago ?? TimeSpan.FromHours(1)),
        };
        h.Db.Comments.Add(question);
        await h.Db.SaveChangesAsync();

        if (answered)
        {
            h.Db.Comments.Add(new EfHatchComment
            {
                IssueId = issue.Id, Author = "person", Body = "That way", Kind = EfHatchComment.Answer,
                AnswersId = question.Id, CreatedAt = Now,
            });
            await h.Db.SaveChangesAsync();
        }

        return question;
    }

    [Fact]
    public async Task ScanAsync_AQuestionSetAside_IsAimedAtByNoAmbition()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);
        // The copy carries no level the board set, so it holds, and a pass cannot be aimed at it.
        await QuestionSetAsideTests.SetAsideAsync(h.Db, question.Id, story.Id);

        Assert.Null((await PassRowForAsync(h, ambition)).Answering);
    }

    private static void AssertReadsAsToday(ScanRow row)
    {
        Assert.Null(row.Answering);
        Assert.Equal(WorkKinds.Advance, row.Kind);
        Assert.Null(row.Blocked);
    }

    [Theory]
    [InlineData(QuestionLevels.BuildName)]
    [InlineData(QuestionLevels.MergeName)]
    public async Task ScanAsync_AnAmbitionWithAnOpenBuildOrMergeQuestionBeneathIt_IsAimedAtIt(string level)
    {
        var (h, ambition, _, story) = await AnswerAsync();
        var question = await QuestionAsync(h, story, level);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.Equal(WorkKinds.Answer, row.Kind);
        Assert.Equal(row.From.Id, row.To!.Id);
        Assert.False(row.Hop);
        var answering = row.Answering!;
        Assert.Equal(question.Id, answering.QuestionId);
        Assert.Equal(story.Id, answering.IssueId);
        Assert.Equal($"{h.ProjectKey}-{story.Number}", answering.IssueKey);
        Assert.Equal("S", answering.IssueTitle);
        Assert.Equal(level, answering.Level);
        Assert.Equal("agent", answering.AskedBy);
        Assert.Equal(question.CreatedAt, answering.AskedAt);
    }

    [Fact]
    public async Task ScanAsync_AQuestionAtHold_IsNeverAimedAt_AndTheAmbitionReadsAsToday()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        await QuestionAsync(h, story, QuestionLevels.HoldName);
        await QuestionAsync(h, story, null);

        AssertReadsAsToday(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_AnAnsweredQuestion_IsNotAimedAt()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        await QuestionAsync(h, story, QuestionLevels.BuildName, answered: true);

        AssertReadsAsToday(await PassRowForAsync(h, ambition));
    }

    [Theory]
    [InlineData("issue")]
    [InlineData("between")]
    [InlineData("ambition")]
    public async Task ScanAsync_ADangerousFlagOnTheIssueTheEpicOrTheAmbition_MeansItIsNeverAimedAt(string where)
    {
        var (h, ambition, epic, story) = await AnswerAsync();
        await QuestionAsync(h, story, QuestionLevels.BuildName);
        await FlagAsync(h, where switch { "issue" => story, "between" => epic, _ => ambition });

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Answering);
        Assert.Equal(WorkKinds.Advance, row.Kind);
    }

    [Fact]
    public async Task ScanAsync_AWorkedRowNamingTheQuestion_MeansItIsNotAimedAtAgain_AndTheAmbitionReadsAsToday()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);
        await PassRowAsync(h, ambition, questionId: question.Id);

        AssertReadsAsToday(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_AnAnsweringSessionsWorkedRow_IsNotAPass_SoItDoesNotSettleTheNextOne()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);
        await PassRowAsync(h, ambition, questionId: question.Id);

        // Room is open and no pass has run, so the ambition is dispatched to its pass.
        Assert.Null((await PassRowForAsync(h, ambition)).Blocked);

        await PassRowAsync(h, ambition);

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Theory]
    [InlineData(ClaimOutcomes.Dropped)]
    [InlineData(null)]
    public async Task ScanAsync_ARowNamingTheQuestionWithAnyOtherOutcome_LeavesItAimedAt(string? outcome)
    {
        var (h, ambition, _, story) = await AnswerAsync();
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);
        await PassRowAsync(h, ambition, outcome, questionId: question.Id);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(WorkKinds.Answer, row.Kind);
        Assert.Equal(question.Id, row.Answering!.QuestionId);
    }

    [Fact]
    public async Task ScanAsync_TwoQualifyingQuestions_AimAtTheNewerOne()
    {
        var (h, ambition, epic, story) = await AnswerAsync();
        await QuestionAsync(h, story, QuestionLevels.BuildName, ago: TimeSpan.FromHours(5));
        var newer = await QuestionAsync(h, epic, QuestionLevels.MergeName, ago: TimeSpan.FromHours(1));

        Assert.Equal(newer.Id, (await PassRowForAsync(h, ambition)).Answering!.QuestionId);
    }

    [Fact]
    public async Task ScanAsync_WhenTheNewerQuestionWasWorked_TheOlderOneIsAimedAt()
    {
        var (h, ambition, epic, story) = await AnswerAsync();
        var older = await QuestionAsync(h, story, QuestionLevels.BuildName, ago: TimeSpan.FromHours(5));
        var newer = await QuestionAsync(h, epic, QuestionLevels.MergeName, ago: TimeSpan.FromHours(1));
        await PassRowAsync(h, ambition, questionId: newer.Id);

        Assert.Equal(older.Id, (await PassRowForAsync(h, ambition)).Answering!.QuestionId);
    }

    [Fact]
    public async Task ScanAsync_AQuestionOnTheAmbitionItself_IsNotAimedAt()
    {
        var (h, ambition, _, _) = await AnswerAsync();
        await QuestionAsync(h, ambition, QuestionLevels.BuildName);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Answering);
        Assert.NotEqual(WorkKinds.Answer, row.Kind);
    }

    [Fact]
    public async Task ScanAsync_AQuestionOnAnIssueOnAClosedColumn_IsNotAimedAt()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        await QuestionAsync(h, story, QuestionLevels.MergeName);
        var done = await h.Db.Statuses.SingleAsync(s => s.Id == h.Done);
        done.IsTerminal = true;
        story.StatusId = h.Done;
        await h.Db.SaveChangesAsync();

        AssertReadsAsToday(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_ABoardWithNoFlaggedRow_RunsThePassAsToday()
    {
        var (h, ambition, _, story) = await AnswerAsync(flaggedRow: false);
        await QuestionAsync(h, story, QuestionLevels.BuildName);

        AssertReadsAsToday(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_AnAmbitionAtItsLimitOrAlreadySettled_StillAnswersItsQuestion()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        ambition.WipLimit = 1;
        await h.Db.SaveChangesAsync();
        await PassRowAsync(h, ambition);
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.Equal(WorkKinds.Answer, row.Kind);
        Assert.Equal(question.Id, row.Answering!.QuestionId);
    }

    [Fact]
    public async Task ScanAsync_AQuestionOnAnIssueBeneathAnotherAmbition_IsNotAimedAtThisOne()
    {
        var (h, ambition, _, _) = await AnswerAsync();
        var other = await h.FileAsync("ambition", "B", h.InProgress);
        var otherEpic = await h.FileAsync("epic", "F", h.Todo, parentId: other.Id);
        await QuestionAsync(h, otherEpic, QuestionLevels.BuildName);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.Null(RowFor(scan, ambition).Answering);
        Assert.Equal(WorkKinds.Answer, RowFor(scan, other).Kind);
    }

    // ---- An ambition's question holds only the ambition itself (HA-2629) ----

    [Fact]
    public async Task ScanAsync_AHoldQuestionOnAnAmbition_FoldsOnlyItsOwnPass()
    {
        var (h, ambition, _, _) = await AnswerAsync();
        await QuestionAsync(h, ambition, QuestionLevels.HoldName);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal("1 unanswered question - it is waiting on a person, not on an agent", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
        Assert.Null(row.Answering);
    }

    [Fact]
    public async Task ScanAsync_AHoldQuestionOnAnAmbition_DispatchesTheEpicAndStoryBeneathItAsUsual()
    {
        var (h, ambition, epic, story) = await AnswerAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await QuestionAsync(h, ambition, QuestionLevels.HoldName);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.DoesNotContain("unanswered question", RowFor(scan, epic).Blocked ?? "");
        Assert.DoesNotContain("unanswered question", RowFor(scan, story).Blocked ?? "");
    }

    // ---- A spent budget and the question it asks (HA-2630) ----

    /// <summary>The ambition's budget set, and a priced session on it that has spent all of it.</summary>
    private static async Task SpendBudgetAsync(Harness h, EfHatchIssue ambition)
    {
        ambition.BudgetUsd = 5m;
        h.Db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = ambition.Id, SessionId = Guid.NewGuid().ToString("N"), StartedAt = Now.AddHours(-3), EndedAt = Now.AddHours(-3),
            DurationMs = 0, CreatedAt = Now.AddHours(-3), CostUsd = 6m,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ScanAsync_ASpentBudgetWithItsQuestionOpen_FoldsTheAmbitionsPassUntilAPersonAnswers()
    {
        var (h, ambition, _, _) = await AnswerAsync();
        await SpendBudgetAsync(h, ambition);
        await QuestionAsync(h, ambition, QuestionLevels.HoldName);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal("1 unanswered question - it is waiting on a person, not on an agent", row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ASpentBudgetWithNoQuestion_DoesNotFoldThePass()
    {
        var (h, ambition, _, _) = await AnswerAsync();
        await SpendBudgetAsync(h, ambition);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_ASpentBudgetWithItsQuestionOpen_StillDispatchesAnEpicAndAStoryBeneathIt()
    {
        var (h, ambition, epic, story) = await AnswerAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await SpendBudgetAsync(h, ambition);
        await QuestionAsync(h, ambition, QuestionLevels.HoldName);

        var scan = await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

        Assert.DoesNotContain("unanswered question", RowFor(scan, epic).Blocked ?? "");
        Assert.DoesNotContain("unanswered question", RowFor(scan, story).Blocked ?? "");
    }

    [Fact]
    public async Task ScanAsync_AHoldQuestionOnAnEpic_StillFoldsTheStoryBeneathItNamingTheEpic()
    {
        var (h, _, epic, story) = await AnswerAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await QuestionAsync(h, epic, QuestionLevels.HoldName);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), story);

        Assert.Equal(
            $"1 unanswered question on {IssueKey.Format(h.ProjectKey, epic.Number)} - it is waiting on a person, not on an agent",
            row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_AQuestionOnAnAmbitionWithADangerousDescendant_StillFoldsItNamingTheAmbition()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress);
        await FlagAsync(h, story);
        await QuestionAsync(h, ambition, QuestionLevels.HoldName);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), story);

        Assert.Equal(
            $"1 unanswered question on {IssueKey.Format(h.ProjectKey, ambition.Number)}, and it is flagged dangerous (load-tests the API) - a person answers before any of it moves",
            row.Blocked);
        Assert.Equal(BlockedKinds.Person, row.BlockedKind);
    }

    [Fact]
    public async Task ScanAsync_ABuildQuestionOnAnAmbition_DoesNotFoldAStorysMoveIntoTheMergeColumn()
    {
        var (h, ambition, _, story) = await AnswerAsync();
        h.Db.Add(new EfHatchStatus { Name = "approved", SortOrder = 37, IsProtected = true, MergesPullRequest = true });
        await h.Db.SaveChangesAsync();
        await h.PreApprovedAsync(story);
        story.StatusId = h.Review;
        story.PullRequestUrl = "https://example.com/o/r/pull/1";
        await h.Db.SaveChangesAsync();
        await h.AddMergeCheckAsync(story, MergeVerdicts.Clean);
        await h.AddBuildCheckAsync(story, BuildVerdicts.Passed);
        await QuestionAsync(h, ambition, QuestionLevels.BuildName);

        var row = RowFor(await h.Dispatch.ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default), story);

        Assert.Equal(HopKinds.Approve, row.HopKind);
        Assert.Null(row.Blocked);
    }

    // ---- An ambition aimed at a change ----

    private const string Edited = """{"id":7,"position":1,"from":{"statement":"a","howToTell":"b"},"to":{"statement":"c","howToTell":"d"}}""";
    private const string Written = """{"id":7,"position":1,"statement":"a","howToTell":"b"}""";

    /// <summary>
    /// An ambition with room standing in the implementation column, the board's flagged
    /// row, and one open epic filed well before any change the tests make.
    /// </summary>
    private static async Task<(Harness H, EfHatchIssue Ambition, EfHatchIssue Epic)> ChangeAsync(bool flaggedRow = true, int? limit = 5)
    {
        var (h, ambition) = await PassAsync(limit, 0);
        if (flaggedRow) await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition", worksOut: true);
        var epic = await OldEpicAsync(h, ambition, "E", h.Todo);
        return (h, ambition, epic);
    }

    /// <summary>An epic filed before the one hour ago that <see cref="EventAsync"/> stamps a change with.</summary>
    private static async Task<EfHatchIssue> OldEpicAsync(Harness h, EfHatchIssue ambition, string title, int statusId)
    {
        var epic = await h.FileAsync("epic", title, statusId, parentId: ambition.Id);
        epic.CreatedAt = Now - TimeSpan.FromHours(3);
        await h.Db.SaveChangesAsync();
        return epic;
    }

    private static Task<long> ChangedAsync(Harness h, EfHatchIssue ambition, string kind = EfHatchIssueEvent.CapabilityEdited, TimeSpan? ago = null) =>
        EventAsync(h, ambition, kind, kind == EfHatchIssueEvent.CapabilityEdited ? Edited : Written, ago);

    private static void AssertNotAimedAtAChange(ScanRow row)
    {
        Assert.Null(row.Changing);
        Assert.Equal(WorkKinds.Advance, row.Kind);
        Assert.Null(row.Blocked);
    }

    [Theory]
    [InlineData(EfHatchIssueEvent.CapabilityEdited)]
    [InlineData(EfHatchIssueEvent.CapabilityAdded)]
    [InlineData(EfHatchIssueEvent.CapabilityRemoved)]
    public async Task ScanAsync_AnAmbitionWhoseCapabilityWasEditedAddedOrRemoved_IsAimedAtTheChange(string kind)
    {
        var (h, ambition, epic) = await ChangeAsync();
        var eventId = await ChangedAsync(h, ambition, kind);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.Equal(WorkKinds.Change, row.Kind);
        Assert.Equal(row.From.Id, row.To!.Id);
        Assert.False(row.Hop);
        Assert.Equal(eventId, row.Changing!.Change.Id);
        Assert.Equal(epic.Title, row.Changing.Epics.Single().Title);
        Assert.Equal($"{h.ProjectKey}-{epic.Number}", row.Changing.Epics.Single().Key);
        Assert.Equal("works out what a change does to 1 epic", row.Changing.Sentence());
    }

    [Fact]
    public async Task ScanAsync_AReorderAlone_DoesNotAimTheAmbitionAtAChange()
    {
        var (h, ambition, _) = await ChangeAsync();
        await EventAsync(h, ambition, EfHatchIssueEvent.CapabilityMoved, Written);

        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_ANameAlone_DoesNotAimTheAmbitionAtAChange()
    {
        var (h, ambition, _) = await ChangeAsync();
        await EventAsync(h, ambition, EfHatchIssueEvent.CapabilityNamed, Written);

        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_AnAmbitionWithNoOpenEpic_IsNotAimedAtItsChange()
    {
        var (h, ambition) = await PassAsync(5, 0, closedEpics: 1, deferredEpics: 1);
        await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition", worksOut: true);
        foreach (var epic in h.Db.Issues.Where(i => i.ParentId == ambition.Id).ToList()) epic.CreatedAt = Now - TimeSpan.FromHours(3);
        await h.Db.SaveChangesAsync();
        await ChangedAsync(h, ambition);

        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_AnEpicFiledAfterTheChange_IsNotWeighed_AndAloneDoesNotAimIt()
    {
        var (h, ambition) = await PassAsync(5, 0);
        await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition", worksOut: true);
        await ChangedAsync(h, ambition);
        await h.FileAsync("epic", "filed after", h.Todo, parentId: ambition.Id);

        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));

        await OldEpicAsync(h, ambition, "filed before", h.Todo);

        var row = await PassRowForAsync(h, ambition);
        Assert.Equal(WorkKinds.Change, row.Kind);
        Assert.Equal(["filed before"], row.Changing!.Epics.Select(e => e.Title));
    }

    [Fact]
    public async Task ScanAsync_AWorkedRowNamingTheChange_StopsItBeingAimedAt()
    {
        var (h, ambition, _) = await ChangeAsync();
        var eventId = await ChangedAsync(h, ambition);
        await PassRowAsync(h, ambition, changeEventId: eventId);

        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));
    }

    [Theory]
    [InlineData(ClaimOutcomes.Dropped)]
    [InlineData(null)]
    public async Task ScanAsync_ARowNamingTheChangeWithAnyOtherOutcome_LeavesItAimedAt(string? outcome)
    {
        var (h, ambition, _) = await ChangeAsync();
        var eventId = await ChangedAsync(h, ambition);
        await PassRowAsync(h, ambition, outcome, changeEventId: eventId);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(WorkKinds.Change, row.Kind);
        Assert.Equal(eventId, row.Changing!.Change.Id);
    }

    [Fact]
    public async Task ScanAsync_ACapabilityEventNewerThanAWorkedRow_IsANewChange_AndIsAimedAt()
    {
        var (h, ambition, _) = await ChangeAsync();
        var first = await ChangedAsync(h, ambition, ago: TimeSpan.FromHours(3));
        await PassRowAsync(h, ambition, changeEventId: first, ago: TimeSpan.FromHours(2));
        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));

        var second = await ChangedAsync(h, ambition, EfHatchIssueEvent.CapabilityAdded);

        var row = await PassRowForAsync(h, ambition);
        Assert.Equal(WorkKinds.Change, row.Kind);
        Assert.Equal(second, row.Changing!.Change.Id);
    }

    [Fact]
    public async Task ScanAsync_AWorkedRowNamingAChange_IsNotAPass_SoItDoesNotSettleTheNextOne()
    {
        var (h, ambition, _) = await ChangeAsync();
        var eventId = await ChangedAsync(h, ambition, ago: TimeSpan.FromHours(3));
        await PassRowAsync(h, ambition, changeEventId: eventId);

        // Room is open and no pass has run, so the ambition is dispatched to its pass.
        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));

        await PassRowAsync(h, ambition);

        Assert.Equal(Settled, (await PassRowForAsync(h, ambition)).Blocked);
    }

    [Fact]
    public async Task ScanAsync_AFullRoomAndASettledPass_DoNotHoldAChange()
    {
        var (h, ambition, _) = await ChangeAsync(limit: 1);
        var eventId = await ChangedAsync(h, ambition, ago: TimeSpan.FromHours(2) + TimeSpan.FromMinutes(30));
        await PassRowAsync(h, ambition);

        var row = await PassRowForAsync(h, ambition);

        Assert.Null(row.Blocked);
        Assert.Equal(WorkKinds.Change, row.Kind);
        Assert.Equal(eventId, row.Changing!.Change.Id);
    }

    [Fact]
    public async Task ScanAsync_AFullRoomWithAChangeWorkedOut_FoldsAsItDidBefore()
    {
        var (h, ambition, _) = await ChangeAsync(limit: 1);
        var eventId = await ChangedAsync(h, ambition);
        await PassRowAsync(h, ambition, changeEventId: eventId);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal("1 of its epics is open, and it runs 1 at once - the next pass runs when one closes", row.Blocked);
    }

    [Fact]
    public async Task ScanAsync_AChangeAndAQuestionBothWaiting_DispatchesTheChange()
    {
        var (h, ambition, epic) = await ChangeAsync();
        await h.AddPlaybookAsync(h.InProgress, h.InProgress, types: "ambition", answers: true);
        var story = await h.FileAsync("story", "S", h.Todo, parentId: epic.Id);
        var question = await QuestionAsync(h, story, QuestionLevels.BuildName);
        var eventId = await ChangedAsync(h, ambition);

        var row = await PassRowForAsync(h, ambition);

        Assert.Equal(WorkKinds.Change, row.Kind);
        Assert.Null(row.Answering);
        Assert.Equal(eventId, row.Changing!.Change.Id);

        await PassRowAsync(h, ambition, changeEventId: eventId);

        row = await PassRowForAsync(h, ambition);
        Assert.Equal(WorkKinds.Answer, row.Kind);
        Assert.Equal(question.Id, row.Answering!.QuestionId);
        Assert.Null(row.Changing);
    }

    [Fact]
    public async Task ScanAsync_ABoardWithNoFlaggedRow_RunsThePassForAChange()
    {
        var (h, ambition, _) = await ChangeAsync(flaggedRow: false);
        await ChangedAsync(h, ambition);

        AssertNotAimedAtAChange(await PassRowForAsync(h, ambition));
    }

    [Fact]
    public async Task ScanAsync_AChangeOnAnIssueNotInTheImplementationColumn_IsNotAimedAt()
    {
        var (h, ambition, _) = await ChangeAsync();
        await ChangedAsync(h, ambition);
        ambition.StatusId = h.Todo;
        await h.Db.SaveChangesAsync();

        Assert.Null((await PassRowForAsync(h, ambition)).Changing);
    }

    [Fact]
    public async Task MatchWorkingOut_KeepsOnlyTheFlaggedRow_AndMatchAndMatchAnsweringKeepOnlyTheOthers()
    {
        var plain = AnsweringRow(1, "ambition", answers: false);
        var flagged = AnsweringRow(2, "ambition", answers: false);
        flagged.WorksOutChanges = true;
        var rows = new List<EfHatchPlaybook> { plain, flagged };

        Assert.Equal(2, Dispatch.MatchWorkingOut(rows, 30, "ambition", isParent: false, projectId: 1)!.Id);
        Assert.Equal(1, Dispatch.Match(rows, 30, 30, "ambition", isParent: false, projectId: 1)!.Id);
        Assert.Null(Dispatch.MatchAnswering(rows, 30, "ambition", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchWorkingOut(rows, 30, "story", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchWorkingOut([plain], 30, "ambition", isParent: false, projectId: 1));
    }

    [Theory]
    [InlineData(1, "works out what a change does to 1 epic")]
    [InlineData(3, "works out what a change does to 3 epics")]
    public void Sentence_ForAChange_SaysHowManyEpicsItWeighs(int epics, string expected)
    {
        var change = new AmbitionChanges.AmbitionChange(9, 0, long.MaxValue, Now, [], null);
        var weighed = Enumerable.Range(1, epics).Select(i => new WorkOutChanges.Epic($"HA-{i}", "E", "To Do", [])).ToList();

        Assert.Equal(expected, new WorkOutChanges.Candidate(change, weighed).Sentence());
    }

    [Fact]
    public async Task MatchAnswering_KeepsOnlyTheFlaggedRow_AndMatchKeepsOnlyTheOther()
    {
        var rows = new List<EfHatchPlaybook> { AnsweringRow(1, "ambition", answers: false), AnsweringRow(2, "ambition", answers: true) };

        Assert.Equal(2, Dispatch.MatchAnswering(rows, 30, "ambition", isParent: false, projectId: 1)!.Id);
        Assert.Equal(1, Dispatch.Match(rows, 30, 30, "ambition", isParent: false, projectId: 1)!.Id);
        Assert.Null(Dispatch.MatchAnswering(rows, 30, "story", isParent: false, projectId: 1));
        Assert.Null(Dispatch.MatchAnswering([AnsweringRow(3, "ambition", answers: false)], 30, "ambition", isParent: false, projectId: 1));
    }

    [Theory]
    [InlineData("Which way should it go?", "answers the question on HA-12: Which way should it go?")]
    [InlineData("\n\n  Second line wins  \nthird", "answers the question on HA-12: Second line wins")]
    public void Sentence_NamesTheIssueAndTheFirstLineOfTheQuestion(string body, string expected) =>
        Assert.Equal(expected, new AnswerQuestions.Candidate(1, "HA-12", "T", 5, body, null, "build", "agent", Now).Sentence());

    [Fact]
    public void Sentence_ClipsALongFirstLine()
    {
        var sentence = new AnswerQuestions.Candidate(1, "HA-12", "T", 5, new string('x', 200), null, "build", "agent", Now).Sentence();

        Assert.Equal("answers the question on HA-12: ".Length + AnswerQuestions.MaxLineLength, sentence.Length);
        Assert.EndsWith("...", sentence);
    }

    // ---- Helpers ----

    private static PlaybookFileRow FileRow(
        int from, int to, IReadOnlyList<string>? types = null, string shape = "any", string model = "sonnet",
        int? quietLimitSeconds = null, int? maxRunSeconds = null) =>
        new(from, to, types ?? [], shape, "do the thing", model, "high", null, null, [], false, quietLimitSeconds, maxRunSeconds);

    private static ScanRow RowFor(Scan scan, EfHatchIssue issue) =>
        scan.Rows.Single(r => r.Issue.Id == issue.Id);

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required Dispatch Dispatch { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required int ProjectId { get; init; }
        public required string ProjectKey { get; init; }
        public required int Inbox { get; init; }
        public required int Todo { get; init; }
        public required int InProgress { get; init; }
        public required int Review { get; init; }
        public required int Done { get; init; }

        private int next = 1;
        private int nextRepoOrder;

        public async Task<EfHatchIssue> FileAsync(string type, string title, int statusId, long rank = 1024, int? projectId = null, long? parentId = null, int? wipLimit = null)
        {
            var issue = new EfHatchIssue
            {
                WipLimit = wipLimit,
                ProjectId = projectId ?? ProjectId,
                Number = next++,
                Type = type,
                Title = title,
                Description = "",
                StatusId = statusId,
                Rank = rank,
                ParentId = parentId,
                CreatedBy = "operator",
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return issue;
        }

        /// <summary>One issue made to wait on another, written straight to the table.</summary>
        public async Task DependsAsync(EfHatchIssue issue, EfHatchIssue blocker)
        {
            Db.Dependencies.Add(new EfHatchIssueDependency
            {
                IssueId = issue.Id,
                DependsOnId = blocker.Id,
                CreatedBy = "hatch-agent",
                CreatedAt = Now,
            });

            await Db.SaveChangesAsync();
        }

        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        public async Task SetRepoSourcedAsync(bool on = true, int? projectId = null)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == (projectId ?? ProjectId));
            project.RepoSourced = on;
            await Db.SaveChangesAsync();
        }

        public async Task RequireTagsAsync(params string[] tags)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }

        /// <summary>An issue's own required tags, written straight to its row - see <see cref="RequireTagsAsync"/> for the project's.</summary>
        public async Task TagAsync(EfHatchIssue issue, params string[] tags)
        {
            issue.RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }

        /// <summary>Turns the WIP section on with no limits - what an epic hop needs to be seen entering it.</summary>
        public async Task TickWipAsync(params int[] statusIds)
        {
            foreach (var id in statusIds)
            {
                var status = await Db.Statuses.FirstAsync(s => s.Id == id);
                status.IsWip = true;
            }

            await Db.SaveChangesAsync();
        }

        public async Task ExpressAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.Express;
            await Db.SaveChangesAsync();
        }

        /// <summary>Marks the issue a stopgap, straight on its row, with <paramref name="cause"/> linked where one is given.</summary>
        public async Task MarkStopgapAsync(EfHatchIssue issue, EfHatchIssue? cause = null)
        {
            issue.Stopgap = "retry until it passes";
            issue.StopgapCauseId = cause?.Id;
            await Db.SaveChangesAsync();
        }

        public async Task TickParentPullsAsync(int statusId)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.ParentPulls = true;
            await Db.SaveChangesAsync();
        }

        public async Task TickExpressSkipsAsync(int statusId)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.ExpressSkips = true;
            await Db.SaveChangesAsync();
        }

        /// <summary>A column's own required tags, written straight to its row - see <see cref="RequireTagsAsync"/> for the project's.</summary>
        public async Task TagColumnAsync(int statusId, params string[] tags)
        {
            var status = await Db.Statuses.FirstAsync(s => s.Id == statusId);
            status.RunnerTags = RunnerTagColumn.Write(tags);
            await Db.SaveChangesAsync();
        }

        /// <summary>
        /// A runner's verdict, written straight to the table. A project binding
        /// no repository counts every verdict, so any remote will do.
        /// </summary>
        /// <summary>A failing trunk that names <paramref name="issue"/> as its fix, written straight to the table (HA-3321).</summary>
        public async Task<EfHatchTrunkBuild> FixesTrunkAsync(EfHatchIssue issue, string trunk = "main")
        {
            var row = new EfHatchTrunkBuild
            {
                Remote = "https://example.com/o/fix",
                Canonical = "example.com/o/fix",
                Trunk = trunk,
                Sha = new string('2', 40),
                ShaSince = Now,
                Verdict = BuildVerdicts.Failed,
                CheckedAt = Now,
                Runner = "box:/work/repo",
                CheckedBy = "runner",
                FixIssueId = issue.Id,
            };
            Db.TrunkBuilds.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public async Task AddMergeCheckAsync(EfHatchIssue issue, string verdict, string? inTrunkBranch = null)
        {
            var remote = "https://example.com/o/r";
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Trunk = "main",
                TrunkSha = new string('a', 40),
                Verdict = verdict,
                Branch = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? "aer-1-thing" : verdict == MergeVerdicts.None ? inTrunkBranch : null,
                BranchSha = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted || (verdict == MergeVerdicts.None && inTrunkBranch is not null) ? new string('b', 40) : null,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>A build verdict on the sha <see cref="AddMergeCheckAsync"/> gives a clean branch.</summary>
        public async Task AddBuildCheckAsync(EfHatchIssue issue, string verdict)
        {
            var remote = "https://example.com/o/r";
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Branch = "aer-1-thing",
                Sha = new string('b', 40),
                ShaSince = Now,
                Verdict = verdict,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });

            await Db.SaveChangesAsync();
        }

        /// <summary>A failing trunk verdict on the repository <see cref="AddMergeCheckAsync"/> uses, naming <paramref name="fix"/> as its fix.</summary>
        public async Task<EfHatchTrunkBuild> AddFailingTrunkAsync(EfHatchIssue fix, params string[] checks)
        {
            var remote = "https://example.com/o/r";
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            var row = new EfHatchTrunkBuild
            {
                Remote = remote,
                Canonical = canonical!,
                Trunk = "main",
                Sha = new string('1', 40),
                ShaSince = Now,
                Verdict = BuildVerdicts.Failed,
                Failing = EfHatchBuildCheck.WriteFailing(checks.Select(c => new FailingCheckDto(c, null)).ToList()),
                OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(checks),
                FailingSince = Now,
                FixIssueId = fix.Id,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            };
            Db.TrunkBuilds.Add(row);
            await Db.SaveChangesAsync();
            return row;
        }

        public async Task AddContributionAsync(EfHatchIssue issue, string? pullRequestUrl, bool preApproved = false)
        {
            Db.Contributions.Add(new EfHatchContribution
            {
                IssueId = issue.Id, PullRequestUrl = pullRequestUrl, HeadBranch = "feature/thing",
                AuthorLogin = "octocat", AuthorAssociation = "NONE", FiledAt = Now, FiledBy = "runner-1",
                PreApprovedFor = preApproved ? Guid.NewGuid() : null,
            });

            await Db.SaveChangesAsync();
        }

        public async Task RunnersWorkContributionsAsync()
        {
            (await Db.Projects.SingleAsync(p => p.Id == ProjectId)).RunnersWorkContributions = true;
            await Db.SaveChangesAsync();
        }

        public async Task<EfHatchProjectRepository> AddRepositoryAsync(
            string remote = "https://example.com/o/r", string? baseBranch = null, int? projectId = null)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            var repo = new EfHatchProjectRepository
            {
                ProjectId = projectId ?? ProjectId,
                Remote = remote,
                Canonical = canonical!,
                BaseBranch = baseBranch,
                SortOrder = nextRepoOrder++,
                CreatedAt = Now,
            };
            Db.Add(repo);
            await Db.SaveChangesAsync();
            return repo;
        }

        public async Task<EfHatchPlaybookFile> PlaybookFileAsync(
            EfHatchProjectRepository repo, string trunk, string state,
            IReadOnlyList<PlaybookFileRow>? rows = null, string? problem = null, string? sha = null)
        {
            var file = new EfHatchPlaybookFile
            {
                Remote = repo.Remote,
                Canonical = repo.Canonical,
                Trunk = trunk,
                Sha = sha ?? new string('a', 40),
                State = state,
                Rows = rows is null ? null : EfHatchPlaybookFile.WriteRows(rows),
                Problem = problem,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            };

            Db.PlaybookFiles.Add(file);
            await Db.SaveChangesAsync();
            return file;
        }

        public async Task AddPlaybookAsync(
            int from, int to, string types = "", string model = "sonnet", string shape = "any",
            int? briefLimit = null, int? projectId = null, bool isCheck = false, bool answers = false, bool worksOut = false, bool shapes = false, bool designs = false)
        {
            Db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = from,
                ToStatusId = to,
                Types = types,
                Shape = shape,
                Prompt = "do the thing",
                Model = model,
                Effort = "high",
                BriefLimit = briefLimit,
                ProjectId = projectId,
                IsCheck = isCheck,
                AnswersQuestions = answers,
                WorksOutChanges = worksOut,
                ShapesAmbition = shapes,
                Designs = designs,
                CreatedAt = Now,
                UpdatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>Marks an issue for design, and optionally says its design is done - straight to the row.</summary>
        public async Task MarkForDesignAsync(EfHatchIssue issue, bool designed = false)
        {
            issue.Design = true;
            issue.DesignedAt = Now;
            issue.DesignDoneAt = designed ? Now : null;
            await Db.SaveChangesAsync();
        }

        public async Task SetCheckApprovesMergeAsync(bool on = true)
        {
            var project = await Db.Projects.SingleAsync(p => p.Id == ProjectId);
            project.CheckApprovesMerge = on;
            await Db.SaveChangesAsync();
        }

        /// <summary>A role on a project, written straight to the table.</summary>
        public async Task MemberAsync(int projectId, Guid personId, string role)
        {
            Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = projectId, PersonId = personId, Role = role, CreatedAt = Now });
            await Db.SaveChangesAsync();
        }

        /// <summary>A level and the person who set it, written straight to the row. A null person is a level no one recorded.</summary>
        public async Task SetLevelAsync(EfHatchIssue issue, int? preApproval, Guid? setter, int? priority = null)
        {
            issue.PreApproval = preApproval;
            issue.PreApprovalSetBy = preApproval is null ? null : setter;
            if (priority is { } p)
            {
                issue.Priority = p;
                issue.PrioritySetBy = setter;
            }

            await Db.SaveChangesAsync();
        }

        public async Task SetScopeAsync(Guid personId, string mode, params int[] projects)
        {
            Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = personId, Mode = mode, UpdatedBy = "test", UpdatedAt = Now });
            Db.PersonScopeProjects.AddRange(projects.Select(id => new EfHatchPersonScopeProject { PersonId = personId, ProjectId = id }));
            await Db.SaveChangesAsync();
        }

        public Task<PriorityTree> TreeAsync() => PriorityTree.ForAsync(Db, Actors, default);

        public async Task PreApprovedAsync(EfHatchIssue issue)
        {
            issue.PreApproval = PreApprovalLevels.PreApproved;
            await Db.SaveChangesAsync();
        }
    }

    // ---- ModelFold: a pinned id is judged against the runner's own list ----

    private static string? FoldPinned(string pinned, ModelDeclaration declared)
    {
        var issue = new EfHatchIssue { ProjectId = 1, Number = 7, Type = "task", Title = "pinned", StatusId = 1, Rank = 1, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now, Project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now }, ModelOverride = pinned };
        return Dispatch.ModelFold(issue, new EfHatchStatus { Name = "todo", SortOrder = 20 }, null, declared, ModelBoard, false);
    }

    [Fact]
    public void ModelFold_APinnedIdTheRunnerLists_IsNotFolded() =>
        Assert.Null(FoldPinned("alpha:1b", ModelDeclaration.Of(["alpha:1b", "beta:2b"], "ollama")));

    [Fact]
    public void ModelFold_APinnedIdMissingFromANonEmptyList_IsFoldedWithTheNotOfferedSentence() =>
        Assert.Equal(
            ModelFamilies.NotOffered("AER-7", "todo", "alpha:1b", "ollama"),
            FoldPinned("alpha:1b", ModelDeclaration.Of(["beta:2b"], "ollama")));

    [Fact]
    public void ModelFold_AnEmptyList_IsJudgedByAgentAlone() =>
        Assert.Null(FoldPinned("alpha:1b", ModelDeclaration.Of([], "ollama")));

    [Fact]
    public void ModelFold_AListOfAliasesOnlyOfTheSameAgent_IsJudgedByAgentAlone()
    {
        Assert.Null(FoldPinned("claude-made-up-1", ModelDeclaration.Of(["haiku", "sonnet"], "claude")));
        Assert.Null(FoldPinned("alpha:1b", ModelDeclaration.Of(["haiku"], "ollama")));
    }

    [Fact]
    public void ModelFold_APinnedIdOfAnotherAgent_KeepsTheWrongAgentSentence() =>
        Assert.Equal(
            ModelFamilies.Default.WrongAgent("alpha:1b", "claude"),
            FoldPinned("alpha:1b", ModelDeclaration.Of(["beta:2b"], "claude")));

    [Fact]
    public void ModelFold_ARunnerWithNoAgent_IsNotFoldedOnAPinnedId() =>
        Assert.Null(FoldPinned("alpha:1b", ModelDeclaration.Of(["beta:2b"], null)));


    // ---- ResolveModel and the local model: a required ticket runs a row's local model, and nowhere else ----

    private static EfHatchIssue ModelIssue(string? modelOverride = null) =>
        new() { ProjectId = 1, Number = 7, Type = "task", Title = "local", StatusId = 1, Rank = 1, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now, Project = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now }, ModelOverride = modelOverride };

    private static EfHatchPlaybook ModelRow(string model, string? localModel) =>
        new() { FromStatusId = 1, ToStatusId = 2, Types = "", Shape = "any", Model = model, Effort = "high", LocalModel = localModel, CreatedAt = Now, UpdatedAt = Now };

    private static string? FoldRequired(ModelDeclaration declared) =>
        Dispatch.ModelFold(ModelIssue(), new EfHatchStatus { Name = "todo", SortOrder = 20 }, ModelRow("sonnet", "alpha:1b"), declared, ModelBoard, false, LocalModelLevels.Require);

    private static (string? Model, bool Local) ResolveModel(
        EfHatchIssue issue, EfHatchPlaybook? row, int level, ModelDeclaration? asker = null)
    {
        var resolved = Dispatch.Resolve(issue, row, TodoColumn, ModelBoard, level, asker, false);
        return (resolved.Model, resolved.Local);
    }

    // ---- Picks: an issue's planning and coding picks lower a row (HA-3579) ----

    /// <summary>In board order: two planning columns, the implementation column and two past it, and a deferred one.</summary>
    private static readonly List<EfHatchStatus> ModelBoard =
    [
        new() { Id = 1, Name = "To Do", SortOrder = 10 },
        new() { Id = 6, Name = "Someday", SortOrder = 15, IsDeferred = true },
        new() { Id = 2, Name = "Breakdown", SortOrder = 20 },
        new() { Id = 3, Name = "In Progress", SortOrder = 30, IsImplementation = true },
        new() { Id = 4, Name = "In Review", SortOrder = 40 },
        new() { Id = 5, Name = "Done", SortOrder = 50, IsTerminal = true },
    ];

    private static EfHatchIssue PickedIssue(
        string? planningModel = "sonnet", string? planningEffort = "medium",
        string? codingModel = "haiku", string? codingEffort = "low")
    {
        var issue = ModelIssue();
        issue.PlanningModel = planningModel;
        issue.PlanningEffort = planningEffort;
        issue.PlanningPickBy = "planner";
        issue.CodingModel = codingModel;
        issue.CodingEffort = codingEffort;
        issue.CodingPickBy = "coder";
        return issue;
    }

    private static EfHatchPlaybook PickRow(string model = "opus", string effort = "xhigh", string? localModel = null)
    {
        var row = ModelRow(model, localModel);
        row.Effort = effort;
        return row;
    }

    private static Dispatch.Resolution Resolve(
        EfHatchIssue issue, EfHatchPlaybook? row, int from = 2, int level = LocalModelLevels.None,
        ModelDeclaration? asker = null, bool fixesTrunk = false) =>
        Dispatch.Resolve(issue, row, ModelBoard.Single(s => s.Id == from), ModelBoard, level, asker, fixesTrunk);

    [Theory]
    [InlineData(1, "sonnet", "medium", PickSides.Planning, "planner")]
    [InlineData(2, "sonnet", "medium", PickSides.Planning, "planner")]
    [InlineData(3, "haiku", "low", PickSides.Coding, "coder")]
    [InlineData(4, "haiku", "low", PickSides.Coding, "coder")]
    [InlineData(5, "haiku", "low", PickSides.Coding, "coder")]
    public void Resolve_APickBelowTheRow_LowersTheMoveOnItsSideOfTheBoard(int from, string model, string effort, string side, string by) =>
        Assert.Equal(
            new Dispatch.Resolution(model, false, effort, ModelSources.Pick, ModelSources.Pick, side, by),
            Resolve(PickedIssue(), PickRow(), from));

    [Fact]
    public void Resolve_AColumnOnNeitherSide_ReadsNoPick() =>
        Assert.Equal(
            new Dispatch.Resolution("opus", false, "xhigh", ModelSources.Row, ModelSources.Row, null, null),
            Resolve(PickedIssue(), PickRow(), from: 6));

    [Fact]
    public void Resolve_ABoardWithNoImplementationColumn_ReadsNoPick()
    {
        List<EfHatchStatus> board =
        [
            new() { Id = 1, Name = "To Do", SortOrder = 10 },
            new() { Id = 5, Name = "Done", SortOrder = 50, IsTerminal = true },
        ];
        Assert.Null(Columns.Implementation(board));

        var resolved = Dispatch.Resolve(PickedIssue(), PickRow(), board[0], board, LocalModelLevels.None, null, false);

        Assert.Equal(("opus", "xhigh", ModelSources.Row, ModelSources.Row), (resolved.Model, resolved.Effort, resolved.ModelFrom, resolved.EffortFrom));
    }

    [Fact]
    public void Resolve_ModelAndEffort_AreLoweredOnTheirOwn()
    {
        Assert.Equal(
            new Dispatch.Resolution("sonnet", false, "xhigh", ModelSources.Pick, ModelSources.Row, PickSides.Planning, "planner"),
            Resolve(PickedIssue(planningEffort: null), PickRow()));
        Assert.Equal(
            new Dispatch.Resolution("opus", false, "medium", ModelSources.Row, ModelSources.Pick, PickSides.Planning, "planner"),
            Resolve(PickedIssue(planningModel: null), PickRow()));
    }

    [Theory]
    [InlineData("sonnet", "high", "sonnet", "high")]
    [InlineData("haiku", "low", "sonnet", "medium")]
    [InlineData("claude-sonnet-5-5", "medium", "sonnet", "medium")]
    [InlineData("opus", "odd", "opus", "low")]
    public void Resolve_APickThatIsNotStrictlyLower_RunsTheRowAsWritten(string rowModel, string rowEffort, string pickModel, string pickEffort) =>
        Assert.Equal(
            new Dispatch.Resolution(rowModel, false, rowEffort, ModelSources.Row, ModelSources.Row, null, null),
            Resolve(PickedIssue(pickModel, pickEffort), PickRow(rowModel, rowEffort)));

    [Fact]
    public void Resolve_APinnedClaudeRowAboveThePick_RunsTheAlias() =>
        Assert.Equal("sonnet", Resolve(PickedIssue(), PickRow("claude-opus-5")).Model);

    [Theory]
    [InlineData("gpt-6-luna")]
    [InlineData("gpt-opus-6")]
    [InlineData("claude-made-up-1")]
    [InlineData("alpha:1b")]
    public void Resolve_ARowWithNoClaudeTier_RunsAsWritten(string rowModel) =>
        Assert.Equal(
            new Dispatch.Resolution(rowModel, false, "xhigh", ModelSources.Row, ModelSources.Row, null, null),
            Resolve(PickedIssue("haiku", "low"), PickRow(rowModel)));

    [Fact]
    public void Resolve_AnOverride_WinsOnItsOwnField_AndMayRaise()
    {
        var model = PickedIssue();
        model.ModelOverride = "fable";
        Assert.Equal(
            new Dispatch.Resolution("fable", false, "medium", ModelSources.Override, ModelSources.Pick, PickSides.Planning, "planner"),
            Resolve(model, PickRow()));

        var effort = PickedIssue();
        effort.EffortOverride = "max";
        Assert.Equal(
            new Dispatch.Resolution("sonnet", false, "max", ModelSources.Pick, ModelSources.Override, PickSides.Planning, "planner"),
            Resolve(effort, PickRow()));
    }

    [Fact]
    public void Resolve_AFailingTrunksFix_RunsOnTheProjectsTrunkBugChoice_UnlessOverridden()
    {
        var issue = PickedIssue();
        issue.Project!.AutoHealBugModel = "fable";
        issue.Project!.AutoHealBugEffort = "max";

        Assert.Equal(
            new Dispatch.Resolution("fable", false, "max", ModelSources.Trunk, ModelSources.Trunk, null, null),
            Resolve(issue, PickRow(localModel: "alpha:1b"), level: LocalModelLevels.Require, fixesTrunk: true));

        issue.ModelOverride = "haiku";
        Assert.Equal(
            new Dispatch.Resolution("haiku", false, "max", ModelSources.Override, ModelSources.Trunk, null, null),
            Resolve(issue, PickRow(), fixesTrunk: true));
    }

    [Theory]
    [InlineData(LocalModelLevels.Require, "claude")]
    [InlineData(LocalModelLevels.Prefer, "ollama")]
    public void Resolve_ALocalRun_IgnoresBothPicks(int level, string agent) =>
        Assert.Equal(
            new Dispatch.Resolution("alpha:1b", true, "xhigh", ModelSources.Local, ModelSources.Row, null, null),
            Resolve(PickedIssue(), PickRow(localModel: "alpha:1b"), level: level, asker: ModelDeclaration.Of(["alpha:1b"], agent)));

    [Fact]
    public void Resolve_APreferringMoveThatFellBack_ReadsThePick() =>
        Assert.Equal(
            ("sonnet", ModelSources.Pick),
            Resolve(PickedIssue(), PickRow(localModel: "alpha:1b"), level: LocalModelLevels.Prefer,
                asker: ModelDeclaration.Of(["sonnet"], "claude")) is var r ? (r.Model, r.ModelFrom) : default);

    [Fact]
    public void Resolve_NoPlaybook_AnswersOnlyTheOverride()
    {
        Assert.Equal(
            new Dispatch.Resolution(null, false, null, ModelSources.Row, ModelSources.Row, null, null),
            Resolve(PickedIssue(), null, fixesTrunk: true));

        var issue = PickedIssue();
        issue.ModelOverride = "opus";
        issue.EffortOverride = "max";
        Assert.Equal(
            new Dispatch.Resolution("opus", false, "max", ModelSources.Override, ModelSources.Override, null, null),
            Resolve(issue, null));
    }

    private static bool PickedHeavy(EfHatchIssue issue, EfHatchPlaybook row, bool fixesTrunk = false) =>
        Dispatch.IsHeavy(issue, row, ModelBoard.Single(s => s.Id == 2), ModelBoard, LocalModelLevels.None, fixesTrunk);

    [Fact]
    public void IsHeavy_APickOfModelOrEffort_TakesTheWeightOff()
    {
        Assert.True(PickedHeavy(PickedIssue(null, null), PickRow(effort: "max")));
        Assert.False(PickedHeavy(PickedIssue("sonnet", null), PickRow(effort: "max")));
        Assert.False(PickedHeavy(PickedIssue(null, "high"), PickRow(effort: "max")));
    }

    [Fact]
    public void IsHeavy_AFailingTrunksFix_IsJudgedOnTheTrunkBugValues()
    {
        var issue = PickedIssue();
        issue.Project!.AutoHealBugModel = "opus";
        issue.Project!.AutoHealBugEffort = "max";

        Assert.False(PickedHeavy(issue, PickRow("sonnet", "low")));
        Assert.True(PickedHeavy(issue, PickRow("sonnet", "low"), fixesTrunk: true));
    }

    [Fact]
    public void ModelFold_JudgesThePickedModel_AndTheTrunkBugsOne()
    {
        var onlyOpus = ModelDeclaration.Of(["opus"], "claude");
        var breakdown = ModelBoard.Single(s => s.Id == 2);
        var issue = PickedIssue();
        issue.Project!.AutoHealBugModel = "opus";

        Assert.Equal(
            ModelFamilies.NotOffered("AER-7", "Breakdown", "sonnet", "claude"),
            Dispatch.ModelFold(issue, breakdown, PickRow(), onlyOpus, ModelBoard, false));
        Assert.Null(Dispatch.ModelFold(issue, breakdown, PickRow(), onlyOpus, ModelBoard, true));
    }

    [Fact]
    public void RefusalFold_JudgesThePickedModel_AndTheTrunkBugsOne()
    {
        var refusal = new RunnerRefusal("night", ["opus"]);
        var breakdown = ModelBoard.Single(s => s.Id == 2);
        var issue = PickedIssue();
        issue.Project!.AutoHealBugModel = "opus";

        Assert.Null(Dispatch.RefusalFold(issue, breakdown, PickRow(), refusal, ModelBoard, false));
        Assert.NotNull(Dispatch.RefusalFold(issue, breakdown, PickRow(), refusal, ModelBoard, true));
    }

    [Fact]
    public void PreferredElsewhere_AFailingTrunksFix_IsNeverLeftForALocalModel()
    {
        var cloud = ModelDeclaration.Of(["sonnet"], "claude");
        var row = PickRow(localModel: "alpha:1b");

        Assert.Equal("alpha:1b", Dispatch.PreferredElsewhere(PickedIssue(), row, LocalModelLevels.Prefer, cloud, false));
        Assert.Null(Dispatch.PreferredElsewhere(PickedIssue(), row, LocalModelLevels.Prefer, cloud, true));
    }

    // ---- IsHeavy: a row that spends a lot of the session window (HA-3560) ----

    private static bool Heavy(string? modelOverride, string playbookModel, string playbookEffort, string? effortOverride = null, string? localModel = null, int level = LocalModelLevels.None)
    {
        var issue = ModelIssue(modelOverride);
        issue.EffortOverride = effortOverride;
        var row = ModelRow(playbookModel, localModel);
        row.Effort = playbookEffort;
        return Dispatch.IsHeavy(issue, row, TodoColumn, ModelBoard, level, false);
    }

    [Theory]
    [InlineData("opus")]
    [InlineData("fable")]
    [InlineData("claude-opus-5")]
    [InlineData("claude-fable-5-2")]
    public void IsHeavy_AnOpusOrFableModelAtMax_IsHeavy(string model) =>
        Assert.True(Heavy(null, model, "max"));

    [Theory]
    [InlineData("sonnet")]
    [InlineData("haiku")]
    [InlineData("claude-sonnet-5-5")]
    [InlineData("claude-haiku-5-5")]
    [InlineData("gpt-opus-6")]
    public void IsHeavy_AnyOtherModel_IsNeverHeavy(string model) =>
        Assert.False(Heavy(null, model, "max"));

    [Theory]
    [InlineData("xhigh", true)]
    [InlineData("max", true)]
    [InlineData("high", false)]
    [InlineData("medium", false)]
    [InlineData("low", false)]
    public void IsHeavy_OnlyXhighAndMaxEffortCount(string effort, bool heavy) =>
        Assert.Equal(heavy, Heavy(null, "opus", effort));

    [Fact]
    public void IsHeavy_AnIssuesOwnModelAndEffort_BeatThePlaybooks()
    {
        Assert.True(Heavy("fable", "sonnet", "high", effortOverride: "max"));
        Assert.False(Heavy("sonnet", "opus", "max"));
        Assert.False(Heavy(null, "opus", "max", effortOverride: "low"));
    }

    [Fact]
    public void IsHeavy_ALocalModel_IsNeverHeavy() =>
        Assert.False(Heavy(null, "opus", "max", localModel: "alpha:1b", level: LocalModelLevels.Require));

    [Fact]
    public void IsHeavy_NoModelAtAll_IsNotHeavy() =>
        Assert.False(Dispatch.IsHeavy(ModelIssue(), new EfHatchPlaybook { FromStatusId = 1, ToStatusId = 2, Types = "", Shape = "any", Model = "", Effort = "max", CreatedAt = Now, UpdatedAt = Now }, TodoColumn, ModelBoard, LocalModelLevels.None, false));

    [Fact]
    public void ResolveModel_AnOverride_BeatsRequire() =>
        Assert.Equal(("opus", false), ResolveModel(ModelIssue("opus"), ModelRow("sonnet", "alpha:1b"), LocalModelLevels.Require));

    [Fact]
    public void ResolveModel_RequireWithARowLocalModel_ResolvesToIt() =>
        Assert.Equal(("alpha:1b", true), ResolveModel(ModelIssue(), ModelRow("sonnet", "alpha:1b"), LocalModelLevels.Require));

    [Fact]
    public void ResolveModel_RequireWithNoRowLocalModel_ResolvesToTheRowsModel()
    {
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), ModelRow("sonnet", null), LocalModelLevels.Require));
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), ModelRow("sonnet", "  "), LocalModelLevels.Require));
    }

    [Theory]
    [InlineData(LocalModelLevels.None)]
    [InlineData(LocalModelLevels.Prefer)]
    public void ResolveModel_NoneAndPrefer_LeaveTheRowsModel(int level) =>
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), ModelRow("sonnet", "alpha:1b"), level));

    [Fact]
    public void ResolveModel_NoPlaybook_NamesNoModel() =>
        Assert.Equal((null, false), ResolveModel(ModelIssue(), null, LocalModelLevels.Require));

    [Fact]
    public void ModelFold_ARequiredMove_OnACloudRunner_IsFoldedWithTheLocalRequiredSentence() =>
        Assert.Equal(
            ModelFamilies.LocalRequired("AER-7", "todo", "alpha:1b", "claude"),
            FoldRequired(ModelDeclaration.Of(["haiku", "sonnet"], "claude")));

    [Fact]
    public void ModelFold_ARequiredMove_OnARunnerListingTheId_IsNotFolded() =>
        Assert.Null(FoldRequired(ModelDeclaration.Of(["alpha:1b", "beta:2b"], "ollama")));

    [Fact]
    public void ModelFold_ARequiredMove_OnARunnerOfTheAgentLackingTheId_IsFoldedAsNotOffered() =>
        Assert.Equal(
            ModelFamilies.NotOffered("AER-7", "todo", "alpha:1b", "ollama"),
            FoldRequired(ModelDeclaration.Of(["beta:2b"], "ollama")));

    [Fact]
    public void ModelFold_WithoutRequire_IgnoresTheRowsLocalModel() =>
        Assert.Null(Dispatch.ModelFold(
            ModelIssue(), new EfHatchStatus { Name = "todo", SortOrder = 20 }, ModelRow("sonnet", "alpha:1b"),
            ModelDeclaration.Of(["haiku", "sonnet"], "claude"), ModelBoard, false, LocalModelLevels.Prefer));

    [Fact]
    public void RefusalFold_ARequiredMove_ReadsTheLocalModel()
    {
        var refusal = new RunnerRefusal("night", ["alpha:1b"]);
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        Assert.NotNull(Dispatch.RefusalFold(ModelIssue(), todo, ModelRow("sonnet", "alpha:1b"), refusal, ModelBoard, false, LocalModelLevels.Require));
        Assert.Null(Dispatch.RefusalFold(ModelIssue(), todo, ModelRow("sonnet", "alpha:1b"), refusal, ModelBoard, false));
    }

    // ---- A column rule: a runner that does not work the column is never handed a move out of it ----

    private static readonly IReadOnlyList<EfHatchStatus> RuleBoard =
    [
        new() { Id = 1, Name = "To Do", SortOrder = 10 },
        new() { Id = 2, Name = "Breakdown", SortOrder = 20 },
        new() { Id = 3, Name = "In Progress", SortOrder = 30 },
        new() { Id = 4, Name = "Testing", SortOrder = 40 },
        new() { Id = 5, Name = "In Review", SortOrder = 50 },
    ];

    private static string? ColumnFoldFrom(int fromId, string mode, params int[] ids) =>
        Dispatch.ColumnFold(ModelIssue(), RuleBoard.Single(s => s.Id == fromId), new RunnerRefusal("build-box", [], mode, ids), RuleBoard);

    [Fact]
    public void ColumnFold_Only_AListedColumnIsClear_AnUnlistedOneFoldsWithTheOnlySentence()
    {
        Assert.Null(ColumnFoldFrom(2, RunnerStatusMode.Only, 5, 2));
        Assert.Equal(
            "AER-7 in To Do is not worked by build-box - it works only Breakdown, In Review",
            ColumnFoldFrom(1, RunnerStatusMode.Only, 5, 2));
    }

    [Fact]
    public void ColumnFold_Except_AListedColumnFoldsWithTheExceptSentence_AnUnlistedOneIsClear()
    {
        Assert.Equal(
            "AER-7 in In Progress is not worked by build-box - it works every column except In Progress, Testing",
            ColumnFoldFrom(3, RunnerStatusMode.Except, 4, 3));
        Assert.Null(ColumnFoldFrom(1, RunnerStatusMode.Except, 4, 3));
    }

    [Fact]
    public void ColumnFold_All_ANullRefusal_AndNoStoredIds_FoldNothing()
    {
        Assert.Null(ColumnFoldFrom(3, RunnerStatusMode.All, 3));
        Assert.Null(Dispatch.ColumnFold(ModelIssue(), RuleBoard[0], null, RuleBoard));
        Assert.Null(Dispatch.ColumnFold(ModelIssue(), RuleBoard[0], new RunnerRefusal("build-box", []), RuleBoard));
        Assert.Null(ColumnFoldFrom(3, RunnerStatusMode.Except));
    }

    [Fact]
    public void ColumnFold_AnOnlyRuleWithNothingListed_WorksNoColumn() =>
        Assert.Equal(
            "AER-7 in To Do is not worked by build-box - it works no column",
            ColumnFoldFrom(1, RunnerStatusMode.Only));

    [Fact]
    public void ColumnFold_AnIdNamingNoColumn_ChangesNothing()
    {
        Assert.Null(ColumnFoldFrom(3, RunnerStatusMode.Except, 99));
        Assert.Equal(
            "AER-7 in To Do is not worked by build-box - it works only Breakdown",
            ColumnFoldFrom(1, RunnerStatusMode.Only, 99, 2));
        Assert.Equal(
            "AER-7 in To Do is not worked by build-box - it works no column",
            ColumnFoldFrom(1, RunnerStatusMode.Only, 99));
    }

    // ---- Signing: a project that allows only signed commits is not worked by a runner that has not said it signs ----

    private static EfHatchIssue SignedOnlyIssue(bool allowsUnsigned = false)
    {
        var issue = ModelIssue();
        issue.Project!.AllowsUnsignedCommits = allowsUnsigned;
        return issue;
    }

    private static string? SigningFoldFor(string? state, string? why = null, string runner = "build-box", bool allowsUnsigned = false) =>
        Dispatch.SigningFold(SignedOnlyIssue(allowsUnsigned), new SigningDeclaration(runner, state, why, true));

    [Fact]
    public void SigningFold_Off_SaysTheRunnerDoesNotSign() =>
        Assert.Equal("AER-7 allows only signed commits - build-box does not sign its commits", SigningFoldFor(RunnerSigning.Off));

    [Fact]
    public void SigningFold_Fails_SaysWhyInParentheses()
    {
        Assert.Equal(
            "AER-7 allows only signed commits - signing fails on build-box (gpg: signing failed: No pinentry)",
            SigningFoldFor(RunnerSigning.Fails, "gpg: signing failed: No pinentry"));
    }

    [Fact]
    public void SigningFold_FailsWithNoReason_HasNoParentheses()
    {
        Assert.Equal("AER-7 allows only signed commits - signing fails on build-box", SigningFoldFor(RunnerSigning.Fails));
        Assert.Equal("AER-7 allows only signed commits - signing fails on build-box", SigningFoldFor(RunnerSigning.Fails, "  "));
    }

    [Fact]
    public void SigningFold_NoAnswer_SaysTheRunnerHasNotSaid()
    {
        Assert.Equal("AER-7 allows only signed commits - build-box has not said whether it signs", SigningFoldFor(null));
        Assert.Equal("AER-7 allows only signed commits - build-box has not said whether it signs", SigningFoldFor("maybe"));
    }

    [Fact]
    public void SigningFold_ARunnerWithNoName_IsThisRunner() =>
        Assert.Equal("AER-7 allows only signed commits - this runner does not sign its commits", SigningFoldFor(RunnerSigning.Off, runner: ""));

    [Fact]
    public void SigningFold_Works_FoldsNothing() => Assert.Null(SigningFoldFor(RunnerSigning.Works));

    [Fact]
    public void SigningFold_AProjectThatAllowsUnsignedCommits_FoldsNothing()
    {
        Assert.Null(SigningFoldFor(RunnerSigning.Off, allowsUnsigned: true));
        Assert.Null(SigningFoldFor(RunnerSigning.Fails, "no", allowsUnsigned: true));
        Assert.Null(SigningFoldFor(null, allowsUnsigned: true));
    }

    [Fact]
    public void SigningFold_AnUnjudgedOrAbsentDeclaration_FoldsNothing()
    {
        Assert.Null(Dispatch.SigningFold(SignedOnlyIssue(), SigningDeclaration.Unjudged));
        Assert.Null(Dispatch.SigningFold(SignedOnlyIssue(), null));
    }

    // ---- Forge: a runner whose forge sign-in fails is not handed a move that ends in a pull request ----

    private static readonly EfHatchStatus BuildingColumn = new() { Id = 2, Name = "building", SortOrder = 30 };
    private static readonly EfHatchStatus ReviewColumn = new() { Id = 3, Name = "review", SortOrder = 40 };

    private static EfHatchIssue ForgeIssue(string type = "task", string? landing = null)
    {
        var issue = ModelIssue();
        issue.Type = type;
        if (landing is not null) issue.Project!.Landing = landing;
        return issue;
    }

    private static string? ForgeFoldFor(
        string? state, string? why = null, string runner = "build-box", EfHatchIssue? issue = null, EfHatchStatus? from = null,
        EfHatchStatus? to = null, bool hop = false, bool reviewBuild = false) =>
        Dispatch.ForgeFold(
            issue ?? ForgeIssue(), new ForgeDeclaration(runner, state, why), from ?? BuildingColumn, to ?? ReviewColumn, hop, reviewBuild,
            BuildingColumn, DependencyGate.None, FamilyGate.None);

    [Fact]
    public void ForgeFold_Fails_AStepOutOfImplementation_SaysItEndsInAPullRequest() =>
        Assert.Equal(
            "AER-7 ends in a pull request - build-box cannot reach its forge (gh said: not logged in)",
            ForgeFoldFor(RunnerForge.Fails, "not logged in"));

    [Fact]
    public void ForgeFold_Fails_BuildWorkInReview_SaysTheBuildCannotBeRead() =>
        Assert.Equal(
            "AER-7's failing build cannot be read by build-box - it cannot reach its forge (gh said: HTTP 401)",
            ForgeFoldFor(RunnerForge.Fails, "HTTP 401", from: ReviewColumn, to: ReviewColumn, reviewBuild: true));

    [Fact]
    public void ForgeFold_FailsWithNoReason_HasNoParentheses()
    {
        Assert.Equal("AER-7 ends in a pull request - build-box cannot reach its forge", ForgeFoldFor(RunnerForge.Fails));
        Assert.Equal("AER-7 ends in a pull request - build-box cannot reach its forge", ForgeFoldFor(RunnerForge.Fails, "  "));
        Assert.Equal(
            "AER-7's failing build cannot be read by build-box - it cannot reach its forge",
            ForgeFoldFor(RunnerForge.Fails, from: ReviewColumn, to: ReviewColumn, reviewBuild: true));
    }

    [Fact]
    public void ForgeFold_ARunnerWithNoName_IsThisRunner()
    {
        Assert.Equal("AER-7 ends in a pull request - this runner cannot reach its forge", ForgeFoldFor(RunnerForge.Fails, runner: ""));
        Assert.Equal(
            "AER-7's failing build cannot be read by this runner - it cannot reach its forge",
            ForgeFoldFor(RunnerForge.Fails, runner: "", from: ReviewColumn, to: ReviewColumn, reviewBuild: true));
    }

    [Fact]
    public void ForgeFold_WorksNoAnswerAWordOffTheListAndNoDeclaration_FoldNothing()
    {
        Assert.Null(ForgeFoldFor(RunnerForge.Works));
        Assert.Null(ForgeFoldFor(null));
        Assert.Null(ForgeFoldFor("maybe"));
        Assert.Null(Dispatch.ForgeFold(ForgeIssue(), ForgeDeclaration.Unjudged, BuildingColumn, ReviewColumn, false, false, BuildingColumn, DependencyGate.None, FamilyGate.None));
        Assert.Null(Dispatch.ForgeFold(ForgeIssue(), null, BuildingColumn, ReviewColumn, false, false, BuildingColumn, DependencyGate.None, FamilyGate.None));
    }

    [Fact]
    public void ForgeFold_AProjectThatLandsOnItsTrunk_FoldsNothing()
    {
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, issue: ForgeIssue(landing: Landings.Trunk)));
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, issue: ForgeIssue(landing: Landings.Trunk), from: ReviewColumn, to: ReviewColumn, reviewBuild: true));
    }

    [Fact]
    public void ForgeFold_AHop_NeverFolds() =>
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, hop: true));

    [Fact]
    public void ForgeFold_AnEpicOrAnAmbition_FoldsNothing()
    {
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, issue: ForgeIssue("epic")));
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, issue: ForgeIssue("ambition")));
    }

    [Fact]
    public void ForgeFold_AMoveLeftOfImplementation_OrWithNoColumnAfter_FoldsNothing()
    {
        var todo = new EfHatchStatus { Id = 1, Name = "todo", SortOrder = 20 };
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, from: todo, to: BuildingColumn));
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, from: ReviewColumn, to: new EfHatchStatus { Id = 4, Name = "merge", SortOrder = 50 }));
        Assert.Null(Dispatch.ForgeFold(
            ForgeIssue(), new ForgeDeclaration("build-box", RunnerForge.Fails, null), BuildingColumn, null, false, false,
            BuildingColumn, DependencyGate.None, FamilyGate.None));
    }

    [Fact]
    public void ForgeFold_AReviewSelfMove_FoldsOnlyWhileItIsBuildWork()
    {
        Assert.Null(ForgeFoldFor(RunnerForge.Fails, from: ReviewColumn, to: ReviewColumn, reviewBuild: false));
        Assert.NotNull(ForgeFoldFor(RunnerForge.Fails, from: ReviewColumn, to: ReviewColumn, reviewBuild: true));
    }

    // ---- A preferred local model: the asker that can run it gets it, and the rest are left for a free one ----

    private static readonly EfHatchStatus TodoColumn = new() { Name = "todo", SortOrder = 20 };

    [Fact]
    public void ResolveModel_Prefer_AnOllamaAskerListingTheId_ResolvesToIt() =>
        Assert.Equal(("alpha:1b", true), ResolveModel(
            ModelIssue(), ModelRow("sonnet", "alpha:1b"), LocalModelLevels.Prefer, ModelDeclaration.Of(["alpha:1b"], "ollama")));

    [Fact]
    public void ResolveModel_Prefer_ACloudAsker_AnAskerLackingTheId_OrNoAsker_ResolvesToTheRowsModel()
    {
        var row = ModelRow("sonnet", "alpha:1b");
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), row, LocalModelLevels.Prefer, ModelDeclaration.Of(["haiku", "sonnet"], "claude")));
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), row, LocalModelLevels.Prefer, ModelDeclaration.Of(["beta:2b"], "ollama")));
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), row, LocalModelLevels.Prefer, ModelDeclaration.Unjudged));
        Assert.Equal(("sonnet", false), ResolveModel(ModelIssue(), row, LocalModelLevels.Prefer));
    }

    [Fact]
    public void ResolveModel_Prefer_AnOverrideBeatsTheLocalModel() =>
        Assert.Equal(("opus", false), ResolveModel(
            ModelIssue("opus"), ModelRow("sonnet", "alpha:1b"), LocalModelLevels.Prefer, ModelDeclaration.Of(["alpha:1b"], "ollama")));

    [Fact]
    public void ModelFold_Prefer_WithAFreeRunner_FoldsACloudAskerWithTheLeftForSentence() =>
        Assert.Equal(
            ModelFamilies.LeftForLocal("AER-7", "todo", "gpu", "alpha:1b"),
            Dispatch.ModelFold(
                ModelIssue(), TodoColumn, ModelRow("sonnet", "alpha:1b"), ModelDeclaration.Of(["haiku", "sonnet"], "claude"),
                ModelBoard, false, LocalModelLevels.Prefer, ("gpu", "alpha:1b")));

    [Fact]
    public void ModelFold_Prefer_WithAFreeRunner_NeverFoldsAnOllamaAskerListingTheId() =>
        Assert.Null(Dispatch.ModelFold(
            ModelIssue(), TodoColumn, ModelRow("sonnet", "alpha:1b"), ModelDeclaration.Of(["alpha:1b"], "ollama"),
            ModelBoard, false, LocalModelLevels.Prefer, ("gpu", "alpha:1b")));

    [Fact]
    public void ModelFold_Prefer_WithNoFreeRunner_LeavesACloudAskerAlone() =>
        Assert.Null(Dispatch.ModelFold(
            ModelIssue(), TodoColumn, ModelRow("sonnet", "alpha:1b"), ModelDeclaration.Of(["haiku", "sonnet"], "claude"),
            ModelBoard, false, LocalModelLevels.Prefer));

    [Fact]
    public void LeftForPreferred_NamesTheRowItsColumnAndThePeer() =>
        Assert.Equal(
            "HA-12 in In Progress is left for build-box, which is preferred and free",
            ModelFamilies.LeftForPreferred("HA-12", "In Progress", "build-box"));

    [Fact]
    public async Task ScanAsync_AnAskerAndNoRunnerStore_FoldsNothingForAPreferredRunner()
    {
        var h = await NewAsync();
        await h.AddPlaybookAsync(h.Todo, h.InProgress, model: "sonnet");
        var issue = await h.FileAsync("task", "nobody to leave it for", h.Todo);

        var scan = await h.Dispatch.ScanAsync(
            new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default, asking: new RunnerAsking("someone", Now));

        Assert.Null(RowFor(scan, issue).Blocked);
    }

    [Fact]
    public void ModelFold_FreeRunner_IsReadOnlyAtPrefer_AndNeverAgainstAnOverride()
    {
        var cloud = ModelDeclaration.Of(["haiku", "sonnet"], "claude");
        Assert.Null(Dispatch.ModelFold(ModelIssue(), TodoColumn, ModelRow("sonnet", "alpha:1b"), cloud, ModelBoard, false, LocalModelLevels.None, ("gpu", "alpha:1b")));
        Assert.Null(Dispatch.ModelFold(ModelIssue("haiku"), TodoColumn, ModelRow("sonnet", "alpha:1b"), cloud, ModelBoard, false, LocalModelLevels.Prefer, ("gpu", "alpha:1b")));
    }

    [Theory]
    [InlineData(LocalModelLevels.Prefer, "alpha:1b", null, false, true)]
    [InlineData(LocalModelLevels.Prefer, "alpha:1b", null, true, false)]
    [InlineData(LocalModelLevels.Prefer, "alpha:1b", "opus", false, false)]
    [InlineData(LocalModelLevels.Prefer, null, null, false, false)]
    [InlineData(LocalModelLevels.Require, "alpha:1b", null, false, false)]
    [InlineData(LocalModelLevels.None, "alpha:1b", null, false, false)]
    public void FellBack_IsTrueOnlyForAPreferringMoveRunningOnTheRowsModel(int level, string? localModel, string? modelOverride, bool local, bool expected)
    {
        var from = local ? ModelSources.Local : modelOverride is not null ? ModelSources.Override : ModelSources.Row;

        Assert.Equal(expected, Dispatch.FellBack(ModelRow("sonnet", localModel), level, From(from)));
    }

    [Theory]
    [InlineData(ModelSources.Pick, true)]
    [InlineData(ModelSources.Trunk, false)]
    public void FellBack_APickStillFellBack_AndATrunkFixDidNot(string modelFrom, bool expected) =>
        Assert.Equal(expected, Dispatch.FellBack(ModelRow("sonnet", "alpha:1b"), LocalModelLevels.Prefer, From(modelFrom)));

    private static Dispatch.Resolution From(string modelFrom) =>
        new(null, modelFrom == ModelSources.Local, null, modelFrom, ModelSources.Row, null, null);

    [Fact]
    public void RunsLocally_NeedsAJudgedRunnerOfTheIdsAgentListingTheId()
    {
        Assert.True(Dispatch.RunsLocally(ModelDeclaration.Of(["alpha:1b"], "ollama"), "alpha:1b"));
        Assert.False(Dispatch.RunsLocally(ModelDeclaration.Of(["alpha:1b"], "claude"), "alpha:1b"));
        Assert.False(Dispatch.RunsLocally(ModelDeclaration.Of(["beta:2b"], "ollama"), "alpha:1b"));
        Assert.False(Dispatch.RunsLocally(ModelDeclaration.Of(["alpha:1b"], null), "alpha:1b"));
        Assert.False(Dispatch.RunsLocally(ModelDeclaration.Unjudged, "alpha:1b"));
        Assert.False(Dispatch.RunsLocally(null, "alpha:1b"));
    }

    // ---- The load and the fold ----

    /// <summary>
    /// <see cref="ScanLoad"/> is what every caller and every runner read alike -
    /// it holds no reference to one caller's own declaration, which
    /// <see cref="ScanDeclaration"/> carries instead. A type that crept into
    /// this list would be a load no peer's scan (HA-2797) could safely share.
    /// </summary>
    [Fact]
    public void ScanLoad_HoldsNoneOfACallersOwnDeclaration()
    {
        var forbidden = new[]
        {
            typeof(TagDeclaration), typeof(ModelDeclaration), typeof(HasDeclaration), typeof(SigningDeclaration),
            typeof(ForgeDeclaration), typeof(RunnerAsking), typeof(RunnerRefusal), typeof(RepositoryDeclaration),
        };

        var type = typeof(ScanLoad);
        var memberTypes = type.GetProperties().Select(p => p.PropertyType)
            .Concat(type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Select(f => f.FieldType))
            .Concat(type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType));

        foreach (var member in memberTypes)
            Assert.DoesNotContain(member, forbidden);
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, inbox, todo, doing, review, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var actors = new StubActorDirectory();

        return new Harness
        {
            Db = db,
            Options = options,
            Actors = actors,
            Dispatch = new Dispatch(db, actors, TestClaims.With(), time),
            ProjectId = project.Id,
            ProjectKey = project.Key,
            Inbox = inbox.Id,
            Todo = todo.Id,
            InProgress = doing.Id,
            Review = review.Id,
            Done = done.Id,
        };
    }
}
