using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A real Postgres for the tests that need one, or an honest absence.
///
/// <para>It exists for one feature. The claim (<see cref="IssueClaims"/>) is
/// built out of conditional <c>UPDATE</c>s, and the guarantee it makes lives in
/// the <c>WHERE</c> clause rather than in anything C# does around it. EF's
/// in-memory provider refuses <c>ExecuteUpdateAsync</c> outright and the SQLite
/// provider cannot translate the <c>DateTimeOffset</c> comparison the expiry
/// rule is, so both would have to be tested against something other than what
/// ships - which is the failure this lane prevents, and the same argument the
/// trading silo's queue lane makes one job over in ci.yml.</para>
///
/// <para>The rest of the suite is untouched: everything that is not a
/// conditional write still runs on the in-memory provider, with no database and
/// no service container.</para>
/// </summary>
internal static class HatchDatabase
{
    /// <summary>
    /// Where the scratch databases come from: the database this names is the
    /// template every class's own is copied from. <b>It is dropped and
    /// recreated</b>, and every database named after it with <c>_cls_</c> is
    /// too, so this must never name a database anybody cares about - which is why it is
    /// demanded explicitly rather than discovered, and why nothing here falls
    /// back to the connection string the app ships with.
    /// </summary>
    /// <remarks>
    /// Either an Npgsql keyword string (<c>Host=…;Database=…</c>) or a
    /// <c>postgresql://</c> URI, because the first is what .NET writes and the
    /// second is what everything else does.
    /// </remarks>
    public const string Variable = "HATCH_TEST_DATABASE_URL";

    /// <summary>The longest a Postgres identifier can be, in bytes.</summary>
    internal const int MaxNameBytes = 63;

    /// <summary>The most of the file's name a scratch database's name carries.</summary>
    private const int StemLimit = 30;

    private static readonly SemaphoreSlim Once = new(1, 1);

    private static readonly Dictionary<string, string> Made = new();

    private static string? template;

    private static bool exitRegistered;

    public static bool Available => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable));

    /// <summary>
    /// The connection string, against a schema that exists and holds nothing.
    ///
    /// <para><b>Each test class gets a database of its own</b>, keyed by the
    /// source file that calls this (<paramref name="owner"/>, filled in by the
    /// compiler), so two classes run at the same time without truncating each
    /// other's rows. xUnit runs classes in parallel and the tests inside one
    /// class one at a time, so a class never meets itself.</para>
    ///
    /// <para>The database named by <see cref="Variable"/> is the template: it is
    /// built once per process, and each class's database is a copy of it made
    /// the first time that class asks. After that, every call empties the
    /// class's tables - dropping the database between tests would race the
    /// connection pool, and a truncate is both faster and honest about what
    /// isolation these tests need.</para>
    ///
    /// <para>A file is a class here: a file holding two classes that both reach
    /// the database would share one, and
    /// <c>HatchDatabaseKeyTests</c> refuses that.</para>
    /// </summary>
    public static async Task<string> PrepareAsync([CallerFilePath] string owner = "")
    {
        var configured = Environment.GetEnvironmentVariable(Variable)
            ?? throw new InvalidOperationException($"{Variable} is unset");

        var baseline = new NpgsqlConnectionStringBuilder(ToConnectionString(configured.Trim()));
        var name = ScratchName(baseline.Database!, owner);

        var connectionString = new NpgsqlConnectionStringBuilder(baseline.ConnectionString)
        {
            Database = name,
            // One pool per class: a hundred and more of them against a server
            // that takes a hundred connections. An idle connection otherwise
            // lives five minutes, so the pools are let go as soon as a class is
            // done with them.
            ConnectionIdleLifetime = 2,
            ConnectionPruningInterval = 1,
        }.ConnectionString;

        string? existing;
        await Once.WaitAsync();
        try
        {
            if (template != baseline.ConnectionString)
            {
                await BuildTemplateAsync(baseline);
                template = baseline.ConnectionString;
                lock (Made) Made.Clear();
            }

            if (!Made.TryGetValue(name, out existing))
            {
                await CopyTemplateAsync(baseline, name);
                lock (Made) Made[name] = owner;
            }
        }
        finally
        {
            Once.Release();
        }

        // Outside the lock: the database is this class's alone, and its tests
        // take turns.
        if (existing is not null) await EmptyAsync(connectionString);

        return connectionString;
    }

    /// <summary>
    /// Every table the context knows about, emptied, and the identities restarted. What
    /// <see cref="PrepareAsync"/> does for every call after a class's first, and what a case does
    /// for a database a host runs over, which <see cref="PrepareAsync"/> did not make.
    /// </summary>
    public static async Task EmptyAsync(string connectionString)
    {
        await using var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        // Every table the context knows about, taken from the model
        // rather than listed here - a list would be one more thing to
        // remember on the day somebody adds a table.
        var tables = db.Model.GetEntityTypes()
            .Select(e => $"{Quote(e.GetSchema() ?? HatchContext.Schema)}.{Quote(e.GetTableName()!)}")
            .Distinct();

        // Composed rather than interpolated at the call site: every
        // name here comes from the EF model, so there is nothing to
        // parameterise and nothing a caller could inject.
        var truncate = "TRUNCATE " + string.Join(", ", tables) + " RESTART IDENTITY CASCADE";
        await db.Database.ExecuteSqlRawAsync(truncate);
    }

    /// <summary>
    /// <c>&lt;configured&gt;_cls_&lt;file name, at most 30 characters&gt;_&lt;six hex of a hash of the full path&gt;</c>,
    /// at most 63 bytes. No process id: a run that was killed leaves its
    /// databases behind, and the next run drops each one before it makes it.
    /// (Two test processes against one server were never supported - both
    /// dropped the configured database.) The hash is what keeps two files of
    /// the same name in different folders apart, and what keeps a name stable
    /// from one run to the next.
    /// </summary>
    internal static string ScratchName(string configuredDatabase, string owner)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)))[..6].ToLowerInvariant();

        var stem = new string(Path.GetFileNameWithoutExtension(owner.Replace('\\', '/')
                .Split('/').Last()).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

        var prefix = $"{configuredDatabase}_cls_";
        var room = MaxNameBytes - Encoding.UTF8.GetByteCount(prefix) - 1 - hash.Length;
        if (room < 0)
            throw new InvalidOperationException(
                $"The database named by {Variable} is too long to hang a scratch database's name off: '{configuredDatabase}'.");

        if (stem.Length > Math.Min(StemLimit, room)) stem = stem[..Math.Min(StemLimit, room)];

        return $"{prefix}{stem}_{hash}";
    }

    /// <summary>
    /// The configured database, dropped and created with the schema: today's
    /// first call, once. Its pool is cleared after, because
    /// <c>CREATE DATABASE ... TEMPLATE</c> refuses a template with any
    /// connection open and an idle pooled one is exactly that.
    /// </summary>
    private static async Task BuildTemplateAsync(NpgsqlConnectionStringBuilder baseline)
    {
        await using (var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseNpgsql(baseline.ConnectionString).Options))
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
        }

        using var connection = new NpgsqlConnection(baseline.ConnectionString);
        NpgsqlConnection.ClearPool(connection);
    }

    private static async Task CopyTemplateAsync(NpgsqlConnectionStringBuilder baseline, string name)
    {
        // Registered before the first copy exists, so a run that fails halfway
        // is cleaned up with the rest.
        if (!exitRegistered)
        {
            exitRegistered = true;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => DropAtExit(baseline);
        }

        await using var maintenance = MinimalDatabases.MaintenanceConnection(baseline);
        await maintenance.OpenAsync();

        // A run that was killed may have left this one behind. FORCE because a
        // pooled idle connection in this very process would otherwise refuse it.
        await MinimalDatabases.ExecuteAsync(maintenance, $"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)");
        await MinimalDatabases.CreateDatabaseAsync(maintenance, name, baseline.Database);
    }

    /// <summary>
    /// Every scratch database this process made, dropped. Synchronous and
    /// swallowing: it runs as the process exits, where an exception helps
    /// nobody and an await may never be given the chance. The test runner can
    /// end the process before it finishes - a hundred drops take about two
    /// seconds with fsync off and over thirty with it on - which is why a
    /// database is also dropped by name before it is made.
    /// </summary>
    private static void DropAtExit(NpgsqlConnectionStringBuilder baseline)
    {
        try
        {
            string[] names;
            lock (Made) names = [.. Made.Keys];

            using var maintenance = MinimalDatabases.MaintenanceConnection(baseline);
            maintenance.Open();

            foreach (var name in names)
            {
                using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)", maintenance);
                command.ExecuteNonQuery();
            }
        }
        catch (Exception)
        {
            // Left behind, and the next run drops each one before it makes it.
        }
    }

    /// <summary>
    /// A URI turned into what Npgsql wants, or a keyword string left alone.
    /// Both forms are accepted because the variable is set from two directions:
    /// a Makefile target here, and a service container in CI whose credentials
    /// read naturally as a URL.
    /// </summary>
    internal static string ToConnectionString(string configured)
    {
        if (!configured.Contains("://")) return configured;

        var uri = new Uri(configured);
        var credentials = uri.UserInfo.Split(':', 2);

        return string.Join(';',
        [
            $"Host={uri.Host}",
            $"Port={(uri.Port > 0 ? uri.Port : 5432)}",
            $"Database={uri.AbsolutePath.TrimStart('/')}",
            $"Username={Uri.UnescapeDataString(credentials[0])}",
            .. credentials.Length > 1 ? new[] { $"Password={Uri.UnescapeDataString(credentials[1])}" } : [],
        ]);
    }

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";
}
