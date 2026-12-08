namespace Hatch.Cli.Tests;

/// <summary>
/// The two-source aggregation: <see cref="Provision"/> writes <see cref="InstallSlot.Declared"/>, a
/// <c>global.json</c> pin check writes <see cref="InstallSlot.Pin"/>, and neither can clear the
/// other's failure of the same id.
/// </summary>
public sealed class InstallSlotTests
{
    [Fact]
    public void Nothing_recorded_is_null()
    {
        var slot = new InstallSlot();

        Assert.Null(slot.Answer());
    }

    [Fact]
    public void A_pin_fine_report_never_clears_a_declared_failure_for_the_same_id()
    {
        var slot = new InstallSlot();

        slot.Record(InstallSlot.Declared, "dotnet", "could not install");
        slot.Record(InstallSlot.Pin, "dotnet", null);

        Assert.Equal(("dotnet", "could not install"), slot.Answer());
    }

    [Fact]
    public void A_declared_fine_report_never_clears_a_pin_failure_for_the_same_id()
    {
        var slot = new InstallSlot();

        slot.Record(InstallSlot.Pin, "dotnet", "the pin is unmet");
        slot.Record(InstallSlot.Declared, "dotnet", null);

        Assert.Equal(("dotnet", "the pin is unmet"), slot.Answer());
    }

    [Fact]
    public void Either_sources_failure_wins_over_the_others_fine()
    {
        var slot = new InstallSlot();

        slot.Record(InstallSlot.Declared, "docker", null);
        slot.Record(InstallSlot.Pin, "dotnet", "the pin is unmet");

        Assert.Equal(("dotnet", "the pin is unmet"), slot.Answer());
    }

    [Fact]
    public void Both_sources_fine_is_fine()
    {
        var slot = new InstallSlot();

        slot.Record(InstallSlot.Declared, "docker", null);
        slot.Record(InstallSlot.Pin, "dotnet", null);

        var answer = slot.Answer();
        Assert.NotNull(answer);
        Assert.Null(answer!.Value.Why);
    }

    [Fact]
    public void A_different_ids_fine_report_does_not_clear_a_held_declared_failure()
    {
        var slot = new InstallSlot();

        slot.Record(InstallSlot.Declared, "dotnet", "no network");
        slot.Record(InstallSlot.Declared, "node", null);

        Assert.Equal(("dotnet", "no network"), slot.Answer());
    }

    [Fact]
    public void A_different_ids_fine_report_does_not_clear_a_held_pin_failure()
    {
        var slot = new InstallSlot();

        slot.Record(InstallSlot.Pin, "dotnet", "the pin is unmet");
        slot.Record(InstallSlot.Pin, "node", null);

        Assert.Equal(("dotnet", "the pin is unmet"), slot.Answer());
    }
}
