using Hatch.Api.Ef;
using Hatch.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Keeps one row for this process saying which build it runs, and whether it
/// is still serving. The migrate step reads these rows to know whether a copy
/// that still depends on something is alive.
/// </summary>
/// <remarks>
/// <para>A row is written when the host starts (<see cref="RegisterAsync"/>),
/// its last beat moves every <see cref="BeatEvery"/> (<see cref="BeatAsync"/>),
/// and a clean stop records itself (<see cref="RecordStopAsync"/>). A process
/// that dies leaves a row nobody stops, which <see cref="Serving"/> stops
/// counting after <see cref="ServingWithin"/>.</para>
///
/// <para>Never stops a server that can serve: a failed write is a warning and
/// the next beat tries again. A singleton that takes a scope for each call, as
/// <see cref="ChatListenService"/> does.</para>
/// </remarks>
public sealed class ServingBuilds(
    IServiceScopeFactory scopes, IHatchRevision revision, TimeProvider time, ILogger<ServingBuilds> logger)
{
    /// <summary>How often a running process says it is still here.</summary>
    public static readonly TimeSpan BeatEvery = TimeSpan.FromSeconds(30);

    /// <summary>How long after its last beat a process still counts as serving.</summary>
    public static readonly TimeSpan ServingWithin = TimeSpan.FromMinutes(2);

    /// <summary>How long a row is kept after its last beat.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    /// <summary>How long a stop waits to write its row.</summary>
    public static readonly TimeSpan StopBound = TimeSpan.FromSeconds(10);

    private Guid? id;

    /// <summary>
    /// The rows that are serving at <paramref name="now"/>: not stopped, and
    /// beaten within <see cref="ServingWithin"/>. The route and the migrate
    /// step share it.
    /// </summary>
    public static IQueryable<EfHatchServingBuild> Serving(IQueryable<EfHatchServingBuild> builds, DateTimeOffset now)
    {
        var cutoff = now - ServingWithin;
        return builds.Where(b => b.StoppedAt == null && b.LastBeatAt > cutoff);
    }

    /// <summary>Writes this process's row. A failure is logged, and the next beat writes it instead.</summary>
    public async Task RegisterAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var now = time.GetUtcNow();
            var row = new EfHatchServingBuild
            {
                Id = Guid.NewGuid(),
                Host = Truncate(Environment.MachineName, EfHatchServingBuild.MaxHostLength),
                Revision = revision.IsDevelopment ? null : revision.Revision,
                Sequence = revision.IsDevelopment ? null : revision.Sequence,
                BuiltAt = revision.IsDevelopment ? null : revision.BuiltAt,
                Migrations = NewestMigrations(scope.ServiceProvider),
                ContractStep = ContractSteps.Newest(scope.ServiceProvider),
                StartedAt = now,
                LastBeatAt = now,
            };
            db.ServingBuilds.Add(row);
            await db.SaveChangesAsync(ct);
            id = row.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not record which build is serving; the next beat will try again.");
        }
    }

    /// <summary>Moves the last beat, or writes the row if the first write failed or the row is gone.</summary>
    public async Task BeatAsync(CancellationToken ct)
    {
        if (id is not { } mine)
        {
            await RegisterAsync(ct);
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var row = await db.ServingBuilds.FirstOrDefaultAsync(b => b.Id == mine, ct);
            if (row is null)
            {
                id = null;
                await RegisterAsync(ct);
                return;
            }

            row.LastBeatAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not move this build's last beat; the next beat will try again.");
        }
    }

    /// <summary>
    /// Records that this process stopped. Bounded by <see cref="StopBound"/>
    /// and not by the host's token, which is already cancelled by the time a
    /// stop runs: the write is the one thing a stop still has to do.
    /// </summary>
    public async Task RecordStopAsync()
    {
        if (id is not { } mine) return;

        using var bound = new CancellationTokenSource(StopBound);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HatchContext>();
            var row = await db.ServingBuilds.FirstOrDefaultAsync(b => b.Id == mine, bound.Token);
            if (row is null) return;

            row.StoppedAt = time.GetUtcNow();
            await db.SaveChangesAsync(bound.Token);
        }
        catch (Exception ex)
        {
            // A row left unstopped goes stale on its own within ServingWithin.
            logger.LogWarning(ex, "Could not record that this build stopped; its row will go stale on its own.");
        }
    }

    /// <summary>
    /// The newest migration each context's assembly carries, as
    /// <c>Context=MigrationId</c>. Read from the assembly and not the
    /// database: it says what this build needs, not what has been applied. A
    /// context that cannot say (a provider with no migrations) is left out.
    /// </summary>
    public static string[] NewestMigrations(IServiceProvider services)
    {
        var contexts = new List<DbContext> { services.GetRequiredService<AppDbContext>() };
        contexts.AddRange(services.GetServices<IModuleContext>().OfType<DbContext>());

        var found = new List<string>();
        foreach (var context in contexts)
        {
            try
            {
                if (context.Database.GetMigrations().LastOrDefault() is { } newest)
                    found.Add($"{context.GetType().Name}={newest}");
            }
            catch (InvalidOperationException)
            {
                // No relational provider, so no migrations to name.
            }
        }

        return [.. found];
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>
/// Beats for <see cref="ServingBuilds"/> for as long as the server runs, and
/// records the stop when it is asked to. The first write is Program.cs's, since
/// Kestrel is listening before a hosted service starts.
/// </summary>
public sealed class ServingBuildBeat(ServingBuilds builds, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(ServingBuilds.BeatEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await builds.BeatAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // The stop that ends the loop.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await builds.RecordStopAsync();
    }
}
