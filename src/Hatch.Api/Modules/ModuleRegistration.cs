using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hatch.Api.Modules;

/// <summary>
/// Wires module <c>DbContext</c>s into DI. Modules share the one Hatch database
/// (so cross-app queries stay plain SQL and one backup covers everything) but
/// each gets its own schema and its own migration history table.
/// </summary>
public static class ModuleRegistration
{
    /// <summary>
    /// Registers a module context against the shared connection string, pinning its
    /// migration history table into <paramref name="schema"/> so <c>dotnet ef</c> and
    /// the startup migrator both track that module independently of everything else.
    /// </summary>
    public static IServiceCollection AddModuleContext<TContext>(
        this IServiceCollection services, IConfiguration configuration, string schema)
        where TContext : DbContext, IModuleContext
    {
        // Same reasoning as Program.cs's AppDbContext registration: in migrate
        // mode the first command against an empty database is a probe of a
        // history table that does not exist yet, and one Error line per module
        // context reads as a broken install. Everywhere else a failed command
        // stays news.
        var quietCommandErrors = configuration["HATCH_MIGRATE"] == "1";

        // The interceptor is added here and not in ConfigureModule, so the
        // design-time factory, which shares that, is left as it was.
        services.AddDbContext<TContext>((sp, o) =>
        {
            ConfigureModule(o, DatabaseConnections.From(configuration).Hatch, schema, quietCommandErrors);
            o.AddInterceptors(StatementCounter.Instance, sp.GetRequiredService<ConnectionTimer>());
            o.AddInterceptors(BoardVersion.Instance.Interceptors);
        });

        // Registered a second time under the marker interface: this is what lets the
        // startup migration loop find every module context without knowing its type.
        services.AddScoped<IModuleContext>(sp => sp.GetRequiredService<TContext>());

        return services;
    }

    /// <summary>
    /// The provider configuration a module context needs, shared by DI registration
    /// above and <see cref="ModuleDesignTimeFactory{TContext}"/>, so a scaffolded
    /// migration lands in the same history table the running app reads.
    /// </summary>
    /// <param name="quietCommandErrors">
    /// Downgrades EF's Error-level CommandError to Debug. Optional and off by
    /// default so <see cref="ModuleDesignTimeFactory{TContext}"/>, which has no
    /// configuration to read the flag from, keeps its one call site untouched.
    /// </param>
    public static void ConfigureModule(
        DbContextOptionsBuilder options, string? connectionString, string schema, bool quietCommandErrors = false)
    {
        options.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, schema));

        if (quietCommandErrors)
            options.ConfigureWarnings(w => w.Log((RelationalEventId.CommandError, LogLevel.Debug)));
    }
}
