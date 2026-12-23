using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// How long the merge train's clock waits between looks: a loop the board has told it drives nothing
/// looks every 30 seconds at the most, and a project named for it ends that wait at once.
/// </summary>
public sealed partial class MergeTrainTests
{
    private static readonly TimeSpan Five = TimeSpan.FromSeconds(5);

    private static ReadoutState Readout(IReadOnlyList<string>? told, TimeSpan? agedBy = null)
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var readout = new ReadoutState(clock);
        if (told is not null) readout.SetDrives(told);
        if (agedBy is { } by) clock.Advance(by);
        return readout;
    }

    [Fact]
    public void A_loop_not_yet_told_anything_waits_its_own_interval() =>
        Assert.Equal(Five, MergeTrain.WaitAfterTick(Readout(null), Five));

    [Fact]
    public void A_loop_told_it_drives_nothing_waits_thirty_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(30), MergeTrain.WaitAfterTick(Readout([]), Five));

    [Fact]
    public void A_loop_that_drives_a_project_waits_its_own_interval() =>
        Assert.Equal(Five, MergeTrain.WaitAfterTick(Readout(["AER"]), Five));

    [Fact]
    public void A_loop_whose_drives_have_aged_out_waits_its_own_interval()
    {
        var readout = Readout(["AER"], ReadoutState.DefaultDriveBound + TimeSpan.FromSeconds(1));

        Assert.True(readout.DrivesAgedOut);
        Assert.Equal(Five, MergeTrain.WaitAfterTick(readout, Five));
    }

    [Fact]
    public void A_loop_told_nothing_keeps_a_longer_interval_of_its_own() =>
        Assert.Equal(TimeSpan.FromSeconds(45), MergeTrain.WaitAfterTick(Readout([]), TimeSpan.FromSeconds(45)));

    private static Rig Quiet(string[] drives)
    {
        var rig = new Rig();
        rig.H.Wire.Json("GET", Review, Array.Empty<ReviewCheckDto>());
        rig.H.Wire.Json("GET", "/api/trunk-builds", Array.Empty<TrunkBuildDto>());
        rig.H.Wire.Json("GET", "/api/projects", Array.Empty<ProjectDto>());
        rig.H.Wire.Serve("GET", RunnerRoute, _ => JsonSerializer.Serialize(RunnerAnswer(drives, 90), Fixtures.Json));
        rig.Runtime.Readout.SetDrives(drives);
        return rig;
    }

    /// <summary>Fake seconds from the first look at what is in review to the second, to the nearest step.</summary>
    private static async Task<double> SecondsBetweenFirstTwoLooksAsync(Rig rig)
    {
        await using var train = MergeTrain.Start(rig.Runtime, Five, TimeSpan.FromSeconds(Interval));
        await Harness.Eventually(() => rig.H.Wire.Count("GET", Review) >= 1, "the first look");
        var first = rig.Clock.GetUtcNow();

        await StepUntilAsync(rig, () => rig.H.Wire.Count("GET", Review) >= 2, "the second look");
        return (rig.Clock.GetUtcNow() - first).TotalSeconds;
    }

    // Ranges, not exact counts: a busy machine arms the timer late.
    [Fact]
    public async Task A_loop_told_nothing_looks_again_in_thirty_to_sixty_seconds()
    {
        using var rig = Quiet([]);

        var waited = await SecondsBetweenFirstTwoLooksAsync(rig);

        Assert.InRange(waited, 30, 60);
    }

    [Fact]
    public async Task A_loop_that_drives_looks_again_in_five_to_thirty_seconds()
    {
        using var rig = Quiet(["AER"]);

        var waited = await SecondsBetweenFirstTwoLooksAsync(rig);

        Assert.InRange(waited, 5, 30);
    }

    [Fact]
    public async Task A_project_named_for_a_loop_that_had_none_is_looked_at_with_the_clock_still()
    {
        using var rig = Quiet([]);

        await using var train = MergeTrain.Start(rig.Runtime, Five, TimeSpan.FromSeconds(Interval));
        await Harness.Eventually(() => rig.H.Wire.Count("GET", Review) >= 1, "the first look");

        rig.Runtime.Readout.SetDrives(["AER"]);

        await Harness.Eventually(() => rig.H.Wire.Count("GET", Review) >= 2, "a second look with no time passed");
    }
}
