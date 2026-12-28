using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Hatch.Api.Ef;

/// <summary>
/// Where the core <see cref="AppDbContext"/> keeps its migration history, and the
/// migrate step that keeps it there.
///
/// <para>The core's history is <c>public."__EFMigrationsHistory"</c>
/// (Modules/README.md). Its table used to be named with no schema, which left it to
/// the connection's search path, <c>"$user", public</c> by default. Where the
/// database role shares a module's name - a role called <c>hatch</c>, and the
/// <c>hatch</c> schema - that path finds the module's history table first, once
/// the first migrate has made it. So the second migrate read the module's table,
/// found no core rows there, ran every core migration again, and recorded them
/// there; every core migration after that was recorded there and nowhere else.
/// A database migrated that way holds its newer core rows in the module's table
/// and not in public's.</para>
///
/// <para><see cref="Pin"/> names the schema, the way
/// <c>ModuleRegistration.ConfigureModule</c> names a module's: the app's
/// registration, the design-time factory and the test harness all pass it, and
/// the readiness check reads through the app's registration, so the check and
/// the migrate step read one table. <see cref="MigrateAsync"/> first copies into
/// public the core rows the bare name finds anywhere else, so a database migrated
/// the old way is not asked to apply those migrations again.</para>
/// </summary>
public static class CoreMigrations
{
    public const string HistorySchema = "public";

    private static readonly string HistoryTable = $"{HistorySchema}.\"{HistoryRepository.DefaultTableName}\"";

    /// <summary>Pins the core's history table into <see cref="HistorySchema"/>. Pass it to every <c>UseNpgsql</c> that builds an <see cref="AppDbContext"/>.</summary>
    public static void Pin(NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, HistorySchema);

    /// <summary>
    /// The core's part of the migrate step: copies the stray history rows into
    /// public, says so when there were any, then migrates. <paramref name="db"/>
    /// must have been built with <see cref="Pin"/>.
    /// </summary>
    public static async Task MigrateAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await CopyStrayHistoryAsync(db, ct) is { Count: > 0 } copied)
            logger.LogInformation(
                "Core migration history: {Count} row{S} copied from {Table} into {History}, where the core context reads it now.",
                copied.Count, copied.Count == 1 ? "" : "s", copied.Table, HistoryTable);

        await db.Database.MigrateAsync(ct);
    }

    /// <summary>
    /// Copies into public every row for a core migration that sits in the table the
    /// history's bare name finds, when that table is not public's. Rows already in
    /// public are left alone, and nothing is taken out of the other table: an older
    /// build reading it by bare name still finds what it applied. Null when the
    /// bare name finds public's table, or no table at all.
    /// </summary>
    internal static async Task<(int Count, string Table)?> CopyStrayHistoryAsync(AppDbContext db, CancellationToken ct)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            string? stray;
            await using (var find = new NpgsqlCommand(
                """
                SELECT format('%I.%I', n.nspname, c.relname)
                FROM pg_catalog.pg_class c
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE c.oid = to_regclass(quote_ident(@table)) AND n.nspname <> @schema
                """, connection))
            {
                find.Parameters.AddWithValue("table", HistoryRepository.DefaultTableName);
                find.Parameters.AddWithValue("schema", HistorySchema);
                stray = await find.ExecuteScalarAsync(ct) as string;
            }

            if (stray is null)
                return null;

            await db.GetService<IHistoryRepository>().CreateIfNotExistsAsync(ct);

            // The name came from format('%I.%I'), so it is quoted by Postgres itself.
            await using var copy = new NpgsqlCommand(
                $"""
                INSERT INTO {HistoryTable} ("MigrationId", "ProductVersion")
                SELECT "MigrationId", "ProductVersion" FROM {stray} WHERE "MigrationId" = ANY(@core)
                ON CONFLICT ("MigrationId") DO NOTHING
                """, connection);
            copy.Parameters.AddWithValue("core", db.Database.GetMigrations().ToArray());

            return (await copy.ExecuteNonQueryAsync(ct), stray);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
