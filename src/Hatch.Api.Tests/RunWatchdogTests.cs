using System.Reflection;
using Xunit.Sdk;

namespace Hatch.Api.Tests;

/// <summary>
/// <see cref="RunWatchdog"/> on its own, with no test host and no sleeping -
/// HA-3396's rule, that a case running 210 seconds, or the host outside a case
/// stalled for 150, is named, and nothing sooner is, plus a read-back of the attribute
/// that applies it, since xUnit ignores a misnamed hook in silence.
/// </summary>
public class RunWatchdogTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, DateTimeOffset> Running(string name, int secondsAgo) =>
        new() { [name] = Now.AddSeconds(-secondsAgo) };

    [Fact]
    public void ACaseAt209Seconds_IsLeftAlone() =>
        Assert.Null(RunWatchdog.Check(Now, Running("SomeTests.TheCase", 209), idleSince: null));

    [Fact]
    public void ACaseAtItsOwn150SecondBudget_IsLeftAlone_SoItsDeadlineCanNameTheStep() =>
        Assert.Null(RunWatchdog.Check(Now, Running("SomeTests.TheCase", 150), idleSince: null));

    [Fact]
    public void ACaseAt210Seconds_IsNamed()
    {
        var message = RunWatchdog.Check(Now, Running("SomeTests.TheCase", 210), idleSince: null);

        Assert.Equal("SomeTests.TheCase has been running for 210s: the host is stalled in it", message);
    }

    [Fact]
    public void OnlyTheStalledCase_IsNamed()
    {
        var running = new Dictionary<string, DateTimeOffset>
        {
            ["SomeTests.Fresh"] = Now.AddSeconds(-3),
            ["SomeTests.Stuck"] = Now.AddSeconds(-300),
        };

        var message = RunWatchdog.Check(Now, running, idleSince: null);

        Assert.Contains("SomeTests.Stuck", message, StringComparison.Ordinal);
        Assert.DoesNotContain("SomeTests.Fresh", message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIdleHostAt149Seconds_IsLeftAlone() =>
        Assert.Null(RunWatchdog.Check(Now, new Dictionary<string, DateTimeOffset>(), Now.AddSeconds(-149), "SomeTests.TheLast"));

    [Fact]
    public void AnIdleHostAt150Seconds_NamesTheLastCase()
    {
        var message = RunWatchdog.Check(Now, new Dictionary<string, DateTimeOffset>(), Now.AddSeconds(-150), "SomeTests.TheLast");

        Assert.Equal("no test has run for 150s since SomeTests.TheLast: the host is stalled outside a case", message);
    }

    [Fact]
    public void AHostThatHasNotRunAnythingYet_IsLeftAlone() =>
        Assert.Null(RunWatchdog.Check(Now, new Dictionary<string, DateTimeOffset>(), idleSince: null));

    [Theory]
    [InlineData("Hatch.Api.Tests.E2e", true)]
    [InlineData("Hatch.Api.Tests.E2e.Pages", true)]
    [InlineData("Hatch.Api.Tests.E2eOther", false)]
    [InlineData("Hatch.Api.Tests.Hatch", false)]
    [InlineData(null, false)]
    public void OnlyE2eCases_AreWatchedForRunningTooLong(string? ns, bool watched) =>
        Assert.Equal(watched, RunWatchdog.Watches(ns));

    [Fact]
    public void TheAssemblyAttribute_IsThisHook_AndXunitCanUseIt()
    {
        var assembly = typeof(RunWatchdog).Assembly;

        var attribute = Assert.Single(assembly.GetCustomAttributes<RunWatchdogAttribute>());
        Assert.IsAssignableFrom<BeforeAfterTestAttribute>(attribute);
        Assert.Contains(assembly.GetCustomAttributesData(), a => a.AttributeType == typeof(RunWatchdogAttribute));
    }
}
