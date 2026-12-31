using System.Security.Cryptography;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// A message that mentions the app, read as a ticket, and the ticket it files: in the room's project,
/// in the name of who wrote it, answered in the thread and marked done on the message. In memory, with
/// <see cref="FakeChatProvider"/>; nothing calls Slack.
/// </summary>
public class ChatMentionFilerTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private const string Origin = "https://hatch.example";
    internal const string Channel = "C1";

    // ---- reading the text ----

    [Theory]
    [InlineData("bug The page will not load", "work", "bug", "The page will not load")]
    [InlineData("Bug: the page will not load", "work", "bug", "The page will not load")]
    [InlineData("story - a list of runners", "story", null, "A list of runners")]
    [InlineData("type: bug\nThe page will not load", "bug", null, "The page will not load")]
    [InlineData("type: feature\nDark mode", "work", "feature", "Dark mode")]
    [InlineData("category: feature\nDark mode", "work", "feature", "Dark mode")]
    [InlineData("Dark mode\ncategory: bug", "work", "bug", "Dark mode")]
    [InlineData("type: story\ncategory: bug\nThe page will not load", "story", "bug", "The page will not load")]
    [InlineData("category: maybe\nDark mode", "work", null, "Category: maybe")]
    [InlineData(":beetle: The page will not load", "bug", null, "The page will not load")]
    [InlineData("🪲 The page will not load", "bug", null, "The page will not load")]
    [InlineData(":issue-epic: Billing", "epic", null, "Billing")]
    [InlineData("The page will not load", "work", null, "The page will not load")]
    [InlineData("A list of runners", "work", null, "A list of runners")]
    public void TheTypeIsTheFirstWord_OrItsEmoji_ElseAWorkTicket_AndBugIsACategory(string text, string type, string? category, string title)
    {
        var read = ChatFilingText.Read(text, ["HA"], "issue-{type}");

        Assert.Equal(type, read.Type);
        Assert.Equal(category, read.Category);
        Assert.Equal(title, read.Title);
        Assert.Equal("HA", read.ProjectKey);
    }

    [Theory]
    [InlineData("DEMO bug Login fails", "DEMO", "work")]
    [InlineData("bug demo: Login fails", "DEMO", "work")]
    [InlineData("DEMO story Login fails", "DEMO", "story")]
    [InlineData("ha: Login fails", "HA", "work")]
    [InlineData("HA Login fails", "HA", "work")]
    [InlineData("Login fails", null, "work")]
    public void ARoomWithSeveralProjects_TakesTheKeyFromTheFront_InEitherOrder(string text, string? key, string type)
    {
        var read = ChatFilingText.Read(text, ["DEMO", "HA"], null);

        Assert.Equal(key, read.ProjectKey);
        Assert.Equal(type, read.Type);
        Assert.Equal("Login fails", read.Title);
    }

    [Fact]
    public void TheFirstLineIsTheTitle_AndTheRestTheDescription()
    {
        var read = ChatFilingText.Read("bug The page will not load\nIt spins.\n\nThen it stops.", ["HA"], null);

        Assert.Equal("The page will not load", read.Title);
        Assert.Equal("It spins.\n\nThen it stops.", read.Description);
    }

    [Fact]
    public void ATitleTooLong_IsCut_AndTheWholeOfItIsTheDescription()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 100));

        var read = ChatFilingText.Read("bug " + words, ["HA"], null);

        Assert.True(read.Title.Length <= EfHatchIssue.MaxTitleLength);
        Assert.EndsWith("…", read.Title);
        Assert.Equal(words, read.Description);
    }

    [Fact]
    public void ATypeAlone_HasNoTitle()
    {
        Assert.Equal("", ChatFilingText.Read("bug", ["HA"], null).Title);
    }

    // ---- reading a request ----

    [Theory]
    [InlineData("new issue to push an empty commit", "work", null, "Push an empty commit", false)]
    [InlineData("new task post empty commit", "task", null, "Post empty commit", false)]
    [InlineData("create a MAP issue for the OP in this thread", "work", null, "", false)]
    [InlineData("make a MAP epic for the home page sample buttons", "epic", null, "The home page sample buttons", false)]
    [InlineData("please file a MAP bug: the export page is blank", "work", "bug", "The export page is blank", false)]
    [InlineData("QZ ticket for the lantern project - mark clashing tiles. ", "work", null, "Mark clashing tiles", false)]
    [InlineData("new MAP epic my description goes here", "epic", null, "My description goes here", false)]
    [InlineData("Add dark mode to the settings page", "work", null, "Add dark mode to the settings page", false)]
    [InlineData("The home page crashes on save", "work", null, "The home page crashes on save", false)]
    [InlineData("could you open a story about faster search", "story", null, "Faster search", false)]
    public void ARequest_IsTakenOff_AndTheWorkIsTheTitle(string text, string type, string? category, string title, bool guess)
    {
        var read = ChatFilingText.Read(text, ["HA", "MAP"], null);

        Assert.Equal(type, read.Type);
        Assert.Equal(category, read.Category);
        Assert.Equal(title, read.Title);
        Assert.Equal(guess, read.TitleIsGuess);
    }

    [Fact]
    public void ARequestNamesItsProject_AnywhereInIt()
    {
        Assert.Equal("MAP", ChatFilingText.Read("make a MAP epic for search", ["HA", "MAP"], null).ProjectKey);
    }

    [Fact]
    public void AGivenTitle_IsTheTitle_AndTheBulletsBecomeAList()
    {
        var text = "- create a new RKT ticket for “Lantern” project\n" +
            "title - “Clean up first run of Lantern” with these requirements:\n" +
            "• remove the time entries posted\n" +
            "• show larger images\n" +
            "    ◦ with minimal cropping";

        var read = ChatFilingText.Read(text, ["HA", "MAP"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal("Clean up first run of Lantern", read.Title);
        Assert.False(read.TitleIsGuess);
        Assert.Equal("- remove the time entries posted\n- show larger images\n      - with minimal cropping", read.Description);
    }

    [Theory]
    [InlineData("title: Faster search\nIt takes ten seconds.", "Faster search", "It takes ten seconds.")]
    [InlineData("new MAP task\ntitle is \"Faster search\" and more\ndetails in thread", "Faster search", "and more\ndetails in thread")]
    public void ATitleLine_GivesTheTitle(string text, string title, string description)
    {
        var read = ChatFilingText.Read(text, ["HA", "MAP"], null);

        Assert.Equal(title, read.Title);
        Assert.Equal(description, read.Description);
    }

    [Theory]
    [InlineData("title: Faster search\nIt takes ten seconds.", true)]
    [InlineData("new MAP task\ntitle is \"Faster search\" and more", true)]
    [InlineData("Faster search\nIt takes ten seconds.", false)]
    [InlineData("new task for the OP in this thread\nThe export button does nothing", false)]
    public void ATitle_IsGiven_OnlyWhereATitleLineSaidIt(string text, bool given)
    {
        Assert.Equal(given, ChatFilingText.Read(text, ["HA", "MAP"], null).TitleGiven);
    }

    [Fact]
    public void ATitleLine_TooLongForATitle_IsStillGiven()
    {
        var read = ChatFilingText.Read("title: " + string.Join(' ', Enumerable.Repeat("word", 80)), ["HA"], null);

        Assert.True(read.TitleGiven);
    }

    [Fact]
    public void AGuessedTitle_IsNeverGiven_EvenOnATitleLine()
    {
        var read = ChatFilingText.Read("title: the OP in this thread\nThe export is blank", ["HA"], null);

        Assert.Equal("The export is blank", read.Title);
        Assert.True(read.TitleIsGuess);
        Assert.False(read.TitleGiven);
    }

    [Fact]
    public void AThreadParentsTitleLine_IsGiven_AndItsPlainFirstLineIsNot()
    {
        Assert.True(ChatFilingText.Read("ticket this", ["HA"], null, Thread("title: Faster search\nIt is slow")).TitleGiven);
        Assert.False(ChatFilingText.Read("ticket this", ["HA"], null, Thread("Faster search\nIt is slow")).TitleGiven);
    }

    [Fact]
    public void AMentionsOwnTitleLine_IsGiven_WhateverTheThreadSays()
    {
        Assert.True(ChatFilingText.Read("title: Faster search", ["HA"], null, Thread("slow things")).TitleGiven);
        Assert.False(ChatFilingText.Read("Faster search", ["HA"], null, Thread("title: slow things")).TitleGiven);
    }

    [Fact]
    public void ARequestAlone_TakesItsTitleFromTheNextLine()
    {
        var read = ChatFilingText.Read("new bug\nThe export page is blank\nSince Tuesday.", ["HA"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal("bug", read.Category);
        Assert.Equal("The export page is blank", read.Title);
        Assert.Equal("Since Tuesday.", read.Description);
    }

    [Fact]
    public void ARequestWithNothingElse_HasNoTitle()
    {
        Assert.Equal("", ChatFilingText.Read("create a MAP ticket", ["HA", "MAP"], null).Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("help")]
    [InlineData("what can you do")]
    [InlineData("What can you do?")]
    [InlineData("how do I use this?")]
    [InlineData("hi!")]
    public void AQuestionToTheApp_IsHelp_NotATicket(string text)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.True(read.IsHelp);
        Assert.Equal("", read.Title);
    }

    [Theory]
    [InlineData("Can we add dark mode to settings?", "Add dark mode to settings")]
    [InlineData("we need to show the runner's name", "Show the runner's name")]
    [InlineData("Could someone please make search faster", "Make search faster")]
    [InlineData("Let's drop the old exporter, thanks!", "Drop the old exporter")]
    [InlineData("it would be nice to pin a ticket asap", "Pin a ticket")]
    [InlineData("*Faster search*", "Faster search")]
    [InlineData("We need text above the bottom row of buttons", "We need text above the bottom row of buttons")]
    [InlineData("Why is search slow?", "Why is search slow")]
    public void TheTitle_LosesTheAskingAroundIt(string text, string title)
    {
        Assert.Equal(title, ChatFilingText.Read(text, ["HA"], null).Title);
    }

    [Theory]
    [InlineData("file this as a bug\nLogin fails on Safari", "work", "bug", "Login fails on Safari")]
    [InlineData("Login fails on Safari, file it as a bug", "work", "bug", "Login fails on Safari")]
    [InlineData("Faster search - as a story", "story", null, "Faster search")]
    [InlineData("Faster search - as a task", "task", null, "Faster search")]
    [InlineData("Allow saving a draft as a task", "work", null, "Allow saving a draft as a task")]
    [InlineData("bug report: the export is blank", "work", "bug", "The export is blank")]
    [InlineData("feature request: dark mode", "work", "feature", "Dark mode")]
    [InlineData("a regression: search ignores case", "work", "bug", "Search ignores case")]
    [InlineData("a defect: search ignores case", "work", "bug", "Search ignores case")]
    [InlineData("new bugfix: search ignores case", "work", "bug", "Search ignores case")]
    [InlineData("an enhancement: dark mode", "work", "feature", "Dark mode")]
    [InlineData("new feature for exporting runs", "work", "feature", "Exporting runs")]
    [InlineData("Dark mode - as a feature", "work", "feature", "Dark mode")]
    [InlineData("Dark mode, file it as an enhancement", "work", "feature", "Dark mode")]
    [InlineData("Idea: a weekly digest", "brainstorm", null, "A weekly digest")]
    [InlineData("Feature flags are slow to load", "work", null, "Feature flags are slow to load")]
    [InlineData("Regression tests are slow", "work", null, "Regression tests are slow")]
    [InlineData("chore ticket to bump the base image", "task", null, "Bump the base image")]
    [InlineData("create a bug the export page is blank", "work", "bug", "The export page is blank")]
    [InlineData("create an epic Faster search", "epic", null, "Faster search")]
    [InlineData("create a story: faster search", "story", null, "Faster search")]
    [InlineData("new task for bumping the base image", "task", null, "Bumping the base image")]
    [InlineData("new story about runner names", "story", null, "Runner names")]
    [InlineData("new bug - login fails on Safari", "work", "bug", "Login fails on Safari")]
    [InlineData("Add a feature flag for search", "work", null, "Add a feature flag for search")]
    public void TheTypeAndTheCategory_AreHeard_InOtherWords(string text, string type, string? category, string title)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal(type, read.Type);
        Assert.Equal(category, read.Category);
        Assert.Equal(title, read.Title);
    }

    [Theory]
    [InlineData("The page will not load")]
    [InlineData("Login fails on Safari")]
    [InlineData("Search crashes on save")]
    [InlineData("Set up database failover")]
    [InlineData("Add a crash reporter")]
    public void ATypeIsNamed_NeverGuessedFromTheWords(string text)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal(text, read.Title);
    }

    [Theory]
    [InlineData("Add a task list to the sidebar")]
    [InlineData("Make the issue list sortable")]
    [InlineData("Add a new issue template")]
    [InlineData("Make the bug report form shorter")]
    [InlineData("Create the epic progress bar")]
    [InlineData("Issue templates for bugs")]
    [InlineData("Add a story picker to new tickets")]
    [InlineData("Let people file this as a bug")]
    [InlineData("Add an item to the menu")]
    [InlineData("Create a card for each runner")]
    public void ATypeWordInsideTheWork_IsNoRequest(string text)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal(text, read.Title);
        Assert.Equal("work", read.Type);
        Assert.Null(read.Category);
    }

    [Theory]
    [InlineData("make this work on phones")]
    [InlineData("Work queue is slow")]
    [InlineData("Make the work list sortable")]
    [InlineData("Work on the login page")]
    [InlineData("Add a way to work offline")]
    public void TheBareWordWork_IsJustAWord(string text)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal(char.ToUpperInvariant(text[0]) + text[1..], read.Title);
    }

    [Theory]
    [InlineData("type: work\nLogin is slow", "Login is slow")]
    [InlineData("file this as work", "")]
    [InlineData("work: split up search", "Split up search")]
    [InlineData("a work ticket for faster search", "Faster search")]
    [InlineData("create a work ticket for faster search", "Faster search")]
    [InlineData("work ticket: faster search", "Faster search")]
    public void WorkSaidAsAType_FilesAWorkTicket(string text, string title)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal(title, read.Title);
    }

    [Fact]
    public void TheMessageThatSaysAsWork_ButTitlesTheRest_FilesAWorkTicket()
    {
        var read = ChatFilingText.Read("Faster search, file this as work", ["HA"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal("Faster search", read.Title);
    }

    [Fact]
    public void TheWorkspacesOwnEmoji_StillNamesAWorkTicket()
    {
        var read = ChatFilingText.Read("🧩 faster search", ["HA"], null);

        Assert.Equal("work", read.Type);
        Assert.Equal("Faster search", read.Title);
    }

    [Theory]
    [InlineData("make an ha epic for faster search", "HA", "epic", "Faster search")]
    [InlineData("create a ha issue for faster search", "HA", "work", "Faster search")]
    [InlineData("map bug: search ignores case", "MAP", "work", "Search ignores case")]
    [InlineData("it crashes when saving", null, "work", "It crashes when saving")]
    public void AKeyInLowerCase_NamesTheProject_OnlyBeforeATypeOrAColon(string text, string? key, string type, string title)
    {
        var read = ChatFilingText.Read(text, ["HA", "MAP", "IT"], null);

        Assert.Equal(key, read.ProjectKey);
        Assert.Equal(type, read.Type);
        Assert.Equal(title, read.Title);
    }

    [Theory]
    [InlineData("new epic: when a draft is promoted, add it as a task", "epic", "When a draft is promoted, add it as a task")]
    [InlineData("new story - Update project: settings page copy", "story", "Update project: settings page copy")]
    [InlineData("new task\n• one\n• two", "task", "One")]
    [InlineData("new task \"Rename settings\" - with care", "task", "Rename settings")]
    public void TheWork_KeepsItsWords(string text, string type, string title)
    {
        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal(type, read.Type);
        Assert.Equal(title, read.Title);
    }

    [Theory]
    [InlineData("-")]
    [InlineData("please")]
    [InlineData("thanks!")]
    [InlineData("...")]
    [InlineData("new")]
    [InlineData("please create a")]
    [InlineData("file this")]
    [InlineData("ticket it")]
    public void AskingAlone_HasNoTitle(string text)
    {
        Assert.Equal("", ChatFilingText.Read(text, ["HA"], null).Title);
    }

    [Theory]
    [InlineData("new bug bounty page", "work", "Bounty page")]
    [InlineData("new story mode for the game", "story", "Mode for the game")]
    [InlineData("Open an issue with the vendor about rate limits", "work", "The vendor about rate limits")]
    public void ARequestReadLoosely_KeepsTheLineAsWritten_AtTheTopOfTheDescription(string text, string type, string title)
    {
        var read = ChatFilingText.Read(text + "\nMore below.", ["HA"], null);

        Assert.Equal(type, read.Type);
        Assert.Equal(title, read.Title);
        Assert.Equal($"> {text}\nMore below.", read.Description);
    }

    [Theory]
    [InlineData("new bug - login fails on Safari")]
    [InlineData("create a ticket for faster search")]
    [InlineData("bug: the page is blank")]
    public void ARequestWithAClearEnd_LeavesTheDescriptionAlone(string text)
    {
        Assert.Equal("", ChatFilingText.Read(text, ["HA"], null).Description);
    }

    [Fact]
    public void APointingTitle_WithNoThread_TakesTheLineBeneath_AsAGuess()
    {
        var read = ChatFilingText.Read("new task for the OP in this thread\nThe export button does nothing on Safari\nSince Tuesday.", ["HA"], null);

        Assert.Equal("task", read.Type);
        Assert.Equal("The export button does nothing on Safari", read.Title);
        Assert.True(read.TitleIsGuess);
        Assert.Equal("Since Tuesday.", read.Description);
    }

    [Theory]
    [InlineData("new bug, see #hatch-ops", "demo-garden", "DEMO")]
    [InlineData("new task tiles hatch too early", "demo-garden", "DEMO")]
    [InlineData("new task\nsame as Hatch last week", "demo-garden", "DEMO")]
    [InlineData("Fix the HA spacing on the board", "demo-garden", "DEMO")]
    [InlineData("an HA bug: the board is slow", "demo-garden", "HA")]
    public void ANameLowerDown_OrInAChannelMention_LosesToTheChannel(string text, string channel, string key)
    {
        var projects = new List<ChatProject> { new(1, "HA", "Hatch"), new(2, "DEMO", "Demo Garden") };

        Assert.Equal(key, ChatProjectChoice.Choose(text, projects, [], () => channel)?.Key);
    }

    [Fact]
    public void TypeAndProjectLines_AreReadAndDropped_AndADetailsLabelGoes()
    {
        var read = ChatFilingText.Read("Faster search\ntype: story\nproject: MAP\ndetails: it takes ten seconds", ["HA", "MAP"], null);

        Assert.Equal("story", read.Type);
        Assert.Equal("MAP", read.ProjectKey);
        Assert.Equal("Faster search", read.Title);
        Assert.Equal("it takes ten seconds", read.Description);
    }

    [Fact]
    public void ALongFirstLine_GivesItsFirstSentence_AndTheRestLeadsTheDescription()
    {
        var text = "Mark clashing tiles red. If two tiles are placed in the same column, mark both so the player knows to move one, and clear it once they do.\nThanks!";

        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal("Mark clashing tiles red", read.Title);
        Assert.Equal("If two tiles are placed in the same column, mark both so the player knows to move one, and clear it once they do.\nThanks!", read.Description);
    }

    [Fact]
    public void ALongFirstLineWithNoSentenceEnd_SplitsAtItsDash()
    {
        var text = "Sample buttons need a label - the row of buttons at the bottom of the home page shows features but nothing says that they are samples";

        var read = ChatFilingText.Read(text, ["HA"], null);

        Assert.Equal("Sample buttons need a label", read.Title);
        Assert.StartsWith("the row of buttons", read.Description);
    }

    // ---- reading a thread ----

    private static ChatThreadContext Thread(string parent, params (string Author, string Text)[] replies) =>
        new(new ChatThreadMessage("Pat", parent), replies.Select(r => new ChatThreadMessage(r.Author, r.Text)).ToList());

    [Theory]
    [InlineData("create a MAP issue for the OP in this thread", "work", null)]
    [InlineData("ticket this", "work", null)]
    [InlineData("MAP bug", "work", "bug")]
    [InlineData("file this as a bug", "work", "bug")]
    [InlineData("make this a bug", "work", "bug")]
    public void AMentionThatOnlyPoints_TakesTheThreadsFirstMessage(string text, string type, string? category)
    {
        var thread = Thread("The compare page breaks with one product\nIt needs two samples.", ("Sam", "same on mobile"));

        var read = ChatFilingText.Read(text, ["HA", "MAP"], null, thread);

        Assert.Equal("The compare page breaks with one product", read.Title);
        Assert.Equal(type, read.Type);
        Assert.Equal(category, read.Category);
        Assert.False(read.TitleIsGuess);
        Assert.Equal("It needs two samples.\n\nFrom the thread:\n\n> **Sam:** same on mobile", read.Description);
    }

    [Fact]
    public void AMentionWithItsOwnTitle_QuotesTheWholeThread_UnderItsOwnWords()
    {
        var thread = Thread("Haha now I'm just QAing this\n• it says something is not quite right", ("Sam", "needs to call out the tiles"));

        var read = ChatFilingText.Read("story Mark clashing tiles\nMake them red.", ["HA"], null, thread);

        Assert.Equal("story", read.Type);
        Assert.Equal("Mark clashing tiles", read.Title);
        Assert.Equal(
            "Make them red.\n\nFrom the thread:\n\n> **Pat:** Haha now I'm just QAing this\n> - it says something is not quite right\n\n> **Sam:** needs to call out the tiles",
            read.Description);
    }

    [Fact]
    public void AMentionsOwnTypeAndProject_WinOverTheThreads()
    {
        var read = ChatFilingText.Read("MAP task for this", ["HA", "MAP"], null, Thread("HA bug: the export is blank"));

        Assert.Equal("task", read.Type);
        Assert.Equal("MAP", read.ProjectKey);
        Assert.Equal("The export is blank", read.Title);
    }

    [Theory]
    [InlineData("bug: the export is blank", "work", "bug")]
    [InlineData("new feature: dark mode", "work", "feature")]
    [InlineData("type: bug\nthe export is blank", "bug", null)]
    [InlineData("the export is blank", "work", null)]
    public void AMentionThatOnlyPoints_TakesTheThreadsFirstMessagesCategory_AsItTakesItsType(string parent, string type, string? category)
    {
        var read = ChatFilingText.Read("ticket this", ["HA"], null, Thread(parent));

        Assert.Equal(type, read.Type);
        Assert.Equal(category, read.Category);
    }

    [Fact]
    public void AMentionsOwnCategory_WinsOverTheThreads()
    {
        var read = ChatFilingText.Read("new feature for this", ["HA"], null, Thread("bug: the export is blank"));

        Assert.Equal("feature", read.Category);
        Assert.Equal("The export is blank", read.Title);
    }

    [Fact]
    public void ALongThread_QuotesItsLatestReplies_AndCountsTheRest()
    {
        var replies = Enumerable.Range(1, ChatFilingText.MaxQuotedReplies + 5).Select(i => ("Sam", $"reply {i}")).ToArray();

        var read = ChatFilingText.Read("Faster search", ["HA"], null, Thread("search is slow", replies));

        Assert.Contains("_6 earlier messages not shown._", read.Description);
        Assert.DoesNotContain("reply 5\n", read.Description);
        Assert.EndsWith($"reply {ChatFilingText.MaxQuotedReplies + 5}", read.Description);
    }

    [Fact]
    public void APointingMention_WithNoThreadToRead_HasNoTitle()
    {
        Assert.Equal("", ChatFilingText.Read("ticket this", ["HA"], null).Title);
    }

    // ---- filing ----

    [Theory]
    [InlineData("bug The page will not load", "work", Categories.Bug)]
    [InlineData("new feature: dark mode", "work", Categories.Feature)]
    [InlineData("type: bug\nThe page will not load", "bug", Categories.Bug)]
    [InlineData("type: bug\ncategory: feature\nThe page will not load", "bug", Categories.Feature)]
    [InlineData("A list of runners", "work", Categories.None)]
    [InlineData("story A list of runners", "story", Categories.None)]
    public async Task AMentionsTicket_IsFiledInTheCategoryItNamed_AndABugTypeIsABug(string text, string type, int category)
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said(text), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(type, issue.Type);
        Assert.Equal(category, issue.Category);
    }

    [Fact]
    public async Task AMention_FilesATicket_RepliesInTheThread_AndMarksTheMessage()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load\nIt spins."), default);

        var issue = await t.Db.Issues.SingleAsync(i => i.Number == 1);
        Assert.Equal("bug", issue.Type);
        Assert.Equal("The page will not load", issue.Title);
        Assert.Equal("It spins.", issue.Description);
        Assert.Equal("Ada", issue.CreatedBy);
        Assert.Equal("Ada", issue.DescriptionWrittenBy);
        Assert.Equal(ActorKind.Person, issue.DescriptionWrittenByKind);
        Assert.Equal(t.Backlog, issue.StatusId);
        Assert.Single(await t.Db.IssueEvents.Where(e => e.IssueId == issue.Id && e.Kind == EfHatchIssueEvent.Created && e.Actor == "Ada").ToListAsync());

        var (token, channel, thread, content) = Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal(FakeChatProvider.AcmeToken, token);
        Assert.Equal(Channel, channel);
        Assert.Equal("1.5", thread);
        Assert.StartsWith("created 🪲 bug *<https://hatch.example/issues/HA-1|HA-1> The page will not load*", SlackChatProvider.Format(content));

        Assert.Equal(
            [(FakeChatProvider.AcmeToken, Channel, "1.5", ChatMentionFiler.FiledReaction), (FakeChatProvider.AcmeToken, Channel, "1.5", "beetle")],
            t.Provider.Reactions);
    }

    [Fact]
    public async Task AWorkspaceWithItsOwnEmoji_ReactsWithIt_AfterTheCheck()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");

        await t.Filer.HandleAsync(t.Workspace, Said("story A list of runners"), default);

        Assert.Equal([ChatMentionFiler.FiledReaction, "issue-story"], t.Provider.Reactions.Select(r => r.Name));
    }

    [Fact]
    public async Task WhereTheServiceKnowsNotTheWorkspacesEmoji_ReactsWithTheStandardOne()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");
        t.Provider.ReactScript = n => n == "issue-bug" ? ChatReactOutcome.UnknownName : ChatReactOutcome.Done;

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load"), default);

        Assert.Equal([ChatMentionFiler.FiledReaction, "issue-bug", "beetle"], t.Provider.Reactions.Select(r => r.Name));
    }

    [Fact]
    public async Task AnyOtherRefusalOfTheWorkspacesEmoji_IsNotRetried_AndTheTicketStands()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");
        t.Provider.ReactScript = n => n == "issue-bug" ? ChatReactOutcome.Refused : ChatReactOutcome.Done;

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load"), default);

        Assert.Equal([ChatMentionFiler.FiledReaction, "issue-bug"], t.Provider.Reactions.Select(r => r.Name));
        Assert.Single(await t.Db.Issues.ToListAsync());
        Assert.Single(t.Provider.ThreadPosts);
    }

    [Fact]
    public async Task AFiling_KeepsTheMessageTheTypeAndTheEmojiThatWentOn_ForAPressToSwap()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load"), default);

        var row = await t.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("1.5", "bug", "beetle"), (row.FiledMessageId, row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task AFiling_KeepsTheWorkspacesOwnEmoji_AndTheStandardOneWhereItWasTheFallback()
    {
        var own = await NewAsync(typeEmoji: "issue-{type}");
        await own.Filer.HandleAsync(own.Workspace, Said("story A list of runners"), default);
        Assert.Equal("issue-story", (await own.Db.ChatFilingReplies.SingleAsync()).ReactedName);

        var fallback = await NewAsync(typeEmoji: "issue-{type}");
        fallback.Provider.ReactScript = n => n == "issue-bug" ? ChatReactOutcome.UnknownName : ChatReactOutcome.Done;
        await fallback.Filer.HandleAsync(fallback.Workspace, Said("type: bug\nThe page will not load"), default);
        var row = await fallback.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("bug", "beetle"), (row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task AFilingWhereTheEmojiWasRefused_StillKeepsWhatWasTried_SoItIsNotTriedAgain()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");
        t.Provider.ReactScript = n => n == "issue-bug" ? ChatReactOutcome.Refused : ChatReactOutcome.Done;

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load"), default);

        var row = await t.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("bug", "issue-bug"), (row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task AFiledAsk_KeepsTheMessageTheTypeAndTheEmojiOnItsOwnRow()
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load"), default);
        var ask = await t.Db.ChatFilingReplies.SingleAsync();
        Assert.Null(ask.FiledMessageId);

        var press = new ChatPress("U1", ask.ChannelId, ask.MessageId, "hatch.fix:project:" + t.Ha, null, "https://chat.example.test/reply");
        Assert.True(await t.Filer.FileFromAskAsync(t.Workspace, press, t.Ha, default));

        var row = await t.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal(("1.5", "bug", "beetle"), (row.FiledMessageId, row.ReactedType, row.ReactedName));
    }

    [Fact]
    public async Task AStandardEmojiRefused_IsAskedOnce()
    {
        var t = await NewAsync();
        t.Provider.ReactScript = n => n == "beetle" ? ChatReactOutcome.UnknownName : ChatReactOutcome.Done;

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load"), default);

        Assert.Equal([ChatMentionFiler.FiledReaction, "beetle"], t.Provider.Reactions.Select(r => r.Name));
        Assert.Single(await t.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task AWorkspaceWithItsOwnEmoji_RepliesWithIt()
    {
        var t = await NewAsync(typeEmoji: "issue-{type}");

        await t.Filer.HandleAsync(t.Workspace, Said("story A list of runners"), default);

        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.StartsWith("created :issue-story: *<https://hatch.example/issues/HA-1|HA-1> A list of runners*", SlackChatProvider.Format(content));
    }

    [Fact]
    public async Task AMemberWithNoLink_FilesInTheirOwnName_AndOthersMentionedAreNamed()
    {
        var t = await NewAsync();
        t.Provider.Members[FakeChatProvider.AcmeToken] = [new ChatMember("U9", "Grace Hopper", "grace"), new ChatMember("U2", "Linus", null)];

        await t.Filer.HandleAsync(t.Workspace, Said("Ask @U2 about it", member: "U9", members: ["U2"]), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("grace", issue.CreatedBy);
        Assert.Equal("Ask @Linus about it", issue.Title);
        Assert.Equal("work", issue.Type);
    }

    [Fact]
    public async Task AMemberTheServiceCannotName_IsSomebody()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("Ask about it", member: "U404"), default);

        Assert.Equal(ChatMentionFiler.Somebody, (await t.Db.Issues.SingleAsync()).CreatedBy);
    }

    [Fact]
    public async Task ARoomWithSeveralProjects_AsksWhichOne_AndFilesNothing()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("Which project is it for?", content.Title);
        Assert.Contains("DEMO or HA", content.Body);
        Assert.Empty(t.Provider.Reactions);
    }

    [Fact]
    public async Task ARoomWithSeveralProjects_FilesInTheOneNamed()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("DEMO bug The page will not load"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(t.Demo, issue.ProjectId);
        Assert.Contains("DEMO-1", SlackChatProvider.Format(Assert.Single(t.Provider.ThreadPosts).Content));
    }

    [Fact]
    public async Task AChannelThatIsNoRoom_FilesToo_InTheWorkspacesOneProject()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("type: bug\nThe page will not load") with { ChannelId = "C404" }, default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("The page will not load", issue.Title);
        Assert.Equal(
            [(FakeChatProvider.AcmeToken, "C404", "1.5", ChatMentionFiler.FiledReaction), (FakeChatProvider.AcmeToken, "C404", "1.5", "beetle")],
            t.Provider.Reactions);
    }

    [Fact]
    public async Task AChannelThatIsNoRoom_FilesInTheProjectItIsNamedFor()
    {
        var t = await NewAsync(secondProject: true);
        t.Provider.Channels[FakeChatProvider.AcmeToken] = [new ChatChannel("C404", "demo-bugs", false, true)];

        await t.Filer.HandleAsync(t.Workspace, Said("The page will not load") with { ChannelId = "C404" }, default);

        Assert.Equal(t.Demo, (await t.Db.Issues.SingleAsync()).ProjectId);
    }

    [Fact]
    public async Task AKeyAnywhereInTheMessage_ChoosesTheProject_AndTheChannelIsAskedOnce()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("please file a DEMO bug: the page will not load"), default);

        Assert.Equal(t.Demo, (await t.Db.Issues.SingleAsync()).ProjectId);
        Assert.Single(t.Provider.ChannelLookups);
    }

    // ---- the eight real requests ----

    /// <summary>
    /// The original requests are not kept on HA-3564, so these stand in for them: the first four are
    /// the rewordings on HA-3566, and the last four come from the first table of
    /// <see cref="ARequest_IsTakenOff_AndTheWorkIsTheTitle"/>. Every name is made up. Each is filed with
    /// HA, MAP and RKT bound. A null <paramref name="key"/> means Quacker asks which project, and files
    /// when HA is pressed.
    /// </summary>
    [Theory]
    [InlineData("new issue to push an empty commit", "all-company", null, null,
        null, "work", "Push an empty commit", false)]
    [InlineData("- create a new RKT ticket for “Lantern” project\ntitle - “Clean up first run of Lantern” with these requirements:\n• show larger images",
        null, null, null,
        "RKT", "work", "Clean up first run of Lantern", false)]
    [InlineData("create a MAP issue for the OP in this thread", null, null, "The export page is blank",
        "MAP", "work", "The export page is blank", false)]
    [InlineData("QZ ticket for the lantern project - mark clashing tiles. ", "rocket-cannon-club", null, null,
        "RKT", "work", "Mark clashing tiles", false)]
    [InlineData("new task post empty commit", null, "HA", null,
        "HA", "task", "Post empty commit", false)]
    [InlineData("make a MAP epic for the home page sample buttons", "rocket-cannon-club", null, null,
        "MAP", "epic", "The home page sample buttons", false)]
    [InlineData("new MAP epic my description goes here", null, null, null,
        "MAP", "epic", "My description goes here", false)]
    [InlineData("please file a MAP bug: the export page is blank", null, null, null,
        "MAP", "work", "The export page is blank", false)]
    public async Task EachRealRequest_IsFiledAsMeant(
        string text, string? channelName, string? roomCarries, string? threadParent,
        string? key, string type, string title, bool guess)
    {
        var t = await NewAsync(roomCarries: roomCarries);
        var seed = new ChatOutboxSeed(t.Db, Now);
        foreach (var (projectKey, name) in new[] { ("MAP", "Mapmaker"), ("RKT", "Rocket Cannon Club") })
        {
            var id = await seed.ProjectAsync(projectKey);
            (await t.Db.Projects.SingleAsync(p => p.Id == id)).Name = name;
            t.Db.ChatWorkspaceProjects.Add(new EfHatchChatWorkspaceProject { WorkspaceId = t.Workspace, ProjectId = id, CreatedAt = Now });
        }
        await t.Db.SaveChangesAsync();

        var mention = Said(text);
        if (threadParent is not null)
        {
            mention = InThread(text);
            t.Provider.Threads[$"{Channel}:1.1"] = ChatThreadRead.Of(Post("U2", threadParent), []);
        }
        if (channelName is not null)
        {
            t.Provider.Channels[FakeChatProvider.AcmeToken] = [new ChatChannel("C404", channelName, false, true)];
            mention = mention with { ChannelId = "C404" };
        }

        await t.Filer.HandleAsync(t.Workspace, mention, default);

        if (key is null)
        {
            Assert.Empty(await t.Db.Issues.ToListAsync());
            Assert.Equal("Which project is it for?", Assert.Single(t.Provider.ThreadPosts).Content.Title);
            var ask = await t.Db.ChatFilingReplies.SingleAsync();
            var press = new ChatPress("U1", ask.ChannelId, ask.MessageId, "hatch.fix:ask:" + t.Ha, null, "https://chat.example.test/reply");
            Assert.True(await t.Filer.FileFromAskAsync(t.Workspace, press, t.Ha, default));
        }

        var issue = await t.Db.Issues.Include(i => i.Project).SingleAsync();
        Assert.Equal(key ?? "HA", issue.Project!.Key);
        Assert.Equal(type, issue.Type);
        Assert.Equal(title, issue.Title);
        Assert.Equal(guess, issue.TitleStandIn);
    }

    // ---- where the ticket came from ----

    [Theory]
    [InlineData("C404", "demo-bugs", "demo-bugs")]
    [InlineData(Channel, "renamed-since", "renamed-since")]
    [InlineData(Channel, null, Channel)]
    [InlineData("C404", null, null)]
    public async Task ATicket_KeepsTheServiceAndTheChannelItWasFiledFrom(string channelId, string? serviceName, string? expected)
    {
        var t = await NewAsync(secondProject: true);
        if (serviceName is not null)
            t.Provider.Channels[FakeChatProvider.AcmeToken] = [new ChatChannel(channelId, serviceName, false, true)];

        await t.Filer.HandleAsync(t.Workspace, Said("DEMO bug The page will not load") with { ChannelId = channelId }, default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal((await t.Db.ChatWorkspaces.SingleAsync()).Provider, issue.ChatProvider);
        Assert.Equal(expected, issue.ChatChannelName);
        Assert.Single(t.Provider.ChannelLookups);
    }

    [Fact]
    public async Task AChannelAskedForTheProject_IsNotAskedAgainForTheTicket()
    {
        var t = await NewAsync(secondProject: true);
        t.Provider.Channels[FakeChatProvider.AcmeToken] = [new ChatChannel("C404", "demo-bugs", false, true)];

        await t.Filer.HandleAsync(t.Workspace, Said("The page will not load") with { ChannelId = "C404" }, default);

        Assert.Equal("demo-bugs", (await t.Db.Issues.SingleAsync()).ChatChannelName);
        Assert.Single(t.Provider.ChannelLookups);
    }

    [Fact]
    public async Task AProjectsName_ChoosesIt()
    {
        var t = await NewAsync(secondProject: true);
        (await t.Db.Projects.SingleAsync(p => p.Id == t.Demo)).Name = "Demo Garden";
        await t.Db.SaveChangesAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("the demo garden page will not load"), default);

        Assert.Equal(t.Demo, (await t.Db.Issues.SingleAsync()).ProjectId);
    }

    [Fact]
    public async Task ARoomThatCarriesOneProject_FilesThere_WhenNothingElseSays()
    {
        var t = await NewAsync(secondProject: true, roomCarries: "DEMO");

        await t.Filer.HandleAsync(t.Workspace, Said("The page will not load"), default);

        Assert.Equal(t.Demo, (await t.Db.Issues.SingleAsync()).ProjectId);
    }

    [Fact]
    public async Task ARoomThatCarriesOneProject_StillFilesInAnotherTheMessageNames()
    {
        var t = await NewAsync(secondProject: true, roomCarries: "DEMO");

        await t.Filer.HandleAsync(t.Workspace, Said("an HA bug: the page will not load"), default);

        Assert.NotEqual(t.Demo, (await t.Db.Issues.SingleAsync()).ProjectId);
    }

    [Fact]
    public async Task AWorkspaceWithNoProjectBound_IsToldSo_AndFilesNothing()
    {
        var t = await NewAsync();
        t.Db.ChatWorkspaceProjects.RemoveRange(t.Db.ChatWorkspaceProjects);
        await t.Db.SaveChangesAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("The page will not load"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.StartsWith("No project is bound", Assert.Single(t.Provider.ThreadPosts).Content.Title);
    }

    // ---- choosing the project ----

    private static readonly ChatProject Ha = new(1, "HA", "Hatch");
    private static readonly ChatProject Rkt = new(2, "RKT", "Rocket Cannon Club");
    private static readonly ChatProject Map = new(3, "MAP", "Mapmaker");
    private static readonly IReadOnlyList<ChatProject> Bound = [Ha, Rkt, Map];

    [Theory]
    [InlineData("create a MAP issue for the OP in this thread", "MAP")]
    [InlineData("make a MAP epic for the home page", "MAP")]
    [InlineData("the mapmaker home page is blank", "MAP")]
    [InlineData("Rocket Cannon Club: the eggs need marking", "RKT")]
    [InlineData("a MAP page that says hatch", "HA")]
    [InlineData("file this in MAP please", "MAP")]
    [InlineData("MAP: the page is blank", "MAP")]
    [InlineData("Fix the MAP spacing", null)]
    [InlineData("like HA-12, the page is blank", null)]
    [InlineData("a map page", null)]
    [InlineData("a MAP work ticket for the page", "MAP")]
    [InlineData("a MAP work queue", null)]
    [InlineData("QZ ticket for the clutch project", null)]
    public void TheMessage_NamesAProject_ByKeyThenByName(string text, string? key)
    {
        Assert.Equal(key, ChatProjectChoice.Named(text, Bound)?.Key);
    }

    [Theory]
    [InlineData("hatch", "HA")]
    [InlineData("hatch-asdf", "HA")]
    [InlineData("#ha-blockers", "HA")]
    [InlineData("rocket-cannon-club", "RKT")]
    [InlineData("rkt-blockers", "RKT")]
    [InlineData("mapmaker", "MAP")]
    [InlineData("all-company", null)]
    [InlineData("", null)]
    public void TheChannelsName_NamesAProject_DroppingWordsFromTheEnd(string channel, string? key)
    {
        Assert.Equal(key, ChatProjectChoice.FromChannel(channel, Bound)?.Key);
    }

    [Fact]
    public void TwoProjectsMatchingTheSameChannel_IsNoMatch()
    {
        IReadOnlyList<ChatProject> both = [new(1, "WEB", "Site"), new(2, "SITE", "Web")];

        Assert.Null(ChatProjectChoice.FromChannel("web", both));
    }

    [Fact]
    public void TheChannelIsAskedOnlyWhenTheMessageWritesNoKey()
    {
        var asked = 0;

        var chosen = ChatProjectChoice.Choose("a MAP bug", Bound, [], () => { asked++; return "hatch"; });

        Assert.Equal("MAP", chosen?.Key);
        Assert.Equal(0, asked);
    }

    [Fact]
    public void TheRoomsOneProject_IsTheLastResort()
    {
        Assert.Equal("RKT", ChatProjectChoice.Choose("a bug", Bound, [Rkt], () => "all-company")?.Key);
        Assert.Null(ChatProjectChoice.Choose("a bug", Bound, [Rkt, Map], () => "all-company"));
    }

    [Fact]
    public async Task AQuestion_IsAnswered_BeforeAnyProjectIsAskedFor()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("what can you do?"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Equal("I file tickets.", Assert.Single(t.Provider.ThreadPosts).Content.Title);
    }

    [Fact]
    public async Task AMentionWithNoTitle_AsksForOne_AndFilesNothing()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("bug"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        Assert.Equal("What should the ticket say?", Assert.Single(t.Provider.ThreadPosts).Content.Title);
    }

    [Fact]
    public async Task WithNoColumnMarkedForFiling_TheTicketGoesLeftmost()
    {
        var t = await NewAsync(agentFiles: false);

        await t.Filer.HandleAsync(t.Workspace, Said("A thing"), default);

        Assert.Equal(t.Leftmost, (await t.Db.Issues.SingleAsync()).StatusId);
    }

    [Fact]
    public async Task AColumnTheWorkspaceChose_WinsOverTheOneMarkedForFiling()
    {
        var t = await NewAsync();
        (await t.Db.ChatWorkspaces.SingleAsync()).FilingStatusId = t.Leftmost;
        await t.Db.SaveChangesAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("A thing"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(t.Leftmost, issue.StatusId);
        Assert.Equal(t.Leftmost, (await t.Db.ChatFiledThreads.SingleAsync()).StatusId);
    }

    [Fact]
    public async Task WithNoColumnChosen_TheColumnMarkedForFilingIsUsed()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("A thing"), default);

        Assert.Equal(t.Backlog, (await t.Db.Issues.SingleAsync()).StatusId);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("deferred")]
    [InlineData("deleted")]
    public async Task AChosenColumn_ThatCanNoLongerBeOne_FallsBackToTheMarkedColumn(string why)
    {
        var t = await NewAsync();
        var chosen = new EfHatchStatus { Name = "Chosen", SortOrder = 20, IsTerminal = why == "done", IsDeferred = why == "deferred" };
        t.Db.Statuses.Add(chosen);
        await t.Db.SaveChangesAsync();
        (await t.Db.ChatWorkspaces.SingleAsync()).FilingStatusId = chosen.Id;
        if (why == "deleted") t.Db.Statuses.Remove(chosen);
        await t.Db.SaveChangesAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("A thing"), default);

        Assert.Equal(t.Backlog, (await t.Db.Issues.SingleAsync()).StatusId);
    }

    [Fact]
    public async Task AChosenColumn_IsUsedWhenAnAskIsPressed_AsWellAsOnAMention()
    {
        var t = await NewAsync(secondProject: true);
        (await t.Db.ChatWorkspaces.SingleAsync()).FilingStatusId = t.Leftmost;
        await t.Db.SaveChangesAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);
        var ask = await t.Db.ChatFilingReplies.SingleAsync();

        var press = new ChatPress("U1", ask.ChannelId, ask.MessageId, "hatch.fix:project:" + t.Ha, null, "https://chat.example.test/reply");
        Assert.True(await t.Filer.FileFromAskAsync(t.Workspace, press, t.Ha, default));

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(t.Leftmost, issue.StatusId);
        Assert.NotNull(issue.ChatProvider);
        Assert.Equal(Channel, issue.ChatChannelName);
    }

    [Fact]
    public async Task APlainMention_IsTitledForRewriting_AndIsNoStandIn()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(TitleLevels.Rewrite, issue.TitleLevel);
        Assert.False(issue.TitleStandIn);
    }

    [Fact]
    public async Task AGuessedTitle_IsRewritable_AndMarkedAsAStandIn()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("new task for the OP in this thread\nThe export button does nothing on Safari"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(TitleLevels.Rewrite, issue.TitleLevel);
        Assert.True(issue.TitleStandIn);
    }

    [Fact]
    public async Task ATitleLine_IsTitledForTidying_AndIsNoStandIn()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("task\ntitle: Faster search"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("Faster search", issue.Title);
        Assert.Equal(TitleLevels.Tidy, issue.TitleLevel);
        Assert.False(issue.TitleStandIn);
    }

    [Fact]
    public async Task ATitleLine_InTheThreadsFirstMessage_IsTitledForTidying()
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", "bug\ntitle: The export page is blank"), []));

        await t.Filer.HandleAsync(t.Workspace, InThread("ticket this"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("The export page is blank", issue.Title);
        Assert.Equal(TitleLevels.Tidy, issue.TitleLevel);
    }

    [Fact]
    public async Task TheNextTicket_TakesTheNextNumber()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("One"), default);
        await t.Filer.HandleAsync(t.Workspace, Said("Two"), default);

        Assert.Equal([1, 2], await t.Db.Issues.OrderBy(i => i.Number).Select(i => i.Number).ToListAsync());
    }

    // ---- a mention inside a thread ----

    private const string Link = "https://chat.example.test/archives/C1/p11";

    private static ChatMention InThread(string text) => Said(text) with { MessageId = "1.9", ThreadId = "1.1" };

    private static ChatThreadPost Post(string author, string text, params string[] members) => new(author, text, members, []);

    private static async Task<Theatre> WithThreadAsync(ChatThreadRead read)
    {
        var t = await NewAsync();
        t.Provider.Threads[$"{Channel}:1.1"] = read;
        t.Provider.Permalinks[$"{Channel}:1.1"] = Link;
        t.Provider.Members[FakeChatProvider.AcmeToken] =
        [
            new ChatMember("U2", "Grace Hopper", "grace"),
            new ChatMember("U3", "Alan Turing", null),
        ];
        return t;
    }

    [Fact]
    public async Task TicketThis_InAThread_TakesTheFirstMessage_NamesThePeople_AndLinksBack()
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(
            Post("U2", "type: bug\nThe export page is blank\nAsk @U3.", "U3"),
            [Post("U3", "It does it for @U2 too", "U2"), Post("", "and on a phone")]));

        await t.Filer.HandleAsync(t.Workspace, InThread("ticket this") with { AppMemberId = "UBOT" }, default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("The export page is blank", issue.Title);
        Assert.Equal("bug", issue.Type);
        Assert.StartsWith("Ask @Alan Turing.", issue.Description);
        Assert.Contains("> **Alan Turing:** It does it for @grace too", issue.Description);
        Assert.Contains("> **Somebody:** and on a phone", issue.Description);
        Assert.EndsWith("\n\n" + Link, issue.Description);
        Assert.Equal((FakeChatProvider.AcmeToken, Channel, "1.1", "1.9", "UBOT"), Assert.Single(t.Provider.ThreadReads));
        Assert.Null(Assert.Single(t.Provider.ThreadPosts).Content.Body);
    }

    [Fact]
    public async Task AMentionWithItsOwnTitle_InAThread_QuotesTheFirstMessageToo()
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", "The export page is blank"), []));

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix the export"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("Fix the export", issue.Title);
        Assert.Equal($"From the thread:\n\n> **grace:** The export page is blank\n\n{Link}", issue.Description);
    }

    [Fact]
    public async Task ALongThread_LooksUpOnlyThoseItQuotes_AndCountsTheRest()
    {
        var replies = Enumerable.Range(1, ChatFilingText.MaxQuotedReplies + 3)
            .Select(i => Post(i <= 3 ? "U3" : "U2", $"reply {i}"))
            .ToList();
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", "The export page is blank"), replies));

        await t.Filer.HandleAsync(t.Workspace, InThread("ticket this"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Contains("_3 earlier messages not shown._", issue.Description);
        Assert.DoesNotContain(t.Provider.MemberLookups, l => l.MemberId == "U3");
        Assert.Single(t.Provider.MemberLookups, l => l.MemberId == "U2");
    }

    [Fact]
    public async Task TicketThis_OnAFirstMessageWithNoWords_AsksForATitle_AndFilesNothing()
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", ""), [Post("U3", "same here")]));

        await t.Filer.HandleAsync(t.Workspace, InThread("ticket this"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var reply = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("What should the ticket say?", reply.Title);
        Assert.DoesNotContain("could not be read", reply.Body);
    }

    [Theory]
    [InlineData("bug The page will not load", "1.9")]
    [InlineData("help", "1.1")]
    [InlineData("", "1.1")]
    public async Task ATopLevelMention_OrAQuestion_ReadsNoThread(string text, string thread)
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", "The export page is blank"), []));

        // "1.9" as the thread is the mention's own id: a message that starts its own thread.
        await t.Filer.HandleAsync(t.Workspace, Said(text) with { MessageId = "1.9", ThreadId = thread }, default);

        Assert.Empty(t.Provider.ThreadReads);
    }

    [Fact]
    public async Task AThreadThatCannotBeRead_FilesAnyway_AndTheReplySaysSo()
    {
        var t = await WithThreadAsync(ChatThreadRead.Refused("the fake refused that thread"));

        await t.Filer.HandleAsync(t.Workspace, InThread("bug The page will not load"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("The page will not load", issue.Title);
        Assert.DoesNotContain(Link, issue.Description);
        var reply = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("HA-1 The page will not load", reply.Title);
        Assert.Equal("the thread could not be read", reply.Body);
    }

    [Fact]
    public async Task TicketThis_OnAThreadThatCannotBeRead_SaysSo_AndFilesNothing()
    {
        var t = await WithThreadAsync(ChatThreadRead.Refused("the fake refused that thread"));

        await t.Filer.HandleAsync(t.Workspace, InThread("ticket this"), default);

        Assert.Empty(await t.Db.Issues.ToListAsync());
        var reply = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("What should the ticket say?", reply.Title);
        Assert.StartsWith("The thread could not be read.", reply.Body);
    }

    // ---- a slow service ----

    /// <summary>
    /// Makes these reads hang: the clock moves on a second at a time until the call is given up on. It
    /// stops at a minute, so a call with no limit fails the test rather than looping.
    /// </summary>
    private static void Hang(Theatre t, params string[] calls) =>
        t.Provider.Lookup = (call, ct) =>
        {
            if (!calls.Contains(call)) return;
            for (var second = 0; second < 60 && !ct.IsCancellationRequested; second++)
                t.Time.Advance(TimeSpan.FromSeconds(1));
        };

    [Fact]
    public async Task AThreadOutOfTime_FilesFromTheMention_AndTheReplySaysSo()
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", "The export page is blank"), []));
        Hang(t, "thread");

        await t.Filer.HandleAsync(t.Workspace, InThread("bug The page will not load"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal("The page will not load", issue.Title);
        Assert.DoesNotContain(Link, issue.Description);
        Assert.Equal(ChatMentionFiler.ThreadUnread, Assert.Single(t.Provider.ThreadPosts).Content.Body);
        Assert.Equal(TimeSpan.FromSeconds(8), t.Time.GetUtcNow() - Now);
    }

    [Fact]
    public async Task NamesOutOfTime_StillQuoteTheThread_WithSomebody()
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(Post("U2", "The export page is blank"), []));
        Hang(t, "member");

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix the export"), default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal($"From the thread:\n\n> **Somebody:** The export page is blank\n\n{Link}", issue.Description);
        Assert.Null(Assert.Single(t.Provider.ThreadPosts).Content.Body);
        Assert.Equal(TimeSpan.FromSeconds(5), t.Time.GetUtcNow() - Now);
    }

    [Fact]
    public async Task WithEveryReadHanging_TheTicketIsStillFiledInTime()
    {
        // No key in the message and a second project bound, so the channel is asked for too.
        var t = await NewAsync(secondProject: true, roomCarries: "HA");
        Hang(t, "thread", "member", "channel", "permalink");

        var mention = InThread("bug Fix the export for @U2") with { MemberId = "U9", Members = ["U2"] };
        await t.Filer.HandleAsync(t.Workspace, mention, default);

        var issue = await t.Db.Issues.SingleAsync();
        Assert.Equal(ChatMentionFiler.Somebody, issue.CreatedBy);
        Assert.Single(t.Provider.ThreadPosts);
        Assert.InRange(t.Time.GetUtcNow() - Now, TimeSpan.Zero, TimeSpan.FromSeconds(18));
    }

    // ---- a thread's screenshots ----

    private static byte[] Png(int length = 32)
    {
        var bytes = new byte[length];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        return bytes;
    }

    private static ChatThreadFile Shot(string id, string mimeType = "image/png", string? name = null) =>
        new(id, name ?? $"{id}.png", mimeType, $"https://files.example.test/{id}");

    private static ChatThreadPost With(string author, string text, params ChatThreadFile[] files) => new(author, text, [], files);

    private static async Task<Theatre> WithShotsAsync(ChatThreadPost parent, params ChatThreadPost[] replies)
    {
        var t = await WithThreadAsync(ChatThreadRead.Of(parent, replies));
        foreach (var file in replies.Prepend(parent).SelectMany(p => p.Files))
            t.Provider.Files[file.Url] = Png();
        return t;
    }

    private static string Image(EfHatchAttachment row) => $"![image](/api/images/{row.Id})";

    [Fact]
    public async Task Screenshots_ComeAlong_AsAttachmentsOfTheProject_LinkedAfterTheThread()
    {
        var t = await WithShotsAsync(
            With("U2", "bug The export page is blank", Shot("F1", name: "first.png")),
            With("U3", "", Shot("F2", name: "second.png")));

        await t.Filer.HandleAsync(t.Workspace, InThread("ticket this"), default);

        var issue = await t.Db.Issues.SingleAsync();
        var rows = (await t.Db.Attachments.ToListAsync()).OrderBy(a => a.FileName).ToList();
        Assert.Equal(["first.png", "second.png"], rows.Select(r => r.FileName));
        Assert.All(rows, r =>
        {
            Assert.Equal((issue.ProjectId, "image/png", 32, Now), (r.ProjectId, r.ContentType, (int)r.Size, r.CreatedAt));
            Assert.Null(r.CreatedById);
        });
        Assert.EndsWith($"{Link}\n\n{Image(rows[0])}\n\n{Image(rows[1])}", issue.Description);
    }

    [Fact]
    public async Task WithNoWordsInTheDescription_AScreenshotStartsIt()
    {
        var t = await WithShotsAsync(With("U2", "", Shot("F1")));
        t.Provider.Permalinks.Clear();

        await t.Filer.HandleAsync(t.Workspace, InThread("bug The page will not load"), default);

        var row = await t.Db.Attachments.SingleAsync();
        Assert.Equal(Image(row), (await t.Db.Issues.SingleAsync()).Description);
    }

    [Fact]
    public async Task AFileThatIsNotAPicture_IsNotDownloaded()
    {
        var t = await WithShotsAsync(With("U2", "The export page is blank", Shot("F1", "application/pdf")));

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        Assert.Empty(t.Provider.Downloads);
        Assert.Empty(await t.Db.Attachments.ToListAsync());
        Assert.Single(await t.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ARefusedFile_AndBytesThatAreNoImage_AreLeftOut()
    {
        var refused = Shot("F1");
        var page = Shot("F2");
        var t = await WithShotsAsync(With("U2", "The export page is blank", refused, page, Shot("F3", name: "kept.png")));
        t.Provider.Files.Remove(refused.Url);
        t.Provider.Files[page.Url] = "<!DOCTYPE html><html>Sign in</html>"u8.ToArray();

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        var row = await t.Db.Attachments.SingleAsync();
        Assert.Equal("kept.png", row.FileName);
        Assert.EndsWith($"{Link}\n\n{Image(row)}", (await t.Db.Issues.SingleAsync()).Description);
    }

    [Fact]
    public async Task OnlySixPictures_AreDownloaded_EachOnce()
    {
        var shots = Enumerable.Range(1, 8).Select(i => Shot($"F{i}")).ToArray();
        var t = await WithShotsAsync(With("U2", "The export page is blank", shots[0]), With("U3", "see", shots));

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        Assert.Equal(shots.Take(6).Select(s => s.Url), t.Provider.Downloads);
        Assert.Equal(6, await t.Db.Attachments.CountAsync());
    }

    [Fact]
    public async Task PicturesOnRepliesOlderThanThoseQuoted_AreNotDownloaded()
    {
        var replies = Enumerable.Range(1, ChatFilingText.MaxQuotedReplies)
            .Select(i => With("U2", $"reply {i}"))
            .Prepend(With("U2", "too old", Shot("F1")))
            .Append(With("U2", "", Shot("F2")))
            .ToArray();
        var t = await WithShotsAsync(With("U2", "The export page is blank"), replies);

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        Assert.Equal(["https://files.example.test/F2"], t.Provider.Downloads);
    }

    [Fact]
    public async Task APictureOverTwoMegabytes_IsStored()
    {
        var shot = Shot("F1");
        var t = await WithShotsAsync(With("U2", "The export page is blank", shot));
        t.Provider.Files[shot.Url] = Png(3 * 1024 * 1024);

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        Assert.Equal(3 * 1024 * 1024, (await t.Db.Attachments.SingleAsync()).Size);
    }

    [Fact]
    public async Task ALongFileName_IsCut()
    {
        var t = await WithShotsAsync(With("U2", "The export page is blank", Shot("F1", name: new string('a', 400))));

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        Assert.Equal(255, (await t.Db.Attachments.SingleAsync()).FileName.Length);
    }

    [Fact]
    public async Task ADownloadOutOfTime_KeepsWhatArrived_AndFiles()
    {
        var t = await WithShotsAsync(With("U2", "The export page is blank", Shot("F1"), Shot("F2"), Shot("F3")));
        t.Provider.DownloadScript = url =>
        {
            if (url.EndsWith("F2", StringComparison.Ordinal)) throw new OperationCanceledException();
        };

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        Assert.Equal(2, t.Provider.Downloads.Count);
        Assert.Equal("F1.png", (await t.Db.Attachments.SingleAsync()).FileName);
        Assert.Single(await t.Db.Issues.ToListAsync());
    }

    [Fact]
    public async Task ANumberTakenByAnother_StillEndsWithOneTicketAndItsPictures()
    {
        var t = await WithShotsAsync(With("U2", "The export page is blank", Shot("F1")));
        var saves = 0;
        t.Db.SavingChanges += (_, _) =>
        {
            if (saves++ == 0) throw new DbUpdateException("somebody took the number");
        };

        await t.Filer.HandleAsync(t.Workspace, InThread("bug Fix it"), default);

        // The failed save, the one that filed it, and the one that keeps its reply by its own message id.
        Assert.Equal(3, saves);
        Assert.Single(await t.Db.Issues.ToListAsync());
        Assert.Single(await t.Db.Attachments.ToListAsync());
    }

    // ---- the reply, and the buttons under it ----

    [Fact]
    public async Task TheReply_NamesProjectTypeAndCategory_AndOffersTheFiveTypes_ThenTheOtherProjects()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("DEMO bug The page will not load"), default);

        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("DEMO-1 The page will not load", content.Title);
        Assert.Equal(["Project: DEMO (DEMO) · Type: work · Category: bug"], content.Lines);
        Assert.Equal(
            ["hatch.fix:type:work", "hatch.fix:type:epic", "hatch.fix:type:story", "hatch.fix:type:task", "hatch.fix:type:bug", $"hatch.fix:project:{t.Ha}"],
            content.Actions!.Select(a => a.Id));
        Assert.Equal(["work", "epic", "story", "task", "bug", "HA"], content.Actions!.Select(a => a.Label));
        Assert.Equal(["work"], content.Actions!.Where(a => a.Primary).Select(a => a.Label));
    }

    [Fact]
    public async Task AReply_ToAFilingWithNoCategory_NamesNone()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("DEMO A list of runners"), default);

        Assert.Equal(["Project: DEMO (DEMO) · Type: work"], Assert.Single(t.Provider.ThreadPosts).Content.Lines);
    }

    [Fact]
    public async Task OnlyTheCurrentTypesButton_IsPrimary()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("story A list of runners"), default);

        var actions = Assert.Single(t.Provider.ThreadPosts).Content.Actions!;
        Assert.Equal(["story"], actions.Where(a => a.Primary).Select(a => a.Label));
        Assert.DoesNotContain(actions, a => a.Id.StartsWith("hatch.fix:project:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGuessedTitle_SaysItWillBeTidied_AndAPlainOneDoesNot()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("new task for the OP in this thread\nThe export button does nothing on Safari"), default);
        Assert.Contains(ChatFiledReply.TitleGuessed, Assert.Single(t.Provider.ThreadPosts).Content.Lines);
        Assert.True((await t.Db.ChatFilingReplies.SingleAsync()).TitleIsGuess);

        var plain = await NewAsync();
        await plain.Filer.HandleAsync(plain.Workspace, Said("bug The page will not load"), default);
        Assert.DoesNotContain(ChatFiledReply.TitleGuessed, Assert.Single(plain.Provider.ThreadPosts).Content.Lines);
    }

    [Fact]
    public async Task TheFiledReply_IsKeptByItsOwnMessageId_OneRowPerReply()
    {
        var t = await NewAsync();

        await t.Filer.HandleAsync(t.Workspace, Said("bug One"), default);
        await t.Filer.HandleAsync(t.Workspace, Said("bug Two") with { MessageId = "1.6" }, default);

        var rows = await t.Db.ChatFilingReplies.OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(["ts-thread-1", "ts-thread-2"], rows.Select(r => r.MessageId));
        Assert.Equal(await t.Db.Issues.OrderBy(i => i.Number).Select(i => (long?)i.Id).ToListAsync(), rows.Select(r => r.IssueId));
        Assert.All(rows, r => { Assert.Null(r.Mention); Assert.Equal(t.Backlog, r.StatusId); });
        // The thread keeps its one row, which follows the latest ticket.
        Assert.Single(await t.Db.ChatFiledThreads.ToListAsync());
    }

    [Fact]
    public async Task TheAsk_HasOneButtonPerCandidateProject_AndKeepsTheMentionUntilPressed()
    {
        var t = await NewAsync(secondProject: true);

        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);

        var content = Assert.Single(t.Provider.ThreadPosts).Content;
        Assert.Equal("Which project is it for?", content.Title);
        Assert.Equal([$"hatch.fix:ask:{t.Demo}", $"hatch.fix:ask:{t.Ha}"], content.Actions!.Select(a => a.Id));
        Assert.Equal(["DEMO", "HA"], content.Actions!.Select(a => a.Label));
        Assert.Contains("DEMO or HA", content.Body);

        var row = await t.Db.ChatFilingReplies.SingleAsync();
        Assert.Equal("ts-thread-1", row.MessageId);
        Assert.Null(row.IssueId);
        Assert.Contains("The page will not load", row.Mention);
    }

    [Fact]
    public async Task TheAsk_OffersEveryBoundProject_InAChannelWithNoRoom()
    {
        var t = await NewAsync(secondProject: true);
        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load") with { ChannelId = "C404" }, default);

        // An unknown channel is no room: every bound project is offered.
        Assert.Equal(2, Assert.Single(t.Provider.ThreadPosts).Content.Actions!.Count);
    }

    [Fact]
    public async Task APostToTheChannel_IsNoFollowUp_AndTheReplyHandlerDoesNothing()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("bug One"), default);

        await t.Filer.HandleAsync(t.Workspace, new ChatMessagePosted("U1", Channel, "1.6", "1.6", "bug Two", [], "channel"), default);

        Assert.Single(await t.Db.Issues.ToListAsync());
        Assert.Single(t.Provider.ThreadPosts);
        Assert.Equal("", (await t.Db.Issues.SingleAsync()).Description ?? "");
    }

    // ---- cancel ----

    private static ChatMessagePosted Plain(string text, string id = "1.6", string member = "U1") =>
        new(member, Channel, id, "1.5", text, []);

    [Theory]
    [InlineData("cancel")]
    [InlineData("Cancel.")]
    [InlineData("  CANCEL!  ")]
    public async Task Cancel_InAReply_SaysHowToRemoveIt_AndChangesNothing(string text)
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load\nIt spins."), default);
        t.Time.Advance(TimeSpan.FromMinutes(9));

        await t.Filer.HandleAsync(t.Workspace, Plain(text), default);

        var said = t.Provider.ThreadPosts[^1];
        Assert.Equal(2, t.Provider.ThreadPosts.Count);
        Assert.Equal("1.5", said.ThreadId);
        Assert.Equal("To remove HA-1, open it in Hatch", said.Content.Title);
        Assert.Contains("Delete", said.Content.Body);
        Assert.Equal(new ChatLink("HA-1", "https://hatch.example/issues/HA-1"), Assert.Single(said.Content.Links));
        var issue = await t.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal("It spins.", issue.Description);
        Assert.Equal("1.5", (await t.Db.ChatFiledThreads.AsNoTracking().SingleAsync()).LastMessageId);
        Assert.Empty(await t.Db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.Redescribed).ToListAsync());
    }

    [Fact]
    public async Task Cancel_InAMention_InTheSameThread_SaysHowToRemoveIt_AndFilesNothingMore()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);

        await t.Filer.HandleAsync(t.Workspace, Said("cancel") with { MessageId = "1.7", ThreadId = "1.5" }, default);

        Assert.Single(await t.Db.Issues.ToListAsync());
        Assert.Equal("To remove HA-1, open it in Hatch", t.Provider.ThreadPosts[^1].Content.Title);
        Assert.Equal(2, t.Provider.ThreadPosts.Count);
    }

    [Fact]
    public async Task Cancel_AfterTheWindow_OrFromAnotherMember_IsNotAnswered()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);

        await t.Filer.HandleAsync(t.Workspace, Plain("cancel", member: "U2"), default);
        t.Time.Advance(ChatMentionFiler.FollowUpWindow + TimeSpan.FromMinutes(1));
        await t.Filer.HandleAsync(t.Workspace, Plain("cancel", id: "1.7"), default);

        Assert.Single(t.Provider.ThreadPosts);
    }

    [Fact]
    public async Task ACancelMention_AfterTheWindow_IsATitleLikeAnyOther()
    {
        var t = await NewAsync();
        await t.Filer.HandleAsync(t.Workspace, Said("bug The page will not load"), default);
        t.Time.Advance(ChatMentionFiler.FollowUpWindow + TimeSpan.FromMinutes(1));

        await t.Filer.HandleAsync(t.Workspace, Said("cancel") with { MessageId = "1.7", ThreadId = "1.5" }, default);

        Assert.Equal(2, await t.Db.Issues.CountAsync());
    }

    private static ChatMention Said(string text, string member = "U1", IReadOnlyList<string>? members = null) =>
        new(member, Channel, "1.5", "1.5", text, members ?? []);

    internal static async Task<Theatre> NewAsync(
        bool secondProject = false, bool agentFiles = true, string? typeEmoji = null, string? roomCarries = null,
        string? filingEmoji = null)
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var appDb = RosterSeed.NewAppDb();
        var seed = new ChatOutboxSeed(db, Now);

        var ha = await seed.ProjectAsync("HA");
        var demo = secondProject ? await seed.ProjectAsync("DEMO") : 0;
        var workspace = secondProject ? await seed.WorkspaceAsync("TACME", ha, demo) : await seed.WorkspaceAsync("TACME", ha);
        if (roomCarries is null)
            await seed.RoomAsync(workspace, Channel, changelog: true);
        else
            await seed.RoomAsync(workspace, Channel, changelog: true, allProjects: false, chosen: [roomCarries == "DEMO" ? demo : ha]);

        var protector = new SecretProtector(new SecretCipher(RandomNumberGenerator.GetBytes(32), null));
        var row = await db.ChatWorkspaces.SingleAsync(w => w.Id == workspace);
        Assert.True(protector.TrySeal(FakeChatProvider.AcmeToken, SecretStores.ChatWorkspace(row.Provider, row.ExternalId), out var sealedToken));
        row.Token = sealedToken;
        row.TypeEmoji = typeEmoji;
        row.FilingEmoji = filingEmoji;

        var leftmost = new EfHatchStatus { Name = "Ideas", SortOrder = 5 };
        var backlog = new EfHatchStatus { Name = "Backlog", SortOrder = 10, AgentFiles = agentFiles };
        db.Statuses.AddRange(leftmost, backlog);
        await db.SaveChangesAsync();

        var person = new EfPerson { Name = "Ada", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        appDb.People.Add(person);
        await appDb.SaveChangesAsync();
        await seed.LinkAsync(workspace, person.Id, "U1");

        var provider = new FakeChatProvider();
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin }));
        var time = new FakeTimeProvider(Now);
        var filer = new ChatMentionFiler(
            db, provider, protector, RosterSeed.For(db, appDb), links, new RankService(db), time,
            NullLogger<ChatMentionFiler>.Instance);

        return new Theatre(db, provider, filer, time, workspace, demo, leftmost.Id, backlog.Id, ha);
    }

    internal sealed record Theatre(
        HatchContext Db, FakeChatProvider Provider, ChatMentionFiler Filer, FakeTimeProvider Time, int Workspace, int Demo,
        int Leftmost, int Backlog, int Ha);
}
