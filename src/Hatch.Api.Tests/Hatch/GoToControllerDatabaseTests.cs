using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the go-to lookup finds, in what order, and for whom - against the Postgres
/// that ships, since the point of the route is the SQL it becomes.
///
/// <para>Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c>
/// sets it. Three projects: <c>HA</c>, <c>HA3</c> (a key that holds a digit, so
/// <c>ha34</c> is two readings) and <c>ZZ</c>.</para>
/// </summary>
public class GoToControllerDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    // ---- Numbers ----

    [SkippableFact]
    public async Task ANumber_IsAPrefixInEveryProject_MostRecentlyActiveFirst_AndNeverAMiddle()
    {
        await using var h = await NewAsync();

        // Each issue is filed a minute after the last, so the later it was filed, the more recently active it is.
        await h.FileAsync(h.Ha, 4, 14, 40, 49, 400, 499, 5);
        await h.FileAsync(h.Zz, 4, 41);

        var result = await h.GoToAsync("4");

        Assert.Equal(
            ["ZZ-41", "ZZ-4", "HA-499", "HA-400", "HA-49", "HA-40", "HA-4"],
            result.Rows.Select(r => r.Key));
        Assert.False(result.More);
    }

    [SkippableFact]
    public async Task ANumber_AcrossManyDigitLengths_RunsMostRecentlyActiveFirst_NotByNumber()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4_500, 45, 4_500_000, 450, 45_000, 450_000, 99, 145, 1_450);

        var result = await h.GoToAsync("45");

        Assert.Equal(
            [450_000, 45_000, 450, 4_500_000, 45, 4_500],
            result.Rows.Select(r => r.Number));
    }

    [SkippableFact]
    public async Task EveryRow_CarriesItsActivityTime()
    {
        await using var h = await NewAsync();
        var at = Now.AddDays(3);
        await h.FileAtAsync(h.Ha, 7, at);

        var row = Assert.Single((await h.GoToAsync("7")).Rows);

        Assert.Equal(at, row.ActivityAt);
    }

    [SkippableFact]
    public async Task ANumberWithALeadingZero_OrElevenDigits_FindsNothing()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 45, 450);

        Assert.Empty((await h.GoToAsync("045")).Rows);
        Assert.Empty((await h.GoToAsync("12345678901")).Rows);
    }

    [SkippableFact]
    public async Task ANumberPastTheTopOfAnInt_FindsNothing_AndDoesNotThrow()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 1, int.MaxValue);

        Assert.Empty((await h.GoToAsync("3000000000")).Rows);
        Assert.Equal(["HA-2147483647"], (await h.GoToAsync("21474")).Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task AClosedIssue_IsFound_WithItsColumn()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, closed: true, 70);
        await h.FileAsync(h.Ha, 7);

        var result = await h.GoToAsync("7");

        var open = result.Rows[0];
        Assert.Equal(("HA-7", "HA", 7, "story", "issue 7"), (open.Key, open.ProjectKey, open.Number, open.Type, open.Title));
        Assert.Equal(("todo", "#3366cc", h.TodoId), (open.StatusName, open.StatusColor, open.StatusId));

        var closed = result.Rows[1];
        Assert.Equal("HA-70", closed.Key);
        Assert.Equal(("done", "#22aa44", h.DoneId), (closed.StatusName, closed.StatusColor, closed.StatusId));
        Assert.All(result.Rows, r => Assert.False(r.OutOfScope));
    }

    [SkippableFact]
    public async Task ANumberRead_IsOneBranchPerDigitLength_JoinedWithUnionAll()
    {
        await using var h = await NewAsync();
        await using var db = h.Connect();

        // 123 is 3 digits to 10: eight reads, seven joins.
        var sql = GoToController.NumberQueryString(db.Issues, "123", 51, [1]);

        Assert.Equal(7, sql.Split("UNION ALL").Length - 1);
    }

    [SkippableFact]
    public async Task ANarrowRange_IsReadByNumberAndSortedWhole_WhereABroadOneIsLeftToWalkTheActivityIndex()
    {
        await using var h = await NewAsync();
        await using var db = h.Connect();

        // EF numbers the table's alias branch by branch (i, i0, i1), so a read by number is found by its shape.
        const string byNumber = @"ORDER BY i\d*\.""Number""";

        // 4000 is one number across a few projects: it can hold few rows, so the read is bounded by number inside.
        var narrow = GoToController.NumberQueryString(db.Issues, "4000", 51, [int.MaxValue, int.MaxValue, int.MaxValue]);
        Assert.Matches(byNumber, narrow);

        // 4 across projects that have handed out every number can hold more than the bound in its last, widest range:
        // no inner read by number.
        var broad = GoToController.NumberQueryString(db.Issues, "4", 51, [int.MaxValue]);
        Assert.DoesNotMatch(byNumber, broad.Split("UNION ALL")[^1]);

        // The same prefix on projects that have handed out few numbers holds few rows: every range is read by number.
        var small = GoToController.NumberQueryString(db.Issues, "4", 51, [500, 500]);
        Assert.All(small.Split("UNION ALL"), branch => Assert.Matches(byNumber, branch));
    }

    // ---- Keys ----

    [SkippableFact]
    public async Task AKeyPrefix_AgreesWhateverThePunctuationAndCase_AndNeverMatchesAMiddle()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 14, 40, 5);

        foreach (var typed in new[] { "ha-4", "ha4", "HA-4", "Ha4", "  ha-4 " })
            Assert.Equal(["HA-4", "HA-40"], (await h.GoToAsync(typed)).Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task AProjectPrefix_ListsEveryIssueOfEveryProjectItStartsTheKeyOf_MostRecentlyActiveFirst()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 2, 1);
        await h.FileAsync(h.Ha3, 1, 2);
        await h.FileAsync(h.Zz, 1);

        var result = await h.GoToAsync("ha");

        Assert.Equal(["HA3-2", "HA3-1", "HA-1", "HA-2"], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task AKeyWithADigitInIt_ReadsBothWays_WholeKeysFirst_ThenMostRecentlyActive()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 34, 340, 3, 35);
        await h.FileAsync(h.Ha3, 4, 40, 5);

        // HA + 34, and HA3 + 4: both name an issue whole, so both come first, the more recently active before the
        // other. HA-340 is a prefix of 34 and HA3-40 of 4, and follow in the same order.
        var result = await h.GoToAsync("ha34");

        Assert.Equal(["HA3-4", "HA-34", "HA3-40", "HA-340"], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task TheWholeKeyTyped_ComesFirst_EvenWhenItIsTheLeastRecentlyActive()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40, 41, 4_000);

        var result = await h.GoToAsync("ha4");

        Assert.Equal(["HA-4", "HA-4000", "HA-41", "HA-40"], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task TheWholeKeyTyped_InScope_ComesAfterTheOneOutsideIt_AndNeverTwice()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha3, 4);
        await h.FileAsync(h.Ha, 34, 340);
        await h.FileAsync(h.Zz, 1);

        // HA3-4 is outside the one project asked for, HA-34 is inside it; HA-340 is neither whole.
        var result = await h.GoToAsync("ha34", narrowedTo: h.Ha);

        Assert.Equal(["HA3-4", "HA-34", "HA-340"], result.Rows.Select(r => r.Key));
        Assert.Equal([true, false, false], result.Rows.Select(r => r.OutOfScope));
    }

    [SkippableFact]
    public async Task AKeyPrefixThatIsAlsoAProjectKey_DoesNotListAnIssueTwice()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha3, 4);

        // "ha3" starts the key HA3, and also splits as HA + 3.
        var result = await h.GoToAsync("ha3");

        Assert.Equal(["HA3-4"], result.Rows.Select(r => r.Key));
    }

    // ---- Title words ----

    [SkippableFact]
    public async Task ATitleWord_FindsAnOpenIssue_AndAClosedOne()
    {
        await using var h = await NewAsync();
        var open = await h.FileTitledAsync(h.Ha, "Dashboard filters");
        var closed = await h.FileTitledAsync(h.Ha, "Dashboard export", closed: true);

        var result = await h.GoToAsync("dashboard");

        Assert.Equal(["HA-" + closed, "HA-" + open], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task ATitleWord_MatchesFromTheStartOfAWord_NeverAMiddle()
    {
        await using var h = await NewAsync();
        await h.FileTitledAsync(h.Ha, "Dashboard filters");

        Assert.Single((await h.GoToAsync("dash")).Rows);
        Assert.Empty((await h.GoToAsync("ash")).Rows);
    }

    [SkippableFact]
    public async Task AWordOnlyInTheDescription_OrOnlyInAPreviousTitle_FindsNothing()
    {
        await using var h = await NewAsync();
        await h.FileTitledAsync(h.Ha, "Dashboard filters", description: "mentions gasket somewhere");
        await h.FileTitledAsync(h.Ha, "Dashboard export", previousTitles: "gasket cleanup");

        Assert.Empty((await h.GoToAsync("gasket")).Rows);
    }

    [SkippableFact]
    public async Task TwoTitleWords_MustBothBePresent_InEitherOrder_AndAStopWordDoesNoHarm()
    {
        await using var h = await NewAsync();
        var fix = await h.FileTitledAsync(h.Ha, "Fix the gasket leak");
        await h.FileTitledAsync(h.Ha, "Fix the drill");
        await h.FileTitledAsync(h.Ha, "Replace the gasket");

        var result = await h.GoToAsync("fix the gasket");

        Assert.Equal(["HA-" + fix], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task TitleRows_RunMostRecentlyActiveFirst_RegardlessOfNumberOrder()
    {
        await using var h = await NewAsync();
        var first = await h.FileTitledAsync(h.Ha, "Dashboard one");
        var third = await h.FileTitledAsync(h.Ha, "Dashboard three");
        var second = await h.FileTitledAsync(h.Ha, "Dashboard two");

        // Filed in the order first, third, second, a minute apart.
        var result = await h.GoToAsync("dashboard");

        Assert.Equal(
            ["HA-" + second, "HA-" + third, "HA-" + first],
            result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task TitleRowsWithTheSameActivityTime_BreakTheTieByIdDescending()
    {
        await using var h = await NewAsync();
        var first = await h.FileTitledAsync(h.Ha, "Dashboard one", at: Now);
        var second = await h.FileTitledAsync(h.Ha, "Dashboard two", at: Now);

        var result = await h.GoToAsync("dashboard");

        Assert.Equal(["HA-" + second, "HA-" + first], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task ACommentOnAnOldIssue_LiftsItAboveTheNewerOnes_ByNumberAndByTitle()
    {
        await using var h = await NewAsync();
        var oldest = await h.FileTitledAsync(h.Ha, "Dashboard one");
        await h.FileTitledAsync(h.Ha, "Dashboard two");
        await h.FileTitledAsync(h.Ha, "Dashboard three");

        // An event added to an issue this context never loaded: one statement lifts it.
        await h.AddEventAsync(h.Ha, oldest, Now.AddDays(1));

        var byTitle = await h.GoToAsync("dashboard");
        Assert.Equal("HA-" + oldest, byTitle.Rows[0].Key);
        Assert.Equal(Now.AddDays(1), byTitle.Rows[0].ActivityAt);

        var byNumber = await h.GoToAsync(oldest.ToString());
        Assert.Equal("HA-" + oldest, byNumber.Rows[0].Key);
    }

    // ---- The activity time ----

    [SkippableFact]
    public async Task ANewIssue_HasItsCreationTime_AndASaveThatTouchesNeitherTimeNorEvent_LeavesItAlone()
    {
        await using var h = await NewAsync();
        var created = Now.AddHours(5);
        await h.FileAtAsync(h.Ha, 7, created);
        Assert.Equal(created, await h.ActivityAsync(h.Ha, 7));

        // What a claim's heartbeat is: a write that changes no time and adds no event.
        await h.ChangeAsync(h.Ha, 7, issue => issue.Rank += 1);

        Assert.Equal(created, await h.ActivityAsync(h.Ha, 7));
    }

    [SkippableFact]
    public async Task ASaveThatChangesUpdatedAt_MovesTheActivityTimeToIt_AndNeverBackward()
    {
        await using var h = await NewAsync();
        var created = Now.AddHours(5);
        await h.FileAtAsync(h.Ha, 7, created);

        await h.ChangeAsync(h.Ha, 7, issue => issue.UpdatedAt = created.AddHours(2));
        Assert.Equal(created.AddHours(2), await h.ActivityAsync(h.Ha, 7));

        await h.ChangeAsync(h.Ha, 7, issue => issue.UpdatedAt = created.AddHours(1));
        Assert.Equal(created.AddHours(2), await h.ActivityAsync(h.Ha, 7));
    }

    [SkippableFact]
    public async Task AnEventAddedThroughALoadedIssue_AndOneAddedToAnIssueNeverLoaded_BothMoveItForward_NeverBackward()
    {
        await using var h = await NewAsync();
        var created = Now.AddHours(5);
        await h.FileAtAsync(h.Ha, 7, created);
        await h.FileAtAsync(h.Ha, 8, created);

        await h.ChangeAsync(h.Ha, 7, issue => issue.Events.Add(Event(created.AddHours(3))));
        await h.AddEventAsync(h.Ha, 8, created.AddHours(3));
        Assert.Equal(created.AddHours(3), await h.ActivityAsync(h.Ha, 7));
        Assert.Equal(created.AddHours(3), await h.ActivityAsync(h.Ha, 8));

        // An event older than what the issue holds, written late.
        await h.ChangeAsync(h.Ha, 7, issue => issue.Events.Add(Event(created.AddHours(1))));
        await h.AddEventAsync(h.Ha, 8, created.AddHours(1));
        Assert.Equal(created.AddHours(3), await h.ActivityAsync(h.Ha, 7));
        Assert.Equal(created.AddHours(3), await h.ActivityAsync(h.Ha, 8));
    }

    [SkippableFact]
    public async Task ManyIssuesTouchedInOneSave_AreLiftedTogether()
    {
        await using var h = await NewAsync();
        await h.FileAtAsync(h.Ha, 7, Now);
        await h.FileAtAsync(h.Ha, 8, Now);
        await h.FileAtAsync(h.Ha, 9, Now);

        await h.AddEventsAsync(h.Ha, [(7, Now.AddHours(1)), (8, Now.AddHours(2)), (7, Now.AddHours(3))]);

        Assert.Equal(Now.AddHours(3), await h.ActivityAsync(h.Ha, 7));
        Assert.Equal(Now.AddHours(2), await h.ActivityAsync(h.Ha, 8));
        Assert.Equal(Now, await h.ActivityAsync(h.Ha, 9));
    }

    [SkippableFact]
    public async Task AGrandchildsEvent_LiftsStoryAndEpic_LoadedOrNeverLoaded_AndGoToListsTheEpicByIt()
    {
        await using var h = await NewAsync();
        await h.FileAtAsync(h.Ha, 1, Now);
        await h.FileAtAsync(h.Ha, 2, Now, parent: 1);
        await h.FileAtAsync(h.Ha, 3, Now, parent: 2);
        await h.FileAtAsync(h.Ha, 4, Now.AddHours(1));

        await h.ChangeAsync(h.Ha, 3, issue => issue.Events.Add(Event(Now.AddHours(2))));
        Assert.Equal(Now.AddHours(2), await h.ActivityAsync(h.Ha, 2));
        Assert.Equal(Now.AddHours(2), await h.ActivityAsync(h.Ha, 1));

        await h.AddEventAsync(h.Ha, 3, Now.AddHours(3));
        Assert.Equal(Now.AddHours(3), await h.ActivityAsync(h.Ha, 2));
        Assert.Equal(Now.AddHours(3), await h.ActivityAsync(h.Ha, 1));

        // The epic, with the story and task under it, is ahead of an issue changed since it was filed.
        var rows = (await h.GoToAsync("ha")).Rows;
        Assert.Equal("HA-4", rows[^1].Key);
        Assert.Equal(Now.AddHours(3), rows.Single(r => r.Key == "HA-1").ActivityAt);
    }

    [SkippableFact]
    public async Task AChildFiledUnderAParent_LiftsIt_AndWhatIsAboveIt()
    {
        await using var h = await NewAsync();
        await h.FileAtAsync(h.Ha, 1, Now);
        await h.FileAtAsync(h.Ha, 2, Now, parent: 1);

        await h.FileAtAsync(h.Ha, 3, Now.AddHours(1), parent: 2);

        Assert.Equal(Now.AddHours(1), await h.ActivityAsync(h.Ha, 2));
        Assert.Equal(Now.AddHours(1), await h.ActivityAsync(h.Ha, 1));
    }

    [SkippableFact]
    public async Task AParentAndItsChildFiledInOneSave_TheParentTakesTheChildsTime()
    {
        await using var h = await NewAsync();

        await h.FileTreeAsync(h.Ha, (1, Now), (2, Now.AddHours(1)), (3, Now.AddHours(2)));

        Assert.Equal(Now.AddHours(2), await h.ActivityAsync(h.Ha, 1));
        Assert.Equal(Now.AddHours(2), await h.ActivityAsync(h.Ha, 2));
    }

    [SkippableFact]
    public async Task AReparent_LiftsTheNewParentAndItsParent_AndTheOldOneKeepsItsTime()
    {
        await using var h = await NewAsync();
        await h.FileAtAsync(h.Ha, 1, Now);
        await h.FileAtAsync(h.Ha, 2, Now, parent: 1);
        await h.FileAtAsync(h.Ha, 3, Now);
        await h.FileAtAsync(h.Ha, 4, Now.AddHours(5), parent: 3);
        Assert.Equal(Now.AddHours(5), await h.ActivityAsync(h.Ha, 3));

        await h.ReparentAsync(h.Ha, 4, under: 2);

        Assert.Equal(Now.AddHours(5), await h.ActivityAsync(h.Ha, 2));
        Assert.Equal(Now.AddHours(5), await h.ActivityAsync(h.Ha, 1));
        Assert.Equal(Now.AddHours(5), await h.ActivityAsync(h.Ha, 3));
    }

    [SkippableFact]
    public async Task AnEpicsOwnChange_LeavesItsChildren()
    {
        await using var h = await NewAsync();
        await h.FileAtAsync(h.Ha, 1, Now);
        await h.FileAtAsync(h.Ha, 2, Now, parent: 1);

        await h.ChangeAsync(h.Ha, 1, issue => issue.UpdatedAt = Now.AddHours(1));
        await h.AddEventAsync(h.Ha, 1, Now.AddHours(2));

        Assert.Equal(Now.AddHours(2), await h.ActivityAsync(h.Ha, 1));
        Assert.Equal(Now, await h.ActivityAsync(h.Ha, 2));
    }

    [SkippableFact]
    public async Task ASaveThreeDeep_SendsOneClimb_AndAParentlessOneSendsNone()
    {
        await using var h = await NewAsync();
        await h.FileAtAsync(h.Ha, 1, Now);
        await h.FileAtAsync(h.Ha, 2, Now, parent: 1);
        await h.FileAtAsync(h.Ha, 3, Now, parent: 2);
        await h.FileAtAsync(h.Ha, 4, Now);

        Assert.Equal(1, await ClimbsAsync(3));
        Assert.Equal(0, await ClimbsAsync(4));

        async Task<int> ClimbsAsync(int number)
        {
            var measured = await ReadCounter.MeasureAsync(h.ConnectionString, async db =>
            {
                var issue = await db.Issues.SingleAsync(i => i.ProjectId == h.Ha && i.Number == number);
                issue.UpdatedAt = Now.AddHours(1);
                issue.Events.Add(Event(Now.AddHours(1)));
                await db.SaveChangesAsync();
            });

            return measured.Statements.Count(s => s.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal));
        }
    }

    private static EfHatchIssueEvent Event(DateTimeOffset at) => new() { Actor = "operator", Kind = EfHatchIssueEvent.Retitled, At = at };

    [SkippableFact]
    public async Task TitleWords_More_IsTruePastTheLimit_AndFalseAtExactlyIt()
    {
        await using var h = await NewAsync();
        await h.FileTitledAsync(h.Ha, "Dashboard one");
        await h.FileTitledAsync(h.Ha, "Dashboard two");
        await h.FileTitledAsync(h.Ha, "Dashboard three");

        var cut = await h.GoToAsync("dashboard", limit: 2);
        Assert.Equal(2, cut.Rows.Count);
        Assert.True(cut.More);

        var whole = await h.GoToAsync("dashboard", limit: 3);
        Assert.Equal(3, whole.Rows.Count);
        Assert.False(whole.More);
    }

    [SkippableFact]
    public async Task AWordThatIsAlsoAKeyPrefix_ListsKeyRowsFirst_ThenTitleRows_NeverTwice()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4);
        var harbor = await h.FileTitledAsync(h.Ha, "Harbor patrol");
        var haystack = await h.FileTitledAsync(h.Zz, "Haystack search");

        // "ha" is a key prefix of project HA, so HA-4 and the harbor issue (whose
        // title also starts with "ha") are both key rows, the harbor issue first
        // for it was filed later; the haystack issue, in another project, is found
        // only as a title row and comes after them.
        var result = await h.GoToAsync("ha");

        Assert.Equal(["HA-" + harbor, "HA-4", "ZZ-" + haystack], result.Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task DigitsAlone_FindNoTitleRows()
    {
        await using var h = await NewAsync();
        await h.FileTitledAsync(h.Ha, "Version 4 notes");

        Assert.Empty((await h.GoToAsync("4")).Rows);
    }

    [SkippableFact]
    public async Task ATitleWord_OutsideTheScopeOrTheNarrowing_IsNotFound()
    {
        await using var h = await NewAsync();
        await h.FileTitledAsync(h.Zz, "Dashboard filters");

        Assert.Empty((await h.GoToAsync("dashboard", h.Ha)).Rows);
        Assert.Empty((await h.GoToAsync("dashboard", scopedTo: h.Ha)).Rows);
    }

    // ---- A whole key, outside the scope ----

    [SkippableFact]
    public async Task AWholeKey_OutsideTheProjectsGiven_ComesFirst_MarkedOutOfScope()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40);
        await h.FileAsync(h.Zz, 4, 40);

        var result = await h.GoToAsync("zz-4", h.Ha);

        // ZZ-40 is a prefix match of a project that is not given, so it is not offered.
        Assert.Equal(["ZZ-4"], result.Rows.Select(r => r.Key));
        Assert.True(Assert.Single(result.Rows).OutOfScope);
    }

    [SkippableFact]
    public async Task AWholeKey_OutsideTheProjectsGiven_NeverListsItsPrefixMatches()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40);
        await h.FileAsync(h.Ha3, 4, 40);

        // ha-4 typed with HA3 given: HA-4 is the key, and is outside; HA-40 only starts it.
        var result = await h.GoToAsync("ha-4", h.Ha3);

        Assert.Equal(["HA-4"], result.Rows.Select(r => r.Key));
        Assert.True(Assert.Single(result.Rows).OutOfScope);
    }

    [SkippableFact]
    public async Task AWholeKey_InsideTheScope_IsNotFlagged()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4);

        var result = await h.GoToAsync("ha-4", h.Ha);

        Assert.False(Assert.Single(result.Rows).OutOfScope);
    }

    [SkippableFact]
    public async Task APrefixOutsideTheProjectsGiven_IsNotFound_NorANumber()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Zz, 4, 40);

        Assert.Empty((await h.GoToAsync("zz", h.Ha)).Rows);
        Assert.Empty((await h.GoToAsync("4", h.Ha)).Rows);
    }

    [SkippableFact]
    public async Task WithNoProjectsGiven_NoWholeKeyIsOutOfScope()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Zz, 4);

        var result = await h.GoToAsync("zz-4");

        Assert.False(Assert.Single(result.Rows).OutOfScope);
    }

    [SkippableFact]
    public async Task TwoReadingsOfAWholeKey_BothOutsideTheScope_ComeFirstInOrder()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 34);
        await h.FileAsync(h.Ha3, 4);

        var result = await h.GoToAsync("ha34", h.Zz);

        Assert.Equal(["HA3-4", "HA-34"], result.Rows.Select(r => r.Key));
        Assert.All(result.Rows, r => Assert.True(r.OutOfScope));
    }

    // ---- Nothing, and the limit ----

    [SkippableFact]
    public async Task BlankOrUnmatchedWords_AnswerNoRows()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4);

        foreach (var typed in new[] { "gasket", "ha 4", "", "   ", null })
        {
            var result = await h.GoToAsync(typed);
            Assert.Empty(result.Rows);
            Assert.False(result.More);
        }
    }

    [SkippableFact]
    public async Task MoreThanTheLimit_IsCutToIt_AndSaysMore()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 1, 2, 3, 4, 5);

        var result = await h.GoToAsync("ha", limit: 2);

        Assert.Equal(["HA-5", "HA-4"], result.Rows.Select(r => r.Key));
        Assert.True(result.More);
    }

    [SkippableFact]
    public async Task ExactlyTheLimit_SaysNoMore()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 1, 2);

        var result = await h.GoToAsync("ha", limit: 2);

        Assert.Equal(2, result.Rows.Count);
        Assert.False(result.More);
    }

    [SkippableFact]
    public async Task TheLimit_CutsANumberRead_AndASplitRead()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 1, 10, 11, 12, 100);
        await h.FileAsync(h.Ha3, 1);

        var byNumber = await h.GoToAsync("1", limit: 3);
        Assert.Equal(["HA3-1", "HA-100", "HA-12"], byNumber.Rows.Select(r => r.Key));
        Assert.True(byNumber.More);

        var bySplit = await h.GoToAsync("ha1", limit: 2);
        // The whole key typed first, then the most recently active.
        Assert.Equal(["HA-1", "HA-100"], bySplit.Rows.Select(r => r.Key));
        Assert.True(bySplit.More);
    }

    [SkippableFact]
    public async Task AnOutOfScopeRow_CountsAgainstTheLimit()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 34, 340);
        await h.FileAsync(h.Ha3, 4);

        // ha34 with HA given: HA3-4 is outside; HA-34 and HA-340 are inside. Three rows.
        var cut = await h.GoToAsync("ha34", h.Ha, limit: 2);
        Assert.Equal(["HA3-4", "HA-34"], cut.Rows.Select(r => r.Key));
        Assert.True(cut.More);

        var whole = await h.GoToAsync("ha34", h.Ha, limit: 3);
        Assert.Equal(["HA3-4", "HA-34", "HA-340"], whole.Rows.Select(r => r.Key));
        Assert.False(whole.More);
    }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(51)]
    [InlineData(-1)]
    public async Task ALimitOutsideOneToFifty_IsRefused(int limit)
    {
        await using var h = await NewAsync();

        var answer = await new GoToController(h.Connect()).GetGoTo("1", null, limit, default);

        var refused = Assert.IsType<BadRequestObjectResult>(answer.Result);
        Assert.Equal($"a limit is between 1 and 50 - not {limit}", refused.Value);
    }

    // ---- Scope ----

    [SkippableFact]
    public async Task APersonScopedToOneProject_NeverGetsARowFromAnother_ByNumberPrefixOrWholeKey()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40);
        await h.FileAsync(h.Zz, 4, 40);

        foreach (var typed in new[] { "4", "ha", "ha-4", "ha4", "zz", "zz-4", "zz4" })
        {
            foreach (var narrowed in new int?[] { null, h.Ha, h.Zz })
            {
                var seen = await h.GoToAsync(typed, narrowed, scopedTo: h.Ha);
                Assert.DoesNotContain(seen.Rows, r => r.ProjectKey == "ZZ");
            }
        }

        Assert.Equal(["HA-40", "HA-4"], (await h.GoToAsync("4", scopedTo: h.Ha)).Rows.Select(r => r.Key));
        Assert.Equal(["HA-40", "HA-4"], (await h.GoToAsync("ha", scopedTo: h.Ha)).Rows.Select(r => r.Key));
    }

    [SkippableFact]
    public async Task AWholeKeyThePersonCannotSee_IsNoRow_NotAnOutOfScopeOne()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4);
        await h.FileAsync(h.Zz, 4);

        // Narrowed to HA, and scoped to HA as well: ZZ-4 is not theirs to be told of.
        var result = await h.GoToAsync("zz-4", h.Ha, scopedTo: h.Ha);

        Assert.Empty(result.Rows);
    }

    [SkippableFact]
    public async Task ASplitReading_InAProjectThePersonCannotSee_IsNotListed()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 34);
        await h.FileAsync(h.Ha3, 4);

        var result = await h.GoToAsync("ha34", scopedTo: h.Ha);

        Assert.Equal(["HA-34"], result.Rows.Select(r => r.Key));
    }

    // ---- The recent window ----

    /// <summary>
    /// The window these cases search. A page of two is read three at a time, so it is the window's when the three
    /// newest issues it reaches all match, and the exact read's when they do not.
    /// </summary>
    private const int Window = 3;

    /// <summary>
    /// Matches older than a filler that is all the window holds, and, when <paramref name="matchesInWindow"/>, three
    /// newer ones of HA that fill it. Every number has been handed out, so no range is small enough to skip the window.
    /// </summary>
    private static async Task<Harness> WindowBoardAsync(bool matchesInWindow)
    {
        var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40);
        await h.FileAsync(h.Zz, 41);
        await h.FileTitledAsync(h.Ha, "Sprocket alpha");
        await h.FileTitledAsync(h.Zz, "Sprocket beta");
        await h.FileAsync(h.Ha, 7, 8, 9);
        await h.FileAsync(h.Zz, 7, 8, 9);

        if (matchesInWindow)
            foreach (var number in new[] { 42, 43, 44 })
                await h.FileTitledAsync(h.Ha, $"Sprocket {number}", number: number);

        await h.MintedAsync(int.MaxValue);
        return h;
    }

    [SkippableTheory]
    [InlineData("4", false, false, "ZZ-41,HA-40")]
    [InlineData("4", true, false, "HA-40,HA-4")]
    [InlineData("ha4", false, false, "HA-4,HA-40")]
    [InlineData("ha4", true, false, "HA-4,HA-40")]
    [InlineData("sprocket", false, false, "ZZ-9001,HA-9000")]
    [InlineData("sprocket", true, false, "HA-9000")]
    [InlineData("4", false, true, "HA-44,HA-43")]
    [InlineData("4", true, true, "HA-44,HA-43")]
    [InlineData("ha4", false, true, "HA-4,HA-44")]
    [InlineData("ha4", true, true, "HA-4,HA-44")]
    [InlineData("sprocket", false, true, "HA-44,HA-43")]
    [InlineData("sprocket", true, true, "HA-44,HA-43")]
    public async Task MatchesInsideTheWindow_AndOlderThanIt_AreTheSameRowsInTheSameOrder(
        string typed, bool narrowed, bool inside, string expected)
    {
        await using var h = await WindowBoardAsync(inside);

        var (result, sent) = await h.WindowedAsync(typed, narrowed ? h.Ha : null, limit: 2);

        Assert.Equal(expected.Split(','), result.Rows.Select(r => r.Key));

        // The exact read is the union of a number's ranges, or the fenced title match: sent only when the window
        // holds too few.
        var exact = typed == "sprocket" ? "OFFSET" : "UNION ALL";
        Assert.Equal(!inside, sent.Any(sql => sql.Contains(exact)));
    }

    [SkippableFact]
    public async Task AScopedCaller_GetsNothingHidden_ThroughTheWindow()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40);
        await h.FileAsync(h.Ha3, 41);
        await h.FileTitledAsync(h.Ha, "Sprocket 42", number: 42);
        await h.FileTitledAsync(h.Zz, "Sprocket 43", number: 43);
        await h.FileTitledAsync(h.Ha, "Sprocket 44", number: 44);
        await h.MintedAsync(int.MaxValue);

        // One project in reach is a window of its own; two are a window of the board, which holds a hidden issue.
        foreach (var scope in new[] { new[] { h.Ha }, [h.Ha, h.Ha3] })
        {
            foreach (var typed in new[] { "4", "43", "zz", "zz4", "zz-43", "sprocket" })
            {
                foreach (var limit in new[] { 1, 2, 50 })
                {
                    var (seen, _) = await h.WindowedAsync(typed, narrowedTo: null, limit, scope);
                    Assert.DoesNotContain(seen.Rows, r => r.ProjectKey == "ZZ");
                }
            }

            var (first, _) = await h.WindowedAsync("4", narrowedTo: null, limit: 1, scope);
            Assert.Equal(["HA-44"], first.Rows.Select(r => r.Key));
            Assert.True(first.More);
        }
    }

    [SkippableFact]
    public async Task NarrowedToOneProject_AKeyOfAnother_ListsOnlyTheWholeKeyOutsideIt()
    {
        await using var h = await NewAsync();
        await h.FileAsync(h.Ha, 4, 40, 41);
        await h.FileAsync(h.Zz, 4);
        await h.MintedAsync(int.MaxValue);

        var (result, _) = await h.WindowedAsync("ha-4", h.Zz, limit: 2);

        Assert.Equal(["HA-4"], result.Rows.Select(r => r.Key));
        Assert.True(Assert.Single(result.Rows).OutOfScope);
    }

    // ---- Harness ----

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the go-to read is a union of ranged reads and what Postgres " +
            "makes of it is the point. Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;

        await using var db = new HatchContext(options);

        var ha = new EfHatchProject { Key = "HA", Name = "Hatch", CreatedAt = Now };
        var ha3 = new EfHatchProject { Key = "HA3", Name = "Hatch three", CreatedAt = Now };
        var zz = new EfHatchProject { Key = "ZZ", Name = "Zed", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20, Color = "#3366cc" };
        var done = new EfHatchStatus { Name = "done", SortOrder = 90, IsTerminal = true, Color = "#22aa44" };
        db.AddRange(ha, ha3, zz, todo, done);
        await db.SaveChangesAsync();

        return new Harness(connectionString, options, ha.Id, ha3.Id, zz.Id, todo.Id, done.Id);
    }

    private sealed class Harness(
        string connectionString, DbContextOptions<HatchContext> options, int ha, int ha3, int zz, int todoId, int doneId)
        : IAsyncDisposable
    {
        private readonly List<HatchContext> open = [];
        private int nextTitledNumber = 9000;
        private int tick;

        /// <summary>Each issue filed without a time of its own is filed a minute after the last.</summary>
        private DateTimeOffset Next() => Now.AddMinutes(++tick);

        public string ConnectionString { get; } = connectionString;
        public int Ha { get; } = ha;
        public int Ha3 { get; } = ha3;
        public int Zz { get; } = zz;
        public int TodoId { get; } = todoId;
        public int DoneId { get; } = doneId;

        public HatchContext Connect()
        {
            var db = new HatchContext(options);
            open.Add(db);
            return db;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }

        /// <summary>Open issues placed directly, titled "issue N".</summary>
        public Task FileAsync(int projectId, params int[] numbers) => FileAsync(projectId, closed: false, numbers);

        public async Task FileAsync(int projectId, bool closed, params int[] numbers)
        {
            var db = Connect();
            foreach (var number in numbers)
            {
                var at = Next();
                db.Issues.Add(new EfHatchIssue
                {
                    ProjectId = projectId,
                    Number = number,
                    Type = "story",
                    Title = $"issue {number}",
                    Description = "",
                    StatusId = closed ? DoneId : TodoId,
                    Rank = 1024 * number,
                    CreatedBy = "operator",
                    CreatedAt = at,
                    UpdatedAt = at,
                    ClosedAt = closed ? at : null,
                });
            }

            await db.SaveChangesAsync();
        }

        /// <summary>An open issue created at a time of the caller's choosing, under <paramref name="parent"/> if one is named.</summary>
        public async Task FileAtAsync(int projectId, int number, DateTimeOffset at, int? parent = null)
        {
            var db = Connect();
            var issue = At(projectId, number, at);
            if (parent is { } above) issue.ParentId = await IdAsync(db, projectId, above);
            db.Issues.Add(issue);

            await db.SaveChangesAsync();
        }

        /// <summary>Issues filed in one save, each under the one before it, none with an id until the save.</summary>
        public async Task FileTreeAsync(int projectId, params (int Number, DateTimeOffset At)[] chain)
        {
            var db = Connect();
            EfHatchIssue? above = null;
            foreach (var (number, at) in chain)
            {
                var issue = At(projectId, number, at);
                issue.Parent = above;
                db.Issues.Add(issue);
                above = issue;
            }

            await db.SaveChangesAsync();
        }

        /// <summary>Moves an issue under another, changing no time of its own.</summary>
        public async Task ReparentAsync(int projectId, int number, int under)
        {
            var db = Connect();
            var parentId = await IdAsync(db, projectId, under);
            var issue = await db.Issues.SingleAsync(i => i.ProjectId == projectId && i.Number == number);
            issue.ParentId = parentId;
            await db.SaveChangesAsync();
        }

        private static Task<long> IdAsync(HatchContext db, int projectId, int number) =>
            db.Issues.Where(i => i.ProjectId == projectId && i.Number == number).Select(i => i.Id).SingleAsync();

        private EfHatchIssue At(int projectId, int number, DateTimeOffset at) => new()
        {
            ProjectId = projectId,
            Number = number,
            Type = "story",
            Title = $"issue {number}",
            Description = "",
            StatusId = TodoId,
            Rank = 1024 * number,
            CreatedBy = "operator",
            CreatedAt = at,
            UpdatedAt = at,
        };

        public async Task<DateTimeOffset> ActivityAsync(int projectId, int number)
        {
            await using var db = new HatchContext(options);
            return await db.Issues.AsNoTracking()
                .Where(i => i.ProjectId == projectId && i.Number == number)
                .Select(i => i.ActivityAt)
                .SingleAsync();
        }

        /// <summary>Loads an issue, changes it, and saves: the tracked path.</summary>
        public async Task ChangeAsync(int projectId, int number, Action<EfHatchIssue> change)
        {
            var db = Connect();
            var issue = await db.Issues.SingleAsync(i => i.ProjectId == projectId && i.Number == number);
            change(issue);
            await db.SaveChangesAsync();
        }

        /// <summary>An event added to an issue the context never loaded: the untracked path.</summary>
        public Task AddEventAsync(int projectId, int number, DateTimeOffset at) =>
            AddEventsAsync(projectId, [(number, at)]);

        public async Task AddEventsAsync(int projectId, IReadOnlyList<(int Number, DateTimeOffset At)> events)
        {
            var db = Connect();
            var numbers = events.Select(e => e.Number).Distinct().ToList();
            var ids = await db.Issues.AsNoTracking()
                .Where(i => i.ProjectId == projectId && numbers.Contains(i.Number))
                .ToDictionaryAsync(i => i.Number, i => i.Id);

            foreach (var (number, at) in events)
                db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = ids[number], Actor = "operator", Kind = EfHatchIssueEvent.Retitled, At = at });

            await db.SaveChangesAsync();
        }

        /// <summary>Says every project has handed out numbers below <paramref name="next"/>.</summary>
        public async Task MintedAsync(int next)
        {
            var db = Connect();
            foreach (var project in await db.Projects.ToListAsync()) project.NextIssueNumber = next;
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// The lookup with a window of <see cref="Window"/> issues, and the statements it sent - none are noted for a
        /// caller scoped to <paramref name="scopedTo"/>, whose context is not the probe's.
        /// </summary>
        public async Task<(GoToDto Result, List<string> Sent)> WindowedAsync(
            string q, int? narrowedTo, int limit, int[]? scopedTo = null)
        {
            GoToDto? result = null;
            var sent = await PlanProbe.CaptureAllAsync(ConnectionString, async probed =>
            {
                var db = probed;
                if (scopedTo is not null)
                {
                    db = ScopeSeed.Request(options, ScopeSeed.Only(scopedTo));
                    open.Add(db);
                }

                List<int>? projectIds = narrowedTo is { } n ? [n] : null;
                var answer = await new GoToController(db) { RecentRows = Window }.GetGoTo(q, projectIds, limit, default);
                result = answer.Value ?? throw new InvalidOperationException("expected rows, got a refusal");
            });

            return (result!, [.. sent.Select(s => s.Sql)]);
        }

        /// <summary>
        /// An issue with a title, and optionally a description or previous titles,
        /// for the title-word tests. Its number is its own counter, away from the
        /// small numbers <see cref="FileAsync"/> tests use, so the two never collide
        /// within one project.
        /// </summary>
        public async Task<int> FileTitledAsync(
            int projectId, string title, string description = "", string previousTitles = "", bool closed = false,
            DateTimeOffset? at = null, int? number = null)
        {
            var db = Connect();
            var filed = number ?? nextTitledNumber++;
            var filedAt = at ?? Next();
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = projectId,
                Number = filed,
                Type = "story",
                Title = title,
                Description = description,
                PreviousTitles = previousTitles,
                StatusId = closed ? DoneId : TodoId,
                Rank = 1024L * filed,
                CreatedBy = "operator",
                CreatedAt = filedAt,
                UpdatedAt = filedAt,
                ClosedAt = closed ? filedAt : null,
            });

            await db.SaveChangesAsync();
            return filed;
        }

        /// <summary>
        /// The lookup as a caller. <paramref name="narrowedTo"/> is the console's
        /// <c>projectId</c>; <paramref name="scopedTo"/> is the caller's own project
        /// scope, which the context's query filters apply.
        /// </summary>
        public async Task<GoToDto> GoToAsync(
            string? q, int? narrowedTo = null, int limit = 50, int? scopedTo = null)
        {
            HatchContext db;
            if (scopedTo is { } scoped)
            {
                db = ScopeSeed.Request(options, ScopeSeed.Only(scoped));
                open.Add(db);
            }
            else db = Connect();

            List<int>? projectIds = narrowedTo is { } n ? [n] : null;
            var answer = await new GoToController(db).GetGoTo(q, projectIds, limit, default);
            return answer.Value ?? throw new InvalidOperationException("expected rows, got a refusal");
        }
    }
}
