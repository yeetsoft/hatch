using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddIssueLookAgainOn"/>'s <c>Up()</c>/<c>Down()</c>, run against a bare
/// <see cref="MigrationBuilder"/> rather than a database.
/// </summary>
public class AddIssueLookAgainOnMigrationTests
{
    [Fact]
    public void Up_OnlyAdds_OneNullableColumnOnIssues()
    {
        var column = Assert.Single(Up);
        var add = Assert.IsType<AddColumnOperation>(column);

        Assert.Equal(("hatch", "Issues", "LookAgainOn", true), (add.Schema, add.Table, add.Name, add.IsNullable));
        Assert.Equal("timestamp with time zone", add.ColumnType);
    }

    [Fact]
    public void Down_DropsIt()
    {
        var drop = Assert.IsType<DropColumnOperation>(Assert.Single(Down));

        Assert.Equal(("hatch", "Issues", "LookAgainOn"), (drop.Schema, drop.Table, drop.Name));
    }

    private static IReadOnlyList<MigrationOperation> Up => new Probe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new Probe().Backward;

    private sealed class Probe : AddIssueLookAgainOn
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
