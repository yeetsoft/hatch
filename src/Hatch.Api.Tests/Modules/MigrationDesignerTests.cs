using System.Reflection;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Modules;

/// <summary>
/// A migration's Designer file holds the product version and no model, so what
/// EF would have read from that model has to be in the migration itself. This
/// reads every migration on both contexts - no database - and refuses one that
/// carries a model again, has lost its version, or makes a change that needs a
/// model. See <c>docs/migrations.md</c>.
/// </summary>
public class MigrationDesignerTests
{
    private const string Guide = "docs/migrations.md";

    private static readonly Assembly MigrationAssembly = typeof(AddContractSteps).Assembly;

    /// <summary>
    /// The migrations that keep their whole model, each with why. The list never
    /// grows: a new migration names its column types, or writes its
    /// <c>CreateIndex</c> out.
    /// </summary>
    private static readonly Dictionary<string, string> Whole = new()
    {
        ["20260720223015_AddOutsideZone"] = "inserts a row without naming the column types",
        ["20260720021240_AddDeviceMapping"] = "rolling back AddOutsideZone reads this model",
        ["20260903031306_Init"] = "inserts rows without naming the column types",
        ["20260903175825_StatusColors"] = "updates rows without naming the column types",
        ["20261121020222_AddIssuePreviousTitles"] = "rebuilds the search column, and its index with it",
        ["20261121003241_AddWorkLogQuestionId"] = "rolling back AddIssuePreviousTitles reads this model",
        ["20261201040000_AddIssueSpecificationToSearchVector"] = "rebuilds the search column, and its index with it",
        ["20261201030000_AddIssueSpecification"] = "rolling back AddIssueSpecificationToSearchVector reads this model",
    };

    // ---- the real migrations --------------------------------------------------

    [Fact]
    public void EveryOtherMigration_HasNoModel_AndNeedsNone()
    {
        var findings = Findings(RealMigrations().Where(m => !Whole.ContainsKey(m.Id)));

        Assert.True(findings.Count == 0, string.Join(Environment.NewLine, findings));
    }

    /// <summary>Shortening one of these changes what a database ends up with, and some do it without an error.</summary>
    [Fact]
    public void TheListedMigrations_StillCarryTheirModels()
    {
        var real = RealMigrations().ToDictionary(m => m.Id);

        foreach (var (id, reason) in Whole)
            Assert.True(
                real.TryGetValue(id, out var m) && m.Migration.TargetModel.GetEntityTypes().Any(),
                $"{id} must keep its whole model, because it {reason}. Restore its Designer file from git. See {Guide}.");
    }

    /// <summary>The reflection finding nothing would pass the test above by reading no migration at all.</summary>
    [Fact]
    public void TheSearchFindsBothContextsMigrations()
    {
        var found = RealMigrations().Select(m => m.Migration.GetType().Namespace).ToHashSet();

        Assert.Contains("Hatch.Api.Migrations", found);
        Assert.Contains(typeof(AddContractSteps).Namespace, found);
    }

    // ---- each refusal fails, naming the migration, the fix and the guide ------

    private const string ProductVersion = "10.0.2";

    // Typed, so each data call below picks the many-columns overload.
    private static readonly string[] Key = ["Id"];
    private static readonly string[] KeyTypes = ["integer"];
    private static readonly string[] Column = ["Name"];
    private static readonly string[] ColumnTypes = ["text"];
    private static readonly object[] One = [1];
    private static readonly object[] Values = ["a"];

    private static readonly Dictionary<string, (FixtureMigration Migration, string Fix)> Refused = new()
    {
        ["a full model"] = (
            new(model: m =>
            {
                Version(m);
                m.Entity("Thing", e => e.Property<int>("Id"));
            }),
            "HasAnnotation(\"ProductVersion\""),
        ["no version line"] = (new(model: _ => { }), "HasAnnotation(\"ProductVersion\""),
        ["an insert with no column types"] = (
            new(up: b => b.InsertData("Things", Key, One)),
            "columnTypes:"),
        ["an insert with no column types on the way down"] = (
            new(down: b => b.InsertData("Things", Key, One)),
            "columnTypes:"),
        ["an update with no column types"] = (
            new(up: b => b.UpdateData("Things", Key, One, Column, Values)),
            "columnTypes:"),
        ["an update with no key column types"] = (
            new(up: b => b.Operations.Add(new UpdateDataOperation
            {
                Table = "Things",
                KeyColumns = ["Id"],
                KeyValues = new object[,] { { 1 } },
                Columns = ["Name"],
                ColumnTypes = ["text"],
                Values = new object[,] { { "a" } },
            })),
            "keyColumnTypes:"),
        ["a delete with no key column types"] = (
            new(up: b => b.DeleteData("Things", "Id", 1)),
            "keyColumnTypes:"),
        ["a computed column's SQL changed"] = (new(up: b => Computed(b)), "CreateIndex"),
        ["a computed column made plain"] = (new(up: b => Computed(b, to: null)), "CreateIndex"),
        ["an index written before the computed column changes"] = (
            new(up: b =>
            {
                Index(b);
                Computed(b);
            }),
            "CreateIndex"),
        ["an index on another table"] = (
            new(up: b =>
            {
                Computed(b);
                Index(b, table: "Others");
            }),
            "CreateIndex"),
    };

    public static TheoryData<string> RefusedNames() => [.. Refused.Keys];

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void ARefusedMigration_FailsAndSaysHowToPutItRight(string name)
    {
        var (migration, fix) = Refused[name];

        var finding = Assert.Single(Findings([Fixture(migration)]));

        Assert.Contains(FixtureId, finding);
        Assert.Contains(fix, finding);
        Assert.Contains(Guide, finding);
    }

    // ---- the same, written out, passes ----------------------------------------

    private static readonly Dictionary<string, FixtureMigration> Passing = new()
    {
        ["the version and nothing else"] = new(),
        ["rows with their column types"] = new(up: b =>
        {
            b.InsertData("Things", Key, KeyTypes, One);
            b.UpdateData("Things", Key, KeyTypes, One, Column, ColumnTypes, Values);
            b.DeleteData("Things", Key, KeyTypes, One);
        }),
        ["an index written after the computed column changes"] = new(up: b =>
        {
            Computed(b);
            Index(b);
        }),
        ["a computed column whose SQL stays"] = new(up: b => Computed(b, to: "old")),
    };

    public static TheoryData<string> PassingNames() => [.. Passing.Keys];

    [Theory]
    [MemberData(nameof(PassingNames))]
    public void AMigrationThatNeedsNoModel_Passes(string name) =>
        Assert.Empty(Findings([Fixture(Passing[name])]));

    // ---- the fixtures ---------------------------------------------------------

    private const string FixtureId = "99999999999999_Fixture";

    private static Candidate Fixture(Migration migration) => new(FixtureId, migration);

    private static void Version(ModelBuilder model) => model.HasAnnotation("ProductVersion", ProductVersion);

    private static void Computed(MigrationBuilder b, string? to = "new") =>
        b.AlterColumn<string>("Search", "Things", type: "tsvector", nullable: true, computedColumnSql: to,
            stored: to is null ? null : true, oldClrType: typeof(string), oldType: "tsvector", oldNullable: true,
            oldComputedColumnSql: "old", oldStored: true);

    private static void Index(MigrationBuilder b, string table = "Things") =>
        b.CreateIndex("IX_Things_Search", table, "Search");

    private sealed class FixtureMigration(
        Action<MigrationBuilder>? up = null,
        Action<MigrationBuilder>? down = null,
        Action<ModelBuilder>? model = null) : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => up?.Invoke(migrationBuilder);

        protected override void Down(MigrationBuilder migrationBuilder) => down?.Invoke(migrationBuilder);

        protected override void BuildTargetModel(ModelBuilder modelBuilder) => (model ?? Version)(modelBuilder);
    }

    // ---- the reader -----------------------------------------------------------

    private static IEnumerable<Candidate> RealMigrations() =>
        MigrationAssembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Migration)))
            .Select(Candidate.From);

    /// <summary>One migration, as the reader sees it.</summary>
    private sealed record Candidate(string Id, Migration Migration)
    {
        public static Candidate From(Type type)
        {
            var id = type.GetCustomAttribute<MigrationAttribute>()?.Id
                ?? throw new InvalidOperationException($"{type.Name} has no [Migration] attribute.");
            return new Candidate(id, (Migration)Activator.CreateInstance(type, nonPublic: true)!);
        }
    }

    private static List<string> Findings(IEnumerable<Candidate> migrations) =>
        migrations.OrderBy(m => m.Id, StringComparer.Ordinal)
            .SelectMany(m => Problems(m).Select(p => $"{m.Id}: {p}. See {Guide}."))
            .ToList();

    private static IEnumerable<string> Problems(Candidate m)
    {
        var versionLine = $"modelBuilder.HasAnnotation(\"ProductVersion\", \"{ProductInfo.GetVersion()}\");";
        var model = m.Migration.TargetModel;

        if (model.GetEntityTypes().Any())
            yield return $"its Designer file holds a model. Make the body of BuildTargetModel the one line {versionLine}";

        if (string.IsNullOrEmpty(model.GetProductVersion()))
            yield return $"its Designer file has no product version. Put {versionLine} back in BuildTargetModel";

        foreach (var problem in NeedsAModel(m.Migration.UpOperations))
            yield return "Up " + problem;
        foreach (var problem in NeedsAModel(m.Migration.DownOperations))
            yield return "Down " + problem;
    }

    /// <summary>What in <paramref name="operations"/> EF cannot write the SQL for, or writes wrongly, with no model.</summary>
    private static IEnumerable<string> NeedsAModel(IReadOnlyList<MigrationOperation> operations)
    {
        for (var i = 0; i < operations.Count; i++)
        {
            switch (operations[i])
            {
                case InsertDataOperation { ColumnTypes: null } insert:
                    yield return $"inserts rows into {insert.Table} with no column types. Add columnTypes: to the InsertData call";
                    break;
                case UpdateDataOperation update when update.KeyColumnTypes is null || update.ColumnTypes is null:
                    yield return $"updates rows of {update.Table} with no column types. Add keyColumnTypes: and columnTypes: to the UpdateData call";
                    break;
                case DeleteDataOperation { KeyColumnTypes: null } delete:
                    yield return $"deletes rows of {delete.Table} with no column types. Add keyColumnTypes: to the DeleteData call";
                    break;
                // The provider drops and re-adds the column, and only a model tells it which indexes went with it.
                case AlterColumnOperation a when a.ComputedColumnSql != a.OldColumn.ComputedColumnSql
                    && !operations.Skip(i + 1).OfType<CreateIndexOperation>().Any(x => x.Schema == a.Schema && x.Table == a.Table):
                    yield return $"changes the SQL of the computed column {a.Table}.{a.Name}, which drops its indexes. " +
                        "Write migrationBuilder.CreateIndex for each of them after the AlterColumn, " +
                        "with .Annotation(\"Npgsql:CreatedConcurrently\", true)";
                    break;
            }
        }
    }
}
