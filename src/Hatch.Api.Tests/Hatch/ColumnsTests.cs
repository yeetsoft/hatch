using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="Columns.AwaitingReview"/> and <see cref="Columns.Target"/> measured
/// off hand-built boards - no <see cref="HatchContext"/> needed, the way
/// <see cref="IssueMomentTests"/> tests a static helper with no rows of its own.
///
/// <para>Every status below gets its own explicit, unique <see cref="EfHatchStatus.Id"/>:
/// built with no <c>SaveChangesAsync</c>, EF never assigns one, and a list where
/// every status shares the default <c>Id = 0</c> would make <see cref="Columns.Board"/>'s
/// and <see cref="Columns.Target"/>'s <c>Id</c> comparisons pass or fail for the
/// wrong reason.</para>
/// </summary>
public class ColumnsTests
{
    static EfHatchStatus S(int id, string name, int sortOrder, bool terminal = false, bool isProtected = false, bool mergesPullRequest = false, bool deferred = false) =>
        new() { Id = id, Name = name, SortOrder = sortOrder, IsTerminal = terminal, IsProtected = isProtected, MergesPullRequest = mergesPullRequest, IsDeferred = deferred };

    [Fact]
    public void PlainBoard_AwaitingReviewIsReview_ImplementationIsDoing()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var done = S(4, "Done", 40, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Equal(review.Id, Columns.AwaitingReview(board)?.Id);
        Assert.Equal(doing.Id, Columns.Implementation(board)?.Id);
    }

    [Fact]
    public void OneProtectedColumnBeforeDone_AwaitingReviewStepsBackOverIt()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var approved = S(4, "Approved", 40, isProtected: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, approved, done };

        Assert.Equal(review.Id, Columns.AwaitingReview(board)?.Id);
        Assert.Equal(doing.Id, Columns.Implementation(board)?.Id);
    }

    [Fact]
    public void TwoProtectedColumnsBeforeDone_AwaitingReviewStepsBackOverBoth()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var approved = S(4, "Approved", 40, isProtected: true);
        var qa = S(5, "QA", 50, isProtected: true);
        var done = S(6, "Done", 60, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, approved, qa, done };

        Assert.Equal(review.Id, Columns.AwaitingReview(board)?.Id);
        Assert.Equal(doing.Id, Columns.Implementation(board)?.Id);
    }

    [Fact]
    public void ProtectedColumnMidBoard_MovesNothing()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20, isProtected: true);
        var review = S(3, "Review", 30);
        var done = S(4, "Done", 40, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Equal(review.Id, Columns.AwaitingReview(board)?.Id);
        Assert.Equal(doing.Id, Columns.Implementation(board)?.Id);
    }

    [Fact]
    public void Target_FromReviewBeforeTerminal_DispatchesToItself()
    {
        var review = S(1, "Review", 10);
        var done = S(2, "Done", 20, terminal: true);
        var board = new List<EfHatchStatus> { review, done };

        Assert.Equal(review.Id, Columns.Target(board, review)?.Id);
    }

    [Fact]
    public void Target_FromReviewBeforeProtected_DispatchesToItself()
    {
        var review = S(1, "Review", 10);
        var approved = S(2, "Approved", 20, isProtected: true);
        var done = S(3, "Done", 30, terminal: true);
        var board = new List<EfHatchStatus> { review, approved, done };

        Assert.Equal(review.Id, Columns.Target(board, review)?.Id);
    }

    [Fact]
    public void Target_FromAProtectedColumn_AdvancesOrdinarilyToReview()
    {
        var doing = S(1, "Doing", 10, isProtected: true);
        var review = S(2, "Review", 20);
        var done = S(3, "Done", 30, terminal: true);
        var board = new List<EfHatchStatus> { doing, review, done };

        Assert.Equal(review.Id, Columns.Target(board, doing)?.Id);
    }

    [Fact]
    public void PlainBoard_SendBackIsTodo()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var done = S(4, "Done", 40, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Equal(todo.Id, Columns.SendBack(board)?.Id);
    }

    [Fact]
    public void NoImplementationColumn_SendBackIsNull()
    {
        var review = S(1, "Review", 10);
        var done = S(2, "Done", 20, terminal: true);
        var board = new List<EfHatchStatus> { review, done };

        Assert.Null(Columns.Implementation(board));
        Assert.Null(Columns.SendBack(board));
    }

    [Fact]
    public void NoTickedColumn_MergesIsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var done = S(4, "Done", 40, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Null(Columns.Merges(board));
    }

    [Fact]
    public void OneTickedProtectedColumn_MergesNamesIt()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var merges = S(4, "Merges", 40, isProtected: true, mergesPullRequest: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, merges, done };

        Assert.Equal(merges.Id, Columns.Merges(board)?.Id);
    }

    [Fact]
    public void Approves_FlagOnFromReviewWithMergeColumnNext_NamesIt()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var merges = S(4, "Merges", 40, isProtected: true, mergesPullRequest: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, merges, done };

        Assert.Equal(merges.Id, Columns.Approves(board, review, true)?.Id);
    }

    [Fact]
    public void Approves_FlagOff_IsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var merges = S(4, "Merges", 40, isProtected: true, mergesPullRequest: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, merges, done };

        Assert.Null(Columns.Approves(board, review, false));
    }

    [Fact]
    public void Approves_NoMergeColumnAfterReview_IsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var done = S(4, "Done", 40, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Null(Columns.Approves(board, review, true));
    }

    [Fact]
    public void Approves_FromNotReviewColumn_IsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var merges = S(4, "Merges", 40, isProtected: true, mergesPullRequest: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, merges, done };

        Assert.Null(Columns.Approves(board, doing, true));
    }

    [Fact]
    public void Approves_NextColumnMergesButNotProtected_IsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        // Terminal, so review stays the awaiting-review column and only the
        // protected test can refuse: an unprotected non-terminal column would
        // itself be what AwaitingReview measures.
        var done = S(4, "Done", 40, terminal: true, mergesPullRequest: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Null(Columns.Approves(board, review, true));
    }

    [Fact]
    public void Approves_NextColumnProtectedButNotMerges_IsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var gate = S(4, "Gate", 40, isProtected: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, gate, done };

        Assert.Null(Columns.Approves(board, review, true));
    }

    [Fact]
    public void RenamedBoard_SendBackIsMeasuredByPosition_NotByName()
    {
        var alpha = S(1, "Alpha", 10);
        var beta = S(2, "Beta", 20);
        var gamma = S(3, "Gamma", 30);
        var delta = S(4, "Delta", 40, terminal: true);
        var board = new List<EfHatchStatus> { alpha, beta, gamma, delta };

        // Shaped exactly like PlainBoard_SendBackIsTodo, with none of its
        // names - Implementation lands on "Beta", not on anything called
        // "Doing", and SendBack names "Alpha" the same way.
        Assert.Equal(beta.Id, Columns.Implementation(board)?.Id);
        Assert.Equal(alpha.Id, Columns.SendBack(board)?.Id);
    }

    [Fact]
    public void PlainBoard_ClosesIsDone()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var done = S(4, "Done", 40, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, done };

        Assert.Equal(done.Id, Columns.Closes(board, review)?.Id);
    }

    [Fact]
    public void OneProtectedColumnBeforeDone_ClosesStepsPastIt()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var approved = S(4, "Approved", 40, isProtected: true);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, review, approved, done };

        Assert.Equal(done.Id, Columns.Closes(board, review)?.Id);
    }

    [Fact]
    public void NoTerminalColumnAnywhere_ClosesIsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var review = S(3, "Review", 30);
        var board = new List<EfHatchStatus> { todo, doing, review };

        Assert.Null(Columns.Closes(board, review));
    }

    [Fact]
    public void FromTheRightmostColumn_ClosesIsNull()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var done = S(3, "Done", 30, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, done };

        Assert.Null(Columns.Closes(board, done));
    }

    [Fact]
    public void FiveColumnBoardWithADeferredColumnMidBoard_AtOrPastImplementationIsMeasuredOffTheBoard()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var parked = S(3, "Parked", 30, deferred: true);
        var review = S(4, "Review", 40);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, parked, review, done };

        Assert.False(Columns.AtOrPastImplementation(board, todo.Id));
        Assert.True(Columns.AtOrPastImplementation(board, doing.Id));
        Assert.False(Columns.AtOrPastImplementation(board, parked.Id));
        Assert.True(Columns.AtOrPastImplementation(board, review.Id));
        Assert.True(Columns.AtOrPastImplementation(board, done.Id));

        Assert.Equal(new HashSet<int> { doing.Id, review.Id, done.Id }, Columns.AtOrPastImplementationIds(board));
    }

    static readonly DateTimeOffset Earlier = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Now = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ClosedAt_IntoANonTerminalColumn_IsNullWhateverTheOtherArgumentsAre()
    {
        var doing = S(1, "Doing", 10);
        var review = S(2, "Review", 20);
        var done = S(3, "Done", 30, terminal: true);

        Assert.Null(Columns.ClosedAt(null, doing, Now, null));
        Assert.Null(Columns.ClosedAt(doing, review, Now, Earlier));
        Assert.Null(Columns.ClosedAt(done, doing, Now, Earlier));
    }

    [Fact]
    public void ClosedAt_IntoATerminalColumnFromAnythingElse_IsNow()
    {
        var review = S(1, "Review", 10);
        var done = S(2, "Done", 20, terminal: true);

        Assert.Equal(Now, Columns.ClosedAt(null, done, Now, null));
        Assert.Equal(Now, Columns.ClosedAt(review, done, Now, null));
        Assert.Equal(Now, Columns.ClosedAt(review, done, Now, Earlier));
    }

    [Fact]
    public void ClosedAt_BetweenTwoTerminalColumns_KeepsTheEarlierInstant()
    {
        var done = S(1, "Done", 10, terminal: true);
        var shipped = S(2, "Shipped", 20, terminal: true);

        Assert.Equal(Earlier, Columns.ClosedAt(done, shipped, Now, Earlier));
        Assert.Null(Columns.ClosedAt(done, shipped, Now, null));
    }

    [Fact]
    public void NoImplementationColumn_AtOrPastImplementationIdsIsEmpty()
    {
        var review = S(1, "Review", 10);
        var done = S(2, "Done", 20, terminal: true);
        var board = new List<EfHatchStatus> { review, done };

        Assert.Empty(Columns.AtOrPastImplementationIds(board));
        Assert.False(Columns.AtOrPastImplementation(board, review.Id));
        Assert.False(Columns.AtOrPastImplementation(board, done.Id));
    }

    [Fact]
    public void LeftOfImplementation_IsTrueOnlyOnTheBoardAndLeftOfTheColumnWhereCodeIsWritten()
    {
        var todo = S(1, "To Do", 10);
        var doing = S(2, "Doing", 20);
        var parked = S(3, "Parked", 30, deferred: true);
        var review = S(4, "Review", 40);
        var done = S(5, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { todo, doing, parked, review, done };

        Assert.True(Columns.LeftOfImplementation(board, todo.Id));
        Assert.False(Columns.LeftOfImplementation(board, doing.Id));
        Assert.False(Columns.LeftOfImplementation(board, review.Id));
        Assert.False(Columns.LeftOfImplementation(board, done.Id));
        Assert.False(Columns.LeftOfImplementation(board, parked.Id));
        Assert.False(Columns.LeftOfImplementation(board, 99));
    }

    [Fact]
    public void NoImplementationColumn_NothingIsLeftOfIt()
    {
        var review = S(1, "Review", 10);
        var done = S(2, "Done", 20, terminal: true);
        var board = new List<EfHatchStatus> { review, done };

        Assert.False(Columns.LeftOfImplementation(board, review.Id));
        Assert.False(Columns.LeftOfImplementation(board, done.Id));
    }

    const string Never = " - this row can never run";

    [Fact]
    public void UnreachableReason_PlainBoard_NamesTheRealTarget()
    {
        var board = new List<EfHatchStatus> { S(1, "To Do", 10), S(2, "Doing", 20), S(3, "Review", 30), S(4, "Done", 40, terminal: true) };

        Assert.Null(Columns.UnreachableReason(board, 1, 2, false));
        Assert.Null(Columns.UnreachableReason(board, 2, 3, false));
        Assert.Null(Columns.UnreachableReason(board, 3, 3, false));
        Assert.Equal(
            "a dispatch from \"To Do\" goes to \"Doing\", not \"Review\"" + Never,
            Columns.UnreachableReason(board, 1, 3, false));
        Assert.Equal(
            "a dispatch from \"Review\" is the review playbook, back to \"Review\" itself" + Never,
            Columns.UnreachableReason(board, 3, 4, false));
        // A check widens a review row only where a protected merge column follows.
        Assert.Equal(
            "a dispatch from \"Review\" is the review playbook, back to \"Review\" itself" + Never,
            Columns.UnreachableReason(board, 3, 4, true));
        Assert.Equal(
            "nothing is dispatched from \"Done\" - it is a terminal column, so this row can never run",
            Columns.UnreachableReason(board, 4, 1, false));
        Assert.Null(Columns.UnreachableReason(board, 99, 1, false));
        Assert.Equal(
            "a dispatch from \"To Do\" goes to \"Doing\", not \"column 99\"" + Never,
            Columns.UnreachableReason(board, 1, 99, false));
    }


    static List<EfHatchStatus> BreakdownBoard() =>
        [S(1, "Breakdown", 10), S(2, "Backlog", 20), S(3, "Doing", 30), S(4, "Review", 40), S(5, "Approved", 50, isProtected: true), S(6, "Done", 60, terminal: true)];

    [Fact]
    public void UnreachableReason_BrainstormAndReflectionRowsRunFromBreakdownToReview()
    {
        var board = BreakdownBoard();

        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "brainstorm"));
        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "reflection"));
        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "brainstorm,reflection"));
        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "screening"));
        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "story,screening"));
        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "shaping"));
        Assert.Null(Columns.UnreachableReason(board, 1, 4, false, "story,shaping"));
        Assert.Null(Columns.UnreachableReason(board, 1, 2, false, "story"));
    }

    [Fact]
    public void UnreachableReason_OtherRowsOnTheBreakdownToReviewEdgeKeepTheSentence()
    {
        var board = BreakdownBoard();
        const string sentence = "a dispatch from \"Breakdown\" goes to \"Backlog\", not \"Review\"" + Never;

        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false, "story"));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false, "epic,story"));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, true, "brainstorm"));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false, "brainstorm", shapesAmbition: true));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false, "brainstorm", designs: true));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, true, "screening"));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false, "screening", designs: true));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, true, "shaping"));
        Assert.Equal(sentence, Columns.UnreachableReason(board, 1, 4, false, "shaping", designs: true));
    }

    [Fact]
    public void UnreachableReason_ABrainstormRowAimedAtAnyOtherEdgeIsStillFlagged()
    {
        var board = BreakdownBoard();

        // Out of the review column and out of the implementation column, nothing is aimed at Done.
        Assert.NotNull(Columns.UnreachableReason(board, 4, 6, false, "brainstorm"));
        Assert.NotNull(Columns.UnreachableReason(board, 3, 6, false, "brainstorm"));
        Assert.NotNull(Columns.UnreachableReason(board, 1, 3, false, "brainstorm"));
        Assert.NotNull(Columns.UnreachableReason(board, 1, 6, false, "brainstorm"));
        Assert.NotNull(Columns.UnreachableReason(board, 2, 6, false, "brainstorm"));
        Assert.NotNull(Columns.UnreachableReason(board, 4, 6, false, "screening"));
        Assert.NotNull(Columns.UnreachableReason(board, 1, 3, false, "screening"));
        Assert.NotNull(Columns.UnreachableReason(board, 4, 6, false, "shaping"));
        Assert.NotNull(Columns.UnreachableReason(board, 1, 3, false, "shaping"));
    }

    [Fact]
    public void ReviewReach_NamesReviewOnlyLeftOfImplementationWhereTargetIsNotAlreadyReview()
    {
        var board = BreakdownBoard();

        Assert.Equal(4, Columns.ReviewReach(board, board[0])!.Id);
        Assert.Equal(4, Columns.ReviewReach(board, board[1])!.Id);
        Assert.Null(Columns.ReviewReach(board, board[2]));   // implementation: its own next column is review
        Assert.Null(Columns.ReviewReach(board, board[3]));   // review itself
        Assert.Null(Columns.ReviewReach(board, board[5]));   // terminal

        // Where the column before review is the implementation column, its target is review already.
        var plain = new List<EfHatchStatus> { S(1, "To Do", 10), S(2, "Doing", 20), S(3, "Review", 30), S(4, "Done", 40, terminal: true) };
        Assert.Equal(3, Columns.ReviewReach(plain, plain[0])!.Id);
        Assert.Null(Columns.ReviewReach(plain, plain[1]));
        Assert.Null(Columns.ReviewReach(plain, S(99, "Elsewhere", 5)));

        var parked = S(7, "Parked", 15, deferred: true);
        Assert.Null(Columns.ReviewReach([.. board, parked], parked));
    }

    [Fact]
    public void ReachesReview_NamesBrainstormAndReflection_AndEmptyTypesDoNotCount()
    {
        Assert.True(Columns.ReachesReview("brainstorm", "brainstorm"));
        Assert.True(Columns.ReachesReview("story,reflection", "reflection"));
        Assert.False(Columns.ReachesReview("", "brainstorm"));
        Assert.False(Columns.ReachesReview("brainstorm", "reflection"));
        Assert.False(Columns.ReachesReview("story", "story"));
    }

    [Fact]
    public void ReachesReview_NamesAScreening_ButOnlyWhereTheTypesListIt()
    {
        Assert.True(Columns.ReachesReview("screening", "screening"));
        Assert.True(Columns.ReachesReview("story,screening", "screening"));
        Assert.False(Columns.ReachesReview("", "screening"));
        Assert.False(Columns.ReachesReview("brainstorm,reflection", "screening"));
        Assert.False(Columns.ReachesReview("screening", "brainstorm"));
    }

    [Fact]
    public void ReachesReview_NamesAShaping_ButOnlyWhereTheTypesListIt()
    {
        Assert.True(Columns.ReachesReview("shaping", "shaping"));
        Assert.True(Columns.ReachesReview("story,shaping", "shaping"));
        Assert.False(Columns.ReachesReview("", "shaping"));
        Assert.False(Columns.ReachesReview("brainstorm,screening", "shaping"));
        Assert.False(Columns.ReachesReview("shaping", "screening"));
    }
    [Fact]
    public void UnreachableReason_ProtectedColumnBeforeDone_ReviewReachesMergesOnlyAsACheck()
    {
        var board = new List<EfHatchStatus>
        {
            S(1, "To Do", 10), S(2, "Doing", 20), S(3, "Review", 30),
            S(4, "Merges", 40, isProtected: true, mergesPullRequest: true), S(5, "Done", 50, terminal: true),
        };

        Assert.Null(Columns.UnreachableReason(board, 3, 3, false));
        Assert.Equal(
            "a dispatch from \"Review\" is the review playbook, back to \"Review\" itself" + Never,
            Columns.UnreachableReason(board, 3, 4, false));
        Assert.Null(Columns.UnreachableReason(board, 3, 4, true));
        var notMerges = "a dispatch from \"Doing\" goes to \"Review\", not \"Merges\"" + Never;
        Assert.Equal(notMerges, Columns.UnreachableReason(board, 2, 4, false));
        Assert.Equal(notMerges, Columns.UnreachableReason(board, 2, 4, true));
        Assert.Equal(
            "nothing is dispatched from \"Done\" - it is a terminal column, so this row can never run",
            Columns.UnreachableReason(board, 5, 3, false));
    }

    [Fact]
    public void UnreachableReason_ReviewIsRightmostWithNoTerminalColumn_SaysRightmost()
    {
        var board = new List<EfHatchStatus> { S(1, "To Do", 10), S(2, "Doing", 20), S(3, "Review", 30) };

        Assert.Null(Columns.UnreachableReason(board, 2, 3, false));
        Assert.Equal(
            "nothing is dispatched from \"Review\" - it is the rightmost column on the board, so this row can never run",
            Columns.UnreachableReason(board, 3, 1, false));
        Assert.Equal(
            "nothing is dispatched from \"Review\" - it is the rightmost column on the board, so this row can never run",
            Columns.UnreachableReason(board, 3, 3, true));
    }

    [Fact]
    public void UnreachableReason_DeferredColumnMidBoard_IsSkippedAndHasNoDispatch()
    {
        var board = new List<EfHatchStatus>
        {
            S(1, "To Do", 10), S(2, "Doing", 20), S(3, "Parked", 30, deferred: true), S(4, "Review", 40), S(5, "Done", 50, terminal: true),
        };

        Assert.Null(Columns.UnreachableReason(board, 2, 4, false));
        Assert.Equal(
            "a dispatch from \"To Do\" goes to \"Doing\", not \"Review\"" + Never,
            Columns.UnreachableReason(board, 1, 4, false));
        Assert.Equal(
            "a dispatch from \"Doing\" goes to \"Review\", not \"Parked\"" + Never,
            Columns.UnreachableReason(board, 2, 3, false));
        Assert.Equal(
            "nothing is dispatched from \"Parked\" - it is a deferred column, so this row can never run",
            Columns.UnreachableReason(board, 3, 4, false));
    }

    static List<EfHatchStatus> AmbitionBoard() =>
        [S(1, "To Do", 10), S(2, "Doing", 20), S(3, "Review", 30), S(4, "Done", 40, terminal: true)];

    [Theory]
    [InlineData("")]
    [InlineData("ambition")]
    [InlineData("epic,ambition")]
    public void UnreachableReason_ImplementationToItself_CoveringAmbitions_IsReachable(string types)
    {
        var board = AmbitionBoard();

        Assert.Null(Columns.UnreachableReason(board, 2, 2, false, types));
        Assert.Null(Columns.UnreachableReason(board, 2, 2, false, types, answersQuestions: true));
        Assert.Null(Columns.UnreachableReason(board, 2, 2, false, types, worksOutChanges: true));
    }

    [Fact]
    public void UnreachableReason_ImplementationToItself_LeavingAmbitionsOut_IsMarked()
    {
        var board = AmbitionBoard();

        Assert.Equal(
            "a dispatch from \"Doing\" goes to \"Review\", not \"Doing\"" + Never,
            Columns.UnreachableReason(board, 2, 2, false, "epic,story"));
        Assert.Equal(
            "a row that answers questions runs only on an ambition, from \"Doing\" back to itself" + Never,
            Columns.UnreachableReason(board, 2, 2, false, "epic,story", answersQuestions: true));
        Assert.Equal(
            "a row that works out changes runs only on an ambition, from \"Doing\" back to itself" + Never,
            Columns.UnreachableReason(board, 2, 2, false, "epic,story", worksOutChanges: true));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    public void UnreachableReason_AQuestionOrChangeRowOnAnyOtherEdge_IsMarked(int from, int to)
    {
        var board = AmbitionBoard();

        Assert.Equal(
            "a row that answers questions runs only on an ambition, from \"Doing\" back to itself" + Never,
            Columns.UnreachableReason(board, from, to, false, "ambition", answersQuestions: true));
        Assert.Equal(
            "a row that works out changes runs only on an ambition, from \"Doing\" back to itself" + Never,
            Columns.UnreachableReason(board, from, to, false, "ambition", worksOutChanges: true));
    }

    [Fact]
    public void UnreachableReason_ACheckOrShapingRowOnImplementationToItself_KeepsItsVerdict()
    {
        var board = AmbitionBoard();
        var goesOn = "a dispatch from \"Doing\" goes to \"Review\", not \"Doing\"" + Never;

        Assert.Equal(goesOn, Columns.UnreachableReason(board, 2, 2, true, "ambition"));
        Assert.Equal(goesOn, Columns.UnreachableReason(board, 2, 2, false, "ambition", shapesAmbition: true));
    }

    [Fact]
    public void UnreachableReason_ADesigningRowOnImplementationToItself_IsMarkedLikeAShapingRow()
    {
        var board = AmbitionBoard();
        var goesOn = "a dispatch from \"Doing\" goes to \"Review\", not \"Doing\"" + Never;

        Assert.Equal(goesOn, Columns.UnreachableReason(board, 2, 2, false, "", designs: true));
        Assert.Null(Columns.UnreachableReason(board, 2, 2, false, ""));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(2, 1)]
    [InlineData(1, 3)]
    [InlineData(3, 1)]
    [InlineData(99, 1)]
    [InlineData(1, 99)]
    public void UnreachableReason_ARowThatSplits_IsNeverMarked_OnAnyEdge(int from, int to)
    {
        var board = AmbitionBoard();

        Assert.Null(Columns.UnreachableReason(board, from, to, false, "", splits: true));
        Assert.Null(Columns.UnreachableReason(board, from, to, false, "story", splits: true));
    }

    [Fact]
    public void UnreachableReason_ADesigningRowOnTheEdgeADispatchTakes_IsNotMarked()
    {
        var board = AmbitionBoard();

        Assert.Null(Columns.UnreachableReason(board, 1, 2, false, "", designs: true));
    }

    [Fact]
    public void UnreachableReason_AQuestionRowOnABoardWithNoImplementationColumn_SaysSo()
    {
        var board = new List<EfHatchStatus> { S(1, "Review", 10), S(2, "Done", 20, terminal: true) };

        Assert.Equal(
            "a row that answers questions runs only on an ambition, from the implementation column, which this board does not have" + Never,
            Columns.UnreachableReason(board, 1, 1, false, "ambition", answersQuestions: true));
    }

    // Five columns, so there is a column to the left of SendBack ("To Do") to
    // move out of: Backlog, To Do, Doing, Review, Done. Implementation is
    // "Doing" (Advance(Doing) lands on Review, the awaiting-review column),
    // and SendBack is "To Do" (Target(To Do) lands on "Doing").
    static List<EfHatchStatus> FiveColumnBoard(out EfHatchStatus backlog, out EfHatchStatus todo, out EfHatchStatus doing, out EfHatchStatus review, out EfHatchStatus done)
    {
        backlog = S(1, "Backlog", 10);
        todo = S(2, "To Do", 20);
        doing = S(3, "Doing", 30);
        review = S(4, "Review", 40);
        done = S(5, "Done", 50, terminal: true);
        return new List<EfHatchStatus> { backlog, todo, doing, review, done };
    }

    [Fact]
    public void CrossesStart_LeftOfSendBackIntoItOrPastIt_IsTrue()
    {
        var board = FiveColumnBoard(out var backlog, out var todo, out var doing, out _, out _);

        Assert.True(Columns.CrossesStart(board, backlog.Id, todo.Id));
        Assert.True(Columns.CrossesStart(board, backlog.Id, doing.Id));
    }

    [Fact]
    public void CrossesStart_RightOfSendBack_IsFalseWhicheverDirection()
    {
        var board = FiveColumnBoard(out _, out _, out var doing, out var review, out _);

        Assert.False(Columns.CrossesStart(board, doing.Id, review.Id));
        Assert.False(Columns.CrossesStart(board, review.Id, doing.Id));
    }

    [Fact]
    public void CrossesStart_WithinSendBackItself_IsFalse()
    {
        var board = FiveColumnBoard(out _, out var todo, out _, out _, out _);

        Assert.False(Columns.CrossesStart(board, todo.Id, todo.Id));
    }

    [Fact]
    public void CrossesStart_FromADeferredColumn_CountsAsLeftOfSendBack()
    {
        var backlog = S(1, "Backlog", 10);
        var todo = S(2, "To Do", 20);
        var parked = S(3, "Parked", 25, deferred: true);
        var doing = S(4, "Doing", 30);
        var review = S(5, "Review", 40);
        var done = S(6, "Done", 50, terminal: true);
        var board = new List<EfHatchStatus> { backlog, todo, parked, doing, review, done };

        Assert.True(Columns.CrossesStart(board, parked.Id, doing.Id));
    }

    [Fact]
    public void CrossesStart_NoSendBackColumn_IsFalse()
    {
        var review = S(1, "Review", 10);
        var done = S(2, "Done", 20, terminal: true);
        var board = new List<EfHatchStatus> { review, done };

        Assert.False(Columns.CrossesStart(board, review.Id, done.Id));
    }
}
