using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one match plain search and a words clause of HQL share, so the two
/// cannot drift apart.
/// </summary>
public static class SearchMatches
{
    /// <summary>
    /// The ids of every issue with a match, read from each table against its own
    /// search index and joined here. One condition across the three tables cannot
    /// use them together, so Postgres would judge every issue (HA-3220). Each set
    /// keeps its table's query filter - the work log's is narrower than the
    /// issue's - so a reader finds through a comment or a work-log entry only what
    /// they could read.
    /// </summary>
    /// <param name="db">The database as the reader sees it.</param>
    /// <param name="tsquery">A <c>tsquery</c> string, from <see cref="SearchQuery"/>.</param>
    public static IQueryable<long> Ids(HatchContext db, string tsquery) =>
        db.Issues
                .Where(i => i.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                .Select(i => i.Id)
            .Concat(db.Comments
                .Where(c => c.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                .Select(c => c.IssueId))
            .Concat(db.WorkLog
                .Where(w => w.Search!.SearchVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
                .Select(w => w.IssueId));

    /// <summary>
    /// The ids of every issue whose title matches, read against the title index
    /// on its own. A title clause that stood in the issue query itself reads the
    /// vector through the <c>Search</c> navigation, which EF sends as a
    /// <c>LEFT JOIN</c> of <c>Issues</c> to itself; Postgres drops that join only
    /// where the match must be true, so inside an <c>or</c> it read the table end
    /// to end twice (HA-3880). As a set of ids it is one index read whatever
    /// surrounds it. The issue's query filter still applies, as it is composed on
    /// <c>db.Issues</c>.
    /// </summary>
    /// <param name="db">The database as the reader sees it.</param>
    /// <param name="tsquery">A <c>tsquery</c> string, from <see cref="SearchQuery"/>.</param>
    public static IQueryable<long> TitleIds(HatchContext db, string tsquery) =>
        db.Issues
            .Where(i => i.Search!.TitleVector.Matches(EF.Functions.ToTsQuery(SearchQuery.Config, tsquery)))
            .Select(i => i.Id);
}
