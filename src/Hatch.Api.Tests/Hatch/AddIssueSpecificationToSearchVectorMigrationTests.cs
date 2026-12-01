using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="AddIssueSpecificationToSearchVector"/>'s <c>Up()</c>/<c>Down()</c>,
/// lifted out and run against a bare <see cref="MigrationBuilder"/> rather than a
/// database - the same probe shape <see cref="AddIssuePreviousTitlesMigrationTests"/>
/// uses.
/// </summary>
public class AddIssueSpecificationToSearchVectorMigrationTests
{
    [Fact]
    public void Up_RebuildsSearchVector_WithTheSpecificationAtTheDescriptionsWeight()
    {
        var expression = Up.OfType<AlterColumnOperation>().Single(c => c.Name == "SearchVector").ComputedColumnSql;

        Assert.Contains("""setweight(to_tsvector('english', "Title"), 'A')""", expression);
        Assert.Contains("""setweight(to_tsvector('english', "Description"), 'B')""", expression);
        Assert.Contains("""setweight(to_tsvector('english', "PreviousTitles"), 'B')""", expression);
        Assert.Contains("""setweight(to_tsvector('english', "Specification"), 'B')""", expression);
    }

    [Fact]
    public void Up_KeepsTheColumnStored_OnTheIssuesTable()
    {
        var column = Up.OfType<AlterColumnOperation>().Single();

        Assert.Equal("hatch", column.Schema);
        Assert.Equal("Issues", column.Table);
        Assert.True(column.IsStored);
    }

    [Fact]
    public void Up_ReadsTheSpecificationColumnThatAddIssueSpecificationAdds()
    {
        // The stamp decides the order: a migration stamped earlier would rebuild
        // the vector from a column that does not exist yet.
        var added = typeof(AddIssueSpecification).GetCustomAttributes(typeof(MigrationAttribute), false)
            .Cast<MigrationAttribute>().Single().Id;
        var rebuilt = typeof(AddIssueSpecificationToSearchVector).GetCustomAttributes(typeof(MigrationAttribute), false)
            .Cast<MigrationAttribute>().Single().Id;

        Assert.True(string.CompareOrdinal(added, rebuilt) < 0);
    }

    [Fact]
    public void Down_RestoresTheExpressionWithoutTheSpecification()
    {
        var expression = Down.OfType<AlterColumnOperation>().Single(c => c.Name == "SearchVector").ComputedColumnSql;

        Assert.Contains("""setweight(to_tsvector('english', "PreviousTitles"), 'B')""", expression);
        Assert.DoesNotContain("Specification", expression);
    }

    private static IReadOnlyList<MigrationOperation> Up => new Probe().Forward;
    private static IReadOnlyList<MigrationOperation> Down => new Probe().Backward;

    private sealed class Probe : AddIssueSpecificationToSearchVector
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
