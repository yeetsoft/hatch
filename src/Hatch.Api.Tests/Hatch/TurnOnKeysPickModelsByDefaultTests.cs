using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="TurnOnKeysPickModelsByDefault"/>: its operations, read off a bare
/// <see cref="MigrationBuilder"/> as <see cref="AddProjectKindMigrationTests"/>
/// does, and its two statements run over real rows as
/// <see cref="IssueClosedAtBackfillTests"/> does.
/// </summary>
public class TurnOnKeysPickModelsByDefaultTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Up_DefaultsTheColumnToTrue_ThenBackfills()
    {
        Assert.Collection(Up,
            operation => AssertDefault(operation, true),
            operation => Assert.IsType<SqlOperation>(operation));
    }

    [Fact]
    public void Down_PutsTheDefaultBack_ThenBackfills()
    {
        Assert.Collection(Down,
            operation => AssertDefault(operation, false),
            operation => Assert.IsType<SqlOperation>(operation));
    }

    [SkippableFact]
    public async Task On_a_real_database_only_a_project_nobody_has_written_is_turned_on()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        await using var db = await NewDatabaseAsync();
        db.Projects.AddRange(
            Project("UNSET", on: false),
            Project("OFF", on: false, by: "an owner"),
            Project("ON", on: true, by: "an owner"));
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync(Sql(Up));

        Assert.Equal([("OFF", false), ("ON", true), ("UNSET", true)], await ReadAsync(db));

        await db.Database.ExecuteSqlRawAsync(Sql(Down));

        Assert.Equal([("OFF", false), ("ON", true), ("UNSET", false)], await ReadAsync(db));
        Assert.Equal(
            2, await db.Projects.CountAsync(p => p.KeysPickModelsBy == "an owner" && p.KeysPickModelsAt == T0));
    }

    [SkippableFact]
    public async Task On_a_real_database_a_new_project_is_on_unless_it_is_saved_off()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        await using var db = await NewDatabaseAsync();
        db.Projects.AddRange(
            new EfHatchProject { Key = "UNSET", Name = "Unset", CreatedAt = T0 },
            Project("OFF", on: false));
        await db.SaveChangesAsync();

        Assert.Equal([("OFF", false), ("UNSET", true)], await ReadAsync(db));
    }

    private static async Task<HatchContext> NewDatabaseAsync()
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        return new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
    }

    private static EfHatchProject Project(string key, bool on, string? by = null) => new()
    {
        Key = key,
        Name = key,
        CreatedAt = T0,
        KeysPickModels = on,
        KeysPickModelsBy = by,
        KeysPickModelsAt = by is null ? null : T0,
    };

    private static async Task<(string, bool)[]> ReadAsync(HatchContext db)
    {
        var rows = await db.Projects.AsNoTracking().OrderBy(p => p.Key).ToListAsync();
        return [.. rows.Select(p => (p.Key, p.KeysPickModels))];
    }

    private static void AssertDefault(MigrationOperation operation, bool value)
    {
        var column = Assert.IsType<AlterColumnOperation>(operation);

        Assert.Equal("Projects", column.Table);
        Assert.Equal("KeysPickModels", column.Name);
        Assert.Equal(value, column.DefaultValue);
        Assert.False(column.IsNullable);
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        operations.OfType<SqlOperation>().Single().Sql;

    private static IReadOnlyList<MigrationOperation> Up => new Probe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new Probe().Backward;

    private sealed class Probe : TurnOnKeysPickModelsByDefault
    {
        public IReadOnlyList<MigrationOperation> Forward
        {
            get
            {
                var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
                Up(builder);
                return builder.Operations;
            }
        }

        public IReadOnlyList<MigrationOperation> Backward
        {
            get
            {
                var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
                Down(builder);
                return builder.Operations;
            }
        }
    }
}
