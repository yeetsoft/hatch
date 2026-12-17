using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Modules;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit.Abstractions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A migration runs while the previous build is still serving, so one that drops,
/// renames or narrows something that build reads breaks it. This reads every
/// migration's <c>UpOperations</c> - no database - and refuses what an old build
/// cannot survive, naming the migration, the operation and <c>docs/migrations.md</c>.
/// </summary>
/// <remarks>
/// Only migrations whose id sorts after <see cref="Baseline"/> are checked; every
/// migration at or before it was written before this test and is left as it is.
/// </remarks>
public class UnsafeMigrationTests(ITestOutputHelper output)
{
    /// <summary>
    /// The newest migration id on either context when this test was written
    /// (<c>AddContractSteps</c>). One id for both contexts, compared ordinally.
    /// </summary>
    private const string Baseline = "20261217072016";

    /// <summary>Npgsql 10.0.0 reads this annotation to emit CREATE INDEX CONCURRENTLY; a test below proves it.</summary>
    private const string ConcurrentIndex = "Npgsql:CreatedConcurrently";

    private const string Guide = "docs/migrations.md";

    private static readonly Assembly MigrationAssembly = typeof(AddContractSteps).Assembly;

    // ---- the real migrations --------------------------------------------------

    [Fact]
    public void EveryMigrationPastTheBaseline_IsSafeForTheBuildStillServing()
    {
        var audit = Audit(RealMigrations(), Baseline);

        foreach (var waived in audit.Waived)
            output.WriteLine("SafeForOldBuilds " + waived);

        Assert.True(audit.Findings.Count == 0, Message(audit.Findings));
    }

    [Fact]
    public void DetectorControl_FlagsTheDestructiveMigrationsAlreadyInTheHistory()
    {
        // Proves the reader works on what EF really wrote, not only on fixtures.
        var flagged = Audit(RealMigrations(), "0").Findings.Select(f => f.Class).ToHashSet();

        Assert.Contains("TrunkBuildFixIssue", flagged);
        Assert.Contains("AttachmentsStore", flagged);
        Assert.Contains("RenameRunnersToLegacyRunners", flagged);
    }

    [Fact]
    public void TheConcurrentIndexAnnotation_IsTheOneTheProviderReads()
    {
        var index = new CreateIndexOperation { Name = "IX_T_C", Table = "T", Columns = ["C"] };
        index.AddAnnotation(ConcurrentIndex, true);

        using var context = new ProbeContext();
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var sql = string.Join(";", generator.Generate([index], null).Select(c => c.CommandText));

        Assert.Contains("CREATE INDEX CONCURRENTLY", sql);
    }

    // ---- each refused operation fails, naming the migration, the operation, the guide ----

    [Theory]
    [InlineData("DropColumn")]
    [InlineData("RenameColumn")]
    [InlineData("DropTable")]
    [InlineData("RenameTable")]
    [InlineData("DropSchema")]
    [InlineData("RenameSchema")]
    [InlineData("AlterColumn NOT NULL")]
    [InlineData("AlterColumn type")]
    [InlineData("AlterColumn narrowing")]
    [InlineData("AddColumn NOT NULL")]
    [InlineData("CreateIndex")]
    [InlineData("Sql DROP TABLE")]
    [InlineData("Sql DROP COLUMN")]
    [InlineData("Sql DROP SCHEMA")]
    [InlineData("Sql ALTER TABLE DROP")]
    [InlineData("Sql RENAME")]
    [InlineData("Sql SET NOT NULL")]
    [InlineData("Sql ALTER COLUMN TYPE")]
    [InlineData("Sql ADD COLUMN NOT NULL")]
    [InlineData("Sql CREATE INDEX")]
    public void ARefusedOperation_FailsAndSaysHowToWriteItInstead(string name)
    {
        var (up, operation) = Refused[name];
        var findings = Audit([Fixture(up)], Baseline).Findings;

        var finding = Assert.Single(findings);
        var message = Message(findings);
        Assert.Contains(FixtureId, message);
        Assert.Contains(FixtureClass, message);
        Assert.Contains(operation, finding.Operation);
        Assert.Contains(Guide, message);
    }

    private static readonly Dictionary<string, (Action<MigrationBuilder> Up, string Operation)> Refused = new()
    {
        ["DropColumn"] = (b => b.DropColumn("Old", "Things"), "DropColumn"),
        ["RenameColumn"] = (b => b.RenameColumn("Old", "Things", "New"), "RenameColumn"),
        ["DropTable"] = (b => b.DropTable("Things"), "DropTable"),
        ["RenameTable"] = (b => b.RenameTable("Things", newName: "Stuff"), "RenameTable"),
        ["DropSchema"] = (b => b.DropSchema("old"), "DropSchema"),
        ["RenameSchema"] = (b => b.RenameTable("Things", schema: "old", newName: "Things", newSchema: "new"), "RenameSchema"),
        ["AlterColumn NOT NULL"] = (b => b.AlterColumn<string>("Name", "Things", type: "text", nullable: false, oldClrType: typeof(string), oldType: "text", oldNullable: true), "AlterColumn"),
        ["AlterColumn type"] = (b => b.AlterColumn<long>("Count", "Things", type: "bigint", nullable: false, oldClrType: typeof(string), oldType: "text"), "AlterColumn"),
        ["AlterColumn narrowing"] = (b => b.AlterColumn<string>("Name", "Things", type: "character varying(20)", maxLength: 20, nullable: false, oldClrType: typeof(string), oldType: "character varying(50)", oldMaxLength: 50), "AlterColumn"),
        ["AddColumn NOT NULL"] = (b => b.AddColumn<string>("Name", "Things", type: "text", nullable: false), "AddColumn"),
        ["CreateIndex"] = (b => b.CreateIndex("IX_Things_Name", "Things", "Name"), "CreateIndex"),
        ["Sql DROP TABLE"] = (b => b.Sql("DROP TABLE IF EXISTS \"Things\";"), "Sql"),
        ["Sql DROP COLUMN"] = (b => b.Sql("ALTER TABLE \"Things\" DROP COLUMN \"Old\";"), "Sql"),
        ["Sql DROP SCHEMA"] = (b => b.Sql("DROP SCHEMA old CASCADE;"), "Sql"),
        ["Sql ALTER TABLE DROP"] = (b => b.Sql("ALTER TABLE \"Things\" ALTER COLUMN \"Name\" DROP DEFAULT;"), "Sql"),
        ["Sql RENAME"] = (b => b.Sql("ALTER TABLE \"Things\" RENAME TO \"Stuff\";"), "Sql"),
        ["Sql SET NOT NULL"] = (b => b.Sql("ALTER TABLE \"Things\" ALTER COLUMN \"Name\" SET NOT NULL;"), "Sql"),
        ["Sql ALTER COLUMN TYPE"] = (b => b.Sql("ALTER TABLE \"Things\" ALTER COLUMN \"Name\" TYPE integer USING 0;"), "Sql"),
        ["Sql ADD COLUMN NOT NULL"] = (b => b.Sql("ALTER TABLE \"Things\" ADD COLUMN \"Name\" text NOT NULL;"), "Sql"),
        ["Sql CREATE INDEX"] = (b => b.Sql("CREATE UNIQUE INDEX \"IX_Things_Name\" ON \"Things\" (\"Name\");"), "Sql"),
    };

    // ---- the same change, written the safe way, passes ------------------------

    [Theory]
    [InlineData("add nullable column")]
    [InlineData("add non-null column with a default")]
    [InlineData("add non-null column with a SQL default")]
    [InlineData("widen varchar")]
    [InlineData("varchar to text")]
    [InlineData("integer to bigint")]
    [InlineData("make a column nullable")]
    [InlineData("concurrent index")]
    [InlineData("index on a table created here")]
    [InlineData("drop index")]
    [InlineData("rename index")]
    [InlineData("create table")]
    [InlineData("Sql add nullable column")]
    [InlineData("Sql add non-null column with a default")]
    [InlineData("Sql concurrent index")]
    [InlineData("Sql index on a table created here")]
    [InlineData("Sql drop constraint")]
    [InlineData("Sql drop not null")]
    [InlineData("Sql rename constraint")]
    [InlineData("Sql drop index, trigger, function, view")]
    [InlineData("Sql backfill")]
    [InlineData("Sql keywords in a comment or a string")]
    public void TheSafeCounterpart_Passes(string name)
    {
        var audit = Audit([Fixture(Safe[name])], Baseline);

        Assert.True(audit.Findings.Count == 0, Message(audit.Findings));
    }

    private static readonly Dictionary<string, Action<MigrationBuilder>> Safe = new()
    {
        ["add nullable column"] = b => b.AddColumn<string>("Name", "Things", type: "text", nullable: true),
        ["add non-null column with a default"] = b => b.AddColumn<string>("Name", "Things", type: "text", nullable: false, defaultValue: ""),
        ["add non-null column with a SQL default"] = b => b.AddColumn<Guid>("Token", "Things", type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
        ["widen varchar"] = b => b.AlterColumn<string>("Name", "Things", type: "character varying(100)", maxLength: 100, nullable: false, oldClrType: typeof(string), oldType: "character varying(50)", oldMaxLength: 50),
        ["varchar to text"] = b => b.AlterColumn<string>("Name", "Things", type: "text", nullable: true, oldClrType: typeof(string), oldType: "character varying(50)", oldMaxLength: 50, oldNullable: true),
        ["integer to bigint"] = b => b.AlterColumn<long>("Count", "Things", type: "bigint", nullable: false, oldClrType: typeof(int), oldType: "integer"),
        ["make a column nullable"] = b => b.AlterColumn<string>("Name", "Things", type: "text", nullable: true, oldClrType: typeof(string), oldType: "text", oldNullable: false),
        ["concurrent index"] = b => b.CreateIndex("IX_Things_Name", "Things", "Name").Annotation("Npgsql:CreatedConcurrently", true),
        ["index on a table created here"] = b =>
        {
            b.CreateTable("Fresh", t => new { Id = t.Column<int>(type: "integer", nullable: false) });
            b.CreateIndex("IX_Fresh_Id", "Fresh", "Id");
        },
        ["drop index"] = b => b.DropIndex("IX_Things_Name", "Things"),
        ["rename index"] = b => b.RenameIndex("IX_Things_Name", "Things", "IX_Things_Title"),
        ["create table"] = b => b.CreateTable("Fresh", t => new { Id = t.Column<int>(type: "integer", nullable: false) }),
        ["Sql add nullable column"] = b => b.Sql("ALTER TABLE \"Things\" ADD COLUMN \"Name\" text;"),
        ["Sql add non-null column with a default"] = b => b.Sql("ALTER TABLE \"Things\" ADD COLUMN \"Name\" text NOT NULL DEFAULT '';"),
        ["Sql concurrent index"] = b => b.Sql("CREATE INDEX CONCURRENTLY IF NOT EXISTS \"IX_Things_Name\" ON \"Things\" (\"Name\");"),
        ["Sql index on a table created here"] = b =>
        {
            b.CreateTable("Fresh", t => new { Id = t.Column<int>(type: "integer", nullable: false) });
            b.Sql("CREATE INDEX \"IX_Fresh_Id\" ON \"public\".\"Fresh\" (\"Id\");");
        },
        ["Sql drop constraint"] = b => b.Sql("ALTER TABLE \"Things\" DROP CONSTRAINT IF EXISTS \"CK_Things_Name\";"),
        ["Sql drop not null"] = b => b.Sql("ALTER TABLE \"Things\" ALTER COLUMN \"Name\" DROP NOT NULL;"),
        ["Sql rename constraint"] = b => b.Sql("ALTER TABLE \"Things\" RENAME CONSTRAINT \"A\" TO \"B\";"),
        ["Sql drop index, trigger, function, view"] = b => b.Sql(
            "DROP INDEX IF EXISTS \"IX_A\"; DROP TRIGGER IF EXISTS t ON \"Things\"; DROP FUNCTION IF EXISTS f(); DROP VIEW IF EXISTS v;"),
        ["Sql backfill"] = b => b.Sql("UPDATE \"Things\" SET \"Name\" = \"Old\" WHERE \"Name\" IS NULL;"),
        ["Sql keywords in a comment or a string"] = b => b.Sql(
            "-- DROP TABLE x\n/* ALTER TABLE t RENAME TO u */ UPDATE \"Things\" SET \"Note\" = 'DROP COLUMN; RENAME';"),
    };

    // ---- the escape hatch -----------------------------------------------------

    [Fact]
    public void AMigrationMarkedSafe_PassesAndTheReasonIsPrinted()
    {
        var audit = Audit([Candidate.From(typeof(MarkedSafeFixture))], Baseline);

        Assert.Empty(audit.Findings);
        var waived = Assert.Single(audit.Waived);
        Assert.Equal("99999999999999_MarkedSafeFixture: Nothing has ever read the table.", waived);
        output.WriteLine("SafeForOldBuilds " + waived);
    }

    [Fact]
    public void AMigrationMarkedSafeWithoutAReason_Fails()
    {
        var findings = Audit([Candidate.From(typeof(BlankReasonFixture))], Baseline).Findings;

        var finding = Assert.Single(findings);
        Assert.Equal("SafeForOldBuilds", finding.Operation);
        Assert.Contains(Guide, Message(findings));
    }

    [Fact]
    public void AMigrationAtOrBeforeTheBaseline_IsNotChecked()
    {
        var older = new Candidate(Baseline + "_Old", "Old", Operations(b => b.DropTable("Things")), null);

        Assert.Empty(Audit([older], Baseline).Findings);
    }

    [Migration("99999999999999_MarkedSafeFixture")]
    [SafeForOldBuilds("Nothing has ever read the table.")]
    private sealed class MarkedSafeFixture : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Things");
    }

    [Migration("99999999999999_BlankReasonFixture")]
    [SafeForOldBuilds("  ")]
    private sealed class BlankReasonFixture : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Things");
    }

    private sealed class ProbeContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) =>
            options.UseNpgsql("Host=localhost;Database=probe");
    }

    // ---- the reader -----------------------------------------------------------

    private const string FixtureId = "99999999999999_Fixture";
    private const string FixtureClass = "FixtureMigration";

    private static Candidate Fixture(Action<MigrationBuilder> up) =>
        new(FixtureId, FixtureClass, Operations(up), null);

    private static IReadOnlyList<MigrationOperation> Operations(Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        up(builder);
        return builder.Operations;
    }

    private static IEnumerable<Candidate> RealMigrations() =>
        MigrationAssembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Migration)))
            .Select(Candidate.From);

    /// <summary>One migration, as the reader sees it.</summary>
    private sealed record Candidate(string Id, string Class, IReadOnlyList<MigrationOperation> Up, SafeForOldBuildsAttribute? Waiver)
    {
        public static Candidate From(Type type)
        {
            var id = type.GetCustomAttribute<MigrationAttribute>()?.Id
                ?? throw new InvalidOperationException($"{type.Name} has no [Migration] attribute.");
            var migration = (Migration)Activator.CreateInstance(type, nonPublic: true)!;
            return new Candidate(id, type.Name, migration.UpOperations, type.GetCustomAttribute<SafeForOldBuildsAttribute>());
        }
    }

    private sealed record Finding(string Id, string Class, string Operation, string Detail);

    private sealed record AuditResult(IReadOnlyList<Finding> Findings, IReadOnlyList<string> Waived);

    private static AuditResult Audit(IEnumerable<Candidate> migrations, string baseline)
    {
        var findings = new List<Finding>();
        var waived = new List<string>();

        foreach (var m in migrations.Where(m => string.CompareOrdinal(Stamp(m.Id), baseline) > 0).OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            if (m.Waiver is { } waiver)
            {
                if (string.IsNullOrWhiteSpace(waiver.Reason))
                    findings.Add(new Finding(m.Id, m.Class, "SafeForOldBuilds", "the attribute has no reason, and the reason is the point"));
                else
                    waived.Add($"{m.Id}: {waiver.Reason}");
                continue;
            }

            findings.AddRange(Findings(m.Up).Select(f => new Finding(m.Id, m.Class, f.Operation, f.Detail)));
        }

        return new AuditResult(findings, waived);
    }

    /// <summary>The <c>yyyyMMddHHmmss</c> before the underscore: the baseline is a stamp, not a full id.</summary>
    private static string Stamp(string id) => id.Split('_')[0];

    private static string Message(IReadOnlyList<Finding> findings) =>
        string.Join(Environment.NewLine, findings.Select(f =>
            $"{f.Id} {f.Class}: {f.Operation} - {f.Detail}. " +
            $"Write it as an additive migration or a contract step; see {Guide}."));

    /// <summary>What in <paramref name="up"/> an old build cannot survive.</summary>
    private static List<(string Operation, string Detail)> Findings(IReadOnlyList<MigrationOperation> up)
    {
        var found = new List<(string, string)>();
        var created = up.OfType<CreateTableOperation>().Select(t => Table(t.Schema, t.Name)).ToHashSet();

        foreach (var op in up)
        {
            switch (op)
            {
                case DropColumnOperation d:
                    found.Add(("DropColumn", $"drops {Table(d.Schema, d.Table)}.{d.Name}, which the old build still reads"));
                    break;
                case RenameColumnOperation r:
                    found.Add(("RenameColumn", $"renames {Table(r.Schema, r.Table)}.{r.Name} to {r.NewName}, and the old build still asks for {r.Name}"));
                    break;
                case DropTableOperation d:
                    found.Add(("DropTable", $"drops {Table(d.Schema, d.Name)}, which the old build still reads"));
                    break;
                case DropSchemaOperation d:
                    found.Add(("DropSchema", $"drops the schema {d.Name}, and every table in it"));
                    break;
                case RenameTableOperation r:
                    if (r.NewName is not null && r.NewName != r.Name)
                        found.Add(("RenameTable", $"renames {Table(r.Schema, r.Name)} to {r.NewName}, and the old build still asks for {r.Name}"));
                    if (r.NewSchema is not null && r.NewSchema != r.Schema)
                        found.Add(("RenameSchema", $"moves {Table(r.Schema, r.Name)} to the schema {r.NewSchema}, and the old build still looks in {r.Schema ?? "the default schema"}"));
                    break;
                case AlterColumnOperation a:
                    found.AddRange(AlterColumn(a));
                    break;
                case AddColumnOperation a when !created.Contains(Table(a.Schema, a.Table)):
                    if (!a.IsNullable && a.DefaultValue is null && a.DefaultValueSql is null && a.ComputedColumnSql is null)
                        found.Add(("AddColumn", $"adds {Table(a.Schema, a.Table)}.{a.Name} as NOT NULL with no default, so the old build's inserts fail"));
                    break;
                case CreateIndexOperation i when !created.Contains(Table(i.Schema, i.Table)):
                    if (i.FindAnnotation(ConcurrentIndex)?.Value is not true)
                        found.Add(("CreateIndex", $"builds {i.Name} on {Table(i.Schema, i.Table)}, which holds rows, and blocks its writes while it does"));
                    break;
                case SqlOperation s:
                    found.AddRange(Sql(s.Sql, created));
                    break;
            }
        }

        return found;
    }

    private static string Table(string? schema, string name) => schema is null ? name : $"{schema}.{name}";

    private static IEnumerable<(string, string)> AlterColumn(AlterColumnOperation a)
    {
        var column = $"{Table(a.Schema, a.Table)}.{a.Name}";

        if (!a.IsNullable && a.OldColumn.IsNullable)
            yield return ("AlterColumn", $"makes {column} NOT NULL, and the old build still writes nulls to it");

        var to = ColumnType(a.ColumnType, a.ClrType, a.MaxLength);
        var from = ColumnType(a.OldColumn.ColumnType, a.OldColumn.ClrType, a.OldColumn.MaxLength);

        if (to is null || from is null)
        {
            var same = a.ClrType == a.OldColumn.ClrType && a.MaxLength == a.OldColumn.MaxLength
                && a.ColumnType == a.OldColumn.ColumnType;
            if (!same)
                yield return ("AlterColumn", $"changes the type of {column} in a way this test cannot read as a widening");
        }
        else if (!IsWidening(from, to))
            yield return ("AlterColumn", $"changes {column} from {from} to {to}, which is not a widening");
    }

    private static string? ColumnType(string? columnType, Type clrType, int? maxLength)
    {
        if (columnType is not null)
            return NormalizeType(columnType);

        var clr = Nullable.GetUnderlyingType(clrType) ?? clrType;
        if (clr == typeof(string)) return maxLength is { } n ? $"varchar({n})" : "text";
        if (clr == typeof(short)) return "smallint";
        if (clr == typeof(int)) return "integer";
        if (clr == typeof(long)) return "bigint";
        return null;
    }

    private static string NormalizeType(string type)
    {
        var t = Regex.Replace(type.Trim().ToLowerInvariant(), @"\s+", " ");
        t = Regex.Replace(t, @"^(character varying|varchar)\s*\(\s*(\d+)\s*\)$", "varchar($2)");
        return t switch
        {
            "character varying" or "varchar" => "text",
            "int" or "int4" => "integer",
            "int8" => "bigint",
            "int2" => "smallint",
            _ => t,
        };
    }

    private static bool IsWidening(string from, string to)
    {
        if (from == to) return true;

        var varchar = new Regex(@"^varchar\((\d+)\)$");
        if (varchar.Match(from) is { Success: true } f)
        {
            if (to == "text") return true;
            if (varchar.Match(to) is { Success: true } t)
                return int.Parse(t.Groups[1].Value) >= int.Parse(f.Groups[1].Value);
            return false;
        }

        return (from, to) is ("smallint", "integer" or "bigint") or ("integer", "bigint");
    }

    // Strings and comments are replaced in one pass, so a `--` inside a string is not
    // a comment and a keyword inside either is not a statement.
    private static readonly Regex Noise = new(@"'(?:[^']|'')*'|--[^\n]*|/\*.*?\*/", RegexOptions.Singleline);
    private static readonly Regex DropObject = new(@"\bDROP\s+(TABLE|COLUMN|SCHEMA)\b", RegexOptions.IgnoreCase);
    private static readonly Regex DropOther = new(@"\bALTER\s+TABLE\b.*?\bDROP\s+(?!CONSTRAINT\b|NOT\s+NULL\b|COLUMN\b|TABLE\b|SCHEMA\b)\w+", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Rename = new(@"\bRENAME\b", RegexOptions.IgnoreCase);
    private static readonly Regex RenameSafe = new(@"\bRENAME\s+CONSTRAINT\b|^\s*ALTER\s+INDEX\b", RegexOptions.IgnoreCase);
    private static readonly Regex SetNotNull = new(@"\bSET\s+NOT\s+NULL\b", RegexOptions.IgnoreCase);
    private static readonly Regex AlterType = new(@"\bALTER\s+(?:COLUMN\s+)?(?:""[^""]+""|\w+)\s+(?:SET\s+DATA\s+)?TYPE\b", RegexOptions.IgnoreCase);
    private static readonly Regex AddColumn = new(@"\bADD\s+(?!CONSTRAINT\b|PRIMARY\b|UNIQUE\b|FOREIGN\b|CHECK\b|EXCLUDE\b)(?:COLUMN\s+)?(?:IF\s+NOT\s+EXISTS\s+)?(?<def>.*?)(?=,\s*(?:ADD|ALTER|DROP)\b|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex NotNull = new(@"\bNOT\s+NULL\b", RegexOptions.IgnoreCase);
    private static readonly Regex HasDefault = new(@"\b(DEFAULT|GENERATED)\b", RegexOptions.IgnoreCase);
    private static readonly Regex CreateIndex = new(@"^\s*CREATE\s+(?:UNIQUE\s+)?INDEX\s+(?<concurrently>CONCURRENTLY\b)?.*?\bON\s+(?:ONLY\s+)?(?<table>(?:""?\w+""?\.)*""?(?<name>\w+)""?)", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static IEnumerable<(string, string)> Sql(string sql, HashSet<string> created)
    {
        var createdNames = created.Select(c => c[(c.LastIndexOf('.') + 1)..]).ToHashSet();
        var text = Noise.Replace(sql, m => m.Value.StartsWith('\'') ? "''" : " ");

        foreach (var raw in text.Split(';'))
        {
            var s = Regex.Replace(raw, @"\s+", " ").Trim();
            if (s.Length == 0) continue;

            if (DropObject.Match(s) is { Success: true } drop)
                yield return ("Sql", $"runs DROP {drop.Groups[1].Value.ToUpperInvariant()} in `{Excerpt(s)}`");
            else if (DropOther.IsMatch(s))
                yield return ("Sql", $"drops something the old build may rely on in `{Excerpt(s)}`");

            if (Rename.IsMatch(s) && !RenameSafe.IsMatch(s))
                yield return ("Sql", $"renames something the old build still asks for by name in `{Excerpt(s)}`");

            if (SetNotNull.IsMatch(s))
                yield return ("Sql", $"sets NOT NULL, and the old build still writes nulls, in `{Excerpt(s)}`");

            if (AlterType.IsMatch(s))
                yield return ("Sql", $"changes a column's type, which this test cannot read as a widening, in `{Excerpt(s)}`");

            if (Regex.IsMatch(s, @"\bALTER\s+TABLE\b", RegexOptions.IgnoreCase))
                foreach (Match add in AddColumn.Matches(s))
                {
                    var definition = add.Groups["def"].Value;
                    if (NotNull.IsMatch(definition) && !HasDefault.IsMatch(definition))
                        yield return ("Sql", $"adds a NOT NULL column with no DEFAULT in `{Excerpt(s)}`");
                }

            if (CreateIndex.Match(s) is { Success: true } index
                && !index.Groups["concurrently"].Success
                && !createdNames.Contains(index.Groups["name"].Value))
                yield return ("Sql", $"builds an index without CONCURRENTLY on a table that holds rows in `{Excerpt(s)}`");
        }
    }

    private static string Excerpt(string statement) =>
        statement.Length <= 80 ? statement : statement[..80] + "...";
}
