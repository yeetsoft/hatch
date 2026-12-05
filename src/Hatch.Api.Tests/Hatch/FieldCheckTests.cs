using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The rule alone, on a type that has nothing to do with a todo: it takes what was seen, what is there and what is wanted, so
/// anything that holds a value can use it.
/// </summary>
public class FieldCheckTests
{
    private sealed record Version(int Major, string Tag);

    [Fact]
    public void WhatWasSeenStillThere_IsWritten()
    {
        Assert.Equal(FieldVerdict.Write, FieldCheck.Judge(new Version(1, "a"), new Version(1, "a"), new Version(2, "b")));
        Assert.Equal(FieldVerdict.Write, FieldCheck.Judge<string?>(null, null, "x"));
    }

    [Fact]
    public void TheNewValueAlreadyThere_IsTheSame_WhateverWasSeen()
    {
        Assert.Equal(FieldVerdict.Same, FieldCheck.Judge(new Version(1, "a"), new Version(2, "b"), new Version(2, "b")));
        Assert.Equal(FieldVerdict.Same, FieldCheck.Judge(1, 1, 1));
        Assert.Equal(FieldVerdict.Same, FieldCheck.Judge<string?>("seen", null, null));
    }

    [Fact]
    public void AnythingElseThere_IsAClash()
    {
        Assert.Equal(FieldVerdict.Clash, FieldCheck.Judge(new Version(1, "a"), new Version(3, "c"), new Version(2, "b")));
        Assert.Equal(FieldVerdict.Clash, FieldCheck.Judge<string?>(null, "someone's", "mine"));
        Assert.Equal(FieldVerdict.Clash, FieldCheck.Judge<string?>("seen", null, "mine"));
    }

    [Fact]
    public void TwoValuesAreOneWhereTheComparerSaysSo()
    {
        var byMajor = EqualityComparer<Version>.Create((a, b) => a?.Major == b?.Major, v => v.Major);

        // Only the tag differs, which this comparer does not see.
        Assert.Equal(FieldVerdict.Write, FieldCheck.Judge(new Version(1, "a"), new Version(1, "z"), new Version(2, "b"), byMajor));
        Assert.Equal(FieldVerdict.Same, FieldCheck.Judge(new Version(1, "a"), new Version(2, "z"), new Version(2, "b"), byMajor));
        Assert.Equal(FieldVerdict.Clash, FieldCheck.Judge(new Version(1, "a"), new Version(3, "z"), new Version(2, "b"), byMajor));

        // And the default comparer does see it.
        Assert.Equal(FieldVerdict.Clash, FieldCheck.Judge(new Version(1, "a"), new Version(1, "z"), new Version(2, "b")));
    }

    [Fact]
    public void TheSameIsTestedFirst_SoAStaleSenderWhoWantsWhatIsThereHasNoClash()
    {
        // Seen differs from there, and wanted equals there: nobody has been overwritten.
        Assert.Equal(FieldVerdict.Same, FieldCheck.Judge("old", "new", "new"));
        // Seen equals there and wanted equals there: nothing to write either.
        Assert.Equal(FieldVerdict.Same, FieldCheck.Judge("new", "new", "new"));
    }
}
