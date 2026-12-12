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
            + "_Answered by Nathan:_ \"neither, try three words\" [change in Hatch]",
            Text(content));
    }

    [Fact]
    public void AnsweredInProse_QuotesTheAnswer()
    {
        var content = QuestionChatContent.Build(
            On(), 7, "HA-1", "Q", "how?", null, QuestionLevels.HoldName, answeredBy: "ada", answerBody: "leaf-weighted");

        Assert.EndsWith("\n_Answered by Ada:_ \"leaf-weighted\" [change in Hatch]", Text(content));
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

    private static ChatLinks On(string? baseUrl = null) => new(Options.Create(new HatchOptions { PublicBaseUrl = baseUrl! }));
}
