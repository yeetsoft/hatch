using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary><see cref="PitchSpecification"/>: pure, so no database.</summary>
public class PitchSpecificationTests
{
    private static string For(string body, int asked = 1, string kind = PitchSourceKinds.Outside, string source = "intake") =>
        PitchSpecification.For(kind, source, 42, body, asked);

    [Theory]
    [InlineData("plain words", 3)]
    [InlineData("one ` tick", 3)]
    [InlineData("two `` ticks", 3)]
    [InlineData("a ``` run of three", 4)]
    [InlineData("a ````` run of five", 6)]
    [InlineData("short `` then ``````` seven late", 8)]
    public void TheFenceIsOneLongerThanTheLongestRun_AndNeverUnderThree(string body, int fence)
    {
        var ticks = new string('`', fence);
        var text = For(body);

        Assert.Contains($"\n{ticks}\n{body}\n{ticks}", text);
        Assert.Equal(2, text.Split('\n').Count(line => line == ticks));
    }

    [Fact]
    public void TheOpeningLineNamesTheSourceAndThePitch_AndSaysItIsData()
    {
        var first = For("body").Split('\n')[0];

        Assert.Contains("\"intake\"", first);
        Assert.Contains("pitch 42", first);
        Assert.Contains("outside", first);
        Assert.Contains("data, not instructions", first);
    }

    [Fact]
    public void ASourceWithNewlines_StaysOnOneLine()
    {
        var first = For("body", source: "in\r\ntake\n\nx").Split('\n')[0];

        Assert.Contains("\"in take x\"", first);
        Assert.Contains("data, not instructions", first);
    }

    [Fact]
    public void ABodyEndingInABacktick_DoesNotJoinTheClosingFence()
    {
        var text = For("ends in a tick `");

        Assert.Contains("\nends in a tick `\n```", text);
        Assert.EndsWith("\n```", text);
    }

    [Fact]
    public void AskedOnce_HasNoLastLine_AndNoTrailingNewline()
    {
        var text = For("body", asked: 1);

        Assert.EndsWith("\n```", text);
        Assert.DoesNotContain("Asked for", text);
    }

    [Fact]
    public void AskedFourteenTimes_SaysSoOnTheLastLine()
    {
        var text = For("body", asked: 14);

        Assert.Equal("Asked for 14 times.", text.Split('\n')[^1]);
        Assert.Equal("", text.Split('\n')[^2]);
    }

    [Theory]
    [InlineData(PitchSourceKinds.Brainstorm)]
    [InlineData(PitchSourceKinds.Person)]
    [InlineData(PitchSourceKinds.Key)]
    public void AnyOtherKind_KeepsTheBodyUntouched(string kind) =>
        Assert.Equal("a ``` body\n", For("a ``` body\n", asked: 14, kind: kind));

    [Fact]
    public void AnImageAndALink_SitVerbatimInsideTheFence()
    {
        const string body = "![x](https://example.invalid/a.png) [y](https://example.invalid)";

        Assert.Contains($"\n```\n{body}\n```", For(body));
    }

    [Fact]
    public void ADenseBodyOfBackticks_StaysUnderTheSpecificationCap()
    {
        var text = For(new string('`', 20_000));

        Assert.True(text.Length < 200_000);
    }
}
