using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Chat;

/// <summary>The time a person waited on their runner: the union of the turns' spans, to now for one still open.</summary>
public class ChatWaitingRunWaitTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    private static (DateTimeOffset, DateTimeOffset?) Span(int from, int? to) =>
        (Now.AddMinutes(from), to is { } t ? Now.AddMinutes(t) : null);

    [Fact]
    public void NoTurns_IsNoWait() =>
        Assert.Equal(TimeSpan.Zero, ChatWaitingRunWait.Of([], Now));

    [Fact]
    public void AnEndedTurn_IsItsLength() =>
        Assert.Equal(TimeSpan.FromMinutes(4), ChatWaitingRunWait.Of([Span(-10, -6)], Now));

    [Fact]
    public void AnOpenTurn_CountsToNow() =>
        Assert.Equal(TimeSpan.FromMinutes(3), ChatWaitingRunWait.Of([Span(-3, null)], Now));

    [Fact]
    public void AnEndAfterNow_IsHeldToNow() =>
        Assert.Equal(TimeSpan.FromMinutes(3), ChatWaitingRunWait.Of([Span(-3, 5)], Now));

    [Fact]
    public void TurnsOpenAtOnce_CountOnce() =>
        Assert.Equal(TimeSpan.FromMinutes(8), ChatWaitingRunWait.Of([Span(-10, -4), Span(-8, -2), Span(-9, -3)], Now));

    [Fact]
    public void AGapBetweenTurns_IsLeftOut() =>
        Assert.Equal(TimeSpan.FromMinutes(3), ChatWaitingRunWait.Of([Span(-20, -19), Span(-10, -8)], Now));

    [Fact]
    public void ASpanEndingBeforeItStarts_CountsNothing() =>
        Assert.Equal(TimeSpan.Zero, ChatWaitingRunWait.Of([Span(-5, -9)], Now));
}
