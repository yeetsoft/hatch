using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddPitches"/>'s <c>Up()</c>/<c>Down()</c>, run against a bare
/// <see cref="MigrationBuilder"/> rather than a database - the same probe shape
/// <c>AddDreamsMigrationTests</c> uses.
/// </summary>
public class AddPitchesMigrationTests
{
    [Fact]
    public void Up_CreatesBothTables()
    {
        var tables = Up.OfType<CreateTableOperation>().Select(t => t.Name).ToHashSet();

        Assert.Equal(new HashSet<string> { "Pitches", "PitchVerdicts" }, tables);
    }

    [Fact]
    public void Up_IndexesPitchesByProjectAndState()
    {
        Assert.Single(Up.OfType<CreateIndexOperation>(), i => i.Table == "Pitches" && i.Columns is ["ProjectId", "State"]);
    }

    [Fact]
    public void Up_OnlyAdds()
    {
        Assert.All(Up, op => Assert.True(op is CreateTableOperation or CreateIndexOperation, op.GetType().Name));
    }

    [Fact]
    public void Down_DropsBothTables()
    {
        var names = Down.OfType<DropTableOperation>().Select(t => t.Name).ToHashSet();

        Assert.Equal(new HashSet<string> { "Pitches", "PitchVerdicts" }, names);
    }

    private static IReadOnlyList<MigrationOperation> Up => new AddPitchesProbe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new AddPitchesProbe().Backward;

    private sealed class AddPitchesProbe : AddPitches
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
