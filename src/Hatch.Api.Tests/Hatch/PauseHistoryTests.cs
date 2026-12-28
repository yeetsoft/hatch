using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>When an issue was paused, folded from the priority changes of it and its ancestors.</summary>
public class PauseHistoryTests
{
    private const long Card = 1;
    private const long Story = 2;
    private const long Epic = 3;

    private static readonly DateTimeOffset Start = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Hour(int hours) => Start.AddHours(hours);

    private static (long Id, int? Priority)[] Alone(int? today = null) => [(Card, today)];

    private static ILookup<long, PauseHistory.Change> Trail(params (long Issue, int Hour, int? From, int? To)[] changes) =>
        changes
            .Select((c, i) => new PauseHistory.Change(c.Issue, i, Hour(c.Hour), c.From, c.To))
            .ToLookup(c => c.IssueId);

    private static double Hours(
        (long Id, int? Priority)[] chain, ILookup<long, PauseHistory.Change> changes, int from = 0, int to = 100) =>
        PauseHistory.PausedBetween(chain, changes, Hour(from), Hour(to)).TotalHours;

    [Fact]
    public void WithNoChanges_TheLevelOnTheRowHoldsThroughout()
    {
        Assert.Equal(100, Hours(Alone(PriorityLevels.Paused), Trail()));
        Assert.Equal(0, Hours(Alone(), Trail()));
    }

    [Fact]
    public void AtAnInstant_TheNewestChangeAtOrBeforeItHolds_ElseWhatTheFirstOneReplaced()
    {
        var trail = Trail(
            (Card, 10, PriorityLevels.Paused, null),
            (Card, 20, null, PriorityLevels.Paused));

        Assert.True(PauseHistory.PausedAt(Alone(), trail, Hour(5)));
        Assert.False(PauseHistory.PausedAt(Alone(), trail, Hour(10)));
        Assert.True(PauseHistory.PausedAt(Alone(), trail, Hour(20)));
    }

    [Fact]
    public void TwoPauses_AreBothCounted()
    {
        var trail = Trail(
            (Card, 10, null, PriorityLevels.Paused), (Card, 15, PriorityLevels.Paused, null),
            (Card, 30, null, PriorityLevels.Paused), (Card, 37, PriorityLevels.Paused, null));

        Assert.Equal(12, Hours(Alone(), trail));
    }

    [Fact]
    public void APauseIsClippedToTheRange_AndOneOutsideItCountsNothing()
    {
        var trail = Trail(
            (Card, 1, null, PriorityLevels.Paused), (Card, 2, PriorityLevels.Paused, null),
            (Card, 5, null, PriorityLevels.Paused), (Card, 15, PriorityLevels.Paused, null),
            (Card, 40, null, PriorityLevels.Paused), (Card, 60, PriorityLevels.Paused, null));

        Assert.Equal(15, Hours(Alone(), trail, from: 10, to: 50));
    }

    [Fact]
    public void PausedByItselfAndByItsEpicAtOnce_CountsOnce()
    {
        var chain = new (long, int?)[] { (Card, null), (Epic, null) };
        var trail = Trail(
            (Epic, 10, null, PriorityLevels.Paused), (Epic, 30, PriorityLevels.Paused, null),
            (Card, 20, null, PriorityLevels.Paused), (Card, 40, PriorityLevels.Paused, null));

        Assert.Equal(30, Hours(chain, trail));
    }

    [Fact]
    public void AnyOwnLevel_StopsTheWalk_NormalIncluded()
    {
        var chain = new (long, int?)[] { (Card, null), (Story, PriorityLevels.Normal), (Epic, PriorityLevels.Paused) };

        Assert.Equal(0, Hours(chain, Trail()));
    }

    [Fact]
    public void Inherit_PassesTheWalkOn_ForAsLongAsItLasts()
    {
        var chain = new (long, int?)[] { (Card, null), (Epic, PriorityLevels.Paused) };
        var trail = Trail((Card, 10, null, PriorityLevels.Expedited), (Card, 25, PriorityLevels.Expedited, null));

        Assert.Equal(85, Hours(chain, trail));
    }

    [Fact]
    public void ChangesAtOneInstant_TakeTheLaterEvent()
    {
        var trail = Trail(
            (Card, 10, null, PriorityLevels.Paused),
            (Card, 10, PriorityLevels.Paused, null));

        Assert.Equal(0, Hours(Alone(), trail));
    }

    [Fact]
    public void AnEmptyOrBackwardRange_IsNoTime()
    {
        Assert.Equal(0, Hours(Alone(PriorityLevels.Paused), Trail(), from: 10, to: 10));
        Assert.Equal(0, Hours(Alone(PriorityLevels.Paused), Trail(), from: 10, to: 5));
    }

    // ---- A paused project ----

    private static PauseHistory.Span[] Spans(params (int From, int To)[] spans) =>
        spans.Select(s => new PauseHistory.Span(Hour(s.From), Hour(s.To))).ToArray();

    [Fact]
    public void ASpan_PausesFromItsFirstInstant_AndNotFromItsLast()
    {
        var spans = Spans((10, 20));

        Assert.False(PauseHistory.PausedAt(Alone(), Trail(), Hour(9), spans));
        Assert.True(PauseHistory.PausedAt(Alone(), Trail(), Hour(10), spans));
        Assert.True(PauseHistory.PausedAt(Alone(), Trail(), Hour(19), spans));
        Assert.False(PauseHistory.PausedAt(Alone(), Trail(), Hour(20), spans));
    }

    [Fact]
    public void ASpan_IsClippedToTheRange_AndOneOutsideItCountsNothing()
    {
        var spans = Spans((10, 20), (200, 300));

        Assert.Equal(10, PauseHistory.PausedBetween(Alone(), Trail(), Hour(0), Hour(100), spans).TotalHours);
        Assert.Equal(5, PauseHistory.PausedBetween(Alone(), Trail(), Hour(15), Hour(100), spans).TotalHours);
        Assert.Equal(5, PauseHistory.PausedBetween(Alone(), Trail(), Hour(0), Hour(15), spans).TotalHours);
        Assert.Equal(0, PauseHistory.PausedBetween(Alone(), Trail(), Hour(30), Hour(100), spans).TotalHours);
    }

    [Fact]
    public void AProjectPausedFromTheBeginningToForever_IsPausedThroughoutAnyRange()
    {
        var spans = new[] { new PauseHistory.Span(DateTimeOffset.MinValue, DateTimeOffset.MaxValue) };

        Assert.Equal(100, PauseHistory.PausedBetween(Alone(), Trail(), Hour(0), Hour(100), spans).TotalHours);
    }

    [Fact]
    public void PausedByItsProjectAndByItself_CountsOnce()
    {
        var trail = Trail((Card, 15, null, PriorityLevels.Paused), (Card, 25, PriorityLevels.Paused, null));

        // The project 10-20, the card 15-25: 15 hours together, not 20.
        Assert.Equal(15, PauseHistory.PausedBetween(Alone(), trail, Hour(0), Hour(100), Spans((10, 20))).TotalHours);
    }

    [Fact]
    public void ACardSetNormalInAPausedProject_IsStillPaused_AsTheDispatcherReadsIt()
    {
        // The project's level is the project's own, whatever the card says of itself.
        var chain = new (long, int?)[] { (Card, PriorityLevels.Normal) };

        Assert.True(PauseHistory.PausedAt(chain, Trail(), Hour(15), Spans((10, 20))));
    }
}
