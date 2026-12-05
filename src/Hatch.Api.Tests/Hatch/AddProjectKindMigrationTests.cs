using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddProjectKind"/>'s <c>Up()</c>/<c>Down()</c>, run against a bare
/// <see cref="MigrationBuilder"/> rather than a database - the same probe shape
/// <see cref="AddProjectPriorityMigrationTests"/> uses.
/// </summary>
public class AddProjectKindMigrationTests
{
    [Fact]
    public void Up_AddsOneColumnToProjects()
    {
        var column = Assert.IsType<AddColumnOperation>(Assert.Single(Up));

        Assert.Equal("Projects", column.Table);
        Assert.Equal("Kind", column.Name);
    }

    [Fact]
    public void Up_MakesEveryExistingProjectABoard_AndNeverNull()
    {
        var column = Up.OfType<AddColumnOperation>().Single();

        Assert.Equal("board", column.DefaultValue);
        Assert.False(column.IsNullable);
    }

    [Fact]
    public void Down_DropsTheColumn()
    {
        var drop = Assert.IsType<DropColumnOperation>(Assert.Single(Down));

        Assert.Equal("Projects", drop.Table);
        Assert.Equal("Kind", drop.Name);
    }

    private static IReadOnlyList<MigrationOperation> Up => new AddProjectKindProbe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new AddProjectKindProbe().Backward;

    private sealed class AddProjectKindProbe : AddProjectKind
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
