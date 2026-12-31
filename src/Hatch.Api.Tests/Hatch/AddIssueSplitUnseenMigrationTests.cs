using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddIssueSplitUnseenAt"/>'s <c>Up()</c>/<c>Down()</c>, run against a bare
/// <see cref="MigrationBuilder"/> rather than a database.
/// </summary>
public class AddIssueSplitUnseenMigrationTests
{
    [Fact]
    public void Up_OnlyAdds_OneNullableColumnOnIssues()
    {
        var column = Assert.Single(Up.OfType<AddColumnOperation>());

        Assert.Equal(("Issues", "SplitUnseenAt", true), (column.Table, column.Name, column.IsNullable));
        Assert.Equal(2, Up.Count);
    }

    [Fact]
    public void Up_IndexesTheMarkedAlone_WithoutBlockingWrites()
    {
        var index = Assert.Single(Up.OfType<CreateIndexOperation>());

        Assert.Equal("\"SplitUnseenAt\" IS NOT NULL", index.Filter);
        Assert.Equal(true, index.FindAnnotation("Npgsql:CreatedConcurrently")?.Value);
    }

    [Fact]
    public void Down_TakesBothBack()
    {
        Assert.Equal("SplitUnseenAt", Assert.Single(Down.OfType<DropColumnOperation>()).Name);
        Assert.Single(Down.OfType<DropIndexOperation>());
    }

    private static IReadOnlyList<MigrationOperation> Up => new Probe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new Probe().Backward;

    private sealed class Probe : AddIssueSplitUnseenAt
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
