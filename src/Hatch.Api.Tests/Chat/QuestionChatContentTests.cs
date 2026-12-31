using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The shape of a question's own message, asked and answered - no database and
/// no Slack. <see cref="Chat.QuestionChatMessageTests"/> covers where it is
/// queued and edited.
/// </summary>
public class QuestionChatContentTests
{
    private const string Origin = "https://hatch.example";

    /// <summary>The message as Slack is sent it: buttons as given, or none, as a workspace with no app-level token sends it.</summary>
    private static string Text(ChatMessageContent content, bool buttons = true) =>
        SlackChatProvider.Format(buttons ? content : content with { Actions = null });

    [Fact]
    public void Asked_ReadsAsTheMockup_TheKeyALink_TheLevelInWords_AndWhereToAnswer()
    {
        var content = QuestionChatContent.Build(
            On(Origin), 7, "HA-1", "Rank weighting", "leaf-weighted or child-weighted?",
            [new QuestionOptionDto("leaf-weighted", Recommended: true), new QuestionOptionDto("child-weighted")],
            QuestionLevels.HoldName);

        Assert.Equal(
            $"*❓ <{Origin}/issues/HA-1|HA-1> Rank weighting*\n"
            + "leaf-weighted or child-weighted?\n"
            + $"_⏸️ This ticket is paused until someone answers._ · <{Origin}/ballot|Answer in Hatch>",
            Text(content));
        Assert.Empty(content.Lines);
        Assert.Empty(content.Links);
    }

    [Theory]
    [InlineData(QuestionLevels.HoldName, "⏸️ This ticket is paused until someone answers.")]
    [InlineData(QuestionLevels.BuildName, "🔨 Work goes ahead but won't merge until someone answers.")]
    [InlineData(QuestionLevels.MergeName, "🚀 Work goes ahead and merges. The answer is checked afterwards.")]
    public void EachLevel_IsSaidInWords(string level, string sentence)
    {
        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "how?", null, level);

        Assert.Contains($"_{sentence}_ · Answer in Hatch", Text(content));
    }

    [Fact]
    public void Asked_WithNoButtons_ListsTheOptionsNumbered_TheRecommendedOneBold()
    {
        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName);

        Assert.Equal(
            "*❓ HA-1 Q*\nwhich?\n1. *Five words* (recommended)\n2. One sentence\n"
            + "_⏸️ This ticket is paused until someone answers._ · Answer in Hatch",
            Text(content, buttons: false));
        Assert.DoesNotContain("Five words", Text(content));
    }

    [Fact]
    public void AskedInProse_NoOptions_HasNoList()
    {
        var content = QuestionChatContent.Build(On(), 7, "HA-1", "A question", "how should this go?", null, QuestionLevels.HoldName);

        Assert.Null(content.InPlaceOfActions);
        Assert.Equal("*❓ HA-1 A question*\nhow should this go?\n_⏸️ This ticket is paused until someone answers._ · Answer in Hatch", Text(content));
    }

    [Fact]
    public void AnsweredWithAnOption_BoldsIt_SaysWhoPickedIt_AndLinksToChangeIt()
    {
        var content = QuestionChatContent.Build(
            On(Origin), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, answeredBy: "nathan", answerBody: "Five words");

        Assert.Equal(
            $"*❓ <{Origin}/issues/HA-1|HA-1> Q*\nwhich?\n"
            + $"1. *Five words* (recommended) --&gt; _picked by Nathan_ [<{Origin}/ballot|change in Hatch>]\n"
            + "2. One sentence",
            Text(content));
    }

    [Fact]
    public void AnsweredInTheirOwnWords_ListsTheOptionsPlain_AndQuotesTheAnswerUnderThem()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, answeredBy: "nathan", answerBody: "neither, try three words");

        Assert.Equal(
            "*❓ HA-1 Q*\nwhich?\n1. Five words (recommended)\n2. One sentence\n"
            + "_Nathan said:_ \"neither, try three words\" [change in Hatch]",
            Text(content));
    }

    [Fact]
    public void AnsweredInProse_QuotesTheAnswer()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "how?", null, QuestionLevels.HoldName, answeredBy: "ada", answerBody: "leaf-weighted");

        Assert.EndsWith("\n_Ada said:_ \"leaf-weighted\" [change in Hatch]", Text(content));
    }

    [Fact]
    public void Answered_WhenEveryAnswerIsAKeys_SaysAProgramInstead()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.MergeName,
            answeredBy: "some-runner", answerBody: "One sentence", lookBack: true);

        Assert.Contains("2. *One sentence* --&gt; _picked by a program_ [change in Hatch]", Text(content));
        Assert.DoesNotContain("some-runner", Text(content));
    }

    [Fact]
    public void ALongTypedAnswer_IsCut()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "how?", null, QuestionLevels.HoldName, answeredBy: "ada", answerBody: new string('x', 1000));

        Assert.Contains(new string('x', QuestionChatContent.MaxAnswerLength) + "…\"", Text(content));
        Assert.DoesNotContain(new string('x', QuestionChatContent.MaxAnswerLength + 1), Text(content));
    }

    [Fact]
    public void Answered_CarriesTheCheckReaction_AndAsked_TakesItOff()
    {
        var asked = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName);
        var answered = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, answeredBy: "ada", answerBody: "Five words");

        Assert.Equal(new ChatReaction("white_check_mark", false), asked.Reaction);
        Assert.Equal(new ChatReaction("white_check_mark", true), answered.Reaction);
    }

    [Fact]
    public void LinksOff_WithNoPublicBaseUrl_ShowAsPlainText()
    {
        var content = QuestionChatContent.Build(On(), 7, "HA-1", "A question", "how?", null, QuestionLevels.HoldName);

        Assert.DoesNotContain("<", Text(content));
    }

    private static readonly QuestionOptionDto[] Two =
        [new("Five words", Recommended: true), new("One sentence")];

    [Fact]
    public void Asked_WithOptions_HasAButtonForEach_TheRecommendedOneFirst_GreenAndMarked()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "which?",
            [new QuestionOptionDto("One sentence"), new QuestionOptionDto("Five words", Recommended: true)],
            QuestionLevels.HoldName);

        // Each keeps its option's own place in its id, so a press reads the stored list as it always did.
        Assert.Equal(
            [
                new ChatAction("hatch.answer:7:1", "Five words (recommended)", Primary: true),
                new ChatAction("hatch.answer:7:0", "One sentence"),
            ],
            content.Actions);
    }

    [Fact]
    public void AskedInProse_HasNoButtons()
    {
        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", null, QuestionLevels.HoldName);

        Assert.Null(content.Actions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void WithNoOrTwoRecommendations_NoButtonIsGreen(int recommended)
    {
        var options = new[] { new QuestionOptionDto("A", Recommended: recommended == 2), new QuestionOptionDto("B", Recommended: recommended == 2) };

        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", options, QuestionLevels.HoldName);

        Assert.Equal(["hatch.answer:7:0", "hatch.answer:7:1"], content.Actions!.Select(a => a.Id));
        Assert.DoesNotContain(content.Actions!, a => a.Primary);
    }

    [Fact]
    public void Answered_HasNoButtons()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, answeredBy: "ada", answerBody: "Five words");

        Assert.Null(content.Actions);
    }

    [Fact]
    public void AChangeOfLevel_KeepsTheButtons()
    {
        var before = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName);
        var after = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.BuildName);

        Assert.Equal(before.Actions, after.Actions);
        Assert.NotEmpty(after.Actions!);
    }

    [Fact]
    public void AMessageWithNoActions_StoresExactlyTheJsonItAlwaysDid()
    {
        var json = new ChatMessageContent("T", null, ["a"], [new ChatLink("L", null)]).Write();

        Assert.DoesNotContain("actions", json);
        Assert.Equal("""{"title":"T","body":null,"lines":["a"],"links":[{"label":"L","url":null}]}""", json);
    }

    [Fact]
    public void AStoredRowWithNoActions_ReadsAsHavingNone()
    {
        var read = ChatMessageContent.Read("""{"title":"T","body":null,"lines":["a"],"links":[]}""");

        Assert.NotNull(read);
        Assert.Null(read.Actions);
    }

    [Fact]
    public void Actions_RoundTrip()
    {
        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName);

        var read = ChatMessageContent.Read(content.Write());

        Assert.Equal(content.Actions, read!.Actions);
        Assert.Equal(content.Write(), read.Write());
    }

    [Fact]
    public void RichLines_TheListInPlaceOfButtons_AndTheReaction_RoundTrip()
    {
        var asked = QuestionChatContent.Build(On(Origin), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName);
        var answered = QuestionChatContent.Build(
            On(Origin), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, answeredBy: "ada", answerBody: "Five words");

        foreach (var content in new[] { asked, answered })
        {
            var read = ChatMessageContent.Read(content.Write())!;

            Assert.Equal(content.Write(), read.Write());
            Assert.Equal(Text(content), Text(read));
            Assert.Equal(Text(content, buttons: false), Text(read, buttons: false));
            Assert.Equal(content.Reaction, read.Reaction);
        }
    }

    private static readonly DateTimeOffset Written = new(2026, 11, 24, 13, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Due = new(2026, 11, 24, 14, 20, 0, TimeSpan.Zero);

    private static QuestionSettling.QuestionForecast Forecast(
        DateTimeOffset? at, string option = "per-node", string? grade = QuestionUndo.Easy, bool needsPerson = false, string? why = null) =>
        new(at, grade, 60, QuestionLevels.BuildName, option, needsPerson, why);

    [Theory]
    [InlineData(QuestionUndo.Easy, "per-node", false, "Goes ahead on \"per-node\" at 14:20 UTC. Easy to undo.")]
    [InlineData(QuestionUndo.Hard, "per-node", false, "Goes ahead on \"per-node\" at 14:20 UTC. Hard to undo.")]
    [InlineData(QuestionUndo.Easy, "skip", true,
        "Goes ahead on \"skip\" at 14:20 UTC, since the recommendation needs a person. Easy to undo.")]
    public void AQuestionThatWillSettle_SaysWhenAndOnWhat(string grade, string option, bool needsPerson, string line)
    {
        var note = QuestionSettleNotes.Open(Forecast(Due, option, grade, needsPerson), Written);

        Assert.Equal([line], note.Lines);
        Assert.True(note.Stoppable);
    }

    [Theory]
    [InlineData(2026, 11, 23, 23, 59, "2026-11-24 14:20 UTC")]
    [InlineData(2026, 11, 24, 0, 0, "14:20 UTC")]
    [InlineData(2026, 11, 25, 9, 0, "2026-11-24 14:20 UTC")]
    public void TheDate_IsSaid_WhereTheTimeIsOnAnotherDayThanTheEdit(int year, int month, int day, int hour, int minute, string when)
    {
        var note = QuestionSettleNotes.Open(Forecast(Due), new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero));

        Assert.Equal([$"Goes ahead on \"per-node\" at {when}. Easy to undo."], note.Lines);
    }

    [Theory]
    [InlineData(QuestionSettling.WhyCodes.Stopped, "The clock is stopped. It waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.LevelSet, "A person set its level, so it waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.NoWait, "No wait is set, so it waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.NoRecommendation, "Nothing is recommended, so it waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.NeedsPerson, "The recommendation needs a person, so it waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.Dangerous, "The ticket is flagged dangerous, so it waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.NoGrade, "Nobody said how hard it is to undo, so it waits for you.")]
    [InlineData(QuestionSettling.WhyCodes.Parked, "The clock is stopped because the ticket is parked.")]
    public void AQuestionThatNeverSettles_SaysWhy_AndOffersNoStop(string why, string line)
    {
        var note = QuestionSettleNotes.Open(Forecast(null, why: why), Written);

        Assert.Equal([line], note.Lines);
        Assert.False(note.Stoppable);
    }

    [Fact]
    public void AStoppableNote_PutsItsLineAboveTheLevel_AndItsButtonAfterTheOptions()
    {
        var note = QuestionSettleNotes.Open(Forecast(Due), Written);

        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, settle: note);

        Assert.Equal(["hatch.answer:7:0", "hatch.answer:7:1", "hatch.clock:7"], content.Actions!.Select(a => a.Id));
        Assert.Equal(new ChatAction("hatch.clock:7", "Stop the clock"), content.Actions![^1]);
        Assert.Contains(
            "which?\nGoes ahead on \"per-node\" at 14:20 UTC. Easy to undo.\n_⏸️ This ticket is paused until someone answers._",
            Text(content));
        Assert.DoesNotContain("Stop the clock", Text(content, buttons: false));
    }

    [Fact]
    public void ANoteThatCannotBeStopped_AddsNoButton()
    {
        var note = QuestionSettleNotes.Open(Forecast(null, why: QuestionSettling.WhyCodes.Stopped), Written);

        var content = QuestionChatContent.Build(On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, settle: note);

        Assert.Equal(["hatch.answer:7:0", "hatch.answer:7:1"], content.Actions!.Select(a => a.Id));
        Assert.Contains("The clock is stopped. It waits for you.", Text(content));
    }

    [Theory]
    [InlineData(60, QuestionUndo.Easy, QuestionLevels.BuildName, "after the 1-hour wait for easy questions, at build.")]
    [InlineData(1440, QuestionUndo.Hard, QuestionLevels.MergeName, "after the 24-hour wait for hard questions, at merge.")]
    [InlineData(90, QuestionUndo.Easy, QuestionLevels.BuildName, "after the 90-minute wait for easy questions, at build.")]
    [InlineData(5, QuestionUndo.Easy, QuestionLevels.BuildName, "after the 5-minute wait for easy questions, at build.")]
    public void ASettledQuestion_SaysWhatWentAhead_AfterWhichWait(int minutes, string grade, string level, string tail)
    {
        var note = QuestionSettleNotes.Settled(new QuestionSettling.Settling(grade, minutes, level, "per-node", false), Due);

        Assert.Equal([$"The board went ahead on \"per-node\" at 14:20 UTC, {tail}"], note.Lines);
        Assert.False(note.Stoppable);
    }

    [Fact]
    public void ASettledQuestionWhoseRecommendationNeededAPerson_SaysSoOnASecondLine()
    {
        var note = QuestionSettleNotes.Settled(
            new QuestionSettling.Settling(QuestionUndo.Easy, 60, QuestionLevels.BuildName, "skip", true), Due);

        Assert.Equal("The recommendation needed a person, and nobody was there.", note.Lines[1]);
        Assert.Equal(2, note.Lines.Count);
    }

    [Fact]
    public void AnAnsweredQuestion_IgnoresTheNote()
    {
        var note = QuestionSettleNotes.Open(Forecast(Due), Written);

        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "which?", Two, QuestionLevels.HoldName, answeredBy: "ada", answerBody: "Five words", settle: note);

        Assert.Null(content.Actions);
        Assert.DoesNotContain("Goes ahead on", Text(content));
    }

    private static ChatLinks On(string? baseUrl = null) => new(Options.Create(new HatchOptions { PublicBaseUrl = baseUrl! }));
}
