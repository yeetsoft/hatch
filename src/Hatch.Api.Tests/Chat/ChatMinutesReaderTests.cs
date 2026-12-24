using Hatch.Api.Services.Chat;

namespace Hatch.Api.Tests.Chat;

/// <summary>How long a person says they have, read from a message that says only that.</summary>
public class ChatMinutesReaderTests
{
    [Theory]
    [InlineData("I have five minutes", 5)]
    [InlineData("i have 5 minutes", 5)]
    [InlineData("10 min", 10)]
    [InlineData("10min", 10)]
    [InlineData("10 mins", 10)]
    [InlineData("1 minute", 1)]
    [InlineData("half an hour", 30)]
    [InlineData("Half an hour!", 30)]
    [InlineData("got an hour?", 60)]
    [InlineData("an hour", 60)]
    [InlineData("a quarter of an hour", 15)]
    [InlineData("I've got twenty minutes", 20)]
    [InlineData("I’ve got twenty minutes.", 20)]
    [InlineData("i got thirty minutes please", 30)]
    [InlineData("forty-five minutes", 45)]
    [InlineData("sixty minutes", 60)]
    [InlineData("1 hr", 60)]
    [InlineData("2 hours", 120)]
    [InlineData("two hours", 120)]
    [InlineData("  I HAVE FIFTEEN MINUTES?!  ", 15)]
    [InlineData("120 minutes", 120)]
    [InlineData("one minute please?", 1)]
    public void ATimeAlone_IsRead(string text, int minutes)
    {
        Assert.True(ChatMinutesReader.TryRead(text, out var read));
        Assert.Equal(minutes, read);
    }

    [Theory]
    [InlineData("I have five minutes of downtime on the login page")]
    [InlineData("the build takes 10 minutes")]
    [InlineData("0 minutes")]
    [InlineData("121 minutes")]
    [InlineData("500 minutes")]
    [InlineData("3 hours")]
    [InlineData("two and a half hours")]
    [InlineData("a few minutes")]
    [InlineData("five")]
    [InlineData("10")]
    [InlineData("minutes")]
    [InlineData("seven-teen minutes")]
    [InlineData("fifty minutes")]
    [InlineData("I have")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("stop")]
    public void AnythingElse_IsNoTime(string text)
    {
        Assert.False(ChatMinutesReader.TryRead(text, out var minutes));
        Assert.Equal(0, minutes);
    }

    [Fact]
    public void NoText_IsNoTime() => Assert.False(ChatMinutesReader.TryRead(null, out _));

    [Theory]
    [InlineData("stop", true)]
    [InlineData("Stop", true)]
    [InlineData("stop it", true)]
    [InlineData("stop!", true)]
    [InlineData("That's all", true)]
    [InlineData("that’s all.", true)]
    [InlineData("enough", true)]
    [InlineData("stop the line", false)]
    [InlineData("please stop the deploy", false)]
    [InlineData("enough is enough", false)]
    [InlineData("five minutes", false)]
    [InlineData("", false)]
    public void Stop_IsTheWholeMessage(string text, bool stop) => Assert.Equal(stop, ChatMinutesReader.IsStop(text));

    [Fact]
    public void ARunsButtons_RoundTrip_AndAnyOtherIdIsNull()
    {
        Assert.Equal("hatch.run:42:a1", ChatRunAction.Write(42, "a1"));
        Assert.Equal(new ChatRunTarget(42, "a1"), ChatRunAction.Read("hatch.run:42:a1"));
        Assert.Equal(new ChatRunTarget(7, ChatRunAction.Later), ChatRunAction.Read(ChatRunAction.Write(7, ChatRunAction.Later)));

        Assert.Null(ChatRunAction.Read(null));
        Assert.Null(ChatRunAction.Read("hatch.answer:1:0"));
        Assert.Null(ChatRunAction.Read("hatch.run:x:a1"));
        Assert.Null(ChatRunAction.Read("hatch.run:-1:a1"));
        Assert.Null(ChatRunAction.Read("hatch.run:1"));
        Assert.Null(ChatRunAction.Read("hatch.run:1:A1"));
        Assert.Null(ChatRunAction.Read("hatch.run:1:a1:b"));
        Assert.Null(ChatRunAction.Read("hatch.run:99999999999999999999:a1"));
        Assert.Throws<ArgumentException>(() => ChatRunAction.Write(1, "Bad Verb"));
    }
}
