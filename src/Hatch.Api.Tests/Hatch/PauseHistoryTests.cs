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
}
