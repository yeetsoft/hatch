using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="TrainWatch.Observe"/> alone, with no database under it: whether
/// a project's merge train has been stuck on the same head long enough that
/// its driver should be passed over.
/// </summary>
public class TrainWatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(10);

    private static EfHatchProject Project(long? watchedIssueId = null, DateTimeOffset? watchedSince = null, string[]? roster = null, string? passedOver = null) => new()
    {
        Key = "AER",
        Name = "Hatch",
        CreatedAt = Now,
        TrainWatchedIssueId = watchedIssueId,
        TrainWatchedSince = watchedSince,
        TrainStalledDrivers = RunnerTagColumn.Write(roster ?? []),
        TrainStalledDriver = passedOver,
    };

    private static Dispatch.TrainHead Head(long issueId = 1, string kind = WorkKinds.Merge, DateTimeOffset? broughtCurrentAt = null) =>
        new(ProjectId: 1, IssueId: issueId, Key: "AER-1", Kind: kind, BroughtCurrentAt: broughtCurrentAt);

    [Fact]
    public void ANewHead_RestartsTheClockAndIsNotYetStalled()
    {
        var project = Project();

        var stalled = TrainWatch.Observe(project, Head(), hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Equal(1, project.TrainWatchedIssueId);
        Assert.Equal(Now, project.TrainWatchedSince);
    }

    [Fact]
    public void ADifferentHeadThanTheOneWatched_ClearsTheLatestPassOverToo()
    {
        var project = Project(watchedIssueId: 9, watchedSince: Now.AddMinutes(-20), roster: ["a"], passedOver: "a");

        TrainWatch.Observe(project, Head(issueId: 1), hasDriver: true, Now, Bound);

        Assert.Null(project.TrainStalledDriver);
    }

    [Fact]
    public void AClearedHead_ClearsTheLatestPassOverToo()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a"], passedOver: "a");

        TrainWatch.Observe(project, null, hasDriver: true, Now, Bound);

        Assert.Null(project.TrainStalledDriver);
    }

    [Fact]
    public void ASameHeadWithNobodyToDrive_KeepsTheLatestPassOver()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a"], passedOver: "a");

        TrainWatch.Observe(project, Head(issueId: 1), hasDriver: false, Now, Bound);

        Assert.Equal("a", project.TrainStalledDriver);
    }

    [Fact]
    public void ADifferentHeadThanTheOneWatched_EmptiesTheRoster()
    {
        var project = Project(watchedIssueId: 9, watchedSince: Now.AddMinutes(-20), roster: ["a", "b"]);

        TrainWatch.Observe(project, Head(issueId: 1), hasDriver: true, Now, Bound);

        Assert.Equal("[]", project.TrainStalledDrivers);
    }

    [Fact]
    public void ADifferentHeadThanTheOneWatched_RestartsTheClockToo()
    {
        var project = Project(watchedIssueId: 9, watchedSince: Now.AddMinutes(-20));

        var stalled = TrainWatch.Observe(project, Head(issueId: 1), hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Equal(1, project.TrainWatchedIssueId);
        Assert.Equal(Now, project.TrainWatchedSince);
    }

    [Fact]
    public void TheSameHead_InsideTheWindow_IsNotStalledAndTheClockIsUntouched()
    {
        var since = Now.AddMinutes(-9);
        var project = Project(watchedIssueId: 1, watchedSince: since);

        var stalled = TrainWatch.Observe(project, Head(), hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Equal(since, project.TrainWatchedSince);
    }

    [Fact]
    public void TheSameHead_PastTheWindow_IsStalled()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-10));

        var stalled = TrainWatch.Observe(project, Head(), hasDriver: true, Now, Bound);

        Assert.True(stalled);
    }

    [Fact]
    public void ExactlyAtTheWindow_IsStalled()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now - Bound);

        Assert.True(TrainWatch.Observe(project, Head(), hasDriver: true, Now, Bound));
    }

    [Fact]
    public void OneTickShortOfTheWindow_IsNotStalled()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now - Bound + TimeSpan.FromTicks(1));

        Assert.False(TrainWatch.Observe(project, Head(), hasDriver: true, Now, Bound));
    }

    [Fact]
    public void ANullHead_ClearsTheWatchAndIsNotStalled()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a"]);

        var stalled = TrainWatch.Observe(project, null, hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Null(project.TrainWatchedIssueId);
        Assert.Null(project.TrainWatchedSince);
        Assert.Equal("[]", project.TrainStalledDrivers);
    }

    [Theory]
    [InlineData(WorkKinds.Hold)]
    [InlineData(WorkKinds.Pending)]
    [InlineData(WorkKinds.Pushback)]
    [InlineData(WorkKinds.Land)]
    public void AHeadNotMergeOrUpdate_ClearsTheWatchAndIsNotStalled(string kind)
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a"]);

        var stalled = TrainWatch.Observe(project, Head(kind: kind), hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Null(project.TrainWatchedIssueId);
        Assert.Null(project.TrainWatchedSince);
        Assert.Equal("[]", project.TrainStalledDrivers);
    }

    [Fact]
    public void NobodyLeftToDrive_OnTheSameHeadWithARoster_KeepsTheWatchAndRestartsTheClock()
    {
        // Every eligible runner has been passed over: the election is empty
        // because of the roster, so the roster must survive it.
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a"]);

        var stalled = TrainWatch.Observe(project, Head(issueId: 1), hasDriver: false, Now, Bound);

        Assert.False(stalled);
        Assert.Equal(1, project.TrainWatchedIssueId);
        Assert.Equal(Now, project.TrainWatchedSince);
        Assert.Equal(["a"], RunnerTagColumn.Read(project.TrainStalledDrivers));
    }

    [Fact]
    public void NobodyLeftToDrive_OnADifferentHead_ClearsTheRosterToo()
    {
        var project = Project(watchedIssueId: 9, watchedSince: Now.AddMinutes(-20), roster: ["a"]);

        TrainWatch.Observe(project, Head(issueId: 1), hasDriver: false, Now, Bound);

        Assert.Null(project.TrainWatchedIssueId);
        Assert.Equal("[]", project.TrainStalledDrivers);
    }

    [Fact]
    public void NobodyEligibleToDrive_ClearsTheWatchAndIsNotStalled()
    {
        // Nobody to pass the driver over to is not a driver's fault.
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20));

        var stalled = TrainWatch.Observe(project, Head(), hasDriver: false, Now, Bound);

        Assert.False(stalled);
        Assert.Null(project.TrainWatchedIssueId);
        Assert.Null(project.TrainWatchedSince);
    }

    [Fact]
    public void ABroughtCurrentMarkInsideTheWindow_DefersTheStall()
    {
        // The window is held to the later of the watch's own start and the
        // head's last BroughtCurrentAt - a build the train just started is
        // not thrown away just because the head itself has sat here a while.
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20));

        var stalled = TrainWatch.Observe(project, Head(broughtCurrentAt: Now.AddMinutes(-5)), hasDriver: true, Now, Bound);

        Assert.False(stalled);
    }

    [Fact]
    public void ABroughtCurrentMarkOutsideTheWindow_DoesNotDeferTheStall()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20));

        var stalled = TrainWatch.Observe(project, Head(broughtCurrentAt: Now.AddMinutes(-15)), hasDriver: true, Now, Bound);

        Assert.True(stalled);
    }

    [Fact]
    public void AProjectWhoseOnlyRowsAreHeld_HasNoHead_SoItIsNeverStalled()
    {
        // TrainHeadsAsync steps over a held row (a failing trunk's wait among them),
        // so a project with nothing else in its merge column reaches Observe with no head.
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20));

        var stalled = TrainWatch.Observe(project, null, hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Null(project.TrainWatchedIssueId);
    }

    // ---- NextPassOverAt ----

    [Fact]
    public void NextPassOverAt_IsTheWatchStartPlusTheBound()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-9));

        var next = TrainWatch.NextPassOverAt(project, Head(), hasDriver: true, Bound);

        Assert.Equal(Now.AddMinutes(-9) + Bound, next);
    }

    [Fact]
    public void NextPassOverAt_ABroughtCurrentMarkLaterThanTheWatchStart_CountsFromThere()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20));

        var next = TrainWatch.NextPassOverAt(project, Head(broughtCurrentAt: Now.AddMinutes(-5)), hasDriver: true, Bound);

        Assert.Equal(Now.AddMinutes(-5) + Bound, next);
    }

    [Fact]
    public void NextPassOverAt_WithNoDriver_IsNull()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-9));

        Assert.Null(TrainWatch.NextPassOverAt(project, Head(), hasDriver: false, Bound));
    }

    [Theory]
    [InlineData(WorkKinds.Hold)]
    [InlineData(WorkKinds.Pending)]
    [InlineData(WorkKinds.Pushback)]
    [InlineData(WorkKinds.Land)]
    public void NextPassOverAt_AHeadNotMergeOrUpdate_IsNull(string kind)
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-9));

        Assert.Null(TrainWatch.NextPassOverAt(project, Head(kind: kind), hasDriver: true, Bound));
    }

    [Fact]
    public void NextPassOverAt_ANullHead_IsNull()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-9));

        Assert.Null(TrainWatch.NextPassOverAt(project, null, hasDriver: true, Bound));
    }

    [Fact]
    public void NextPassOverAt_AProjectNotYetWatchingThisHead_IsNull()
    {
        var project = Project(watchedIssueId: 9, watchedSince: Now.AddMinutes(-9));

        Assert.Null(TrainWatch.NextPassOverAt(project, Head(issueId: 1), hasDriver: true, Bound));
    }

    [Fact]
    public void Forget_ClearsTheHead_BothClocks_AndTheWholeRoster()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a", "b"], passedOver: "b");
        project.TrainReadySince = Now.AddMinutes(-40);

        TrainWatch.Forget(project);

        Assert.Null(project.TrainWatchedIssueId);
        Assert.Null(project.TrainWatchedSince);
        Assert.Null(project.TrainReadySince);
        Assert.Null(project.TrainStalledDriver);
        Assert.Equal("[]", project.TrainStalledDrivers);
    }

    [Fact]
    public void AfterForget_TheSameHeadIsLookedAtAsForTheFirstTime()
    {
        var project = Project(watchedIssueId: 1, watchedSince: Now.AddMinutes(-20), roster: ["a"], passedOver: "a");
        project.TrainReadySince = Now.AddMinutes(-40);

        TrainWatch.Forget(project);
        var stalled = TrainWatch.Observe(project, Head(issueId: 1), hasDriver: true, Now, Bound);

        Assert.False(stalled);
        Assert.Equal(Now, project.TrainWatchedSince);
        Assert.Equal(Now, project.TrainReadySince);
        Assert.Equal("[]", project.TrainStalledDrivers);
    }
}
