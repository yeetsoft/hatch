using Hatch.Api.Modules.Hatch;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Chat;

/// <summary>The messages already answered with cards: once each, for ten minutes, a thousand at most.</summary>
public class ChatLinkCardsRepliedTests
{
    private readonly FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));

    private ChatLinkCardsReplied New() => new(time);

    [Fact]
    public void AMessage_IsAddedOnce()
    {
        var replied = New();

        Assert.False(replied.Contains(1, "C1", "1.1"));
        Assert.True(replied.TryAdd(1, "C1", "1.1"));
        Assert.True(replied.Contains(1, "C1", "1.1"));
        Assert.False(replied.TryAdd(1, "C1", "1.1"));
    }

    [Fact]
    public void TheWorkspace_TheChannel_AndTheMessage_AreEachPartOfTheName()
    {
        var replied = New();
        replied.TryAdd(1, "C1", "1.1");

        Assert.False(replied.Contains(2, "C1", "1.1"));
        Assert.False(replied.Contains(1, "C2", "1.1"));
        Assert.False(replied.Contains(1, "C1", "1.2"));
    }

    [Fact]
    public void AfterTenMinutes_TheMessageIsGone_AndCanBeAddedAgain()
    {
        var replied = New();
        replied.TryAdd(1, "C1", "1.1");

        time.Advance(TimeSpan.FromMinutes(9));
        Assert.True(replied.Contains(1, "C1", "1.1"));

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.False(replied.Contains(1, "C1", "1.1"));
        Assert.True(replied.TryAdd(1, "C1", "1.1"));
        Assert.False(replied.TryAdd(1, "C1", "1.1"));
    }

    [Fact]
    public void TheThousandAndFirst_DropsTheFirst()
    {
        var replied = New();
        for (var n = 0; n < ChatLinkCardsReplied.Capacity; n++) replied.TryAdd(1, "C1", $"m{n}");
        Assert.True(replied.Contains(1, "C1", "m0"));

        Assert.True(replied.TryAdd(1, "C1", "last"));

        Assert.False(replied.Contains(1, "C1", "m0"));
        Assert.True(replied.Contains(1, "C1", "m1"));
        Assert.True(replied.Contains(1, "C1", "last"));
    }
}
