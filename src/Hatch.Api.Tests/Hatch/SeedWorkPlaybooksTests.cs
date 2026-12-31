using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The work playbooks are seeded once: the breakdown row, where a board has a story
/// breakdown row to take its model from, and a copy of each story build or review row
/// that no row covers work for, in the shape only it covers. Nothing is taken back that
/// somebody has written.
/// </summary>
public class SeedWorkPlaybooksTests
{
    /// <summary>
    /// This test's own copy of the stock text, on purpose. A migration is frozen
    /// text: an edit to it that forgets the row's guard would fail a rollback,
    /// and an edit here that forgets the migration fails this instead.
    /// </summary>
    private const string Expected = """
        You are turning a captured idea into a work ticket that can be picked up cold, and
        deciding for yourself whether it is built in one go or broken into smaller work
        tickets. No person chooses for you.

        - Read the issue's comments and events first. A previous run may have been
          aborted partway; continue it rather than starting again, and if it ran to
          completion and only the status was left behind, say so and move it on.
        - Where the prompt shows that the description has changed, or that a person edited
          the Specification, revise the Specification to fit the description as it now
          reads. Keep a person's own edits to it.
        - Where the Specification carries a `## Design` section, a design session wrote it
          before you. Keep it word for word and work from it. Give each child the part of the
          design it is for, and the links to its pictures, `![name](/api/images/<id>)`, in the
          child's own Specification. Do not redraw what it drew.
        - Where the prompt lists its children, revise them and file no second set. Leave a
          finished child, one in a terminal column or the column that merges, as it is.
          Rewrite the Specification of an unfinished child the change touches, keeping any
          edit a person made to it. File what is now missing, and whatever is needed to put
          right work that has landed, as new children. Where an unfinished child is no
          longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
          two choices, shelve it or keep it. Move no child to a terminal or deferred column.
        - Say who it is for and what they get, in one sentence, concrete enough that
          somebody could disagree with it - and make that sentence the first line of
          the Specification. Leave the description as the person wrote it.
        - Keep to the title's level, which the prompt names. At `rewrite`, or where the
          prompt says the board made the title up, give it a title of a handful of words,
          the thing itself and not a coined name for it. At `tidy`, fix its spelling,
          grammar and length and leave it recognisably as written. At `locked`, leave it.
          Where the prompt names no level, read `titleLevel` and `titleStandIn` on
          `hatch api GET /api/issues/<KEY>`.
        - Choose first, before you write anything else, by asking one question: is this well
          defined and tightly scoped enough to build in one go? One go is the default. It is
          ready when one session can carry and test it, five acceptance criteria or fewer say
          it is done, and no open question would change what is built. Break it down only
          along a real seam, into pieces that can each land alone. Never one piece per
          criterion, and never a single child: one child alone is no breakdown.
        - Built in one go: write at most five acceptance criteria into the Specification,
          each a fact a user could observe about the finished system, or one technical
          criterion where the ticket is a fix or a change on the inside, with how to
          reproduce it where it is a bug. Technical detail is not a criterion. Name the files
          and the pattern to copy, by path, where you found them, so the next session does not
          search twice. File nothing under it.
        - Broken down: the Specification is a short summary, the acceptance criteria for the
          whole, the decisions taken and the order. The plan goes on the children, not into
          the Specification. File each child with `POST /api/issues`, `"type": "work"` and
          `parentKey` set to this ticket, and open its Specification with one sentence saying
          who gets what. A child need not be ready to build: it comes back through this same
          row on its own turn and is asked the same question.
        - Where a child goes, set by `statusId` on `POST /api/issues`. A child that is ready
          to build goes to the column this ticket is going to, which the end of the prompt
          names. A child that is not ready goes to the column this ticket stands in, which
          `hatch api GET /api/issues/<KEY>` gives as its `statusId`. Without a `statusId`, a
          key's ticket lands in the column where agents file, and skips its breakdown.
        - Give every child a category, `category` on the same call: `bug` where it puts
          right something that is wrong, `feature` where it adds something, `none` only where
          neither is true.
        - Where the prompt says this project lets a session pick, give each child you file a
          planning pick: `planningModel` on the `POST /api/issues` that files it, or
          `hatch pick <key> --planning <model>` on one already filed. Say why in one line of
          its Specification. `sonnet` with `planningEffort` `medium`
          (`--planning sonnet:medium`): trivial and already fully specified, such as a copy
          change, a rename or a flag that follows a pattern the Specification names.
          `sonnet`: clear and contained - one area of the code, a pattern to copy, no open
          question. No pick for anything else: dispatch, permissions, migrations, money,
          security, several areas at once or an open question. Never pick `haiku` or
          `fable` for planning. Where the prompt does not say so, or a pick is refused,
          file without one and carry on.
        - Give a coding pick to a child that is ready to build, and to no other. A key can
          lower a pick and never raise it, so an early guess on a child that is not ready
          would stick. Where the prompt says this project lets a session pick, and the code is
          not hard, set it with `codingModel` on the `POST /api/issues` that files the child,
          or `hatch pick <key> --coding <model>`, and say why in one line of its
          Specification. `haiku`: the child names every file and what changes in it, the
          change is mechanical and the tests are named. `sonnet`: the ordinary case. Add an
          effort (`<model>:<effort>`) only where the case is plainly small. A hard child gets
          no pick, and its Specification says it needs `opus` or more, for a person to raise.
          Never pick `fable`. Where the prompt does not say so, or a pick is refused, file
          without one and carry on.
        - Leave no question for a later session. Never write into a Specification that it
          should ask. Where the answer would change what gets built, ask now with `hatch ask`
          and stop. Where it would not, such as a fact to look up, a file or a sign-in this
          runner lacks, or a check on a device, plan the rest to land without it and file that
          part as its own work ticket: beside this ticket, with the same parent, where it is
          built in one go, and under it where it is broken down. Where only a person can do
          it, file it with `"humanWork":"human"` and a `humanNote` that says what to do.
        - Where this ticket has no parent, search the Dream Board for dreams that bear on it -
          `hatch api GET /api/dreams?q=<words from the title and the brief>`
          lists them best first, any word matching. Read the ones that do bear on it
          and fold what they ask for into the brief, quoting them. Record which you
          drew on with `hatch api PUT /api/issues/<KEY>/dreams
          '{"dreamIds":[...]}'`. An empty answer costs one call; say
          *no dream bore on this* in the Specification and move on.
        - Sequence the children. Anything that has to wait for a date or an event gets a
          readyAt; anything owed gets a dueAt. A note in a description saying "not until
          March" is a note nobody will see in March. Work that has to land in order says so
          with `hatch depends <waiting> <waited-on>`, one call per edge: filing children in
          order is not saying they are ordered.

        Research the repository as much as the criteria need to be accurate. Write no
        implementation code; that is a later increment's job.
        """;

    [Fact]
    public void The_migration_seeds_the_text_this_test_holds()
    {
        Assert.Equal(Expected, SeedWorkPlaybooks.Stock);
        Assert.Contains($"$prompt${Expected}$prompt$", Sql(Probe.Forward));
        Assert.Contains($"$prompt${Expected}$prompt$", Sql(Probe.Backward));
        Assert.True(Expected.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_text_names_no_board_repository_domain_or_person()
    {
        Assert.DoesNotContain("http", Expected);
        Assert.DoesNotContain("github", Expected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".com", Expected);
        Assert.DoesNotContain(".net", Expected);
        Assert.DoesNotContain("issues.md", Expected);
        Assert.DoesNotMatch(@"\b[A-Z]{2,}-\d+\b", Expected);
    }

    [Fact]
    public void The_text_makes_the_choice_first_and_keeps_one_go_as_the_default()
    {
        var text = OneLine(Expected);

        Assert.Contains("is this well defined and tightly scoped enough to build in one go? One go is the default", text);
        Assert.Contains("five acceptance criteria or fewer", text);
        Assert.Contains("no open question would change what is built", text);
        Assert.Contains("along a real seam", text);
        Assert.Contains("Never one piece per criterion, and never a single child", text);
        Assert.Contains("File nothing under it", text);
        Assert.Contains("`\"type\": \"work\"`", text);
        Assert.Contains("comes back through this same row", text);
    }

    [Fact]
    public void The_text_says_where_a_child_goes_and_what_it_carries()
    {
        var text = OneLine(Expected);

        Assert.Contains("`statusId` on `POST /api/issues`", text);
        Assert.Contains("goes to the column this ticket is going to", text);
        Assert.Contains("goes to the column this ticket stands in", text);
        Assert.Contains("lands in the column where agents file, and skips its breakdown", text);
        Assert.Contains("`bug` where it puts right something that is wrong, `feature` where it adds something, `none` only where neither is true", text);
        Assert.Contains("Give a coding pick to a child that is ready to build, and to no other", text);
        Assert.Contains("`codingModel`", text);
        Assert.Contains("A hard child gets no pick", text);
        Assert.Contains("beside this ticket, with the same parent, where it is built in one go, and under it where it is broken down", text);
    }

    [Fact]
    public void The_text_keeps_the_earlier_run_the_design_and_the_epic_rows_planning_aids()
    {
        var text = OneLine(Expected);

        Assert.Contains("Read the issue's comments and events first", text);
        Assert.Contains("the description has changed", text);
        Assert.Contains("`## Design` section", text);
        Assert.Contains("Where the prompt lists its children, revise them and file no second set", text);
        Assert.Contains("make that sentence the first line of the Specification", text);
        Assert.Contains("`titleLevel` and `titleStandIn`", text);
        Assert.Contains("a planning pick", text);
        Assert.Contains("Where this ticket has no parent, search the Dream Board", text);
        Assert.Contains("readyAt", text);
        Assert.Contains("dueAt", text);
        Assert.Contains("`hatch depends <waiting> <waited-on>`", text);
        Assert.DoesNotContain("retype", text);
    }

    [Fact]
    public void It_seeds_the_default_prompt_and_leaves_the_operators_prompt_null()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("\"Prompt\", \"DefaultPrompt\"", sql);
        Assert.Contains($"'work', 'any', NULL, $prompt${Expected}$prompt$", sql);
        Assert.Contains("f.\"Name\" = 'Breakdown'", sql);
        Assert.Contains("t.\"Name\" = 'Backlog'", sql);
    }

    [Fact]
    public void The_guards_leave_out_the_special_rows_and_check_leaf_and_parent_apart()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("NOT (c.\"AnswersQuestions\" OR c.\"WorksOutChanges\" OR c.\"ShapesAmbition\" OR c.\"Designs\")", sql);
        Assert.Contains("NOT (p.\"AnswersQuestions\" OR p.\"WorksOutChanges\" OR p.\"ShapesAmbition\" OR p.\"Designs\")", sql);
        Assert.Contains("c.\"Shape\" IN ('any', 'leaf')", sql);
        Assert.Contains("c.\"Shape\" IN ('any', 'parent')", sql);
        Assert.Contains("DISTINCT ON", sql);
    }

    [Fact]
    public void Down_removes_only_rows_still_saying_what_this_migration_wrote()
    {
        var sql = Sql(Probe.Backward);

        Assert.Contains("p.\"Types\" = 'work'", sql);
        Assert.Contains("p.\"Prompt\" IS NULL", sql);
        Assert.Contains($"p.\"DefaultPrompt\" = $prompt${Expected}$prompt$", sql);
        Assert.Contains("s.\"DeniedTools\" IS NOT DISTINCT FROM p.\"DeniedTools\"", sql);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_stock_board_with_the_design_row_gains_the_breakdown_row_and_nothing_else()
    {
        await using var db = await OpenAsync();
        var board = await StockBoardAsync(db);

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToListAsync();
        Assert.Equal(StockRowCount + 1, rows.Count);

        var seeded = rows.Single(p => p.Types == "work");
        Assert.Equal(board.Breakdown.Id, seeded.FromStatusId);
        Assert.Equal(board.Backlog.Id, seeded.ToStatusId);
        Assert.Equal("any", seeded.Shape);
        Assert.Null(seeded.Prompt);
        Assert.Equal(Expected, seeded.DefaultPrompt);
        Assert.Equal("opus", seeded.Model);
        Assert.Equal("xhigh", seeded.Effort);
        Assert.False(seeded.IsCheck);
        Assert.Null(seeded.DeniedTools);

        // The design row sits on the same move with no type and does not count as covering work.
        var all = rows;
        Assert.Equal(seeded.Id, Dispatch.Match(all, board.Breakdown.Id, board.Backlog.Id, "work", false, 1)!.Id);
        Assert.Equal(seeded.Id, Dispatch.Match(all, board.Breakdown.Id, board.Backlog.Id, "work", true, 1)!.Id);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_narrowed_board_gains_the_breakdown_a_leaf_build_and_an_any_review_with_the_persons_words()
    {
        await using var db = await OpenAsync();
        var board = await NarrowedBoardAsync(db);

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToListAsync();
        Assert.Equal(NarrowedRowCount + 3, rows.Count);

        var breakdown = rows.Single(p => p.Types == "work" && p.FromStatusId == board.Breakdown.Id);
        Assert.Equal(Expected, breakdown.DefaultPrompt);
        Assert.Null(breakdown.Prompt);
        Assert.Equal("opus", breakdown.Model);
        Assert.Equal("high", breakdown.Effort);

        var build = rows.Single(p => p.Types == "work" && p.FromStatusId == board.InProgress.Id);
        Assert.Equal(board.InReview.Id, build.ToStatusId);
        Assert.Equal("leaf", build.Shape);
        Assert.Equal("Our build words.", build.Prompt);
        Assert.Equal("Build default.", build.DefaultPrompt);
        Assert.Equal("haiku", build.Model);
        Assert.Equal("low", build.Effort);
        Assert.Equal("llama", build.LocalModel);
        Assert.Equal(7, build.Budget);
        Assert.Equal(8, build.BriefLimit);
        Assert.Equal(9, build.QuietLimitSeconds);
        Assert.Equal(10, build.MaxRunSeconds);
        Assert.Equal("""["WebFetch"]""", build.DeniedTools);
        Assert.True(build.IsCheck);

        var review = rows.Single(p => p.Types == "work" && p.FromStatusId == board.InReview.Id);
        Assert.Equal(board.InReview.Id, review.ToStatusId);
        Assert.Equal("any", review.Shape);
        Assert.Equal("Our review words.", review.Prompt);
        Assert.Equal("opus", review.Model);

        // The analysis row names no type, so it already covers work and gets no copy.
        Assert.Equal(0, rows.Count(p => p.Types == "work" && p.FromStatusId == board.ToDo.Id));

        // A work ticket with no children is built and worked in review as a story is; one with children meets the closing check.
        var story = Dispatch.Match(rows, board.InProgress.Id, board.InReview.Id, "story", false, 1)!;
        var leaf = Dispatch.Match(rows, board.InProgress.Id, board.InReview.Id, "work", false, 1)!;
        Assert.Equal(build.Id, leaf.Id);
        Assert.Equal(story.Prompt, leaf.Prompt);
        Assert.Equal(story.Model, leaf.Model);

        var parent = Dispatch.Match(rows, board.InProgress.Id, board.InReview.Id, "work", true, 1)!;
        Assert.Equal("Closing check.", parent.DefaultPrompt);
        Assert.Equal("parent", parent.Shape);

        Assert.Equal(review.Id, Dispatch.Match(rows, board.InReview.Id, board.InReview.Id, "work", false, 1)!.Id);
        Assert.Equal(review.Id, Dispatch.Match(rows, board.InReview.Id, board.InReview.Id, "work", true, 1)!.Id);

        var work = Dispatch.Match(rows, board.Breakdown.Id, board.Backlog.Id, "work", false, 1)!;
        Assert.Equal(breakdown.Id, work.Id);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_board_with_no_story_rows_gains_none()
    {
        await using var db = await OpenAsync();
        var board = await StatusesAsync(db);
        db.AddRange(
            Row(board.Breakdown, board.Backlog, "", designs: true, model: "fable", effort: "max"),
            Row(board.Breakdown, board.Backlog, "epic"),
            Row(board.InProgress, board.InReview, "task,bug"),
            Row(board.InReview, board.InReview, "task,bug"));
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        Assert.Equal(4, await db.Set<EfHatchPlaybook>().CountAsync());
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Types == "work"));
    }

    [SkippableFact]
    public async Task On_a_real_database_a_row_already_covering_work_is_not_copied_over()
    {
        await using var db = await OpenAsync();
        var board = await NarrowedBoardAsync(db);
        // A person's own row for work, on the build move and on the breakdown move.
        db.AddRange(
            Row(board.InProgress, board.InReview, "work", prompt: "Ours, leaf."),
            Row(board.InReview, board.InReview, "story,work", prompt: "Ours, review."),
            Row(board.Breakdown, board.Backlog, "work", prompt: "Ours, breakdown."));
        await db.SaveChangesAsync();
        var before = await db.Set<EfHatchPlaybook>().CountAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        Assert.Equal(before, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    [SkippableFact]
    public async Task On_a_real_database_a_build_row_of_shape_any_is_copied_as_leaf_only_and_parent_only_where_that_is_the_gap()
    {
        await using var db = await OpenAsync();
        var board = await StatusesAsync(db);
        db.AddRange(
            Row(board.Breakdown, board.Backlog, "story"),
            // The build is any and the closing check is a person's own work row for leaves: only parent is open.
            Row(board.InProgress, board.InReview, "story", prompt: "Story build."),
            Row(board.InProgress, board.InReview, "work", shape: "leaf", prompt: "Own leaf."),
            // Nothing covers this move: both shapes are open, so the copy is any.
            Row(board.InReview, board.InReview, "story", prompt: "Story review."));
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().Where(p => p.Types == "work").ToListAsync();
        var build = rows.Single(p => p.FromStatusId == board.InProgress.Id && p.Prompt == "Story build.");
        Assert.Equal("parent", build.Shape);
        Assert.Equal("any", rows.Single(p => p.FromStatusId == board.InReview.Id).Shape);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_source_row_of_shape_leaf_is_never_copied_wider()
    {
        await using var db = await OpenAsync();
        var board = await StatusesAsync(db);
        db.AddRange(
            Row(board.Breakdown, board.Backlog, "story"),
            Row(board.InProgress, board.InReview, "story", shape: "leaf", prompt: "Leaf only."));
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var copy = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Types == "work" && p.FromStatusId == board.InProgress.Id);
        Assert.Equal("leaf", copy.Shape);
    }

    [SkippableFact]
    public async Task On_a_real_database_two_story_rows_on_one_move_give_one_copy_from_the_lowest_id()
    {
        await using var db = await OpenAsync();
        var board = await StatusesAsync(db);
        var first = Row(board.InProgress, board.InReview, "story", prompt: "First.");
        var second = Row(board.InProgress, board.InReview, "story,bug", prompt: "Second.", model: "opus");
        db.AddRange(Row(board.Breakdown, board.Backlog, "story"), first, second);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var copies = await db.Set<EfHatchPlaybook>().Where(p => p.Types == "work" && p.FromStatusId == board.InProgress.Id).ToListAsync();
        Assert.Equal("First.", Assert.Single(copies).Prompt);
        Assert.Equal("any", copies[0].Shape);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_row_for_another_project_does_not_cover_work_and_a_project_row_is_copied_for_its_project()
    {
        await using var db = await OpenAsync();
        var board = await StatusesAsync(db);
        var one = new EfHatchProject { Key = "ONE", Name = "One", CreatedAt = DateTimeOffset.UtcNow };
        var two = new EfHatchProject { Key = "TWO", Name = "Two", CreatedAt = DateTimeOffset.UtcNow };
        db.AddRange(one, two);
        await db.SaveChangesAsync();

        var storyOfOne = Row(board.InProgress, board.InReview, "story", prompt: "One's build.");
        storyOfOne.ProjectId = one.Id;
        var workOfTwo = Row(board.InProgress, board.InReview, "work", prompt: "Two's work.");
        workOfTwo.ProjectId = two.Id;
        var typelessForOne = Row(board.InReview, board.InReview, "", prompt: "Review for one.");
        typelessForOne.ProjectId = one.Id;
        var storyReview = Row(board.InReview, board.InReview, "story", prompt: "Story review.");
        storyReview.ProjectId = one.Id;
        db.AddRange(Row(board.Breakdown, board.Backlog, "story"), storyOfOne, workOfTwo, typelessForOne, storyReview);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var copies = await db.Set<EfHatchPlaybook>().Where(p => p.Types == "work" && p.FromStatusId != board.Breakdown.Id && p.Prompt != "Two's work.").ToListAsync();
        // Two's work row covers two only, so one's build still gains a copy, for one.
        var build = Assert.Single(copies, p => p.FromStatusId == board.InProgress.Id);
        Assert.Equal(one.Id, build.ProjectId);
        Assert.Equal("One's build.", build.Prompt);
        // A typeless row of one's own covers one's review.
        Assert.DoesNotContain(copies, p => p.FromStatusId == board.InReview.Id);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_second_run_adds_none()
    {
        await using var db = await OpenAsync();
        await NarrowedBoardAsync(db);

        await RunAsync(db, Probe.Forward);
        var after = await db.Set<EfHatchPlaybook>().CountAsync();
        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        Assert.Equal(after, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    [SkippableFact]
    public async Task On_a_real_database_down_keeps_an_edited_row_and_removes_one_still_saying_the_stock_text()
    {
        await using var db = await OpenAsync();
        var board = await NarrowedBoardAsync(db);
        var before = await db.Set<EfHatchPlaybook>().CountAsync();

        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        var seeded = await db.Set<EfHatchPlaybook>().Where(p => p.Types == "work").ToListAsync();
        Assert.Equal(3, seeded.Count);

        // The person edits the breakdown row's own words and the build copy's model.
        seeded.Single(p => p.FromStatusId == board.Breakdown.Id).Prompt = "Our own breakdown.";
        seeded.Single(p => p.FromStatusId == board.InProgress.Id).Model = "opus";
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Backward);

        db.ChangeTracker.Clear();
        var left = await db.Set<EfHatchPlaybook>().Where(p => p.Types == "work").ToListAsync();
        Assert.Equal(2, left.Count);
        Assert.Equal(before + 2, await db.Set<EfHatchPlaybook>().CountAsync());
        Assert.DoesNotContain(left, p => p.FromStatusId == board.InReview.Id);

        // Put both back as seeded: they go.
        foreach (var row in left)
        {
            if (row.FromStatusId == board.Breakdown.Id) row.Prompt = null;
            else row.Model = "haiku";
        }
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);

        db.ChangeTracker.Clear();
        Assert.Equal(before, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    private const int StockRowCount = 8;
    private const int NarrowedRowCount = 6;

    private sealed record Board(
        EfHatchStatus Breakdown, EfHatchStatus Backlog, EfHatchStatus ToDo, EfHatchStatus InProgress,
        EfHatchStatus InReview, EfHatchStatus Approved, EfHatchStatus Done);

    private static async Task<HatchContext> OpenAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        return new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
    }

    /// <summary>The stock layout: a protected column and a deferred one stand right of review.</summary>
    private static async Task<Board> StatusesAsync(HatchContext db)
    {
        var board = new Board(
            new EfHatchStatus { Name = "Breakdown", SortOrder = 20 },
            new EfHatchStatus { Name = "Backlog", SortOrder = 30 },
            new EfHatchStatus { Name = "To Do", SortOrder = 40 },
            new EfHatchStatus { Name = "In Progress", SortOrder = 50, IsImplementation = true },
            new EfHatchStatus { Name = "In Review", SortOrder = 60 },
            new EfHatchStatus { Name = "Approved", SortOrder = 70, IsProtected = true },
            new EfHatchStatus { Name = "Done", SortOrder = 80, IsTerminal = true });
        db.AddRange(board.Breakdown, board.Backlog, board.ToDo, board.InProgress, board.InReview, board.Approved, board.Done,
            new EfHatchStatus { Name = "Deferred", SortOrder = 90, IsDeferred = true });
        await db.SaveChangesAsync();
        return board;
    }

    /// <summary>What a new board seeds: eight rows, and none of them names a type but the breakdown ones.</summary>
    private static async Task<Board> StockBoardAsync(HatchContext db)
    {
        var board = await StatusesAsync(db);
        db.AddRange(
            Row(board.Breakdown, board.Backlog, "", designs: true, model: "fable", effort: "max"),
            Row(board.Breakdown, board.Backlog, "epic"),
            Row(board.Breakdown, board.Backlog, "story,bug"),
            Row(board.Breakdown, board.Backlog, "task"),
            Row(board.ToDo, board.InProgress, ""),
            Row(board.InProgress, board.InReview, "", shape: "leaf"),
            Row(board.InProgress, board.InReview, "", shape: "parent"),
            Row(board.InReview, board.InReview, ""));
        await db.SaveChangesAsync();
        return board;
    }

    /// <summary>
    /// A board a person narrowed to story, task and bug, with a closing check of shape parent
    /// that names no type, and wording and limits of their own.
    /// </summary>
    private static async Task<Board> NarrowedBoardAsync(HatchContext db)
    {
        var board = await StatusesAsync(db);
        var build = Row(board.InProgress, board.InReview, "story,task,bug", prompt: "Our build words.", model: "haiku", effort: "low");
        build.DefaultPrompt = "Build default.";
        build.LocalModel = "llama";
        build.Budget = 7;
        build.BriefLimit = 8;
        build.QuietLimitSeconds = 9;
        build.MaxRunSeconds = 10;
        build.DeniedTools = """["WebFetch"]""";
        build.IsCheck = true;
        var closing = Row(board.InProgress, board.InReview, "", shape: "parent");
        closing.DefaultPrompt = "Closing check.";
        db.AddRange(
            Row(board.Breakdown, board.Backlog, "", designs: true, model: "fable", effort: "max"),
            Row(board.Breakdown, board.Backlog, "story,task,bug", model: "opus", effort: "high"),
            Row(board.ToDo, board.InProgress, ""),
            build,
            closing,
            Row(board.InReview, board.InReview, "story,task,bug", prompt: "Our review words."));
        await db.SaveChangesAsync();
        return board;
    }

    private static EfHatchPlaybook Row(
        EfHatchStatus from, EfHatchStatus to, string types, string shape = "any", string? prompt = "A person's words.",
        string model = "opus", string effort = "xhigh", bool designs = false) => new()
    {
        FromStatusId = from.Id,
        ToStatusId = to.Id,
        Types = types,
        Shape = shape,
        Prompt = prompt,
        Model = model,
        Effort = effort,
        Designs = designs,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private static string OneLine(string text) => Regex.Replace(text, @"\s+", " ");

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var sql in Sql(operations).Split("\u0000"))
            // ExecuteSqlRaw reads braces as format placeholders and a migration does not: the prompt has some.
            await db.Database.ExecuteSqlRawAsync(sql.Replace("{", "{{").Replace("}", "}}"));
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\u0000", operations.OfType<SqlOperation>().Select(o => o.Sql));

    private static SeedWorkPlaybooksProbe Probe => new();

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class SeedWorkPlaybooksProbe : SeedWorkPlaybooks
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);

        public IReadOnlyList<MigrationOperation> Backward => Operations(Down);

        private IReadOnlyList<MigrationOperation> Operations(Action<MigrationBuilder> step)
        {
            var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
            step(builder);
            return builder.Operations;
        }
    }
}
