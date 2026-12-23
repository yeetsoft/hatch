using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// An issue, a comment, a work-log entry and a dream carry no search vector
/// (HA-3880). Each vector is a stored generated column that only a search reads,
/// in SQL, yet a whole load of the entity selected it and Npgsql built an object
/// for every lexeme: the api ran out of heap in that reader (HA-3875). The
/// vectors live on a split entity mapped to the same table, so a whole load does
/// not name them and a search reaches them through the <c>Search</c> navigation.
///
/// <para>The model is read from a context built with <c>UseNpgsql</c> and a
/// connection string that is never opened: reading a model, and asking a query
/// for its SQL, need no database.</para>
/// </summary>
public class NoVectorOnTheFourEntitiesTests
{
    private static readonly Type[] Entities =
        [typeof(EfHatchIssue), typeof(EfHatchComment), typeof(EfHatchWorkLogEntry), typeof(EfHatchDream)];

    private static readonly Type[] Splits =
        [typeof(EfHatchIssueSearch), typeof(EfHatchCommentSearch), typeof(EfHatchWorkLogSearch), typeof(EfHatchDreamSearch)];

    private static HatchContext Npgsql() =>
        new(new DbContextOptionsBuilder<HatchContext>()
            .UseNpgsql("Host=nowhere.invalid;Database=never_opened;Username=u;Password=p").Options);

    private static List<string> VectorsOn(HatchContext db, Type entity) =>
        db.Model.FindEntityType(entity)!.GetProperties()
            .Where(p => p.ClrType == typeof(NpgsqlTsVector))
            .Select(p => $"{entity.Name}.{p.Name}")
            .ToList();

    [Fact]
    public void NoneOfTheFourEntities_HasAPropertyOfTypeTsVector()
    {
        using var db = Npgsql();

        var found = Entities.SelectMany(e => VectorsOn(db, e)).ToList();

        Assert.True(found.Count == 0,
            $"{string.Join(", ", found)} is a tsvector on an entity a whole load reads. Every load then builds an object for each " +
            "lexeme, which ran the api out of memory (HA-3875). Put it on the entity's search split (SearchVectors.cs) and read it " +
            "through the Search navigation in a predicate.");
    }

    [Fact]
    public void TheVectorsAreStillMapped_OnTheSplitEntities()
    {
        using var db = Npgsql();

        // So the guard above cannot pass by the vectors vanishing from the model.
        Assert.Equal(
            ["EfHatchIssueSearch.SearchVector", "EfHatchIssueSearch.TitleVector"],
            VectorsOn(db, typeof(EfHatchIssueSearch)).Order());
        Assert.Equal(["EfHatchCommentSearch.SearchVector"], VectorsOn(db, typeof(EfHatchCommentSearch)));
        Assert.Equal(["EfHatchWorkLogSearch.SearchVector"], VectorsOn(db, typeof(EfHatchWorkLogSearch)));
        Assert.Equal(["EfHatchDreamSearch.SearchVector"], VectorsOn(db, typeof(EfHatchDreamSearch)));
    }

    [Fact]
    public void EachSplit_SharesItsTablesTable_AndKeepsItsIndexNames()
    {
        using var db = Npgsql();

        for (var i = 0; i < Entities.Length; i++)
        {
            var main = db.Model.FindEntityType(Entities[i])!;
            var split = db.Model.FindEntityType(Splits[i])!;
            Assert.Equal(main.GetTableName(), split.GetTableName());
            Assert.Equal(main.GetSchema(), split.GetSchema());
        }

        var names = Splits.SelectMany(s => db.Model.FindEntityType(s)!.GetIndexes().Select(x => x.GetDatabaseName())).Order();
        Assert.Equal(
            ["IX_Comments_SearchVector", "IX_Dreams_SearchVector", "IX_Issues_SearchVector", "IX_Issues_TitleVector", "IX_WorkLogEntries_SearchVector"],
            names);
    }

    [Fact]
    public void AWholeLoadOfEachEntity_SendsNoVectorColumn_AndJoinsNoSplit()
    {
        using var db = Npgsql();

        var loads = new (string Table, string Sql)[]
        {
            ("Issues", db.Issues.ToQueryString()),
            ("Comments", db.Comments.ToQueryString()),
            ("WorkLogEntries", db.WorkLog.ToQueryString()),
            ("Dreams", db.Dreams.ToQueryString()),
        };

        Assert.All(loads, load =>
        {
            Assert.DoesNotContain("SearchVector", load.Sql);
            Assert.DoesNotContain("TitleVector", load.Sql);
            // The query filters join other tables (Projects, Issues); the split must not add a join of its own.
            Assert.DoesNotContain($"JOIN \"{load.Table}\"", load.Sql);
        });
    }

    [Fact]
    public void ASearchThroughTheNavigation_ReadsItsTableOnce_WithNoSelfJoin()
    {
        using var db = Npgsql();

        // The query text is written inside each lambda: EF translates ToTsQuery only there.
        var searches = new (string Table, string Column, string Sql)[]
        {
            ("Issues", "SearchVector", db.Issues.Where(i => i.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, "sprocket"))).ToQueryString()),
            ("Issues", "TitleVector", db.Issues.Where(i => i.Search!.TitleVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, "sprocket"))).ToQueryString()),
            ("Comments", "SearchVector", db.Comments.Where(c => c.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, "sprocket"))).ToQueryString()),
            ("WorkLogEntries", "SearchVector", db.WorkLog.Where(w => w.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, "sprocket"))).ToQueryString()),
            ("Dreams", "SearchVector", db.Dreams.Where(d => d.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, "sprocket"))).ToQueryString()),
        };

        Assert.All(searches, s =>
        {
            Assert.Contains($"\"{s.Column}\" @@", s.Sql);
            Assert.DoesNotContain($"JOIN \"{s.Table}\"", s.Sql);
            Assert.Equal(1, Occurrences(s.Sql, $"\"{s.Table}\" AS "));
        });
    }

    private static int Occurrences(string text, string of)
    {
        var count = 0;
        for (var at = text.IndexOf(of, StringComparison.Ordinal); at >= 0; at = text.IndexOf(of, at + of.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
