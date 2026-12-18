using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A host's logger factory that keeps Quartz's own loggers off the host. Quartz holds its log
/// provider in a static that every host's <c>AddQuartz</c> rebinds to that host's
/// <see cref="ILoggerFactory"/>, last one wins, and nothing unbinds it when the host is disposed. So
/// a host that started after another and stopped first left a disposed factory for the next
/// scheduler to resolve a logger through (<c>ObjectDisposedException</c>), and that is why every
/// class that boots a host used to be in one collection and run alone.
///
/// <para>Here, a logger whose category starts <c>Quartz</c> comes from <see cref="QuartzLoggers"/>, a
/// factory nothing disposes, and any other comes from the host's own factory. Whichever host Quartz
/// last bound itself to, its loggers are the same ones. No test reads Quartz's own lines out of the
/// captured logs, so they go nowhere.</para>
///
/// <para>Register it with <see cref="UseQuartzSafeLogging"/>. A guard test
/// (<c>QuartzSafeLoggingGuardTests</c>) fails a factory that does not.</para>
/// </summary>
internal sealed class QuartzSafeLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    /// <summary>The one factory every host's Quartz loggers come from. Never disposed, on purpose.</summary>
    private static readonly ILoggerFactory QuartzLoggers = LoggerFactory.Create(logging => logging.ClearProviders());

    public ILogger CreateLogger(string categoryName) =>
        categoryName.StartsWith("Quartz", StringComparison.Ordinal)
            ? QuartzLoggers.CreateLogger(categoryName)
            : inner.CreateLogger(categoryName);

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    /// <summary>Disposes the host's own factory only; <see cref="QuartzLoggers"/> outlives every host.</summary>
    public void Dispose() => inner.Dispose();
}

/// <summary>The registration for <see cref="QuartzSafeLoggerFactory"/>.</summary>
internal static class QuartzSafeLogging
{
    /// <summary>
    /// Replaces the host's <see cref="ILoggerFactory"/> with a <see cref="QuartzSafeLoggerFactory"/> and
    /// gives its scheduler a name of its own. Hosts run at the same time, and
    /// <c>StdSchedulerFactory</c> hands back the same scheduler for the same name, so without a name
    /// per host a second host would share the first one's scheduler and database, and lose them when
    /// the first stopped.
    ///
    /// <para>Applied with <c>ConfigureTestServices</c>, after <c>Program.cs</c>, so the replacement
    /// lands after Quartz's own registrations. Call it before a case's own <c>services</c> are
    /// applied, so that those still win.</para>
    /// </summary>
    /// <param name="schedulerName">
    /// Left out, a fresh <c>HatchTests-&lt;guid&gt;</c> name as before. Given, two hosts share it -
    /// which is what a case testing two copies of one cluster wants, since Quartz's own clustering is
    /// by scheduler name, not instance id.
    /// </param>
    internal static IWebHostBuilder UseQuartzSafeLogging(this IWebHostBuilder builder, string? schedulerName = null) =>
        builder.ConfigureTestServices(services => Register(services, schedulerName));

    /// <summary>The registration itself, apart from a host, so a case can apply it to a bare collection.</summary>
    internal static void Register(IServiceCollection services, string? schedulerName = null)
    {
        services.RemoveAll<ILoggerFactory>();
        // The providers are resolved when the factory is first asked for, so the captured logs a
        // case adds with ConfigureLogging, and anything added after this call, are in it.
        services.AddSingleton<ILoggerFactory>(sp => new QuartzSafeLoggerFactory(
            new LoggerFactory(sp.GetServices<ILoggerProvider>(), sp.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>())));

        // Chosen here, once per registration, so every reader of the options sees the same name.
        var name = schedulerName ?? $"HatchTests-{Guid.NewGuid():N}";
        services.Configure<QuartzOptions>(options => options["quartz.scheduler.instanceName"] = name);
    }
}
