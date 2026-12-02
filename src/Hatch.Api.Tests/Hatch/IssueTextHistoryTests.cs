using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Who wrote an issue's description, read from its history alone: pure, so no
/// database. Ada and Bea are people, Claude and Codex are keys, Dual is both,
/// and Ghost is nobody.
/// </summary>
public class IssueTextHistoryTests
{
    private static readonly IssueTextWriterDirectory Directory =
        new(["Ada", "Bea", "Dual"], ["Claude", "Codex", "Dual"]);

    private static TextWriting Read(IssueHeldTexts issue, params RedescribedEvent[] events) =>
        IssueTextHistory.Read(issue, events, Directory);

    private static IssueHeldTexts Issue(string description, string createdBy, string? by = null, string? kind = null) =>
        new(description, by, kind, createdBy);

    private static RedescribedEvent Edit(string actor, string from, string to) =>
        new(actor, JsonSerializer.Serialize(new { from, to }));

    // ---- The five answers ----

    [Fact]
    public void ATicketWithNoEvents_IsWrittenByWhoFiledIt()
    {
        Assert.Equal(new TextWriting.PersonsText("Ada"), Read(Issue("mine", "Ada")));
        Assert.Equal(new TextWriting.KeysText("Claude"), Read(Issue("theirs", "Claude")));
    }

    [Fact]
    public void EveryTextAPersonWrote_IsAPersons_NamingTheLastWriter()
    {
        var result = Read(Issue("two", "Ada"), Edit("Bea", "one", "two"));

        Assert.Equal(new TextWriting.PersonsText("Bea"), result);
    }

    [Fact]
    public void EveryTextAKeyWrote_IsAKeys_NamingTheLastWriter()
    {
        var result = Read(Issue("two", "Claude"), Edit("Codex", "one", "two"));

        Assert.Equal(new TextWriting.KeysText("Codex"), result);
    }

    [Fact]
    public void AChainOfTwoKeys_IsAKeys_NamingTheLast()
    {
        var result = Read(
            Issue("three", "Claude"),
            Edit("Codex", "one", "two"),
            Edit("Claude", "two", "three"));

        Assert.Equal(new TextWriting.KeysText("Claude"), result);
    }

    [Fact]
    public void AKeyAfterAPerson_IsSplit_WithTheFilingAsThePersonsText()
    {
        var result = Read(Issue("theirs", "Ada"), Edit("Claude", "mine", "theirs"));

        Assert.Equal(new TextWriting.Split("mine", "Ada", "theirs", "Claude"), result);
    }

    [Fact]
    public void ThePersonsLastText_IsTheToOfTheLastEventAPersonWrote()
    {
        var result = Read(
            Issue("c", "Ada"),
            Edit("Bea", "a", "b"),
            Edit("Claude", "b", "c"));

        Assert.Equal(new TextWriting.Split("b", "Bea", "c", "Claude"), result);
    }

    [Fact]
    public void APersonAfterASession_IsLeftWhole()
    {
        var result = Read(Issue("edited", "Claude"), Edit("Ada", "drafted", "edited"));

        Assert.Equal(new TextWriting.PersonAfterSession(), result);
        Assert.Equal("person_after_session", TextWriting.PersonAfterSession.Reason);
    }

    [Fact]
    public void APersonWhoClearedTheTextBeforeAKeyWrote_LeavesAKeysText()
    {
        var cleared = Read(
            Issue("theirs", "Ada"),
            Edit("Ada", "mine", ""),
            Edit("Claude", "", "theirs"));
        Assert.Equal(new TextWriting.KeysText("Claude"), cleared);

        var blank = Read(
            Issue("theirs", "Ada"),
            Edit("Ada", "mine", " \n\t "),
            Edit("Claude", " \n\t ", "theirs"));
        Assert.Equal(new TextWriting.KeysText("Claude"), blank);
    }

    [Fact]
    public void ABlankTextFromAKey_StillCountsAsAKeyWriting()
    {
        var result = Read(Issue("", "Ada"), Edit("Claude", "mine", ""));

        Assert.Equal(new TextWriting.Split("mine", "Ada", "", "Claude"), result);
    }

    // ---- Cannot say ----

    [Fact]
    public void AnUnknownWriter_CannotBeSaid_WithTheName()
    {
        var result = Read(Issue("two", "Ada"), Edit("Ghost", "one", "two"));

        Assert.Equal(new TextWriting.CannotSay("unknown_writer", "Ghost"), result);
    }

    [Fact]
    public void ANameThatIsBoth_CannotBeSaid_WithTheName()
    {
        var result = Read(Issue("one", "Dual"));

        Assert.Equal(new TextWriting.CannotSay("shared_name", "Dual"), result);
    }

    [Fact]
    public void ABrokenHistory_CannotBeSaid()
    {
        var result = Read(Issue("two", "Ada"), Edit("Claude", "one", "other"));

        Assert.Equal(new TextWriting.CannotSay("broken_history"), result);
    }

    /// <summary>A ticket is never split on a history that holds a name nobody can place.</summary>
    [Fact]
    public void Names_AreJudgedBeforeTheHistoryJoinsUp()
    {
        var result = Read(Issue("two", "Ada"), Edit("Ghost", "one", "unrelated"));

        Assert.Equal(new TextWriting.CannotSay("unknown_writer", "Ghost"), result);
    }

    [Fact]
    public void Names_AreJudgedOldestFirst()
    {
        var result = Read(Issue("two", "Dual"), Edit("Ghost", "one", "two"));

        Assert.Equal(new TextWriting.CannotSay("shared_name", "Dual"), result);
    }

    [Fact]
    public void ANameInTheMiddle_IsJudged_NotOnlyTheEnds()
    {
        var result = Read(
            Issue("three", "Ada"),
            Edit("Ghost", "one", "two"),
            Edit("Claude", "two", "three"));

        Assert.Equal(new TextWriting.CannotSay("unknown_writer", "Ghost"), result);
    }

    // ---- The name of a caller nobody could identify ----

    /// <summary>The three histories a ticket typed with nobody signed in can come to.</summary>
    public static TheoryData<string> UnattributedHistories => new() { "only", "rewritten", "edited" };

    private static (IssueHeldTexts Issue, RedescribedEvent[] Events) Unattributed(string history) => history switch
    {
        "only" => (Issue("typed", "operator"), []),
        "rewritten" => (Issue("rewritten", "operator"), [Edit("Claude", "typed", "rewritten")]),
        _ => (Issue("edited", "Ada"), [Edit("operator", "filed", "edited")]),
    };

    [Theory]
    [MemberData(nameof(UnattributedHistories))]
    public void AHistoryUnderTheUnattributedName_CannotBeSaid_WithTheName(string history)
    {
        var (issue, events) = Unattributed(history);

        Assert.Equal(new TextWriting.CannotSay("unknown_writer", "operator"), Read(issue, events));
    }

    [Theory]
    [MemberData(nameof(UnattributedHistories))]
    public void TheUnattributedName_IsNeverLookedUp_ThoughAPersonOrAKeyHoldsItToday(string history)
    {
        var (issue, events) = Unattributed(history);
        IssueTextWriterDirectory[] held =
        [
            new(["Ada", "operator"], ["Claude"]),
            new(["Ada"], ["Claude", "operator"]),
        ];

        foreach (var directory in held)
            Assert.Equal(
                new TextWriting.CannotSay("unknown_writer", "operator"),
                IssueTextHistory.Read(issue, events, directory));
    }

    [Theory]
    [InlineData("the board")]
    [InlineData("Hatch")]
    public void ATextOnlyTheBoardWrote_IsAKeys_UnderEitherOfItsNames(string name)
    {
        Assert.Equal(new TextWriting.KeysText(name), Read(Issue("filed", name)));
    }

    [Fact]
    public void ANamedWriter_SettlesTheLastText_ThoughTheNameIsTheUnattributedOne()
    {
        var result = Read(Issue("typed", "operator", "operator", ActorKind.Key));

        Assert.Equal(new TextWriting.KeysText("operator"), result);
    }

    // ---- The first text, and who filed it ----

    /// <summary>An imported ticket has an imported event where a created one would be; neither is read, only CreatedBy.</summary>
    [Fact]
    public void TheFirstText_IsTheFromOfTheFirstEvent_AndItsWriterIsCreatedBy()
    {
        var result = Read(Issue("now", "Ada"), Edit("Claude", "as imported", "now"));

        Assert.Equal(new TextWriting.Split("as imported", "Ada", "now", "Claude"), result);
    }

    // ---- The writer the issue names ----

    [Fact]
    public void ANamedWriter_SettlesTheLastText_WhateverTheLastEventsNameResolvesTo()
    {
        // The last event's name is a key's, but the issue says a person wrote the text last.
        var result = Read(Issue("two", "Ada", "Bea", ActorKind.Person), Edit("Claude", "one", "two"));

        Assert.Equal(new TextWriting.PersonsText("Bea"), result);
    }

    [Fact]
    public void ANamedWriter_IsNotLookedUp()
    {
        var result = Read(Issue("two", "Claude", "Ghost", ActorKind.Key), Edit("Ghost", "one", "two"));

        Assert.Equal(new TextWriting.KeysText("Ghost"), result);
    }

    [Fact]
    public void ANamedWriter_ReplacesCreatedBy_WhereThereAreNoEvents()
    {
        var result = Read(Issue("one", "Ada", "Claude", ActorKind.Key));

        Assert.Equal(new TextWriting.KeysText("Claude"), result);
    }

    [Fact]
    public void ANamedKey_AfterAPerson_Splits()
    {
        var result = Read(Issue("two", "Ada", "Codex", ActorKind.Key), Edit("Ada", "one", "two"));

        Assert.Equal(new TextWriting.Split("one", "Ada", "two", "Codex"), result);
    }

    [Fact]
    public void AWriterWithNoKnownKind_IsNotNamed()
    {
        var result = Read(Issue("two", "Ada", "Bea", "robot"), Edit("Claude", "one", "two"));

        Assert.Equal(new TextWriting.Split("one", "Ada", "two", "Claude"), result);
    }

    // ---- A history that does not join up ----

    [Fact]
    public void AHistoryBroken_AtItsFirstEvent()
    {
        var result = Read(
            Issue("three", "Ada"),
            new RedescribedEvent("Claude", """{"to":"two"}"""),
            Edit("Claude", "two", "three"));

        Assert.Equal(new TextWriting.CannotSay("broken_history"), result);
    }

    [Fact]
    public void AHistoryBroken_AtAMiddleEvent()
    {
        var result = Read(
            Issue("four", "Ada"),
            Edit("Claude", "one", "two"),
            Edit("Claude", "elsewhere", "three"),
            Edit("Claude", "three", "four"));

        Assert.Equal(new TextWriting.CannotSay("broken_history"), result);
    }

    [Fact]
    public void AHistoryBroken_AtItsLastEvent_WhereTheToIsNotTheDescriptionHeld()
    {
        var result = Read(
            Issue("held", "Ada"),
            Edit("Claude", "one", "two"),
            Edit("Claude", "two", "three"));

        Assert.Equal(new TextWriting.CannotSay("broken_history"), result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"from":"one"}""")]
    [InlineData("""{"to":"two"}""")]
    [InlineData("""{"from":1,"to":"two"}""")]
    [InlineData("""{"from":"one","to":null}""")]
    public void APayloadWithoutAStringFromAndTo_BreaksTheHistory(string? payload)
    {
        var result = Read(Issue("two", "Ada"), new RedescribedEvent("Claude", payload));

        Assert.Equal(new TextWriting.CannotSay("broken_history"), result);
    }

    /// <summary>A text is compared as it is stored: a trailing newline is a different text.</summary>
    [Fact]
    public void TextsAreComparedAsStored()
    {
        var result = Read(Issue("two\n", "Ada"), Edit("Claude", "one", "two"));

        Assert.Equal(new TextWriting.CannotSay("broken_history"), result);
    }
}
