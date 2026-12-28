using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>The name of the area a yes makes from a pitch: <see cref="PitchAreaName"/>.</summary>
public class PitchAreaNameTests
{
    private const int Limit = EfHatchArea.MaxNameLength;

    [Theory]
    [InlineData("Alerts", "Alerts")]
    [InlineData("  Alerts\r\n\tfor   owners ", "Alerts for owners")]
    public void ATitleThatFits_IsOneLine(string title, string name) => Assert.Equal(name, PitchAreaName.Of(title));

    [Fact]
    public void ALongTitle_IsCutAtAWord()
    {
        var title = "Tell the owner of a service when its alerts have gone unread for a whole working day";

        var name = PitchAreaName.Of(title);

        Assert.Equal("Tell the owner of a service when its alerts have gone unread", name);
        Assert.True(name.Length <= Limit);
    }

    [Fact]
    public void WordsThatFitExactly_AreAllKept()
    {
        var exact = new string('a', 30) + " " + new string('b', 29);

        Assert.Equal(exact, PitchAreaName.Of(exact + " more"));
    }

    [Fact]
    public void OneWordTooLong_IsCutInsideIt_AndNotThroughASurrogatePair()
    {
        Assert.Equal(new string('x', Limit), PitchAreaName.Of(new string('x', 100)));

        var name = PitchAreaName.Of(new string('x', Limit - 1) + "😀tail");

        Assert.Equal(new string('x', Limit - 1), name);
    }

    [Fact]
    public void ANumberedName_EndsWithThePitchsId_StillWithinTheLimit()
    {
        Assert.Equal("Alerts #41", PitchAreaName.Numbered("Alerts", 41));

        var name = PitchAreaName.Numbered(new string('x', 100), 1234);

        Assert.Equal(new string('x', Limit - 6) + " #1234", name);
    }
}
