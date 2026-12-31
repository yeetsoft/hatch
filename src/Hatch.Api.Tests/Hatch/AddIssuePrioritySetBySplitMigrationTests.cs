using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddIssuePrioritySetBySplit"/>'s <c>Up()</c>/<c>Down()</c>, run against a bare
/// <see cref="MigrationBuilder"/> rather than a database.
/// </summary>
public class AddIssuePrioritySetBySplitMigrationTests
{
    [Fact]
    public void Up_OnlyAdds_OneBooleanColumnOnIssues_ThatDefaultsToFalse()
    {
        var column = Assert.Single(Up.OfType<AddColumnOperation>());

        Assert.Equal(("Issues", "PrioritySetBySplit", false), (column.Table, column.Name, column.IsNullable));
        Assert.Equal(typeof(bool), column.ClrType);
        Assert.Equal(false, column.DefaultValue);
        Assert.Single(Up);
    }

    [Fact]
    public void Down_TakesItBack()
    {
        Assert.Equal("PrioritySetBySplit", Assert.Single(Down.OfType<DropColumnOperation>()).Name);
        Assert.Single(Down);
    }

    private static IReadOnlyList<MigrationOperation> Up => new Probe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new Probe().Backward;

    private sealed class Probe : AddIssuePrioritySetBySplit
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
