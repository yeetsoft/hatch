namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where a column sits on the board, answered once for everybody who asks.
///
/// Every rule here is measured off the board's own shape rather than off a
/// column's name, because an operator renames columns and a hardcoded "review"
/// is a rule that quietly stops applying. That reasoning was written for the
/// dispatcher, but it is not the dispatcher's alone: <see cref="WorkController"/>
/// decides what an unattended run may start, and <see cref="AttentionRead"/>
/// decides which issues are waiting on a person to look at them, and the two
/// must not come to different answers about which column is which.
///
/// <para>This file holds that the way <see cref="Questions"/> holds the one
/// definition of "open" - a shared static rather than a private helper copied
/// into a second controller.</para>
/// </summary>
public static class Columns
{
    /// <summary>
    /// The columns the board actually draws, in order: every status that is not
    /// deferred.
    ///
    /// <para>Every measurement below is taken off this list rather than off the
    /// status table, because a deferred column is not a lane work passes
    /// through - it is a siding. Counting one would move the board's landmarks
    /// by one the moment somebody ticked a box on the Statuses page: a
    /// <c>Parked</c> column sorted between review and done would make
    /// <see cref="AwaitingReview"/> name it, and the attention panel would go
    /// looking for pull requests in a column nothing is dispatched from.</para>
    ///
    /// <para>Sort order is the operator's, so a deferred column can sit
    /// anywhere in it; the board simply closes over the gap.</para>
    /// </summary>
    public static List<EfHatchStatus> Board(List<EfHatchStatus> statuses) =>
        statuses.Where(s => !s.IsDeferred).ToList();

    /// <summary>
    /// The column immediately to the right, or null at the end of the board.
    /// Terminal columns are returned rather than skipped - a caller refusing a
    /// move wants to name the one it is refusing.
    ///
    /// <para>Deferred columns are skipped on the way past and have nothing
    /// after them: work is never advanced into a siding, and nothing advances
    /// out of one either. A ticket comes back off the shelf because a person
    /// put it back, which is a press on the issue page and not a step a pass
    /// takes.</para>
    /// </summary>
    public static EfHatchStatus? Advance(List<EfHatchStatus> statuses, EfHatchStatus from)
    {
        if (from.IsTerminal || from.IsDeferred) return null;

        var board = Board(statuses);
        var at = board.FindIndex(s => s.Id == from.Id);
        return at >= 0 && at + 1 < board.Count ? board[at + 1] : null;
    }

    /// <summary>
    /// The column a dispatch out of <paramref name="from"/> ends in: the next
    /// one, except for the review column, which is dispatched to itself.
    /// </summary>
    /// <remarks>
    /// <para>Review is the one column whose next move is the operator's - only
    /// a person decides that something shipped - so there is nowhere to
    /// <em>advance</em> it to. There is something to do <em>in</em> it,
    /// though: a pull request that has stopped merging cleanly, or whose build
    /// has failed, is an agent's to fix, and that increment starts and ends in
    /// the column. A move is a review move exactly when <c>to.Id == from.Id</c>;
    /// nothing compares column names.</para>
    ///
    /// <para>Only where the next column is terminal or protected - a column a
    /// dispatch is not allowed to land work in. On a board with neither after
    /// review, <see cref="AwaitingReview"/> is the rightmost column and is
    /// where work ends, so it is not dispatchable at all and
    /// <see cref="Advance"/>'s null stands.</para>
    /// </remarks>
    public static EfHatchStatus? Target(List<EfHatchStatus> statuses, EfHatchStatus from) =>
        Advance(statuses, from) is { } next && (next.IsTerminal || next.IsProtected) && AwaitingReview(statuses)?.Id == from.Id
            ? from
            : Advance(statuses, from);

    /// <summary>
    /// The review column a brainstorm, a reflection, a screening or a shaping standing in
    /// <paramref name="from"/> may be aimed at instead of <see cref="Target"/>:
    /// <see cref="AwaitingReview"/>, when <paramref name="from"/> is on the board,
    /// is not terminal or deferred, is not the review column itself, stands left
    /// of <see cref="Implementation"/>, and <see cref="Target"/> is not already
    /// that column. Null otherwise.
    /// </summary>
    /// <remarks>
    /// <para>These four types file their work as tickets, as verdicts, as drafts and as comments rather
    /// than as code, so their one row runs from the breakdown column straight to review.
    /// The rule is written once, here, for the scan, the named dispatch and the
    /// unreachable-row flag to share. Whether a ticket takes the route is
    /// <see cref="ReachesReview"/>'s question, asked of the row's types. Nothing
    /// compares a column's name.</para>
    /// </remarks>
    public static EfHatchStatus? ReviewReach(List<EfHatchStatus> statuses, EfHatchStatus from)
    {
        if (from.IsTerminal || from.IsDeferred) return null;
        if (Board(statuses).All(s => s.Id != from.Id)) return null;
        if (AwaitingReview(statuses) is not { } review || review.Id == from.Id) return null;
        if (!LeftOfImplementation(statuses, from.Id)) return null;

        return Target(statuses, from)?.Id == review.Id ? null : review;
    }

    /// <summary>
    /// Whether a row's <paramref name="types"/> name <paramref name="type"/>, which
    /// must be <c>brainstorm</c>, <c>reflection</c>, <c>screening</c> or <c>shaping</c> - the four
    /// types that run to the review column from the breakdown column. Empty types do not count:
    /// a row that covers everything is not one an operator wrote for these four,
    /// and counting it would take every default-types row on that edge out of the
    /// unreachable flag.
    /// </summary>
    public static bool ReachesReview(string types, string type) =>
        type is "brainstorm" or "reflection" or "screening" or "shaping" && EfHatchPlaybook.SplitTypes(types).Contains(type);

    /// <summary>
    /// The last stop before shipped: the column immediately left of the first
    /// terminal one, or the rightmost column on a board with no terminal column
    /// at all - stepping back further over any protected columns standing in
    /// that run, since a protected column is one a person gated, not one a
    /// dispatch can land work in.
    ///
    /// Measured rather than named, and measured the same way the <c>review</c>
    /// column was placed by the migration that added it
    /// (20260903204217_Playbooks.cs). An operator renames columns, and a
    /// hardcoded "review" would be a rule that quietly stopped applying.
    ///
    /// <para>It is a landmark as well as a column: <see cref="Implementation"/>
    /// is measured from it where no column is ticked, and the attention panel's pull request half is the
    /// issues standing in it.</para>
    /// </summary>
    public static EfHatchStatus? AwaitingReview(List<EfHatchStatus> statuses)
    {
        var board = Board(statuses);
        var terminal = board.FindIndex(s => s.IsTerminal);
        var at = terminal < 0 ? board.Count - 1 : terminal - 1;
        while (at >= 0 && board[at].IsProtected) at--;
        return at >= 0 ? board[at] : null;
    }

    /// <summary>
    /// Whether a column is the review column or stands to its right, and is
    /// not terminal - the lane a task is finished in once its work is pushed.
    /// A deferred column is on no lane, so it is never in this one.
    /// </summary>
    public static bool AtOrPastReview(List<EfHatchStatus> statuses, int statusId) =>
        AtOrPastReviewIds(statuses).Contains(statusId);

    /// <summary>
    /// Every column <see cref="AtOrPastReview"/> is true of, worked out once - for
    /// the caller that asks it of every issue on the board.
    /// </summary>
    public static HashSet<int> AtOrPastReviewIds(List<EfHatchStatus> statuses)
    {
        if (AwaitingReview(statuses) is not { } review) return [];

        var board = Board(statuses);
        return board.Skip(board.FindIndex(s => s.Id == review.Id)).Where(s => !s.IsTerminal).Select(s => s.Id).ToHashSet();
    }

    /// <summary>
    /// The column a person ticked <see cref="EfHatchStatus.MergesPullRequest"/>
    /// on - found the same way <see cref="AwaitingReview"/> is, off the board
    /// rather than off a name.
    /// </summary>
    public static EfHatchStatus? Merges(List<EfHatchStatus> statuses) =>
        Board(statuses).FirstOrDefault(s => s.MergesPullRequest);

    /// <summary>
    /// The merge column a check's pass in review may land in, for a project
    /// with the setting on: the column immediately after
    /// <paramref name="from"/>, when <paramref name="from"/> is
    /// <see cref="AwaitingReview"/> and that next column is protected and
    /// ticked <see cref="EfHatchStatus.MergesPullRequest"/>. Null otherwise.
    ///
    /// Measured off <see cref="AwaitingReview"/> and <see cref="Advance"/> plus
    /// the two flags on the next column, never off a name: an operator renames
    /// columns, and a hardcoded name is a rule that quietly stops applying.
    ///
    /// <para>Both flags are required. A column ticked Merges PR but not
    /// protected is not one a dispatch is barred from, so a pass would land
    /// work there unattended.</para>
    /// </summary>
    public static EfHatchStatus? Approves(List<EfHatchStatus> statuses, EfHatchStatus from, bool checkApprovesMerge) =>
        checkApprovesMerge
        && AwaitingReview(statuses)?.Id == from.Id
        && Advance(statuses, from) is { IsProtected: true, MergesPullRequest: true } next
            ? next
            : null;

    /// <summary>
    /// Why a playbook row from <paramref name="fromStatusId"/> to
    /// <paramref name="toStatusId"/> can never be picked by the dispatcher, as
    /// one sentence - or null when it can, or when
    /// <paramref name="fromStatusId"/> is not a column in the list.
    ///
    /// <para>The one definition every reader of the playbooks calls: a row is
    /// reachable when <see cref="Target"/> of its from column is its to column,
    /// or, for a check, when <see cref="Approves"/> names it. Columns are
    /// compared by id and never by name; the names appear only in the
    /// sentence. A tick on <paramref name="isCheck"/> only widens a review row,
    /// so a row from any other column stays unreachable with it.</para>
    ///
    /// <para>An ambition is the exception: in the <see cref="Implementation"/>
    /// column it is aimed back at that column (<see cref="Dispatch.PassStands"/>),
    /// so a row on that edge is reachable when its <paramref name="types"/>
    /// cover ambitions. Shape is not asked, since an ambition is a leaf before
    /// its first epic and a parent after. A row that answers questions or works
    /// out changes is reachable there and nowhere else.</para>
    ///
    /// <para>A brainstorm, a reflection, a screening or a shaping is the other: standing left of the
    /// implementation column it is aimed at the review column (<see cref="ReviewReach"/>), so a plain row
    /// on that edge is reachable when its <paramref name="types"/> name one of the four. Empty
    /// types do not count, and a row naming any other type there keeps the sentence.</para>
    ///
    /// <para>A row that <paramref name="splits"/> is the last: the board reads neither of its columns, so it is
    /// never unreachable.</para>
    ///
    /// <para>It reads the list it is handed, with no database call.</para>
    /// </summary>
    public static string? UnreachableReason(
        List<EfHatchStatus> statuses, int fromStatusId, int toStatusId, bool isCheck,
        string types = "", bool answersQuestions = false, bool worksOutChanges = false, bool shapesAmbition = false,
        bool designs = false, bool splits = false)
    {
        // A row that splits is never read by the board, so its two columns are never
        // "unreachable": it stands for any open column.
        if (splits) return null;

        var from = statuses.FirstOrDefault(s => s.Id == fromStatusId);
        if (from is null) return null;

        var implementation = Implementation(statuses);
        var ambitionRuns = implementation is not null
            && fromStatusId == implementation.Id && toStatusId == implementation.Id
            && (types.Length == 0 || EfHatchPlaybook.SplitTypes(types).Contains("ambition"));

        if (answersQuestions || worksOutChanges)
        {
            if (ambitionRuns) return null;
            var does = answersQuestions ? "answers questions" : "works out changes";
            var edge = implementation is null
                ? "from the implementation column, which this board does not have"
                : $"from \"{implementation.Name}\" back to itself";
            return $"a row that {does} runs only on an ambition, {edge} - this row can never run";
        }

        if (ambitionRuns && !isCheck && !shapesAmbition && !designs) return null;

        // A brainstorm, a reflection, a screening or a shaping runs from the breakdown column to
        // review, where the scan aims it (Dispatch.RunsToReview): a plain row naming one of the
        // four on that edge is reachable. A check or a flagged row never is.
        if (!isCheck && !shapesAmbition && !designs
            && ReviewReach(statuses, from)?.Id == toStatusId
            && (ReachesReview(types, "brainstorm") || ReachesReview(types, "reflection")
                || ReachesReview(types, "screening") || ReachesReview(types, "shaping"))) return null;

        var target = Target(statuses, from);
        if (target?.Id == toStatusId) return null;
        if (isCheck && Approves(statuses, from, true)?.Id == toStatusId) return null;

        if (target is null)
        {
            var why = from.IsTerminal ? "a terminal column"
                : from.IsDeferred ? "a deferred column"
                : "the rightmost column on the board";
            return $"nothing is dispatched from \"{from.Name}\" - it is {why}, so this row can never run";
        }

        if (target.Id == from.Id)
            return $"a dispatch from \"{from.Name}\" is the review playbook, back to \"{from.Name}\" itself - this row can never run";

        var to = statuses.FirstOrDefault(s => s.Id == toStatusId)?.Name ?? $"column {toStatusId}";
        return $"a dispatch from \"{from.Name}\" goes to \"{target.Name}\", not \"{to}\" - this row can never run";
    }

    /// <summary>
    /// The column where an agent writes the code: the one a person ticked
    /// <em>Code written here</em> on. Where none is ticked, the one whose own
    /// next move is into the awaiting-review column. Null only on an unticked
    /// board too short to have one, where a dependency therefore gates nothing.
    /// </summary>
    /// <remarks>
    /// The measurement holds only on the stock layout, where it is "In
    /// Progress" and the gated move is "To Do" to "In Progress" - the one
    /// transition where code gets written. A board with agent check columns
    /// between building and review measures the last check column instead,
    /// which is why a person can tick the right one. Measured and not named,
    /// for the reason <see cref="AwaitingReview"/> is: an operator renames
    /// columns, and a hardcoded name is a rule that quietly stops applying.
    ///
    /// <para>A tick on a deferred or terminal column is ignored. The route
    /// refuses to set one there, but a column can become either after it was
    /// ticked, and the board then answers as if nothing were ticked. It reads
    /// the list it is handed, with no database call.</para>
    /// </remarks>
    public static EfHatchStatus? Implementation(List<EfHatchStatus> statuses) =>
        statuses.FirstOrDefault(s => s.IsImplementation && !s.IsDeferred && !s.IsTerminal)
        ?? (AwaitingReview(statuses) is { } review
            ? statuses.FirstOrDefault(s => Advance(statuses, s)?.Id == review.Id)
            : null);

    /// <summary>
    /// Whether a column is the implementation column or stands to its right -
    /// a terminal column included, since a terminal column is further along
    /// than implementation, not off the lane work is in. A deferred column is
    /// on no lane, so it is never in this one.
    /// </summary>
    public static bool AtOrPastImplementation(List<EfHatchStatus> statuses, int statusId) =>
        AtOrPastImplementationIds(statuses).Contains(statusId);

    /// <summary>
    /// Whether a column is on the board and stands left of the column where
    /// code is written: work there is still being broken down. False on a
    /// board with no implementation column, where
    /// <see cref="AtOrPastImplementationIds"/> is empty and would otherwise
    /// read as "all left". A terminal column is past implementation and a
    /// deferred one is off the board, so neither is left of it.
    /// </summary>
    public static bool LeftOfImplementation(List<EfHatchStatus> statuses, int statusId) =>
        Implementation(statuses) is not null
        && Board(statuses).Any(s => s.Id == statusId)
        && !AtOrPastImplementationIds(statuses).Contains(statusId);

    /// <summary>
    /// Whether a column is on the board and stands strictly left of
    /// <see cref="SendBack"/>, the column that feeds implementation: only a
    /// person's move puts a started issue there, since the crossing into that
    /// column or past it is what starts one. False on a board with no
    /// <see cref="SendBack"/> column, and for a deferred, terminal or unknown
    /// column, which <see cref="Board"/> does not hold left of anything.
    /// </summary>
    public static bool LeftOfSendBack(List<EfHatchStatus> statuses, int statusId)
    {
        if (SendBack(statuses) is not { } sendBack) return false;

        var board = Board(statuses);
        var at = board.FindIndex(s => s.Id == statusId);
        return at >= 0 && at < board.FindIndex(s => s.Id == sendBack.Id);
    }

    /// <summary>
    /// Every column <see cref="AtOrPastImplementation"/> is true of, worked out
    /// once - for the caller that asks it of every issue on the board.
    /// </summary>
    public static HashSet<int> AtOrPastImplementationIds(List<EfHatchStatus> statuses)
    {
        if (Implementation(statuses) is not { } implementation) return [];

        var board = Board(statuses);
        return board.Skip(board.FindIndex(s => s.Id == implementation.Id)).Select(s => s.Id).ToHashSet();
    }

    /// <summary>
    /// Whether a move from <paramref name="fromId"/> to <paramref name="toId"/>
    /// starts the issue: a rightward move from a column left of
    /// <see cref="SendBack"/> to that column or any column past it. False on a
    /// board with no <see cref="SendBack"/> column at all. A deferred
    /// <paramref name="fromId"/> counts as left of it, since <see cref="Board"/>
    /// excludes it and it is never found at or past any column measured off
    /// that list.
    /// </summary>
    public static bool CrossesStart(List<EfHatchStatus> statuses, int fromId, int toId)
    {
        if (SendBack(statuses) is not { } sendBack) return false;

        var board = Board(statuses);
        var sendBackAt = board.FindIndex(s => s.Id == sendBack.Id);
        var fromAt = board.FindIndex(s => s.Id == fromId);
        var toAt = board.FindIndex(s => s.Id == toId);

        return fromAt < sendBackAt && toAt >= sendBackAt;
    }

    /// <summary>
    /// The column that feeds <see cref="Implementation"/>: the one whose own
    /// <see cref="Target"/> is the implementation column, measured the same
    /// way <see cref="Implementation"/>'s own fallback measures the
    /// awaiting-review column's feeder - off <c>Target</c>, since that is what
    /// every forward dispatch actually reads, rather than the structurally-next
    /// column. Null on a board with no implementation column, and null where
    /// nothing's <c>Target</c> lands on it.
    /// </summary>
    public static EfHatchStatus? SendBack(List<EfHatchStatus> statuses) =>
        Implementation(statuses) is { } implementation
            ? statuses.FirstOrDefault(s => Target(statuses, s)?.Id == implementation.Id)
            : null;

    /// <summary>
    /// The last stop before shipped, named the way a close hop lands there: the
    /// first terminal column strictly right of <paramref name="from"/>, or null
    /// where there is none - a board with no terminal column anywhere, or where
    /// <paramref name="from"/> is the rightmost column already. Measured off the
    /// board's own shape, the way every other landmark in this file is - see
    /// HA-472.
    /// </summary>
    public static EfHatchStatus? Closes(List<EfHatchStatus> statuses, EfHatchStatus from)
    {
        var board = Board(statuses);
        var at = board.FindIndex(s => s.Id == from.Id);
        return at >= 0 ? board.Skip(at + 1).FirstOrDefault(s => s.IsTerminal) : null;
    }

    /// <summary>
    /// What <see cref="EfHatchIssue.ClosedAt"/> becomes on a move from
    /// <paramref name="from"/> to <paramref name="to"/>: <paramref name="now"/>
    /// the first time a non-terminal column empties into a terminal one,
    /// <paramref name="current"/> unchanged on a move between two terminal
    /// columns - closed once, not re-closed - and null on a move into any
    /// non-terminal column, terminal or not where it started.
    /// </summary>
    /// <remarks>
    /// <paramref name="from"/> is nullable because one caller
    /// (<see cref="IssuesController"/>'s patch path) reads it with
    /// <c>AsNoTracking</c> and a default against a status id that should
    /// always resolve but is typed as a maybe; treated the same as "was not
    /// terminal".
    /// </remarks>
    public static DateTimeOffset? ClosedAt(EfHatchStatus? from, EfHatchStatus to, DateTimeOffset now, DateTimeOffset? current) =>
        !to.IsTerminal ? null : from?.IsTerminal == true ? current : now;
}
