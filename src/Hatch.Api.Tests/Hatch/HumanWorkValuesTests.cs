using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The four names a human-work setting goes by on the wire, and that
/// <see cref="HumanWorkValues"/> reads and writes them the same way in both
/// directions - including the two-argument <c>TryParse</c> a reader that does
/// not care about the local mark still calls.
/// </summary>
public class HumanWorkValuesTests
{
    [Theory]
    [InlineData(HumanWorkValues.Human, true, false)]
    [InlineData(HumanWorkValues.Local, true, true)]
    [InlineData(HumanWorkValues.Agent, false, false)]
    [InlineData(HumanWorkValues.Inherit, null, false)]
    public void ANameAndItsValue_AgreeBothWays(string name, bool? value, bool local)
    {
        Assert.Equal(name, HumanWorkValues.Name(value, local));

        Assert.True(HumanWorkValues.TryParse(name, out var parsed, out var parsedLocal));
        Assert.Equal(value, parsed);
        Assert.Equal(local, parsedLocal);

        // A reader that does not ask about the mark reads local as human work.
        Assert.True(HumanWorkValues.TryParse(name, out var plain));
        Assert.Equal(value, plain);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Local")]
    [InlineData("sometimes")]
    public void AnythingElse_IsNotAName(string? name)
    {
        Assert.False(HumanWorkValues.TryParse(name, out _, out var local));
        Assert.False(local);
        Assert.False(HumanWorkValues.TryParse(name, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public void TheMark_CountsOnlyBesideHuman(bool? value) =>
        Assert.Equal(HumanWorkValues.Name(value), HumanWorkValues.Name(value, local: true));

    [Fact]
    public void TheUnknownNameSentence_NamesAllFour()
    {
        var sentence = IssueHumanWorkController.UnknownValue("sometimes");

        foreach (var name in new[] { HumanWorkValues.Human, HumanWorkValues.Local, HumanWorkValues.Agent, HumanWorkValues.Inherit })
            Assert.Contains(name, sentence);
    }
}
