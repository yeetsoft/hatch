using Hatch.Api.Services.Chat;

namespace Hatch.Api.Tests.Chat;

/// <summary>What a runner button carries is written and read in one place.</summary>
public class ChatRunnerActionTests
{
    [Fact]
    public void WhatIsWritten_IsRead()
    {
        var key = Guid.NewGuid();

        var read = ChatRunnerAction.Read(ChatRunnerAction.Write(42, key));

        Assert.Equal(new ChatRunnerTarget(42, key), read);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hatch.fix:type:bug")]
    [InlineData("hatch.answer:1:2")]
    [InlineData("hatch.runner:")]
    [InlineData("hatch.runner:42")]
    [InlineData("hatch.runner:x:3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("hatch.runner:0:3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("hatch.runner:-1:3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("hatch.runner:42:not-a-key")]
    [InlineData("hatch.runner:42:3f2504e0-4f89-11d3-9a0c-0305e82c3301:more")]
    [InlineData("hatch.runner:٤٢:3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public void AnythingElse_ReadsAsNull(string? id) => Assert.Null(ChatRunnerAction.Read(id));

    [Fact]
    public void AFixButton_IsNotARunnerButton_AndARunnerButtonIsNotAFixButton()
    {
        Assert.Null(ChatRunnerAction.Read(ChatFixAction.WriteType("bug")));
        Assert.Null(ChatFixAction.Read(ChatRunnerAction.Write(1, Guid.NewGuid())));
    }
}
