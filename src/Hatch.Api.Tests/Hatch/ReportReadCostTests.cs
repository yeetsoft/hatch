using System.Text;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What every report read costs the database, at two sizes of history, in one
/// table. Anyone who changes a read edits a line of it, and so sees in the
/// same diff what the change did to the number of statements and rows.
///
/// <para>Counts, not times: a count is the same on every run, and a time is not.
/// Three are taken for each read. <b>Statements</b> are the commands sent.
/// <b>Rows</b> are what the database returned, with the rows of statements that
/// load <c>Issues</c> stated apart, since one row per issue per read is allowed.
/// <b>Read</b> is what Postgres itself read to answer, per table, which is the
/// only number that sees a scan whose result a <c>WHERE</c> threw away.</para>
///
/// <para><b>The two sizes.</b> Both hold 200 issues and the same thirty days of
/// work: about 500 moves, 150 claim events, 60 questions with answers, 300
/// sessions and the leaderboard-sized rest (see <see cref="ReadCostSeed"/>).
/// The large one holds, from before that window, six times the sessions and
/// comments and, for each issue, five more trips to review and back (so about
/// five times the moves) - the history a long-running board accumulates.</para>
///
/// <para><b>How the test reads.</b> A read in <see cref="Same"/> does not grow
/// with history: it sends the same statements and returns the same rows at both
/// sizes, and Postgres reads no more of any table at the large size than at the
/// small one. It may read less, because on a table of a few hundred rows the
/// planner reads the whole table where it would use an index on a large one, so
/// both costs are written down. A read in <see cref="Grows"/> costs more at the
/// large size, and the test says both costs. The test fails when a read in
/// <see cref="Grows"/> stops growing, so the list has to be edited, and when a
/// read outside it starts. A read that gets cheaper is a line moved from the
/// one list to the other.</para>
///
/// <para>The health reads build their API-key checks on an in-memory
/// <c>AppDbContext</c>, which this counter does not see; they are not part of
/// the hatch database.</para>
///
/// <para>The seed waits until the visibility map is complete before a read is measured
/// (<see cref="ReadCostSeed"/>). An index-only scan fetches a heap row for each page not yet marked
/// all-visible, and Postgres counts that fetch; <c>VACUUM</c> leaves pages unmarked while any other
/// transaction is open in the database, so without the wait a run that overlapped one read a few
/// hundred more <c>Issues</c> rows than the table says (HA-2976).</para>
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is dropped and
/// recreated, so it must never name a database anybody uses.</para>
/// </summary>
public class ReportReadCostTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The limit the leaderboard read below is asked for.</summary>
    private const int LeaderboardLimit = 20;

    /// <summary>The podium the leaderboard asks for beside its table.</summary>
    private const int LeaderboardTop = 5;

    private static readonly DateTimeOffset WindowStart = Now.AddDays(-ReadCostSeed.WindowDays);

    private static readonly string From = Now.AddDays(-ReadCostSeed.WindowDays).ToString("O");
    private static readonly string To = Now.ToString("O");

    /// <summary>What a read cost: statements, issue loads, rows, rows outside the issue loads, and rows Postgres read per table.</summary>
    public sealed record Row(int Statements, int IssueLoads, long Rows, long RowsOutsideIssueLoads, string Read);

    // ---- The table ----
    // Each cost is: statements, issue loads, rows returned, rows returned
    // outside the issue loads, rows Postgres read per table. Paste-ready: a
    // failure prints the measured table in these shapes.
    //
    // Reading it: every read here loads Issues, which is allowed once per
    // issue, so "outside the issue loads" is the number to watch. The reads
    // that return the same rows at both sizes and still read more are the ones
    // whose WHERE throws rows away after reading them.

    /// <summary>Reads that do not grow with history: the small cost, then the large.</summary>
    private static readonly Dictionary<string, (Row Small, Row Large)> Same = new()
    {
        // The rows in the range, off the end-time index (HA-2782), and the two bounds. The small
        // board reads its whole table, for the reason in the summary above.
        ["GET /api/reports/consumption"] = (
            new(5, 2, 316, 100, "Issues=435;Projects=7;WorkLogEntries=556"),
            new(5, 2, 316, 100, "Issues=435;Projects=7;WorkLogEntries=356")),
        ["GET /api/reports/consumption.csv"] = (
            new(3, 2, 266, 50, "Issues=408;Projects=4;WorkLogEntries=506"),
            new(3, 2, 266, 50, "Issues=408;Projects=4;WorkLogEntries=306")),
        // Summed by the database: a row per bucket that holds a session, and the
        // two bounds. Reads the window and one row off each end of the end-time index.
        ["GET /api/work-log/history"] = (
            new(3, 0, 32, 32, "Issues=206;Projects=5;WorkLogEntries=508"),
            new(3, 0, 32, 32, "Issues=206;Projects=5;WorkLogEntries=308")),
        // The totals, the page, the paths read and the two bounds: at most
        // twenty rows of page, one of totals, one per distinct path, two bounds.
        ["GET /api/work-log/sessions"] = (
            new(5, 0, 24, 24, "Issues=614;Projects=9;WorkLogEntries=1520"),
            new(5, 0, 24, 24, "Issues=614;Projects=9;WorkLogEntries=920")),
        // The same, and the heaviest five: one more read, five more rows, and
        // still the totals, the paths and the bounds once - what the
        // leaderboard asks instead of the line above twice.
        ["GET /api/work-log/sessions?top"] = (
            new(6, 0, 29, 29, "Issues=818;Projects=11;WorkLogEntries=2026"),
            new(6, 0, 29, 29, "Issues=818;Projects=11;WorkLogEntries=1226")),
        ["GET /api/work-log/by-playbook"] = (
            new(2, 0, 312, 312, "Issues=204;Projects=2;Statuses=6;WorkLogEntries=506"),
            new(2, 0, 312, 312, "Issues=204;Projects=2;Statuses=6;WorkLogEntries=306")),
        // The health poll's own trail reads (HA-2783): the window off the event indexes, and for each
        // issue and kind one probe of (IssueId, Kind, At) for the newest earlier event. The same rows
        // at both sizes, and the large board reads no more of any table than the small one. The claims
        // read sends its probes for every kind as one statement (HA-3813), not one a kind.
        ["BoardHealthTrail.MovesAsync"] = (
            new(3, 1, 908, 704, "IssueEvents=704;Issues=408;Projects=4"),
            new(3, 1, 908, 704, "IssueEvents=704;Issues=408;Projects=4")),
        ["BoardHealthTrail.ReadAsync (claims)"] = (
            new(2, 1, 558, 150, "IssueEvents=150;Issues=612;Projects=2"),
            new(2, 1, 558, 150, "IssueEvents=150;Issues=612;Projects=2")),
        // The trail's reads of levels and pull request records, each of the thirty days' changes and one probe
        // per issue: the same rows at both sizes. Postgres reads Issues the same number of times at both now
        // that the pre-approval column is nullable and the seed leaves it unset, where it scanned it a time
        // more at the large size before. A planner choice on few rows; see the note above the other list.
        ["BoardHealthTrail.LevelsAsync"] = (
            new(3, 1, 454, 250, "IssueEvents=250;Issues=408;Projects=4"),
            new(3, 1, 454, 250, "IssueEvents=250;Issues=408;Projects=4")),
        ["BoardHealthTrail.RecordsAsync"] = (
            new(3, 1, 454, 250, "IssueEvents=250;Issues=408;Projects=4"),
            new(3, 1, 454, 250, "IssueEvents=250;Issues=408;Projects=4")),
        // One statement whatever the number of runners (HA-3813): the window and a lateral probe of the newest
        // row before it for each name. It was one for the window and one more for each runner.
        ["BoardHealthTrail.RunnerStatesAsync"] = (
            new(1, 0, 21, 21, "RunnerStates=96"),
            new(1, 0, 21, 21, "RunnerStates=21")),
        // The status changes the range needs and no more (HA-2784): the window, the newest move before
        // it per issue, and for an issue that has not moved by its end the first one after. Two loads
        // of Issues: the report's rows, and BoardHealthTrail's probe, one row per issue each.
        ["GET /api/reports/cumulative-flow"] = (
            new(5, 2, 1118, 710, "IssueEvents=704;Issues=612;Projects=6;Statuses=6"),
            new(5, 2, 1118, 710, "IssueEvents=704;Issues=612;Projects=6;Statuses=6")),
        // Read for its window alone (HA-2785): the moves the window needs, the questions asked in it or
        // answered in it, and the drops and the sessions as counts, a row for each of the two. Rows
        // returned are the same at both sizes, and so is what Postgres reads of every table but the
        // ones it scans in full. It sat in the other list for one figure: at the large size Postgres
        // scanned Issues for the question reads where the small one did not. With the ambition the
        // seed now holds (HA-2850) the large size reads less of it. That is the planner's choice on
        // a few hundred rows, not the read's, so the test below keeps holding apart what the report
        // is meant to keep equal. Three loads of Issues: the report's rows, the trail's probe, and the
        // chains a pause reaches a stay through (HA-3746), which also reads who may set a level. One statement
        // more than it was, 15 to 16 (HA-3747): the level changes of the projects the stays sit in, so a paused
        // project's time stays out of a dwell. Two more rows of Projects, the project read's own, and no more
        // of anything else: the seed holds no project level change.
        ["GET /api/reports/flow"] = (
            new(16, 3, 1450, 838, "Comments=568;IssueEvents=704;Issues=1429;Projects=18;Statuses=6;WorkLogEntries=506"),
            new(16, 3, 1450, 838, "Comments=245;IssueEvents=704;Issues=1429;Projects=18;Statuses=6;WorkLogEntries=306")),
        // The decisions-owed read (HA-3492) is the board health trail's own five reads and the flow
        // report's question read, each bounded in the query to the window and the newest event before
        // it, so it does not grow with history: the rows are the same at both sizes. Comments reads
        // less at the large size for the planner's reason given on the flow report above, not the read's.
        // The figures are from a Postgres run (make test-api-db).
        // Six statements more (HA-4129), 15 to 21, since the seed has something waiting: the chains a pause
        // reaches an issue through, with who may set a level across a project line, then the priority changes
        // of those issues and of their projects. None is one a question.
        ["GET /api/reports/decisions"] = (
            new(21, 5, 2357, 1337, "Comments=568;IssueEvents=1204;Issues=2041;Projects=26;Statuses=6"),
            new(21, 5, 2357, 1337, "Comments=245;IssueEvents=1204;Issues=2041;Projects=26;Statuses=6")),
        // Three statements, none of them a scan of history: the first issue's creation, for the clamp, the
        // issues closed in the range off the (status, close) index, and which of those are anyone's parent.
        // Rows returned are the closed issues and their parents, the same at both sizes.
        ["GET /api/reports/velocity"] = (
            new(3, 3, 27, 0, "Issues=225;Projects=3;Statuses=6"),
            new(3, 3, 27, 0, "Issues=225;Projects=3;Statuses=6")),
        // The column normals read the thirty days' moves alone (HA-2786): the issues once for the rows,
        // and the trail's probe, which reads them again. The same rows at both sizes. Unlike the flow
        // report, the read opts out of the query filters; since HA-3101 it keeps the board rows by a join to
        // the issue and its project, which reads Issues and Projects once more. One statement more for the
        // priority changes its stays are read against (HA-3746), bounded by the earliest entry.
        // And one more, 5 to 6 (HA-3747): the level changes of the stays' projects. Two more rows of Projects, its own.
        ["ColumnNormals.ForAsync"] = (
            new(6, 2, 931, 565, "IssueEvents=704;Issues=816;Projects=10"),
            new(6, 2, 931, 565, "IssueEvents=704;Issues=816;Projects=10")),
    };

    /// <summary>
    /// Whether the large cost is more than the small one: a different number of
    /// statements or rows, or more rows read of any table. Less read is not
    /// growth - see the class summary.
    /// </summary>
    private static bool Grew(Row small, Row large)
    {
        if (small.Statements != large.Statements || small.IssueLoads != large.IssueLoads
            || small.Rows != large.Rows || small.RowsOutsideIssueLoads != large.RowsOutsideIssueLoads)
            return true;

        var before = ReadPerTable(small.Read);
        return ReadPerTable(large.Read).Any(t => t.Value > before.GetValueOrDefault(t.Key));
    }

    private static Dictionary<string, long> ReadPerTable(string read) =>
        read.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('='))
            .ToDictionary(part => part[0], part => long.Parse(part[1]));

    /// <summary>
    /// Reads that still grow with history: the small cost, then the large.
    ///
    /// The operator chose to keep them listed (HA-2816, HA-2820), so this list is not empty on
    /// purpose. What grows in each is Comments, CapabilityVerdicts in the last, and Projects in the two
    /// health lines, read whole at the large size. The cost seed holds 720 comments and 200 issues, too few for Postgres to prefer an
    /// index to a scan, so no change to a read can make it read the same rows at both sizes: a
    /// trial partial index on Comments (IssueId) where Kind = 'question' moved neither health line.
    /// Do not edit a line out of this list unless it is measured the same at both sizes; to settle
    /// them for good, enlarge the seed and measure again.
    /// </summary>
    private static readonly Dictionary<string, (Row Small, Row Large)> Grows = new()
    {
        // Its status changes are bounded to the range (HA-2784): IssueEvents is the same at both sizes,
        // and the test below holds it so. It stays here for the cards, which read Comments, and the
        // priority tree, which reads Issues, both with no range. Four loads of Issues: the report's
        // rows, BoardHealthTrail's probe, the cards and the priority tree.
        ["GET /api/reports/timeline"] = (
            new(13, 4, 1513, 717, "Comments=223;IssueEvents=704;Issues=1428;Projects=13;Statuses=24"),
            new(13, 4, 1513, 717, "Comments=723;IssueEvents=704;Issues=1428;Projects=13;Statuses=24")),
        // The cards' read of waiting questions, with no range (HA-2816): the card load goes through the
        // priority tree to Questions.WaitingLevelsAsync, and the changelog's rollup reads
        // Questions.WaitingCountsAsync, which both join Comments to Issues and Statuses. The changelog does
        // not read QuestionTrail. It loads the priority tree for each entry's effective priority (HA-2984),
        // so the epic read costs a tree load more than it did.
        ["GET /api/reports/changelog (epic level)"] = (
            new(21, 6, 639, 22, "Comments=1466;Issues=1985;Projects=25;Statuses=68"),
            new(21, 6, 639, 22, "Comments=3144;Issues=1985;Projects=25;Statuses=68")),
        ["GET /api/reports/changelog (story level)"] = (
            new(23, 8, 847, 22, "Comments=1466;Issues=2415;Projects=32;Statuses=74"),
            new(23, 8, 847, 22, "Comments=3144;Issues=2415;Projects=32;Statuses=74")),
        ["GET /api/reports/changelog (loose=true)"] = (
            new(23, 8, 643, 22, "Comments=1466;Issues=2010;Projects=30;Statuses=74"),
            new(23, 8, 643, 22, "Comments=3144;Issues=2010;Projects=30;Statuses=74")),
        // The actor's events in the range, and the first event for the start clamp, read off the index as
        // one row (HA-2817): IssueEvents is no longer what grows, and the large board reads fewer of it.
        // It stays here for the cards, which read Comments and Issues through the same waiting-question
        // read as the lines above (HA-2816). The first-event read is held equal to MIN(At) by
        // ActivityFirstEventTests.
        ["GET /api/reports/activity"] = (
            new(12, 3, 1877, 1287, "Comments=223;IssueEvents=2309;Issues=1429;Projects=15;Statuses=18"),
            new(12, 3, 1877, 1287, "Comments=723;IssueEvents=1280;Issues=1429;Projects=15;Statuses=18")),
        // The poll sends the same statements and returns the same rows at both sizes, and whatever stands
        // in review: BoardHealthReadCostTests holds that apart. It loads Issues end to end once, in the
        // priority tree (HA-2790); the strip's rows, the column normals and the wait history are cut
        // from that load. The loads that remain are the trail's probes (the window's moves, claims,
        // levels and records, the kept thirty days' moves, levels and records, and the normals' moves),
        // which read an id and a time per issue, and the partial reads for the titles and the cards
        // with children. It stays in this list because Postgres still reads more of two tables at the
        // large size: Comments, and Projects, which the query filters join to ask each row's project its
        // kind (HA-3084). Neither comes from the trail's reads. Measured alone at the large size, the priority tree's read of the waiting
        // questions (Questions.WaitingLevelsAsync) has Postgres read 720 rows of Comments against 220,
        // and 400 of Issues against 201, because it joins Issues and Statuses with no index that
        // answers it. The attention panel's Questions.WaitingAsync also joins Issues through the query
        // filters in each of its subqueries, and is shared with GET /api/attention. Neither can
        // change without a new index or a change to what the attention panel answers.
        // One statement more than it was (HA-3745): the priority changes of the issues in flight and of their
        // ancestors, from the earliest entry any bar reads, so paused time stays out of the ages. It is one
        // statement, bounded in time and by those ids, and is not sent when nothing is in flight
        // (BoardHealthPausesReadTests). The seed holds no priority changes, so the rows are as they were.
        // Two statements more again (HA-3747), 64 to 66 and 68 to 70: the projects of those issues with their
        // level changes, one for the bars' ages and one for the column normals' stays. The rows are the same,
        // but for the project read's own: four more of Projects.
        // Nine fewer (HA-3813), 66 to 57 and 70 to 61: the runner states and the idle reasons are one statement
        // each and no longer one for each runner (three here, so four to one each), and the claims read's probes
        // are one statement and not one a kind. The rows are the same. The loop's cost grew with the fleet; this
        // seed's three runners understate it by about two statements a runner.
        // Two statements more (HA-4128), 59 to 61 and 63 to 65: the pause trail of what waits on a person, issue
        // events and projects, read once for the oldest wait, however many wait. Two more rows of Projects again.
        // Two statements more (HA-4129), 57 to 59 and 61 to 63: the kept wait history reads the priority
        // changes and the projects' for what may have waited in its thirty days. The bars' own read of them
        // now covers the waits too and is still one. Two more rows of Projects.
        ["GET /api/board/health"] = (
            new(61, 11, 5155, 2655, "Comments=2319;IssueEvents=2759;Issues=6308;LegacyRunners=3;Projects=70;RunnerStates=27;Statuses=44"),
            new(61, 11, 5155, 2655, "Comments=2790;IssueEvents=2647;Issues=6308;LegacyRunners=3;Projects=218;RunnerStates=3;Statuses=44")),
        // Issues reads 5,696 and not 6,920 (HA-4092): the new IX_Issues_ProjectId_ActivityAt_Id gives a project's issues
        // a narrower index to read, so Postgres reads fewer of them. Every other count is the same.
        ["GET /api/board/health?project"] = (
            new(65, 12, 5118, 2603, "Comments=2319;IssueEvents=2803;Issues=5696;LegacyRunners=3;Projects=76;RunnerStates=27;Statuses=44"),
            new(65, 12, 5118, 2603, "Comments=2790;IssueEvents=2691;Issues=5696;LegacyRunners=3;Projects=222;RunnerStates=3;Statuses=44")),
        // What changed under the ambitions (HA-2850): the same statements, the same rows and the same rows of
        // IssueEvents at both sizes - the window off IX_IssueEvents_Kind_At, never the old trail - which the test
        // below holds apart. It is here for one table: CapabilityVerdicts. The seed holds a few dozen, too
        // few for Postgres to prefer an index to a scan, so the large size reads more of it. The anti-join's
        // answer is one row per capability either way. Comments reads less at the large size, and is no growth.
        // Projects reads six more than it did (HA-3619): a capability's filter now reads its own project and falls
        // back to its ambition's, so its reads touch Projects more often.
        // Do not move it to Same unless it is measured the same at both sizes.
        ["GET /api/ambitions/changes"] = (
            new(21, 7, 27, 20, "Capabilities=14;CapabilityLinks=3;CapabilityVerdicts=36;Comments=2359;IssueEvents=3;Issues=1983;Projects=54;Statuses=22"),
            new(21, 7, 27, 20, "Capabilities=14;CapabilityLinks=3;CapabilityVerdicts=144;Comments=1103;IssueEvents=3;Issues=1983;Projects=53;Statuses=17")),
        // Where each area stands on the readiness scale (HA-3642, HA-3650, HA-3929, HA-3945): forty statements at one area and at
        // twenty. Eleven are the read's own - the projects, the areas, their newest numbers (HA-3948), the capabilities, the newest verdicts, when
        // each that does not hold stopped holding, the epics serving them, the columns, the shaping asks (HA-4063), every area's level history
        // (HA-3617) and the projects' ladders (HA-3935). Seven are the
        // priority tree, read once because the seed has an open epic serving a capability that does not hold, and
        // asked of it whether each such epic waits on a person; a read with no such epic sends none of them.
        // Ten are the climbs (HA-3919), sent because the seed's project has a ladder: ClimbStanding's ladders, areas,
        // open climbs, filed issues, which of those are open, capabilities, newest verdicts, projects with their
        // repositories and the playbooks of the one project climbing, and one for the issues the last climbs left open.
        // The last three are the stages of the ambition driving part of a gap, now that each area has a goal. A read of
        // a project with no ladder and no goal still sends the first eleven and the tree's seven. The last three are what an
        // area has cost (HA-3929): the issues its climbs filed, the issue tree, and the work log summed by issue. They are the
        // same three at one area and at twenty, and the work log is read as sums, so the sessions returned are one row for
        // each counted issue and not one for each session.
        // Two more are the proposals (HA-3941), again for the ladder: the waiting pitches, and the keys' latest calls
        // on them counted. The seed has a waiting pitch for each area, each with one call. Four more are what agents started
        // (HA-3945): one for the pitches a key's yes started in the last seven days, and three for the owner check on the
        // allowance's setter - the member rows and the two scope tables. The seed gives the project an allowance and each
        // area a started pitch.
        // The test below holds the statements equal. Postgres reads more of Areas, Capabilities and
        // CapabilityVerdicts at the large size, which holds fifteen verdicts per capability to the small size's
        // three, and more of Projects and Comments for the filters. None of it is a statement per area. AreaNumbers
        // grows with areas and names and not with days (HA-3948): three rows an area and name are read of the large
        // size's four hundred days, and the small size's ninety rows are scanned whole. The numbers' query filter
        // asks Projects of each of those rows. The seed has an ask waiting on each area (HA-4063), and at the large size
        // Postgres joins the twenty to Issues by reading that table once, whole, which on a table this small is cheaper
        // than twenty lookups. The measured table, from a run against Postgres 18.
        ["GET /api/readiness"] = (
            new(40, 3, 472, 63, "AreaClimbIssues=2;AreaClimbs=2;AreaLevels=2;AreaNumbers=90;AreaShapings=1;Areas=4;Capabilities=54;CapabilityLinks=3;CapabilityVerdicts=176;Comments=223;Issues=3069;PitchVerdicts=6;Pitches=8;ProjectLadders=2;Projects=101;Statuses=27;WorkLogEntries=6"),
            new(40, 3, 817, 407, "AreaClimbIssues=4;AreaClimbs=40;AreaLevels=40;AreaNumbers=180;AreaShapings=20;Areas=64;Capabilities=126;CapabilityLinks=3;CapabilityVerdicts=1856;Comments=723;Issues=3298;PitchVerdicts=120;Pitches=160;ProjectLadders=2;Projects=356;Statuses=30;WorkLogEntries=6")),
        // The same read asked from a given day (HA-3617): the level history is read once either way, so the same
        // forty statements. The measured table, from a run against Postgres 18.
        ["GET /api/readiness (since)"] = (
            new(40, 3, 472, 63, "AreaClimbIssues=2;AreaClimbs=2;AreaLevels=2;AreaNumbers=90;AreaShapings=1;Areas=4;Capabilities=54;CapabilityLinks=3;CapabilityVerdicts=176;Comments=223;Issues=3069;PitchVerdicts=6;Pitches=8;ProjectLadders=2;Projects=101;Statuses=27;WorkLogEntries=6"),
            new(40, 3, 817, 407, "AreaClimbIssues=4;AreaClimbs=40;AreaLevels=40;AreaNumbers=180;AreaShapings=20;Areas=64;Capabilities=126;CapabilityLinks=3;CapabilityVerdicts=1856;Comments=723;Issues=3298;PitchVerdicts=120;Pitches=160;ProjectLadders=2;Projects=356;Statuses=30;WorkLogEntries=6")),
        // A page of area rows (HA-3951) reads what GET /api/readiness reads, once for every area, and narrows, orders and pages
        // in memory: so the same forty statements and the same rows as it, at both sizes, and at a thousand areas
        // (TheAreasList_SendsTheSameStatements_ForOneAreaTwentyAndAThousand). The measured table, from a run against Postgres 18.
        ["GET /api/readiness/areas"] = (
            new(40, 3, 472, 63, "AreaClimbIssues=2;AreaClimbs=2;AreaLevels=2;AreaNumbers=90;AreaShapings=1;Areas=4;Capabilities=54;CapabilityLinks=3;CapabilityVerdicts=176;Comments=223;Issues=3069;PitchVerdicts=6;Pitches=8;ProjectLadders=2;Projects=101;Statuses=27;WorkLogEntries=6"),
            new(40, 3, 817, 407, "AreaClimbIssues=4;AreaClimbs=40;AreaLevels=40;AreaNumbers=180;AreaShapings=20;Areas=64;Capabilities=126;CapabilityLinks=3;CapabilityVerdicts=1856;Comments=723;Issues=3298;PitchVerdicts=120;Pitches=160;ProjectLadders=2;Projects=356;Statuses=30;WorkLogEntries=6")),
        // One area's page (HA-4078) reads its project as GET /api/readiness does, without the foot: thirty-six statements
        // at both sizes, four fewer than the list. The measured table, from a run against Postgres 18.
        ["GET /api/readiness/areas/{id}"] = (
            new(36, 3, 470, 61, "AreaClimbIssues=2;AreaClimbs=2;AreaLevels=2;AreaNumbers=90;AreaShapings=1;Areas=5;Capabilities=54;CapabilityLinks=3;CapabilityVerdicts=176;Comments=223;Issues=3069;ProjectLadders=2;Projects=99;Statuses=27;WorkLogEntries=6"),
            new(36, 3, 758, 348, "AreaClimbIssues=4;AreaClimbs=40;AreaLevels=40;AreaNumbers=180;AreaShapings=20;Areas=84;Capabilities=126;CapabilityLinks=3;CapabilityVerdicts=1856;Comments=723;Issues=3298;ProjectLadders=2;Projects=350;Statuses=30;WorkLogEntries=6")),
        // The whole status history of every issue that moved in the two windows, and every session of the
        // tickets done or merged in them: both grow with history, and the seed's large size has more of each
        // inside the window. The measured table, from a run against Postgres (HA-3475).
        ["GET /api/reports/rework"] = (
            new(6, 1, 1412, 1208, "IssueEvents=3616;Issues=816;Projects=10;Statuses=6;WorkLogEntries=506"),
            new(6, 1, 3587, 3383, "IssueEvents=6684;Issues=816;Projects=10;Statuses=6;WorkLogEntries=1506")),
    };

    private sealed record Read(string Name, Func<Harness, Task> Call);

    /// <summary>The areas list, which <see cref="TheAreasList_SendsTheSameStatements_ForOneAreaTwentyAndAThousand"/> measures at a thousand areas as well.</summary>
    private const string AreasRead = "GET /api/readiness/areas";

    private static readonly Read[] Reads =
    [
        new("GET /api/reports/timeline", h => Ok(h.Reports.GetTimeline(From, To, null, null, default))),
        new("GET /api/reports/cumulative-flow", h => Ok(h.Reports.GetCumulativeFlow(From, To, null, default))),
        new("GET /api/reports/flow", h => Ok(h.Reports.GetFlow(From, To, null, null, default))),
        new("GET /api/reports/velocity", h => Ok(h.Reports.GetVelocity(From, To, null, null, default))),
        new("GET /api/reports/rework", h => Ok(h.Reports.GetRework(From, To, null, default))),
        new("GET /api/reports/decisions", h => Ok(h.Reports.GetDecisions(From, To, null, default))),
        new("GET /api/reports/changelog (epic level)",
            h => Ok(h.Reports.GetChangelogReport(From, To, null, null, 0, null, null, default))),
        new("GET /api/reports/changelog (story level)",
            h => Ok(h.Reports.GetChangelogReport(From, To, null, null, 0, "story", null, default))),
        new("GET /api/reports/changelog (loose=true)",
            h => Ok(h.Reports.GetChangelogReport(From, To, null, null, 0, null, "true", default))),
        new("GET /api/reports/activity",
            h => Ok(h.Reports.GetActivityReport(ReadCostSeed.Actor, From, To, null, 0, 30, 15, 3, false, default))),
        new("GET /api/reports/consumption",
            h => Ok(h.Reports.GetConsumption(From, To, null, null, 100, 0, null, null, default))),
        new("GET /api/reports/consumption.csv", async h =>
        {
            var result = await h.Reports.GetConsumptionCsv(From, To, null, null, 0, null, null, default);
            Assert.IsType<FileContentResult>(result);
        }),
        new("GET /api/work-log/history", h => Ok(h.WorkLog.GetHistory(From, To, null, 0, null, null, null, default))),
        new("GET /api/work-log/sessions", h => Ok(h.WorkLog.GetSessions(From, To, null, null, LeaderboardLimit, null, null, null, default))),
        new("GET /api/work-log/sessions?top",
            h => Ok(h.WorkLog.GetSessions(From, To, null, null, LeaderboardLimit, null, null, LeaderboardTop, default))),
        new("GET /api/work-log/by-playbook", h => Ok(h.WorkLog.GetByPlaybook(From, To, null, null, null, default))),
        new("GET /api/board/health", h => Ok(h.Health.GetBoardHealth("24h", null, default))),
        new("GET /api/board/health?project", h => Ok(h.Health.GetBoardHealth("24h", [ReadCostSeed.KeyA], default))),
        // What changed under the ambitions since the window opened (HA-2850): the same four lines at both sizes.
        new("GET /api/ambitions/changes", h => Ok(h.Ambitions.GetChanges(From, null, default))),
        // Where each area stands on the readiness scale (HA-3642): the same statements for one area as for twenty.
        new("GET /api/readiness", h => Ok(h.Readiness.Get(null, null, default))),
        new("GET /api/readiness (since)", h => Ok(h.Readiness.Get(null, WindowStart.ToString("o"), default))),
        // A page of area rows, narrowed and ordered, with every waiting pitch beside it (HA-3951): the same statements as the
        // readiness read, whatever the page and however many areas. The defaults: the first fifty, in the chart's order.
        new(AreasRead, h => Ok(h.Readiness.GetAreas(null, null, null, null, null, false, 0, 50, default))),
        // One area's page (HA-4078): the readiness read of its project, without the foot, and two lookups for the area.
        new("GET /api/readiness/areas/{id}",
            h => Ok(h.Readiness.GetAreaPage(h.AreaId, new ProjectAccess(h.Db, new StubActorDirectory()), default))),
        new("ColumnNormals.ForAsync", async h => await new ColumnNormals().ForAsync(h.Db, h.Statuses, Now, h.Tree!, default)),
        // The poll's own trail reads, apart from the rest of the poll (HA-2783).
        new("BoardHealthTrail.MovesAsync", async h => await BoardHealthTrail.MovesAsync(h.Db, WindowStart, null, default)),
        new("BoardHealthTrail.ReadAsync (claims)", async h => await BoardHealthTrail.ReadAsync(
            h.Db, [EfHatchIssueEvent.ClaimTaken, EfHatchIssueEvent.ClaimReleased], WindowStart, null, null, default,
            olderOnlyIf: EfHatchIssueEvent.ClaimTaken)),
        new("BoardHealthTrail.LevelsAsync", async h => await BoardHealthTrail.LevelsAsync(h.Db, WindowStart, default)),
        new("BoardHealthTrail.RecordsAsync", async h => await BoardHealthTrail.RecordsAsync(h.Db, WindowStart, null, default)),
        new("BoardHealthTrail.RunnerStatesAsync", async h => await BoardHealthTrail.RunnerStatesAsync(
            h.Db, [.. Enumerable.Range(1, ReadCostSeed.Runners).Select(r => $"runner-{r}")], WindowStart, default)),
    ];

    private static async Task Ok<T>(Task<ActionResult<T>> call)
    {
        var result = await call;
        Assert.True(result.Value is not null,
            $"the read was refused ({result.Result?.GetType().Name}: {(result.Result as BadRequestObjectResult)?.Value}) - " +
            "a refusal costs nothing and would be written down as a cheap read");
    }

    [SkippableFact]
    public async Task EveryReportRead_CostsWhatTheTableSays_AtTwoSizesOfHistory()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var small = await MeasureAllAsync(ReadCostSeed.Small);
        var large = await MeasureAllAsync(ReadCostSeed.Large);

        var failures = new List<string>();

        // The two boards differ only before the window. Said out loud here, so
        // a change to the seed that breaks it breaks this and not the numbers.
        var (sm, lg) = (sizes["small"], sizes["large"]);
        if (sm.WindowMoves != lg.WindowMoves || sm.WindowSessions != lg.WindowSessions
            || sm.WindowLevels != lg.WindowLevels || sm.WindowRecords != lg.WindowRecords
            || sm.WindowRunnerStates != lg.WindowRunnerStates || sm.WindowVerdicts != lg.WindowVerdicts)
            failures.Add($"the window differs between the sizes: {sm} and {lg}");
        if (lg.OldMoves < 5 * sm.OldMoves || lg.OldSessions < 5 * sm.OldSessions || lg.OldComments < 5 * sm.OldComments
            || lg.OldLevels < 5 * sm.OldLevels || lg.OldRecords < 5 * sm.OldRecords || lg.OldRunnerStates < 5 * sm.OldRunnerStates
            || lg.OldVerdicts < 5 * sm.OldVerdicts)
            failures.Add($"the large size holds less than five times the small one's history: {sm} and {lg}");
        if (sm.WindowSessions < 10 * ReadCostSeed.WindowDays)
            failures.Add($"the window holds {sm.WindowSessions} sessions, fewer than ten per day bucket");

        foreach (var read in Reads)
        {
            var s = small[read.Name];
            var l = large[read.Name];

            var listedSame = Same.TryGetValue(read.Name, out var same);
            var listedGrows = Grows.TryGetValue(read.Name, out var grows);

            if (listedSame == listedGrows)
                failures.Add($"{read.Name} is in {(listedSame ? "both" : "neither")} of the lists");
            else if (listedSame)
            {
                if (Grew(s.Row, l.Row)) failures.Add($"{read.Name} is listed as not growing, but grew: {s.Row} -> {l.Row}");
                else if (s.Row != same.Small || l.Row != same.Large)
                    failures.Add($"{read.Name} costs {s.Row} then {l.Row}, the table says {same.Small} then {same.Large}");
            }
            else
            {
                if (!Grew(s.Row, l.Row)) failures.Add($"{read.Name} is listed as growing, but costs {s.Row} then {l.Row} - move it to the list that does not");
                else if (s.Row != grows.Small || l.Row != grows.Large)
                    failures.Add($"{read.Name} costs {s.Row} then {l.Row}, the table says {grows.Small} then {grows.Large}");
            }
        }

        // Neither consumption route sends a candidate or descendant id list -
        // the bound reads page instead (see ReportsController.BoundSessionAsync)
        // - and this request names no project, so no array parameter should
        // reach the database at all.
        foreach (var name in new[] { "GET /api/reports/consumption", "GET /api/reports/consumption.csv" })
        {
            var worst = Math.Max(
                small[name].Statements.Max(s => s.MaxArrayParameter),
                large[name].Statements.Max(s => s.MaxArrayParameter));
            if (worst != 0)
                failures.Add($"{name} sends an array parameter of length {worst} - no id list should reach the database here");
        }

        // The leaderboard is summed by the database, so what it returns does not
        // grow with the sessions in the window: history is a row per bucket that
        // holds a session plus the two bounds, and sessions is the page, one row
        // of totals, a row per distinct path read, and the two bounds. Checked
        // apart from the table, which is about what Postgres read - these rows do not grow.
        foreach (var (size, measured) in new[] { ("small", small), ("large", large) })
        {
            var history = measured["GET /api/work-log/history"].Row.Rows;
            var historyBound = ReadCostSeed.WindowDays + 1 + 2;
            if (history > historyBound)
                failures.Add($"history returned {history} rows at the {size} size, more than a row per bucket and the two bounds ({historyBound})");

            var sessions = measured["GET /api/work-log/sessions"].Row.Rows;
            var sessionsBound = LeaderboardLimit + 1 + ReadCostSeed.DistinctReadPaths + 2;
            if (sessions > sessionsBound)
                failures.Add($"sessions returned {sessions} rows at the {size} size, more than the page, the totals, the paths read and the two bounds ({sessionsBound})");

            // The one request the leaderboard makes for both lists: the same,
            // and the top five besides. What is held equal here is what it
            // returns and how many statements it takes.
            var withTop = measured["GET /api/work-log/sessions?top"].Row;
            var withTopBound = LeaderboardLimit + LeaderboardTop + 1 + ReadCostSeed.DistinctReadPaths + 2;
            if (withTop.Rows > withTopBound)
                failures.Add($"sessions?top returned {withTop.Rows} rows at the {size} size, more than the page, the top, the totals, the paths read and the two bounds ({withTopBound})");
        }

        var topSmall = small["GET /api/work-log/sessions?top"].Row;
        var topLarge = large["GET /api/work-log/sessions?top"].Row;
        if (topSmall.Statements != topLarge.Statements || topSmall.Rows != topLarge.Rows)
            failures.Add($"sessions?top costs {topSmall.Statements} statements and {topSmall.Rows} rows at the small size and {topLarge.Statements} and {topLarge.Rows} at the large - it should be the same");

        // The reports read the moves their range needs and no more (HA-2784, HA-2785), so
        // the rows of IssueEvents are the same at both sizes. Timeline stays in
        // the Grows list for its cards and priority tree, so the shared Grew
        // check cannot see this figure alone, and it is held apart. Issues is loaded as many
        // times as the lines in the table say: the report's rows and the trail's
        // probe for cumulative flow (2), and those and the cards and the priority
        // tree for the timeline (4).
        foreach (var (name, loads) in new[]
                 { ("GET /api/reports/timeline", 4), ("GET /api/reports/cumulative-flow", 2), ("GET /api/reports/flow", 3) })
        {
            var (before, after) = (small[name].Row, large[name].Row);
            var (eventsBefore, eventsAfter) = (
                ReadPerTable(before.Read).GetValueOrDefault("IssueEvents"),
                ReadPerTable(after.Read).GetValueOrDefault("IssueEvents"));
            if (eventsBefore != eventsAfter || eventsBefore == 0)
                failures.Add($"{name} read {eventsBefore} IssueEvents rows at the small size and {eventsAfter} at the large - " +
                    "the same number is the point, and none would mean the read was not measured");
            if (before.IssueLoads != loads || after.IssueLoads != loads)
                failures.Add($"{name} loads Issues {before.IssueLoads} then {after.IssueLoads} times, not {loads}");
        }

        // The flow report reads its window alone (HA-2785): the rows IssueEvents and Comments return
        // are the same at both sizes, and the sessions are counted by the database, so no more than
        // the two groups come back from WorkLogEntries.
        {
            var (before, after) = (small["GET /api/reports/flow"], large["GET /api/reports/flow"]);

            foreach (var table in new[] { "IssueEvents", "Comments" })
            {
                var (rowsBefore, rowsAfter) = (ReturnedBy(before, table), ReturnedBy(after, table));
                if (rowsBefore != rowsAfter || rowsBefore == 0)
                    failures.Add($"GET /api/reports/flow returned {rowsBefore} {table} rows at the small size and {rowsAfter} at the large - " +
                        "the same number is the point, and none would mean the read was not measured");
            }

            foreach (var (size, m) in new[] { ("small", before), ("large", after) })
            {
                var sessions = ReturnedBy(m, "WorkLogEntries");
                if (sessions is 0 or > 2)
                    failures.Add($"GET /api/reports/flow returned {sessions} WorkLogEntries rows at the {size} size - the sessions are counted by the database, two groups at most");
            }
        }

        // The readiness read sends the same statements for one area as for twenty (HA-3642): the number is fixed,
        // never one per area or per capability. What Postgres reads of Areas and Capabilities grows with the
        // areas and is no cost of history, so it is held here by the statements and not by the rows.
        {
            const string name = "GET /api/readiness";
            var (before, after) = (small[name], large[name]);

            if (before.Row.Statements != after.Row.Statements)
                failures.Add($"{name} sends {before.Row.Statements} statements at one area and {after.Row.Statements} at twenty - it should be the same");
        }

        // The areas list reads what the readiness read does, once for every area (HA-3951): the same statements for one area as
        // for twenty, and the same as the readiness read.
        {
            var (before, after) = (small[AreasRead], large[AreasRead]);

            if (before.Row.Statements != after.Row.Statements)
                failures.Add($"{AreasRead} sends {before.Row.Statements} statements at one area and {after.Row.Statements} at twenty - it should be the same");
            if (after.Row.Statements != large["GET /api/readiness"].Row.Statements)
                failures.Add($"{AreasRead} sends {after.Row.Statements} statements and GET /api/readiness {large["GET /api/readiness"].Row.Statements} - they read the same things, so it should be the same");
        }

        // And the same again with a since: the level history is one statement however many areas (HA-3617).
        {
            const string name = "GET /api/readiness (since)";
            var (before, after) = (small[name], large[name]);

            if (before.Row.Statements != after.Row.Statements)
                failures.Add($"{name} sends {before.Row.Statements} statements at one area and {after.Row.Statements} at twenty - it should be the same");
        }

        // The readiness read returns at most three numbers for each area and name - the latest and the two before it -
        // however many days are kept (HA-3948): thirty at the small size and four hundred at the large.
        foreach (var (size, areas, m) in new[]
                 {
                     ("small", ReadCostSeed.Small.Areas, small["GET /api/readiness"]),
                     ("large", ReadCostSeed.Large.Areas, large["GET /api/readiness"]),
                 })
        {
            var returned = ReturnedBy(m, "AreaNumbers");
            var most = 3 * ReadCostSeed.NumberNames * areas;
            if (returned == 0 || returned > most)
                failures.Add($"GET /api/readiness returned {returned} AreaNumbers rows at the {size} size - {most} at most, three an area and name, and none would mean the read was not measured");
        }

        // What an area has cost is summed by the database, one row for each counted issue and never one for each session
        // (HA-3929): the same WorkLogEntries rows at both sizes of history, above none and no more than the issues counted.
        foreach (var (size, m) in new[] { ("small", small["GET /api/readiness"]), ("large", large["GET /api/readiness"]) })
        {
            var returned = ReturnedBy(m, "WorkLogEntries");
            var counted = ReadCostSeed.CostCountedIssues;
            if (returned == 0 || returned > counted)
                failures.Add($"GET /api/readiness returned {returned} WorkLogEntries rows at the {size} size - {counted} at most, one an issue counted, and none would mean the read was not measured");
        }

        {
            var (before, after) = (ReturnedBy(small["GET /api/readiness"], "WorkLogEntries"), ReturnedBy(large["GET /api/readiness"], "WorkLogEntries"));
            if (before != after)
                failures.Add($"GET /api/readiness returned {before} WorkLogEntries rows at the small size and {after} at the large - it should be the same, whatever the history");
        }

        // What changed under the ambitions reads from the instant on only (HA-2850): the same
        // statements, the same rows and the same rows of IssueEvents at both sizes, whatever else
        // Postgres reads more of at the large one (see Grows). The read draws four lines, so no
        // IssueEvents rows would mean the seed no longer gives it anything to read.
        {
            const string name = "GET /api/ambitions/changes";
            var (before, after) = (small[name], large[name]);

            if (before.Row.Statements != after.Row.Statements || before.Row.Rows != after.Row.Rows
                || before.Row.RowsOutsideIssueLoads != after.Row.RowsOutsideIssueLoads)
                failures.Add($"{name} sends {before.Row.Statements} statements and returns {before.Row.Rows} rows at the small size and {after.Row.Statements} and {after.Row.Rows} at the large - it should be the same");

            var (eventsBefore, eventsAfter) = (
                ReadPerTable(before.Row.Read).GetValueOrDefault("IssueEvents"),
                ReadPerTable(after.Row.Read).GetValueOrDefault("IssueEvents"));
            if (eventsBefore != eventsAfter || eventsBefore == 0)
                failures.Add($"{name} read {eventsBefore} IssueEvents rows at the small size and {eventsAfter} at the large - " +
                    "the same number is the point, from the instant on and never the whole trail, and none would mean the read was not measured");

            foreach (var (size, m) in new[] { ("small", before), ("large", after) })
                if (ReturnedBy(m, "IssueEvents") == 0)
                    failures.Add($"{name} returned no IssueEvents rows at the {size} size - the seed gives it nothing to read");
        }

        if (failures.Count > 0)
            Assert.Fail(
                string.Join(Environment.NewLine, failures) + Environment.NewLine + Environment.NewLine
                + Table(small, large) + Environment.NewLine + Statements(large));
    }

    private sealed record Measurement(Row Row, IReadOnlyList<ReadCounter.Statement> Statements);

    /// <summary>The rows the statements that begin on this table returned.</summary>
    private static long ReturnedBy(Measurement m, string table) =>
        m.Statements.Where(s => s.Table == table).Sum(s => s.Rows);

    /// <summary>What a seed holds: its window and its history before the window.</summary>
    private sealed record Seeded(
        long WindowMoves, long OldMoves, long WindowSessions, long OldSessions, long OldComments,
        long WindowLevels, long OldLevels, long WindowRecords, long OldRecords,
        long WindowRunnerStates, long OldRunnerStates, long WindowVerdicts, long OldVerdicts);

    private static readonly Dictionary<string, Seeded> sizes = [];

    private static async Task<Seeded> CountSeedAsync(string connectionString)
    {
        var windowStart = Now.AddDays(-ReadCostSeed.WindowDays);
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var moves = db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.StatusChanged);
        var levels = db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.PreApprovalChanged);
        var records = db.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.PullRequestChanged);
        return new Seeded(
            await moves.CountAsync(e => e.At >= windowStart), await moves.CountAsync(e => e.At < windowStart),
            await db.WorkLog.CountAsync(w => w.StartedAt >= windowStart), await db.WorkLog.CountAsync(w => w.StartedAt < windowStart),
            await db.Comments.CountAsync(c => c.Kind == EfHatchComment.Note && c.CreatedAt < windowStart),
            await levels.CountAsync(e => e.At >= windowStart), await levels.CountAsync(e => e.At < windowStart),
            await records.CountAsync(e => e.At >= windowStart), await records.CountAsync(e => e.At < windowStart),
            await db.RunnerStates.CountAsync(r => r.At >= windowStart), await db.RunnerStates.CountAsync(r => r.At < windowStart),
            await db.CapabilityVerdicts.CountAsync(v => v.CreatedAt >= windowStart), await db.CapabilityVerdicts.CountAsync(v => v.CreatedAt < windowStart));
    }

    /// <param name="only">The names of the reads to measure; every read where none is given.</param>
    private static async Task<Dictionary<string, Measurement>> MeasureAllAsync(ReadCostSeed.Size size, params string[] only)
    {
        var (connectionString, _) = await ReadCostSeed.SeedAsync(size, Now,
            extend: (db, board, issues) => ReadCostSeed.AddAmbitionAsync(db, board, issues, size, Now));
        sizes[size.Name] = await CountSeedAsync(connectionString);

        // Not counted: the statuses a read is handed rather than loads.
        await using var setup = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        var statuses = await setup.Statuses.AsNoTracking().ToListAsync();
        // Nor the tree the column normals are handed: both of their callers already hold one.
        var tree = await PriorityTree.ForAsync(setup, new StubActorDirectory(), default, ignoreFilters: true);
        // Nor the area the area page is asked for.
        var areaId = await setup.Areas.OrderBy(a => a.Id).Select(a => a.Id).FirstAsync();

        var measured = new Dictionary<string, Measurement>();

        foreach (var read in Reads.Where(r => only.Length == 0 || only.Contains(r.Name)))
        {
            // Every read gets a context, controllers and caches of its own, so
            // nothing a read before it left behind hides what this one does.
            var m = await ReadCounter.MeasureAsync(connectionString, async db =>
                await read.Call(Harness.On(db, statuses, tree, areaId)));

            var c = m.Cost;
            measured[read.Name] = new Measurement(new Row(c.Statements, c.IssueLoads, c.Rows, c.RowsOutsideIssueLoads, c.Read), m.Statements);
        }

        return measured;
    }

    private static string Table(Dictionary<string, Measurement> small, Dictionary<string, Measurement> large)
    {
        var same = new StringBuilder();
        var grows = new StringBuilder();

        foreach (var read in Reads)
        {
            var (s, l) = (small[read.Name].Row, large[read.Name].Row);
            if (!Grew(s, l))
                same.AppendLine($"        [\"{read.Name}\"] = ({Environment.NewLine}            {Literal(s)},{Environment.NewLine}            {Literal(l)}),");
            else
                grows.AppendLine($"        [\"{read.Name}\"] = ({Environment.NewLine}            {Literal(s)},{Environment.NewLine}            {Literal(l)}),");
        }

        return "Measured, paste-ready:" + Environment.NewLine
            + "Same:" + Environment.NewLine + same + "Grows:" + Environment.NewLine + grows;
    }

    private static string Literal(Row r) =>
        $"new({r.Statements}, {r.IssueLoads}, {r.Rows}, {r.RowsOutsideIssueLoads}, \"{r.Read}\")";

    private static string Statements(Dictionary<string, Measurement> measured)
    {
        var text = new StringBuilder("Statements at the large size, by first table:").AppendLine();

        foreach (var read in Reads)
        {
            text.AppendLine(read.Name);
            foreach (var g in measured[read.Name].Statements.GroupBy(s => s.Table).OrderBy(g => g.Key, StringComparer.Ordinal))
                text.AppendLine($"    {g.Key}: {g.Count()} statement(s), {g.Sum(s => s.Rows)} rows");
        }

        return text.ToString();
    }

    /// <summary>
    /// The areas list at a thousand areas sends the statements it sends at twenty (HA-3951): the number is fixed, never one per
    /// area, so nothing on the page or in the narrowing is read apart for each row.
    /// </summary>
    [SkippableFact]
    public async Task TheAreasList_SendsTheSameStatements_ForOneAreaTwentyAndAThousand()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
            "or point the variable at a scratch database that may be dropped.");

        var large = await MeasureAllAsync(ReadCostSeed.Large, AreasRead);
        var thousand = await MeasureAllAsync(ReadCostSeed.Thousand, AreasRead);

        Assert.True(
            ReturnedBy(thousand[AreasRead], "Areas") >= ReadCostSeed.Thousand.Areas,
            "the read returned fewer areas than the seed holds, so it was not measured at a thousand");
        Assert.Equal(large[AreasRead].Row.Statements, thousand[AreasRead].Row.Statements);
    }

    // ---- The counter itself ----

    [SkippableFact]
    public async Task TheCounter_CountsStatementsAndTheRowsTheyReturn()
    {
        var connectionString = await PrepareThreeProjectsAsync();

        var measured = await ReadCounter.MeasureAsync(
            connectionString, async db => Assert.Equal(3, (await db.Projects.AsNoTracking().ToListAsync()).Count));

        Assert.Equal(1, measured.Cost.Statements);
        Assert.Equal(3, measured.Cost.Rows);
        Assert.Equal(0, measured.Cost.IssueLoads);
    }

    [SkippableFact]
    public async Task TheCounter_ReportsASequentialScanAsExactlyTheRowsInTheTable()
    {
        var connectionString = await PrepareThreeProjectsAsync();

        var measured = await ReadCounter.MeasureAsync(
            connectionString, async db => await db.Projects.AsNoTracking().ToListAsync());

        Assert.Equal("Projects=3", measured.Cost.Read);
    }

    /// <summary>
    /// A second connection reads the table while the call is being measured, and publishes what it
    /// read before the call ends. Those rows are not the call's (HA-3098).
    /// </summary>
    [SkippableFact]
    public async Task TheCounter_IgnoresWhatAnotherConnectionReads()
    {
        var connectionString = await PrepareThreeProjectsAsync();

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            await db.Projects.AsNoTracking().ToListAsync();

            await using var other = new NpgsqlConnection(connectionString);
            await other.OpenAsync();
            await SendAsync(other, ReadEveryProject);
            await SendAsync(other, "SELECT pg_stat_force_next_flush()");
        });

        Assert.Equal("Projects=3", measured.Cost.Read);
        Assert.Equal(1, measured.Cost.Statements);
    }

    /// <summary>
    /// The measured connection read the table itself, just before the call. Postgres publishes a
    /// connection's reads at most once a second, so the connection still holds those rows as
    /// unpublished when the call begins. They are not the call's either (HA-3098).
    ///
    /// <para>On a machine that stalls for a second between the read and the call, Postgres
    /// publishes the read first and the call starts from nothing: the test then passes without
    /// having shown anything, and is never red for it.</para>
    /// </summary>
    [SkippableFact]
    public async Task TheCounter_IgnoresWhatItsOwnConnectionReadBeforeTheCall()
    {
        // A connection string nothing else uses has a pool of its own, which holds one connection
        // by the time the call is measured: the one that read first.
        var connectionString = await PrepareThreeProjectsAsync() + ";Application Name=the connection that read first";

        int readFirst;
        await using (var earlier = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options))
        {
            await earlier.Database.OpenConnectionAsync();
            var connection = (NpgsqlConnection)earlier.Database.GetDbConnection();
            readFirst = connection.ProcessID;

            // Published now, so nothing this connection reads is published for the next second.
            // The read is sent raw, with nothing for Entity Framework to compile in that second.
            await SendAsync(connection, "SELECT pg_stat_force_next_flush()");
            await SendAsync(connection, ReadEveryProject);
        }

        var measuredOn = 0;
        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            measuredOn = ((NpgsqlConnection)db.Database.GetDbConnection()).ProcessID;
            await db.Projects.AsNoTracking().ToListAsync();
        });

        Assert.True(
            readFirst == measuredOn,
            $"the call was measured on backend {measuredOn} and the earlier read was made on backend {readFirst} - " +
            "the pool did not hand the same connection back, so this run shows nothing about the counter");
        Assert.Equal("Projects=3", measured.Cost.Read);
    }

    /// <summary>
    /// Postgres is told to run the read in a parallel worker, which counts the rows it reads in a
    /// backend of its own. The counter keeps workers off while it measures, so the rows are read,
    /// and counted, on the measured connection all the same.
    /// </summary>
    [SkippableFact]
    public async Task TheCounter_CountsAReadPostgresWouldHaveHandedToAWorker()
    {
        var connectionString = await PrepareThreeProjectsAsync();

        var measured = await ReadCounter.MeasureAsync(connectionString, async db =>
        {
            await SendAsync((NpgsqlConnection)db.Database.GetDbConnection(), "SET LOCAL debug_parallel_query = on");
            await db.Projects.AsNoTracking().ToListAsync();
        });

        Assert.Equal("Projects=3", measured.Cost.Read);
    }

    /// <summary>A statement that reads every row of <c>Projects</c>.</summary>
    private static readonly string ReadEveryProject = $"SELECT count(*) FROM \"{HatchContext.Schema}\".\"Projects\"";

    /// <summary>One statement on a connection, sent outside Entity Framework, so the counter's interceptor does not see it.</summary>
    private static async Task SendAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteScalarAsync();
    }

    private static async Task<string> PrepareThreeProjectsAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        db.Projects.AddRange(
            new EfHatchProject { Key = "ONE", Name = "one", CreatedAt = Now },
            new EfHatchProject { Key = "TWO", Name = "two", CreatedAt = Now },
            new EfHatchProject { Key = "THR", Name = "three", CreatedAt = Now });
        await db.SaveChangesAsync();
        return connectionString;
    }

    /// <summary>The controllers, built over the one measured context.</summary>
    internal sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required List<EfHatchStatus> Statuses { get; init; }
        public PriorityTree? Tree { get; init; }
        public long AreaId { get; init; }
        public required ReportsController Reports { get; init; }
        public required WorkLogController WorkLog { get; init; }
        public required BoardHealthController Health { get; init; }
        public required AmbitionsController Ambitions { get; init; }
        public required ReadinessController Readiness { get; init; }

        public static Harness On(HatchContext db, List<EfHatchStatus> statuses, PriorityTree? tree = null, long areaId = 0)
        {
            var time = new FakeTimeProvider(Now);
            var actors = new StubActorDirectory();
            var auth = new AuthOptions();
            var authOptions = Microsoft.Extensions.Options.Options.Create(auth);
            var runners = new Runners(
                Microsoft.Extensions.Options.Options.Create(new HatchOptions()), authOptions, new StubHatchRevision());

            // The keys are checked against an in-memory database. The counter
            // does not see it, and none of it is this board.
            var coreDb = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var keys = new AuthService(coreDb, authOptions, time, NullLogger<AuthService>.Instance);
            var sessions = new RunnerSessions(runners);

            return new Harness
            {
                Db = db,
                Statuses = statuses,
                Tree = tree,
                AreaId = areaId,
                Reports = new ReportsController(db, actors, TestClaims.With(), time),
                WorkLog = new WorkLogController(db, time),
                Ambitions = new AmbitionsController(db, actors, new StubCallerIdentity(), time),
                Readiness = new ReadinessController(db, actors, new StubCallerIdentity(), time, RosterSeed.For(db, RosterSeed.NewAppDb())),
                Health = new BoardHealthController(
                    db, actors, runners, new Dispatch(db, actors, TestClaims.With(), time, keys, sessions), time,
                    new ColumnNormals(), new WaitHistory(), new StubCallerIdentity(), authOptions, keys,
                    new RunnerStateLog(runners), sessions),
            };
        }
    }
}
