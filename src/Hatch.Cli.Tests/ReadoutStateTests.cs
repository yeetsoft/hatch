namespace Hatch.Cli.Tests;

/// <summary>
/// The one object a live increment and the idle loop between them both write
/// to - what it remembers, and what it forgets.
/// </summary>
public sealed class ReadoutStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BeginningAnIncrement_ClearsWhateverIdleLineWasShowing()
    {
        var state = new ReadoutState();
        state.SetIdle("nothing on the board is an agent's to move", Now);

        state.BeginIncrement("HA-1", "A ticket", "In Progress -> In Review", null, Now);

        var snapshot = state.Snapshot();
        Assert.NotNull(snapshot.Increment);
        Assert.Null(snapshot.Idle);
    }

    [Fact]
    public void Activity_UpdatesTheRunningIncrementAndKeepsTheLastToolWhenNoneIsGiven()
    {
        var state = new ReadoutState();
        state.BeginIncrement("HA-1", "A ticket", "W", null, Now);

        state.Activity(100, Now.AddSeconds(1), "Bash  make build");
        state.Activity(250, Now.AddSeconds(2), lastTool: null);

        var inc = state.Snapshot().Increment;
        Assert.Equal(250, inc!.TokensSoFar);
        Assert.Equal(Now.AddSeconds(2), inc.LastActivityAt);
        Assert.Equal("Bash  make build", inc.LastTool);
    }

    [Fact]
    public void ActivityAfterTheIncrementEnded_IsDropped()
    {
        var state = new ReadoutState();
        state.BeginIncrement("HA-1", "A ticket", "W", null, Now);
        state.EndIncrement();

        state.Activity(999, Now, "Bash  rm -rf /");

        Assert.Null(state.Snapshot().Increment);
    }

    [Fact]
    public void EndingAnIncrement_LeavesNothingShowingUntilTheNextOneBegins()
    {
        var state = new ReadoutState();
        state.BeginIncrement("HA-1", "A ticket", "W", null, Now);

        state.EndIncrement();

        var snapshot = state.Snapshot();
        Assert.Null(snapshot.Increment);
        Assert.Null(snapshot.Idle);
    }

    [Fact]
    public void RunnerAndUsage_AreRememberedAcrossIncrements()
    {
        var state = new ReadoutState();
        var runner = new RunnerSnapshot("Chrissy", "Nathan", 3, TimeSpan.FromMinutes(5), 1.5m, null);
        state.SetRunner(runner);
        state.SetUsage([new UsageWindow("session", "Session", 0.5, null)], Now, "probe");

        state.BeginIncrement("HA-1", "A ticket", "W", null, Now);
        state.EndIncrement();

        var snapshot = state.Snapshot();
        Assert.Equal(runner, snapshot.Runner);
        Assert.Single(snapshot.UsageWindows);
    }

    [Fact]
    public void SetUsage_StampsTheInstantItWasRead_AndALaterCallMovesIt()
    {
        var state = new ReadoutState();

        state.SetUsage([new UsageWindow("session", "Session", 0.5, null)], Now, "stream");
        Assert.Equal(Now, state.Snapshot().UsageReadAt);

        var later = Now.AddMinutes(10);
        state.SetUsage([new UsageWindow("session", "Session", 0.6, null)], later, "probe");
        Assert.Equal(later, state.Snapshot().UsageReadAt);
    }

    [Fact]
    public void SetUsage_StampsTheSourceItWasGiven()
    {
        var state = new ReadoutState();

        state.SetUsage([new UsageWindow("session", "Session", 0.5, null)], Now, "stream");
        Assert.Equal("stream", state.Snapshot().UsageSource);

        state.SetUsage([new UsageWindow("session", "Session", 0.6, null)], Now, "probe");
        Assert.Equal("probe", state.Snapshot().UsageSource);
    }

    [Fact]
    public void SetProbeOff_IsIndependentOfSetUsage()
    {
        var state = new ReadoutState();
        Assert.Null(state.Snapshot().UsageProbeOff);

        state.SetProbeOff("the CLI took /usage as a model turn");
        Assert.Equal("the CLI took /usage as a model turn", state.Snapshot().UsageProbeOff);
        Assert.Null(state.Snapshot().UsageSource);

        state.SetUsage([new UsageWindow("session", "Session", 0.5, null)], Now, "stream");
        Assert.Equal("the CLI took /usage as a model turn", state.Snapshot().UsageProbeOff);
        Assert.Equal("stream", state.Snapshot().UsageSource);

        state.SetProbeOff(null);
        Assert.Null(state.Snapshot().UsageProbeOff);
    }

    [Fact]
    public void AHeardRestart_IsPendingUntilTaken_AndTakenOnce()
    {
        var state = new ReadoutState();

        state.Hear([new TrainRestartToldDto("AER", 1), new TrainRestartToldDto("LAB", 4)]);

        Assert.Equal(["AER:1", "LAB:4"], state.TakeRestarts().Select(r => $"{r.Project}:{r.Sequence}").Order().ToList());
        Assert.Empty(state.TakeRestarts());
    }

    [Fact]
    public void WhenAProjectIsToldOfSeveralRestarts_TheHighestWins()
    {
        var state = new ReadoutState();

        state.Hear([new TrainRestartToldDto("AER", 2), new TrainRestartToldDto("AER", 3), new TrainRestartToldDto("AER", 1)]);

        Assert.Equal(new TrainRestartToldDto("AER", 3), Assert.Single(state.TakeRestarts()));
    }

    [Fact]
    public void ARestartAtOrBelowTheOneConfirmed_IsIgnored_AndAHigherOneIsNot()
    {
        var state = new ReadoutState();
        state.Heard("AER", 2);

        state.Hear([new TrainRestartToldDto("AER", 1), new TrainRestartToldDto("AER", 2)]);
        Assert.Empty(state.TakeRestarts());

        state.Hear([new TrainRestartToldDto("AER", 3)]);
        Assert.Equal(new TrainRestartToldDto("AER", 3), Assert.Single(state.TakeRestarts()));
    }

    [Fact]
    public void ARestartTakenButNeverConfirmed_IsHeardAgain()
    {
        var state = new ReadoutState();
        state.Hear([new TrainRestartToldDto("AER", 1)]);
        state.TakeRestarts();

        state.Hear([new TrainRestartToldDto("AER", 1)]);

        Assert.Single(state.TakeRestarts());
    }

    [Fact]
    public void HearingNullOrNothing_ChangesNothing()
    {
        var state = new ReadoutState();

        state.Hear(null);
        state.Hear([]);

        Assert.Empty(state.TakeRestarts());
    }

    [Fact]
    public void ProjectNamed_EndsWhenNoneBecomesOne_FromNotToldAndFromTold()
    {
        var fresh = new ReadoutState();
        var before = fresh.ProjectNamed;
        fresh.SetDrives(["AER"]);
        Assert.True(before.IsCompleted);

        var told = new ReadoutState();
        told.SetDrives([]);
        var waiting = told.ProjectNamed;
        Assert.False(waiting.IsCompleted);
        told.SetDrives(["AER"]);
        Assert.True(waiting.IsCompleted);
    }

    [Fact]
    public void ProjectNamed_DoesNotEndForOneToOneOrNoneToNone()
    {
        var state = new ReadoutState();
        state.SetDrives([]);
        var none = state.ProjectNamed;
        state.SetDrives([]);
        Assert.False(none.IsCompleted);

        state.SetDrives(["AER"]);
        var one = state.ProjectNamed;
        Assert.NotSame(none, one);
        state.SetDrives(["AER", "HA"]);
        state.SetDrives(["HA"]);
        Assert.False(one.IsCompleted);
    }

    [Fact]
    public void ProjectNamed_IsFreshAfterEachNaming()
    {
        var state = new ReadoutState();
        state.SetDrives(["AER"]);
        state.SetDrives([]);
        var again = state.ProjectNamed;
        Assert.False(again.IsCompleted);

        state.SetDrives(["AER"]);

        Assert.True(again.IsCompleted);
    }
}
