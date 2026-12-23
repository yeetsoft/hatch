using NpgsqlTypes;

namespace Hatch.Api.Modules.Hatch;

// The search vectors of the four searchable tables, split out of their main
// entities. Each is a STORED generated column that only a search predicate or
// rank ever reads, in SQL; yet a whole-entity load selects every mapped column,
// and Npgsql turns each lexeme of each vector into an object. So the vectors
// live on a second entity type mapped to the same table (EF table splitting,
// one-to-one on the key), reached through the main entity's Search navigation.
//
// Nothing writes one: Postgres computes the columns. Nothing loads one whole:
// a query reads a vector through the navigation, inside SQL. EF sends that as a
// join of the table to itself, which Postgres drops only where the match must
// be true; HatchContext says more.
//
// One cost: EF refuses ExecuteDelete on a table two entity types share, and
// says so only when the query runs. Delete an issue, a comment, a work-log
// entry or a dream through the change tracker. ExecuteUpdate still works.

/// <summary>
/// The search vectors of an <see cref="EfHatchIssue"/>.
/// </summary>
public class EfHatchIssueSearch
{
    /// <summary>The issue's own id: the key of this split and its foreign key.</summary>
    public long Id { get; private set; }

    /// <summary>
    /// <see cref="EfHatchIssue.Title"/> weighted A, <see cref="EfHatchIssue.Description"/>,
    /// <see cref="EfHatchIssue.PreviousTitles"/> and <see cref="EfHatchIssue.Specification"/> all weighted B - see
    /// <see cref="SearchQuery"/>. Never assigned in code: Postgres computes
    /// it from those columns the moment any of them is written.
    /// </summary>
    public NpgsqlTsVector SearchVector { get; private set; } = null!;

    /// <summary>
    /// <see cref="EfHatchIssue.Title"/> alone, unweighted - the go-to lookup's title search
    /// (<see cref="GoToController"/>). A weight check against
    /// <see cref="SearchVector"/> reads every candidate row from the table to
    /// recheck the weight, which is fast for most words but not for one whose
    /// matches are not spread evenly through the id order the lookup sorts by;
    /// this column's own GIN index never needs the recheck. Never assigned in
    /// code: Postgres computes it from <see cref="EfHatchIssue.Title"/> the moment it is
    /// written.
    /// </summary>
    public NpgsqlTsVector TitleVector { get; private set; } = null!;
}

/// <summary>
/// The search vector of an <see cref="EfHatchComment"/>.
/// </summary>
public class EfHatchCommentSearch
{
    public long Id { get; private set; }

    /// <summary>
    /// <see cref="EfHatchComment.Body"/> weighted C - see <see cref="SearchQuery"/>. Never
    /// assigned in code.
    /// </summary>
    public NpgsqlTsVector SearchVector { get; private set; } = null!;
}

/// <summary>
/// The search vector of an <see cref="EfHatchWorkLogEntry"/>.
/// </summary>
public class EfHatchWorkLogSearch
{
    public long Id { get; private set; }

    /// <summary>
    /// <see cref="EfHatchWorkLogEntry.Title"/> and <see cref="EfHatchWorkLogEntry.Summary"/>, both weighted D - see
    /// <see cref="SearchQuery"/>. Never assigned in code.
    /// </summary>
    public NpgsqlTsVector SearchVector { get; private set; } = null!;
}

/// <summary>
/// The search vector of an <see cref="EfHatchDream"/>.
/// </summary>
public class EfHatchDreamSearch
{
    public long Id { get; private set; }

    /// <summary>
    /// <see cref="EfHatchDream.Body"/> weighted A - see <see cref="SearchQuery"/>. Never
    /// assigned in code.
    /// </summary>
    public NpgsqlTsVector SearchVector { get; private set; } = null!;
}
