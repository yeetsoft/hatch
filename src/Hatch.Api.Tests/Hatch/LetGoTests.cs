using System.Text.Json;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="LetGo.By"/> over hand-built trails, newest first: which runner
/// let a ticket go last, and what clears the record.
/// </summary>
public class LetGoTests
{
    private static readonly DateTimeOffset At = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private static (string Kind, string? Payload, DateTimeOffset At) Release(string? outcome, string? runner, int minutesAgo)
    {
        var payload = new Dictionary<string, object?> { ["from"] = "someone on somewhere", ["to"] = null };
        if (outcome is not null) payload["outcome"] = outcome;
        if (runner is not null) payload["runner"] = runner;
        return (EfHatchIssueEvent.ClaimReleased, JsonSerializer.Serialize(payload), At.AddMinutes(-minutesAgo));
    }

    /// <summary>A dropped release the board marked as having spent nothing.</summary>
    private static (string Kind, string? Payload, DateTimeOffset At) MarkedDrop(string runner, int minutesAgo) =>
        (EfHatchIssueEvent.ClaimReleased,
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["from"] = "someone on somewhere",
                ["to"] = null,
                ["outcome"] = ClaimOutcomes.Dropped,
                ["runner"] = runner,
                [SpentNothing.Marker] = true,
            }),
            At.AddMinutes(-minutesAgo));

    private static (string Kind, string? Payload, DateTimeOffset At) Other(string kind, string? payload, int minutesAgo) =>
        (kind, payload, At.AddMinutes(-minutesAgo));

    [Fact]
    public void ADroppedReleaseThatNamesItsRunner_IsTheRecord()
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        var by = LetGo.By([Release(ClaimOutcomes.Dropped, runner, 5)]);

        Assert.Equal(new LetGoBy(runner, At.AddMinutes(-5)), by);
    }

    [Fact]
    public void ATrailWithNoReleaseAtAll_RecordsNothing() =>
        Assert.Null(LetGo.By([]));

    [Fact]
    public void ADropWrittenBeforeThePayloadNamedTheRunner_RecordsNothing() =>
        Assert.Null(LetGo.By([Release(ClaimOutcomes.Dropped, null, 5)]));

    [Theory]
    [InlineData(ClaimOutcomes.Worked)]
    [InlineData(ClaimOutcomes.Preempted)]
    [InlineData(ClaimOutcomes.Recused)]
    [InlineData(ClaimOutcomes.Unservable)]
    [InlineData(ClaimOutcomes.Abandoned)]
    [InlineData(ClaimOutcomes.Unstarted)]
    [InlineData(ClaimOutcomes.UsageLimited)]
    [InlineData(null)]
    public void ANewerReleaseOfAnyOtherOutcome_ClearsTheRecord(string? outcome)
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        Assert.Null(LetGo.By([Release(outcome, runner, 1), Release(ClaimOutcomes.Dropped, runner, 5)]));
    }

    [Fact]
    public void ANewerStatusChange_ClearsTheRecord()
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        Assert.Null(LetGo.By([
            Other(EfHatchIssueEvent.StatusChanged, "{}", 1),
            Release(ClaimOutcomes.Dropped, runner, 5)]));
    }

    [Fact]
    public void ANewerAnswerFromAPerson_ClearsTheRecord_ButALapsesDoesNot()
    {
        var runner = $"runner-{Guid.NewGuid():N}";
        var drop = Release(ClaimOutcomes.Dropped, runner, 5);

        Assert.Null(LetGo.By([Other(EfHatchIssueEvent.Answered, "{\"questionId\":1}", 1), drop]));
        Assert.NotNull(LetGo.By([Other(EfHatchIssueEvent.Answered, "{\"questionId\":1,\"lapsed\":true}", 1), drop]));
    }

    [Fact]
    public void ANewerResume_ClearsTheRecord_ButAHoldDoesNot()
    {
        var runner = $"runner-{Guid.NewGuid():N}";
        var drop = Release(ClaimOutcomes.Dropped, runner, 5);

        Assert.Null(LetGo.By([Other(EfHatchIssueEvent.Resumed, "{}", 1), drop]));
        Assert.Equal(runner, LetGo.By([Other(EfHatchIssueEvent.Held, "{}", 1), drop])?.Runner);
    }

    [Fact]
    public void ADropNewerThanAResume_IsStillTheRecord()
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        var by = LetGo.By([Release(ClaimOutcomes.Dropped, runner, 1), Other(EfHatchIssueEvent.Resumed, "{}", 5)]);

        Assert.Equal(runner, by?.Runner);
    }

    private static int Count(params (string Kind, string? Payload, DateTimeOffset At)[] newestFirst) =>
        LetGo.Count(newestFirst.Select(e => (e.Kind, e.Payload)));

    [Fact]
    public void Count_StopsAtAResume()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var resumed = Other(EfHatchIssueEvent.Resumed, "{}", 0);

        Assert.Equal(1, Count(drop, resumed, drop, drop));
        Assert.Equal(0, Count(resumed, drop, drop));
    }

    [Fact]
    public void Count_StepsOverAHold()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var held = Other(EfHatchIssueEvent.Held, "{}", 0);

        Assert.Equal(2, Count(drop, held, drop));
    }

    [Fact]
    public void Count_NeitherCountsNorStopsAtADropThatSpentNothing()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var marked = MarkedDrop("runner", 1);
        var worked = Release(ClaimOutcomes.Worked, "runner", 2);

        // Not counted: two plain drops with a marked one between them are two.
        Assert.Equal(2, Count(drop, marked, drop));
        Assert.Equal(0, Count(marked, marked, marked));

        // Not stopped at: the walk goes on through it to the drop behind.
        Assert.Equal(1, Count(marked, marked, drop));

        // And it is no worked release either: the walk still ends at one.
        Assert.Equal(1, Count(drop, marked, worked, drop));
    }

    [Fact]
    public void By_StepsOverADropThatSpentNothing_SoItsRunnerIsNotNamed()
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        Assert.Null(LetGo.By([MarkedDrop(runner, 1)]));
        Assert.Null(LetGo.By([MarkedDrop(runner, 1), MarkedDrop(runner, 5)]));
    }

    [Fact]
    public void By_NamesAnEarlierRealDrop_BehindADropThatSpentNothing()
    {
        var earlier = $"runner-{Guid.NewGuid():N}";
        var marked = $"runner-{Guid.NewGuid():N}";

        var by = LetGo.By([MarkedDrop(marked, 1), Release(ClaimOutcomes.Dropped, earlier, 5)]);

        Assert.Equal(earlier, by?.Runner);
    }

    [Fact]
    public void By_StillStopsAtAStatusChange_BehindADropThatSpentNothing()
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        Assert.Null(LetGo.By([
            MarkedDrop(runner, 1),
            Other(EfHatchIssueEvent.StatusChanged, "{}", 2),
            Release(ClaimOutcomes.Dropped, runner, 5)]));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("not json", false)]
    [InlineData("{\"outcome\":\"dropped\"}", false)]
    [InlineData("{\"outcome\":\"dropped\",\"spentNothing\":false}", false)]
    [InlineData("{\"outcome\":\"dropped\",\"spentNothing\":\"true\"}", false)]
    [InlineData("{\"outcome\":\"dropped\",\"spentNothing\":true}", true)]
    public void IsSpentNothing_ReadsOnlyAnExplicitTrue(string? payload, bool expected) =>
        Assert.Equal(expected, LetGo.IsSpentNothing(payload));

    [Fact]
    public void Count_StepsOverAnUnservableRelease()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var unservable = Release(ClaimOutcomes.Unservable, "runner", 1);

        Assert.Equal(2, Count(drop, unservable, drop));
    }

    [Fact]
    public void Count_StepsOverAnAbandonedRelease()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var abandoned = Release(ClaimOutcomes.Abandoned, "runner", 1);
        var worked = Release(ClaimOutcomes.Worked, "runner", 2);

        // Neither counted...
        Assert.Equal(2, Count(drop, abandoned, drop));

        // ...nor stopped at.
        Assert.Equal(1, Count(drop, abandoned, worked, drop));
    }

    [Fact]
    public void Count_StepsOverAnUnstartedRelease()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var unstarted = Release(ClaimOutcomes.Unstarted, "runner", 1);
        var worked = Release(ClaimOutcomes.Worked, "runner", 2);

        // Neither counted...
        Assert.Equal(2, Count(drop, unstarted, drop));

        // ...nor stopped at: newest first, an unstarted before a worked counts zero
        // and the walk ends at the worked.
        Assert.Equal(0, Count(unstarted, worked, drop));
        Assert.Equal(1, Count(drop, unstarted, worked, drop));
    }

    [Fact]
    public void Count_StepsOverAUsageLimitedRelease()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var limited = Release(ClaimOutcomes.UsageLimited, "runner", 1);
        var worked = Release(ClaimOutcomes.Worked, "runner", 2);

        // Neither counted...
        Assert.Equal(2, Count(drop, limited, drop));

        // ...nor stopped at: newest first, a usage-limited before a worked counts zero
        // and the walk ends at the worked.
        Assert.Equal(0, Count(limited, worked, drop));
        Assert.Equal(1, Count(drop, limited, worked, drop));
    }

    [Fact]
    public void Count_AnUnservableBetweenAWorkedAndADrop_ChangesNothing()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var unservable = Release(ClaimOutcomes.Unservable, "runner", 1);
        var worked = Release(ClaimOutcomes.Worked, "runner", 2);

        Assert.Equal(1, Count(drop, unservable, worked, drop));
    }

    [Fact]
    public void Count_StopsAtARecusedRelease()
    {
        var drop = Release(ClaimOutcomes.Dropped, "runner", 0);
        var recused = Release(ClaimOutcomes.Recused, "runner", 1);

        Assert.Equal(1, Count(drop, recused, drop));
    }

    [Fact]
    public void TakesLapsesClearsAndComments_AreSteppedOver()
    {
        var runner = $"runner-{Guid.NewGuid():N}";

        var by = LetGo.By([
            Other(EfHatchIssueEvent.ClaimTaken, "{}", 1),
            Other(EfHatchIssueEvent.ClaimLapsed, "{}", 2),
            Other(EfHatchIssueEvent.ClaimCleared, "{}", 3),
            Other(EfHatchIssueEvent.Commented, "{}", 4),
            Release(ClaimOutcomes.Dropped, runner, 5)]);

        Assert.Equal(runner, by?.Runner);
    }

    [Fact]
    public void TheNewestDrop_IsTheRecord_WhoeverLetGoBefore()
    {
        var first = $"runner-{Guid.NewGuid():N}";
        var second = $"runner-{Guid.NewGuid():N}";

        var by = LetGo.By([Release(ClaimOutcomes.Dropped, second, 1), Release(ClaimOutcomes.Dropped, first, 5)]);

        Assert.Equal(second, by?.Runner);
    }
}
