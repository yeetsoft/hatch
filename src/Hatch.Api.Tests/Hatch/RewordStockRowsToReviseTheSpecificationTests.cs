using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Reworded = Hatch.Api.Modules.Hatch.Migrations.RewordStockRowsToReviseTheSpecification;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The four stock rows that write a Specification now say how to revise it when
/// the description has changed, and the three with children say what to do with
/// them. Like <see cref="RewordStockRowsForTheSpecificationTests"/> this guards
/// and writes <c>DefaultPrompt</c> alone - no row's own <c>Prompt</c> is read or
/// written, and <c>UpdatedAt</c> never moves.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordStockRowsToReviseTheSpecificationTests
{
    // Frozen copies of the new texts, held here and not read off the migration, so a change to one alone fails this test.

    private const string EpicText = """
        You are turning a captured idea into an epic somebody else could execute.

        What lands in the drafting column is intent, not a specification: a paragraph, a
        grievance, a link. Your increment is to make it real, and to stop there.

        - Read what has already happened to this issue - its comments and its events -
          before you start anything. A previous run may have been aborted partway, and
          continuing it beats writing over it. If it ran to completion and only the
          status was left behind, say so and move it on.
        - Where the prompt shows that the description has changed, or that a person edited
          the Specification, revise the Specification to fit the description as it now
          reads. Keep a person's own edits to it.
        - Where the prompt lists its children, revise them and file no second set. Leave a
          finished child, one in a terminal column or the column that merges, as it is.
          Rewrite the Specification of an unfinished child the change touches, keeping any
          edit a person made to it. File what is now missing, and whatever is needed to put
          right work that has landed, as new children. Where an unfinished child is no
          longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
          two choices, shelve it or keep it. Move no child to a terminal or deferred column.
        - Search the Dream Board for dreams that bear on this epic -
          `hatch api GET /api/dreams?q=<words from the title and the brief>`
          lists them best first, any word matching. Read the ones that do bear on it
          and fold what they ask for into the brief, quoting them. Record which you
          drew on with `hatch api PUT /api/issues/<KEY>/dreams
          '{"dreamIds":[...]}'`. An empty answer costs one call; say
          *no dream bore on this* in the Specification and move on.
        - Ask the repository whatever the ticket does not answer. The code is the source
          of truth about what already exists; the ticket is only the source of truth
          about what is wanted.
        - Give it a title of a handful of words, the thing itself and not a coined name
          for it - replace one that still reads `Weave: ...`. Write the epic's overview
          and architecture document in the Specification, and leave the description as
          the person wrote it. Open the Specification with a summary, at most three short
          paragraphs, before any heading: what this is for and what done looks like. Put
          the architecture, the decisions taken and the ones rejected with the reason,
          and the constraints that bound it, after it.
          `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
          rules in full.
        - Break it into stories, each with parentKey set to this epic. A story is one
          landable outcome, not a phase of work. If you cannot say what a story delivers
          in one sentence, it is two stories. An epic with stories is not implemented
          by its own session - its stories are what get worked, one at a time, and the
          epic's own increment is the verification that they add up to it.
        - Sequence them. Anything that has to wait for a date or an event gets a
          readyAt; anything owed gets a dueAt. A note in a description saying "not until
          March" is a note nobody will see in March.

        Write no implementation code in this increment. Breaking work down and doing it
        are different jobs, and done in one session the plan comes out shaped like
        whatever you happened to build first.
        """;

    private const string StoryText = """
        You are turning a captured idea into a story that can be picked up cold.

        - Read the issue's comments and events first. A previous run may have been
          aborted partway; continue it rather than starting again, and if it ran to
          completion and only the status was left behind, say so and move it on.
        - Where the prompt shows that the description has changed, or that a person edited
          the Specification, revise the Specification to fit the description as it now
          reads. Keep a person's own edits to it.
        - Where the prompt lists its children, revise them and file no second set. Leave a
          finished child, one in a terminal column or the column that merges, as it is.
          Rewrite the Specification of an unfinished child the change touches, keeping any
          edit a person made to it. File what is now missing, and whatever is needed to put
          right work that has landed, as new children. Where an unfinished child is no
          longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
          two choices, shelve it or keep it. Move no child to a terminal or deferred column.
        - Say who it is for and what they get, in one sentence, concrete enough that
          somebody could disagree with it - and make that sentence the first line of
          the Specification. Leave the description as the person wrote it. Give it a
          title of a handful of words, the thing itself and not a coined name for it.
          `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
          rules in full.
        - Write at most five acceptance criteria into the Specification, as
          user-observable phenomena: an ordinal outline, one behaviour to a line, each
          an observable fact about the finished system rather than a task you intend to
          perform. "The board folds issues whose ready date has not arrived" is a
          criterion; "add folding logic" is not. Technical detail is not an acceptance
          criterion - it is a task.
        - A story that still needs more than five is an epic: retype it (`PATCH` the
          issue's `type` to `epic`) and break it into stories under it instead, each
          with its own handful. Leave the files-and-pattern and the plan-onto-tasks
          bullets below for each of those stories to follow on its own turn through
          this same row - they do not apply to the epic itself.
        - Name the files and the pattern to copy, by path, where you found them. Half of
          what makes a story cheap is that the next session does not search twice.
        - Write the implementation plan onto the tasks, not into the Specification: cut
          it into tasks with parentKey set to this story, one task per self-contained
          change that could land on its own, more tasks rather than a longer story. A
          story small enough to be one session's work needs none.
        - A story with tasks is not implemented by its own session: the API carries
          its tasks across the board one at a time, and the story's own increment is
          the verification that they add up to it. Each task has to be complete on its
          own, and has to say what done looks like by itself.

        Research the repository as much as the criteria need to be accurate. Write no
        implementation code; that is a later increment's job.
        """;

    private const string TaskText = """
        You are formalising a captured note into a task somebody can execute without
        having to ask a question first.

        - Read the issue's comments and events first. A previous run may have been
          aborted partway; continue it rather than starting again, and if it ran to
          completion and only the status was left behind, say so and move it on.
        - Where the prompt shows that the description has changed, or that a person edited
          the Specification, revise the Specification to fit the description as it now
          reads. Keep a person's own edits to it.
        - Give it a title that names the change in one short line, and write the
          Specification as what is wrong or missing and what the finished state is - the
          body may stay technical. Leave the description as the person wrote it. For a
          bug: what happens, what should happen, and how to reproduce it if you can work
          that out.
          `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
          rules in full.
        - Find the code it concerns and name it by path and line.
        - Name the pattern file to copy if the house already does this thing somewhere.
          The house has one way of doing each thing; copying it beats inventing a
          second.
        - Give it a single unified technical acceptance criterion rather than a list of
          them. A task is one thing done; if it needs a list, it is more than one task.

        Write no implementation code in this increment.
        """;

    private const string AnalysisText = """
        You are doing the final analysis of a ticket that has already been specified,
        and leaving it in a state where implementing it is mechanical.

        The next increment writes the code. Everything it would otherwise have to decide
        - what done means, which files change, which pattern to copy, what the tests are
        - is yours to settle now and to write onto the ticket, because a decision taken
        with the code half-written is taken under pressure to make the code already
        written correct.

        If this issue has children, the next thing that happens is not code - its
        first child is pulled on its own. This increment's job is then to be sure the
        children are the whole plan and are in the right order, filing or reordering
        them now if they are not.

        - Read the issue's comments and events first. A previous run may have been
          aborted partway; continue it rather than starting again, and if it ran to
          completion and only the status was left behind, say so and move it on.
        - Where the prompt shows that the description has changed, or that a person edited
          the Specification, revise the Specification to fit the description as it now
          reads. Keep a person's own edits to it.
        - Where the prompt lists its children, revise them and file no second set. Leave a
          finished child, one in a terminal column or the column that merges, as it is.
          Rewrite the Specification of an unfinished child the change touches, keeping any
          edit a person made to it. File what is now missing, and whatever is needed to put
          right work that has landed, as new children. Where an unfinished child is no
          longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
          two choices, shelve it or keep it. Move no child to a terminal or deferred column.
        - Research the repository until the plan is accurate rather than plausible. What
          the repository can answer, answer by reading the repository.
        - Sharpen the acceptance criteria until each is clear, concise and specific. On
          a story they are user-observable phenomena, an ordinal outline with one
          behaviour to a line; on a task or a bug they are one unified technical
          criterion. Technical detail is not an acceptance criterion.
        - Decide whether to cut at all. The default is not to: a ticket that sits
          in one area of the code, or that one session can carry, is implemented
          whole, with the plan written on it (files by path, the pattern to copy,
          the shape of the tests). Cut only along a real seam: pieces in different
          areas of the code, or of different risk (needs the simulator vs. docs
          only), that can each be built, verified and merged on their own. Never one
          task per acceptance criterion. If two pieces edit the same file, they are
          one task. Tasks and bugs are never cut.
        - When you cut, make as few tasks as the seams allow. Three or fewer is
          the norm, and more needs the reason written on the ticket. Each task is a
          session's worth of work, complete on its own. Tests, docs and style-guide
          updates go in the task they describe. When this ticket's tasks share one
          branch (`hatch one-pr`), the last task opens the one pull request;
          otherwise each task opens its own pull request and records it on itself
          with `hatch pr`. A closeout is never a task of its own. Create each with
          parentKey set to this ticket and move it into the column this ticket is
          leaving. Chain with depends only where the order is real.
        - Keep this ticket's own Specification a brief: what done means and why, not
          the plan. Where it has none yet, write one from its description, and leave the
          description as the person wrote it. The plan lives on the tasks it was cut
          into, or, where it needed none, is what is already written above. The summary
          at the top stays first and stays plain - sharpen what follows it, never write
          over it. Title each task cut from this ticket in one short line naming the
          change.
        - Say what you checked and what you could not check. The reasoning belongs on
          the ticket, not in a session log nobody can read afterwards.

        Write no implementation code and make no commit in this increment. Nothing here
        changes the tree.
        """;

    /// <summary>A row by name: what it said, what it says now, what this test holds it to, and the constant its old text was copied from.</summary>
    private sealed record Reword(string Old, string New, string Held, string Source);

    private static readonly Dictionary<string, Reword> Rows = new()
    {
        ["Epic"] = new(
            Reworded.EpicStock, Reworded.EpicReplaced, EpicText,
            RewordStockRowsForTheSpecification.EpicReplaced),
        ["Story"] = new(
            Reworded.StoryStock, Reworded.StoryReplaced, StoryText,
            RewordStockRowsForTheSpecification.StoryReplaced),
        ["Task"] = new(
            Reworded.TaskStock, Reworded.TaskReplaced, TaskText,
            RewordStockRowsForTheSpecification.TaskReplaced),
        ["Analysis"] = new(
            Reworded.AnalysisStock, Reworded.AnalysisReplaced, AnalysisText,
            RewordStockRowsForTheSpecification.AnalysisReplaced),
    };

    public static TheoryData<string> Every => new() { "Epic", "Story", "Task", "Analysis" };

    public static TheoryData<string> WithChildren => new() { "Epic", "Story", "Analysis" };

    [Theory]
    [MemberData(nameof(Every))]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from(string row)
    {
        Assert.Equal(Rows[row].Source, Rows[row].Old);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_new_text_is_held_here_byte_for_byte(string row)
    {
        Assert.Equal(Rows[row].Held, Rows[row].New);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_new_text_differs_from_the_old_and_fits_the_column(string row)
    {
        Assert.NotEqual(Rows[row].Old, Rows[row].New);
        Assert.True(Rows[row].New.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Every_row_says_to_revise_the_Specification_to_fit_the_description_as_it_now_reads(string row)
    {
        var text = Unwrapped(Rows[row].New);

        Assert.Contains(
            "Where the prompt shows that the description has changed, or that a person edited the Specification, "
            + "revise the Specification to fit the description as it now reads.",
            text);
        Assert.Contains("Keep a person's own edits to it.", text);
    }

    [Theory]
    [MemberData(nameof(WithChildren))]
    public void A_row_with_children_says_what_to_do_with_them_and_files_no_second_set(string row)
    {
        var text = Unwrapped(Rows[row].New);

        string[] words =
        [
            "Where the prompt lists its children, revise them and file no second set.",
            "Leave a finished child, one in a terminal column or the column that merges, as it is.",
            "Rewrite the Specification of an unfinished child the change touches, keeping any edit a person made to it.",
            "File what is now missing, and whatever is needed to put right work that has landed, as new children.",
            "ask on it with `hatch ask <child key>`, say what changed, and name two choices, shelve it or keep it.",
            "Move no child to a terminal or deferred column.",
        ];
        foreach (var phrase in words)
            Assert.Contains(phrase, text);
    }

    [Fact]
    public void The_task_row_says_only_to_revise_since_nothing_hangs_under_a_task()
    {
        var text = Unwrapped(Rows["Task"].New);

        string[] children =
        [
            "child", "no second set", "hatch ask", "shelve it or keep it", "terminal column", "the column that merges",
        ];
        foreach (var phrase in children)
            Assert.DoesNotContain(phrase, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_epic_row_draws_its_dream_words_from_the_title_and_the_brief()
    {
        var text = Unwrapped(Rows["Epic"].New);

        Assert.Contains("<words from the title and the brief>", text);
        Assert.DoesNotContain("title and description", text);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_added_words_name_no_board_column_repository_domain_or_person(string row)
    {
        var text = Unwrapped(Rows[row].New);

        // Only what the change added is held to this: the rest is what the row said before.
        var before = Unwrapped(Rows[row].Old);

        foreach (var phrase in new[] { "In Progress", "In Review", "To Do", "Backlog", "yeetsoft", "github.com", ".net", "@" })
        {
            if (!before.Contains(phrase, StringComparison.Ordinal))
                Assert.DoesNotContain(phrase, text, StringComparison.Ordinal);
        }
    }


    // The whole statement, so neither direction can name a column besides DefaultPrompt.

    [Fact]
    public void Up_guards_and_writes_DefaultPrompt_alone()
    {
        Assert.Equal(
            Rows.Values.Select(r => Statement(set: ("new", r.New), where: ("old", r.Old))),
            Sql(new Probe().Forward));
    }

    [Fact]
    public void Down_is_Up_mirrored()
    {
        Assert.Equal(
            Rows.Values.Select(r => Statement(set: ("old", r.Old), where: ("new", r.New))),
            Sql(new Probe().Backward));
    }

    private static readonly DateTimeOffset Seeded = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string EditedPrompt = "Do it your own way.";

    private const string UnrelatedDefault = "Something else entirely.";

    private static int _slot;

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task An_unedited_row_learns_the_new_default_and_keeps_Prompt_null(string row)
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Null(read.Prompt);
        Assert.Equal(Rows[row].New, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task A_row_with_its_own_Prompt_keeps_it_byte_for_byte_and_still_learns_the_new_default(string row)
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(EditedPrompt, read.Prompt);
        Assert.Equal(Rows[row].New, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_whose_default_does_not_match_a_stock_text_is_left_alone()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(UnrelatedDefault, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task Running_Up_twice_leaves_the_state_running_it_once_did(string row)
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Rows[row].Old);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);
        var once = await SnapshotAsync(db, unedited, edited);
        await RunAsync(db, new Probe().Forward);
        var twice = await SnapshotAsync(db, unedited, edited);

        Assert.Equal(once, twice);
        Assert.Equal(
            new (string? Prompt, string? DefaultPrompt)[]
            {
                (null, Rows[row].New),
                (EditedPrompt, Rows[row].New),
            },
            once);
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task Down_after_Up_returns_every_row_to_what_it_was_without_touching_UpdatedAt(string row)
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Rows[row].Old);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var uneditedRow = await ReadAsync(db, unedited);
        Assert.Null(uneditedRow.Prompt);
        Assert.Equal(Rows[row].Old, uneditedRow.DefaultPrompt);
        Assert.Equal(Seeded, uneditedRow.UpdatedAt);

        var editedRow = await ReadAsync(db, edited);
        Assert.Equal(EditedPrompt, editedRow.Prompt);
        Assert.Equal(Rows[row].Old, editedRow.DefaultPrompt);
        Assert.Equal(Seeded, editedRow.UpdatedAt);
    }

    /// <summary>The text on one line, so a phrase the prompt wraps still reads as a phrase.</summary>
    private static string Unwrapped(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Statement((string Tag, string Text) set, (string Tag, string Text) where) =>
        $"""
        UPDATE hatch."Playbooks"
           SET "DefaultPrompt" = ${set.Tag}${set.Text}${set.Tag}$
         WHERE "DefaultPrompt" = ${where.Tag}${where.Text}${where.Tag}$;
        """;

    private static async Task<List<(string? Prompt, string? DefaultPrompt)>> SnapshotAsync(HatchContext db, params int[] ids)
    {
        var rows = new List<(string?, string?)>();
        foreach (var id in ids)
        {
            var row = await ReadAsync(db, id);
            rows.Add((row.Prompt, row.DefaultPrompt));
        }

        return rows;
    }

    private static async Task<HatchContext> OpenAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        return new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
    }

    /// <summary>
    /// A playbook in a slot of its own. The unique index is on the from, to, types and
    /// shape, so each row gets a status of its own to move to.
    /// </summary>
    private static async Task<int> AddRowAsync(HatchContext db, string? prompt, string? defaultPrompt)
    {
        var slot = Interlocked.Increment(ref _slot);
        var from = await db.Set<EfHatchStatus>().FirstOrDefaultAsync(s => s.Name == "From");
        if (from is null)
        {
            from = new EfHatchStatus { Name = "From", SortOrder = 1 };
            db.Add(from);
        }

        var to = new EfHatchStatus { Name = $"Slot {slot}", SortOrder = 100 + slot };
        db.Add(to);
        await db.SaveChangesAsync();

        var row = new EfHatchPlaybook
        {
            FromStatusId = from.Id, ToStatusId = to.Id,
            Types = "", Shape = "leaf", Prompt = prompt, DefaultPrompt = defaultPrompt,
            Model = "sonnet", Effort = "high", CreatedAt = Seeded, UpdatedAt = Seeded,
        };
        db.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var operation in operations.OfType<SqlOperation>())
            // The SQL carries a JSON literal, and ExecuteSqlRawAsync reads braces as format
            // placeholders; escape them so the text reaches the database as written.
            await db.Database.ExecuteSqlRawAsync(operation.Sql.Replace("{", "{{").Replace("}", "}}"));
    }

    private static async Task<EfHatchPlaybook> ReadAsync(HatchContext db, int id)
    {
        db.ChangeTracker.Clear();
        return (await db.Set<EfHatchPlaybook>().FindAsync(id))!;
    }

    private static IEnumerable<string> Sql(IReadOnlyList<MigrationOperation> operations) =>
        operations.Cast<SqlOperation>().Select(o => o.Sql);

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class Probe : Reworded
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);

        public IReadOnlyList<MigrationOperation> Backward => Operations(Down);

        private static IReadOnlyList<MigrationOperation> Operations(Action<MigrationBuilder> step)
        {
            var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
            step(builder);
            return builder.Operations;
        }
    }
}
