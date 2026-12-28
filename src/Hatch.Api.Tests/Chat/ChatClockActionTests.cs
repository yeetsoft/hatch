using Hatch.Api.Services.Chat;

namespace Hatch.Api.Tests.Chat;

/// <summary>What the <em>Stop the clock</em> button carries, written and read.</summary>
public class ChatClockActionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    [InlineData(long.MaxValue)]
    public void WhatIsWritten_IsReadBack(long questionId) =>
        Assert.Equal(questionId, ChatClockAction.Read(ChatClockAction.Write(questionId)));

    [Fact]
    public void TheFormIsFixed() => Assert.Equal("hatch.clock:42", ChatClockAction.Write(42));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("approve")]
    [InlineData("hatch.answer:42:0")]
    [InlineData("HATCH.CLOCK:42")]
    [InlineData("hatch.clock:")]
    [InlineData("hatch.clock:-1")]
    [InlineData("hatch.clock:+1")]
    [InlineData("hatch.clock: 1")]
    [InlineData("hatch.clock:1 ")]
    [InlineData("hatch.clock:1:0")]
    [InlineData("hatch.clock:abc")]
    [InlineData("hatch.clock:١٢")]
    [InlineData("hatch.clock:9223372036854775808")]
    public void JunkReadsAsNothing(string? actionId) => Assert.Null(ChatClockAction.Read(actionId));

    [Fact]
    public void ANegativeId_IsNeverWritten() => Assert.Throws<ArgumentOutOfRangeException>(() => ChatClockAction.Write(-1));

    [Fact]
    public void NeitherKindOfButton_ReadsTheOthers()
    {
        Assert.Null(ChatPressAction.Read(ChatClockAction.Write(42)));
        Assert.Null(ChatClockAction.Read(ChatPressAction.Write(42, 0)));
    }
}
