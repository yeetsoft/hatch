using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How long a card normally stands in each active column: the ninetieth
/// percentile of the stays that ended over the last thirty days, across every
/// project, counting only issues with no children at all. Time an issue was
/// paused is left out of its stay.
///
/// The percentile is not written a second time here. <see cref="FlowReport.Fold"/>
/// already answers it per column (<c>Dwelled</c> and <c>P90DwellSeconds</c>:
/// nearest rank, the whole stay, a stay counts when it ends in the range), and
/// the board's normal is that answer, so the flow page and the board cannot
/// disagree about it.
///
/// A class rather than a static because it keeps its last answer: a board is
/// refetched after every action. The read is every issue and, for the issues
/// with no children, the status changes the thirty days need
/// (<see cref="FlowRead.MovesAsync"/>) and the priority changes their stays can
/// be read against (<see cref="PauseTrail.BetweenAsync"/>), not the whole trail. Like
/// <see cref="DoneHorizon"/>, it takes the instant it is judging against and
/// never reads a clock.
/// </summary>
public sealed class ColumnNormals
{
    /// <summary>One column's normal, in seconds, or null where it has too few stays to go on.</summary>
    public sealed record Normal(int StatusId, long? Seconds);

    /// <summary>The fewest finished stays a column needs before it has a normal.</summary>
    public const int MinimumStays = 10;

    /// <summary>How far back a stay may have ended and still count.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    /// <summary>How long an answer is reused, while the board's columns are unchanged.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether a card that entered <paramref name="statusId"/> at <paramref name="enteredAt"/>
    /// has stood past that column's normal at <paramref name="now"/>: the column has a
    /// normal, and the time in it, less <paramref name="paused"/>, is strictly greater.
    /// The board's aged flag, which leaves paused time out, and the board health's
    /// past-normal count both read this.
    /// </summary>
    public static bool PastNormal(
        IReadOnlyDictionary<int, long> normalOf, int statusId, DateTimeOffset enteredAt, DateTimeOffset now,
        TimeSpan paused = default) =>
        normalOf.TryGetValue(statusId, out var seconds) && (now - enteredAt - paused).TotalSeconds > seconds;

    /// <summary>Under half the column's normal.</summary>
    public const string Healthy = "healthy";

    /// <summary>From half the column's normal up to, and including, the normal.</summary>
    public const string Aging = "aging";

    /// <summary>Longer than the column's normal, as <see cref="PastNormal"/> says.</summary>
    public const string PastNormalBand = "pastNormal";

    /// <summary>The column has no normal yet.</summary>
    public const string NoNormal = "noNormal";

    /// <summary>
    /// Which of the four age groups a card that entered <paramref name="statusId"/> at
    /// <paramref name="enteredAt"/> is in at <paramref name="read"/>. The column has no
    /// normal: <see cref="NoNormal"/>. <see cref="PastNormal"/> is true:
    /// <see cref="PastNormalBand"/>. Under half the normal: <see cref="Healthy"/>;
    /// otherwise <see cref="Aging"/>. The seconds are never rounded, so exactly half
    /// and exactly the normal are both aging. <paramref name="paused"/> is time the card
    /// was paused in the column, left out of its age.
    /// </summary>
    public static string AgeBand(
        IReadOnlyDictionary<int, long> normalOf, int statusId, DateTimeOffset enteredAt, DateTimeOffset read,
        TimeSpan paused = default)
    {
        if (!normalOf.TryGetValue(statusId, out var normal)) return NoNormal;
        if (PastNormal(normalOf, statusId, enteredAt, read, paused)) return PastNormalBand;
        return (read - enteredAt - paused).TotalSeconds * 2 < normal ? Healthy : Aging;
    }

    private readonly SemaphoreSlim _one = new(1, 1);
    private IReadOnlyList<Normal>? _answer;
    private DateTimeOffset _madeAt;
    private string? _fingerprint;

    /// <summary>
    /// One entry for every active column, in board order. A column with fewer
    /// than <see cref="MinimumStays"/> stays over the window has a null
    /// <see cref="Normal.Seconds"/>.
    /// </summary>
    public static IReadOnlyList<Normal> Fold(
        IReadOnlyList<TimelineReport.Row> rows, IReadOnlyList<FlowReport.Event> events,
        IReadOnlyList<EfHatchStatus> statuses, DateTimeOffset now,
        Func<long, DateTimeOffset, DateTimeOffset, TimeSpan>? pausedBetween = null)
    {
        // A parent's own stay is its children's work over again, and says nothing
        // about how long a piece of work normally waits.
        var kept = Leaves(rows);

        var flow = FlowReport.Fold(kept, events, [], [], statuses, now - Window, now, null, null, pausedBetween);
        var byColumn = flow.Columns.ToDictionary(c => c.StatusId);

        var active = TimelineReport.IndexOf(statuses).Active;
        var ordered = statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();

        return Columns.Board(ordered)
            .Where(s => active.Contains(s.Id))
            .Select(s => byColumn.TryGetValue(s.Id, out var c) && c.Dwelled >= MinimumStays
                ? new Normal(s.Id, c.P90DwellSeconds)
                : new Normal(s.Id, null))
            .ToList();
    }

    /// <summary>
    /// The normals as of <paramref name="now"/>: the last answer while the
    /// board's columns are as they were and under five minutes have passed,
    /// otherwise a fresh read. Concurrent callers wait for one read. Nothing is
    /// kept if the read throws or is cancelled.
    /// </summary>
    /// <param name="tree">
    /// Every project's tree, for the ancestors whose pause reaches a leaf. Both
    /// callers already hold one. Only a fresh read uses it.
    /// </param>
    /// <param name="rows">
    /// Every project's rows when the caller already holds them (a health poll reads
    /// them off its priority tree, see <see cref="BoardHealthTrail.RowsFrom"/>); read
    /// here from <c>Issues</c> when null. Only a fresh read uses them.
    /// </param>
    public async Task<IReadOnlyList<Normal>> ForAsync(
        HatchContext db, List<EfHatchStatus> statuses, DateTimeOffset now, PriorityTree tree, CancellationToken ct,
        IReadOnlyList<TimelineReport.Row>? rows = null)
    {
        var fingerprint = Fingerprint(statuses);

        await _one.WaitAsync(ct);
        try
        {
            if (_answer is { } held && _fingerprint == fingerprint && now - _madeAt < Lifetime)
                return held;

            rows ??= await ReadAsync(db, ct);
            var leaves = Leaves(rows);
            var moves = await FlowRead.MovesAsync(
                db, leaves, statuses, now - Window, now, leaves.Select(r => r.Id).ToList(), true, ct);
            var needs = FlowReport.PauseNeeds(leaves, moves, statuses, now - Window, now, null, null);
            var paused = await PauseTrail.BetweenAsync(db, tree, needs, ct);
            var answer = Fold(rows, moves, statuses, now, paused);

            _answer = answer;
            _madeAt = now;
            _fingerprint = fingerprint;
            return answer;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// What a normal depends on besides the history: every column's id, place
    /// and flags. A flag changed by an operator recomputes at once.
    /// </summary>
    private static string Fingerprint(List<EfHatchStatus> statuses) =>
        string.Join(";", statuses
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => $"{s.Id},{s.SortOrder},{s.IsTerminal},{s.IsDeferred}"));

    /// <summary>The rows no other row names as its parent: a parent's own stay is its children's work over again.</summary>
    private static List<TimelineReport.Row> Leaves(IReadOnlyList<TimelineReport.Row> rows)
    {
        var parents = rows.Where(r => r.ParentId is not null).Select(r => r.ParentId!.Value).ToHashSet();
        return rows.Where(r => !parents.Contains(r.Id)).ToList();
    }

    private static async Task<List<TimelineReport.Row>> ReadAsync(HatchContext db, CancellationToken ct) =>
        (await db.Issues.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
                .Select(i => new
                {
                    i.Id,
                    i.ParentId,
                    i.ProjectId,
                    ProjectKey = i.Project!.Key,
                    i.Number,
                    i.Type,
                    i.StatusId,
                    i.Rank,
                    i.CreatedAt,
                    i.CreatedBy,
                })
                .ToListAsync(ct))
            .Select(i => new TimelineReport.Row(
                i.Id, i.ParentId, i.ProjectId, i.ProjectKey, i.Number, i.Type,
                i.StatusId, i.Rank, i.CreatedAt, i.CreatedBy))
            .ToList();
}
