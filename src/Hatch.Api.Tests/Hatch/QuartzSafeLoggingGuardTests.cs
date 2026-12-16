using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Keeps true what lets the classes that boot a host run at the same time: every test host takes
/// its Quartz loggers from a factory nothing disposes, and names its scheduler, by way of
/// <see cref="QuartzSafeLogging.UseQuartzSafeLogging"/>. A host built without it lets one class's
/// disposal break the next class's scheduler, at random, and only when the two happen to overlap.
/// No database is needed.
/// </summary>
public class QuartzSafeLoggingGuardTests
{
    private const string Instruction = "register QuartzSafeLoggerFactory with UseQuartzSafeLogging";

    /// <summary>
    /// Every file in this project that makes a host - a class derived from
    /// <c>WebApplicationFactory&lt;</c>, or a call to <c>AddQuartz</c> - also registers the wrapper.
    /// A new one that does not is named here, before it has made anybody's run fail.
    /// </summary>
    [Fact]
    public void EveryFileThatBuildsAHostRegistersTheQuartzSafeLogger()
    {
        var project = Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests");
        var own = new[] { nameof(QuartzSafeLoggingGuardTests), nameof(QuartzSafeLoggerFactory) }.Select(n => n + ".cs").ToHashSet();

        var offenders = Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(project, path) && !own.Contains(Path.GetFileName(path)))
            .Select(path => (path, text: File.ReadAllText(path)))
            .Where(file => (file.text.Contains(": WebApplicationFactory<", StringComparison.Ordinal)
                            || file.text.Contains("AddQuartz(", StringComparison.Ordinal))
                           && !file.text.Contains("UseQuartzSafeLogging(", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(project, file.path))
            .Order()
            .ToList();

        Assert.True(offenders.Count == 0, $"{Instruction}: {string.Join(", ", offenders)}");
    }

    /// <summary>
    /// The registration does what it is for, with no host: the first factory to be resolved is
    /// disposed - as a finished class's host is - and a Quartz logger still logs, from that
    /// factory and from a second host's. Each registration also names its scheduler differently.
    /// </summary>
    [Fact]
    public void AQuartzLoggerSurvivesTheHostThatBoundItBeingDisposed()
    {
        var first = Host();
        var second = Host();
        var bound = first.GetRequiredService<ILoggerFactory>();
        var other = second.GetRequiredService<ILoggerFactory>();

        first.Dispose();

        var failure = Record.Exception(() =>
        {
            bound.CreateLogger("Quartz.Foo").LogInformation("a line from a scheduler whose host has gone");
            other.CreateLogger("Quartz.Core.QuartzScheduler").LogWarning("and another");
        });
        Assert.True(failure is null, $"{Instruction}: {failure}");

        var names = new[] { second, Host() }.Select(sp => sp.GetRequiredService<IOptions<QuartzOptions>>().Value["quartz.scheduler.instanceName"]).ToList();
        Assert.All(names, name => Assert.StartsWith("HatchTests-", name));
        Assert.Equal(2, names.Distinct().Count());
        second.Dispose();
    }

    /// <summary>A container as a host has one: logging, and then what a test host registers.</summary>
    private static ServiceProvider Host()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        QuartzSafeLogging.Register(services);
        return services.BuildServiceProvider();
    }

    private static bool IsBuildOutput(string project, string path)
    {
        var first = Path.GetRelativePath(project, path).Split(Path.DirectorySeparatorChar)[0];
        return first is "obj" or "bin";
    }
}
