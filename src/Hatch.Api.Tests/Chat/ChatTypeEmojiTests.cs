using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;

namespace Hatch.Api.Tests.Chat;

/// <summary>How a message names an issue's type: the standard emoji, or a workspace's own by its pattern.</summary>
public class ChatTypeEmojiTests
{
    [Theory]
    [InlineData("ambition", "🎯")]
    [InlineData("epic", "🏛️")]
    [InlineData("story", "📘")]
    [InlineData("task", "🔧")]
    [InlineData("bug", "🪲")]
    [InlineData("reflection", "💭")]
    [InlineData("brainstorm", "💡")]
    [InlineData("screening", "🔍")]
    [InlineData("shaping", "📐")]
    [InlineData("work", "🧩")]
    public void WithNoPattern_EachTypeIsItsStandardEmoji_AndItsName(string type, string emoji)
    {
        Assert.Equal($"{emoji} {type}", ChatTypeEmoji.For(type, null));
    }

    [Fact]
    public void WithNoPattern_EachTypeReactsWithItsStandardName()
    {
        foreach (var (type, name) in ChatTypeEmoji.StandardNames)
            Assert.Equal(name, ChatTypeEmoji.ReactionName(type, null));
    }

    [Fact]
    public void WithAPattern_ATypeReactsWithTheWorkspacesOwnName_ColonsLeftOff()
    {
        Assert.Equal("issue-bug", ChatTypeEmoji.ReactionName("bug", "issue-{type}"));
    }

    [Fact]
    public void ATypeWithNoStandardName_AndNoPattern_HasNoReaction()
    {
        Assert.Null(ChatTypeEmoji.ReactionName("mystery", null));
    }

    [Theory]
    [InlineData("issue-bug", "issue-{type}", "bug")]
    [InlineData("issue-story", "issue-{type}", "story")]
    [InlineData("issue-todo", "issue-{type}", null)]
    [InlineData("issue-mystery", "issue-{type}", null)]
    [InlineData("beetle", "issue-{type}", null)]
    [InlineData("beetle", null, null)]
    [InlineData("issue-bug", null, null)]
    [InlineData("issue-bug", "", null)]
    public void AReactionName_IsReadBackToItsType_OnlyUnderAPattern(string name, string? pattern, string? expected)
    {
        Assert.Equal(expected, ChatTypeEmoji.TypeOfReaction(name, pattern));
    }

    [Fact]
    public void EveryBoardType_HasAStandardEmoji_AndNoneIsOneAQuestionUses()
    {
        Assert.Equal(EfHatchIssue.BoardTypes.Order(), ChatTypeEmoji.Standard.Keys.Order());
        Assert.DoesNotContain(ChatTypeEmoji.Standard.Values, e => e is "❓" or "✅" or "🚀");
    }

    [Fact]
    public void ATypeWithNoEmoji_IsNamedInWords()
    {
        Assert.Equal("todo", ChatTypeEmoji.For("todo", null));
    }

    [Fact]
    public void WithAPattern_EveryTypeIsTheWorkspacesOwnEmoji()
    {
        Assert.Equal(":issue-task:", ChatTypeEmoji.For("task", "issue-{type}"));
        Assert.Equal(":hatch_todo:", ChatTypeEmoji.For("todo", "hatch_{type}"));
    }

    [Fact]
    public void Apply_PutsTheEmojiAtTheEndOfThePrefix_AndLeavesNoTypeBehind()
    {
        var content = new ChatMessageContent("HA-1 Title", null, [], [], TitlePrefix: "shipped", TitleType: "bug");

        var applied = ChatTypeEmoji.Apply(content, "issue-{type}");

        Assert.Equal("shipped :issue-bug:", applied.TitlePrefix);
        Assert.Null(applied.TitleType);
        Assert.Same(applied, ChatTypeEmoji.Apply(applied, "other-{type}"));
    }

    [Fact]
    public void Format_GivesTheStandardEmojiAndTheType_WhereNoWorkspaceChoseOne()
    {
        var text = SlackChatProvider.Format(new ChatMessageContent(
            "HA-1 Title", null, [], [], TitleLink: new ChatLink("HA-1", "https://hatch.example/issues/HA-1"),
            TitlePrefix: "shipped", TitleType: "task"));

        Assert.Equal("shipped 🔧 task *<https://hatch.example/issues/HA-1|HA-1> Title*", text);
    }

    [Theory]
    [InlineData("issue-{type}", "issue-{type}")]
    [InlineData("  :issue-{type}:  ", "issue-{type}")]
    [InlineData("hatch_{type}_2", "hatch_{type}_2")]
    public void Normalize_TrimsSpacesAndColons(string input, string stored)
    {
        Assert.Equal((stored, null), ChatTypeEmoji.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("::")]
    public void Normalize_EmptyIsNone(string? input)
    {
        Assert.Equal((null, null), ChatTypeEmoji.Normalize(input));
    }

    [Theory]
    [InlineData("issue-task", "{type}")]
    [InlineData("Issue-{type}", "lower-case")]
    [InlineData("issue {type}", "lower-case")]
    [InlineData("issue-{type}🦆", "lower-case")]
    public void Normalize_RefusesWhatSlackWouldNot_WithASentence(string input, string said)
    {
        var (pattern, refusal) = ChatTypeEmoji.Normalize(input);

        Assert.Null(pattern);
        Assert.Contains(said, refusal);
    }

    [Fact]
    public void Normalize_RefusesALongPattern()
    {
        Assert.NotNull(ChatTypeEmoji.Normalize(new string('a', ChatTypeEmoji.MaxPatternLength) + "{type}").Refusal);
    }
}
