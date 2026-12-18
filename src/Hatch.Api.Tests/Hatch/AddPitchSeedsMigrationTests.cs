using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddPitchSeeds"/>'s <c>Up()</c>/<c>Down()</c>, run against a bare
/// <see cref="MigrationBuilder"/> rather than a database - the same probe shape
/// <c>AddPitchesMigrationTests</c> uses.
/// </summary>
public class AddPitchSeedsMigrationTests
{
    [Fact]
    public void Up_CreatesTheLinkTableKeyedOnBothPitches()
    {
        var table = Assert.Single(Up.OfType<CreateTableOperation>());

        Assert.Equal("PitchSeeds", table.Name);
        Assert.Equal(["PitchId", "SeedId"], table.PrimaryKey!.Columns);
        Assert.Equal(2, table.ForeignKeys.Count);
        Assert.All(table.ForeignKeys, f => Assert.Equal(ReferentialAction.Cascade, f.OnDelete));
    }

    [Fact]
    public void Up_IndexesTheLinkBySeed()
    {
        Assert.Single(Up.OfType<CreateIndexOperation>(), i => i.Table == "PitchSeeds" && i.Columns is ["SeedId"]);
    }

    [Fact]
    public void Up_OnlyAdds()
    {
        Assert.All(Up, op => Assert.True(op is CreateTableOperation or CreateIndexOperation, op.GetType().Name));
    }

    [Fact]
    public void Down_DropsTheLinkTable()
    {
        Assert.Equal("PitchSeeds", Assert.Single(Down.OfType<DropTableOperation>()).Name);
    }

    private static IReadOnlyList<MigrationOperation> Up => new AddPitchSeedsProbe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new AddPitchSeedsProbe().Backward;

    private sealed class AddPitchSeedsProbe : AddPitchSeeds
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
