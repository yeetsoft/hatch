using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The reflection row now reads a hypothesis from an issue's Specification and
/// files the block as the issue's text. Like
/// <see cref="RewordAmbitionShapingForNameTests"/> this guards and writes
/// <c>DefaultPrompt</c> alone - no row's own <c>Prompt</c> is read or written,
/// and <c>UpdatedAt</c> never moves.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordReflectionRowToReadTheSpecificationTests
{
    /// <summary>A frozen copy of the new text, held here and not read off the migration, so a change to one alone fails this test.</summary>
    private const string NewText = """
        You are reflecting on how this board has been run, not on any one ticket on it.

        - Read this ticket's own comments and events first. A previous run may have been
          aborted partway; continue it rather than starting again, and if it ran to
          completion and only the status was left behind, say so and move it on.
        - Read the window this ticket's own brief names - the thirty days before it was
          filed, where it names none. Read it through the folds, not the rows: spend by
          playbook, flow by column, the timeline, the queue, utilization, the activity
          trail, and which playbooks spoke in it.
        - Read the hypotheses earlier reflections filed. List the project's reflections
          with GET /api/issues?type=reflection&projectId=, this ticket's own
          project, leaving this ticket out. List each one's filed issues with
          GET /api/issues?filedFromKey=, and read every one whose Specification
          carries a "## Hypothesis" block. Report the verdict already commented on it.
          Where its read-after date has passed and it carries no verdict, measure it
          yourself: compare its metric over the baseline window and the after window -
          the same length, ending on the read-after date - through the same folds the
          block names. Call it confirmed, refuted or unreadable (the metric is no longer
          produced, or the after window holds too little to say), and comment the
          verdict on the hypothesis issue.
        - Write the Specification as the report, in this shape and no other:
          Window; What ran and what it cost; Where the time went; Findings, each with
          its evidence; Recommendations, each either filed as an issue or written as an
          instruction for a person; Hypotheses read, each confirmed, refuted or
          unreadable with its numbers and its key, and written as "None" with the reason
          where the project has no earlier reflection or none of their hypotheses is
          due, never left out; Hypotheses filed, each as the block below; What
          reflection could not see. Leave the description as it is.
        - File every recommendation that is a change to make, and every hypothesis, as
          an issue with filedFromKey set to this reflection and no parent, in the
          project it reflects on - epic, story, task or bug, whichever its size calls
          for. An epic, with its stories under it, is filed the same way: only the top
          issue carries the link. Propose code changes only where that project's own
          repository is this one, told by the tree this session stands in rather than
          by name; otherwise write the finding as an instruction for a person.
        - File each hypothesis with a readyAt set to its read-after date, a dependency
          (hatch depends <hypothesis key> <key>) on the issue its Change line names, and
          this as the issue's text, which a key files as its Specification:

          ## Hypothesis
          - Metric: the fold and the series, named so it can be read again
          - Baseline: the window, from and to, and the value over it
          - Change: what is expected to move, and the key of the issue that carries it
          - Read after: the date, the same as its readyAt

          ## How to read it
          - Compare the metric above over the baseline window and the after window - the
            same length, ending on the read-after date - through the same folds.
          - Call it confirmed, refuted or unreadable (the metric is no longer produced,
            or the after window holds too little to say), and comment the verdict with
            the numbers.
          - Declare no code: this ticket measures, it does not implement.

          so the session that takes it on can measure it without the reflection.
        - A refuted hypothesis whose change landed as code gets an issue filed with
          filedFromKey set to the hypothesis to revert or amend it, where that project's
          own repository is this one, and an instruction for a person where it is not.
        - Where the project reflected on binds no repository at all, say so under "What
          reflection could not see" as an instrumentation request, rather than filing
          work against code nobody can reach. Where an instrumentation gap lies in the
          tracker itself rather than in that project's own repository - something the
          tracker does not record or expose - name it under "What reflection could not
          see" as well, and also file it as an issue, with filedFromKey set to this
          reflection and no parent, in the project that GET /api/projects flags
          with "bindsTracker": true, if the board has one. Where none is flagged, leave
          it in the report as prose.
        - Name no board, repository, domain or person: nothing said here may be true of
          only the installation this happens to run on.
        - You judge and you file; you never edit the tree. Once the report is written
          and its issues are filed, declare no code with hatch pr <key> --none
          "<reason>", naming the report as the reason, and move this ticket to the
          column named at the end of this prompt.
        """;

    [Fact]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from()
    {
        Assert.Equal(RewordStockRowsForTheSpecification.ReflectionReplaced, RewordReflectionRowToReadTheSpecification.Stock);
    }

    [Fact]
    public void The_new_text_is_held_here_byte_for_byte()
    {
        Assert.Equal(NewText, RewordReflectionRowToReadTheSpecification.Replaced);
    }

    [Fact]
    public void The_new_text_reads_the_Specification_and_files_the_block_as_the_issues_text()
    {
        var replaced = RewordReflectionRowToReadTheSpecification.Replaced;

        Assert.Contains("whose Specification\n  carries a \"## Hypothesis\" block", replaced);
        Assert.Contains("this as the issue's text, which a key files as its Specification:", replaced);
    }

    [Fact]
    public void The_new_text_names_the_description_only_to_leave_it_alone()
    {
        var replaced = RewordReflectionRowToReadTheSpecification.Replaced;

        Assert.Single(Regex.Matches(replaced, "description", RegexOptions.IgnoreCase));
        Assert.Contains("Leave the description as it is.", replaced);
    }

    [Fact]
    public void The_new_text_fits_the_column()
    {
        var replaced = RewordReflectionRowToReadTheSpecification.Replaced;

        Assert.True(replaced.Length <= EfHatchPlaybook.MaxPromptLength);
        Assert.NotEqual(RewordReflectionRowToReadTheSpecification.Stock, replaced);
    }

    [Fact]
    public void Up_guards_and_writes_DefaultPrompt_alone()
    {
        var sql = Sql(new Probe().Forward);

        Assert.Contains($"WHERE \"DefaultPrompt\" = $old${RewordReflectionRowToReadTheSpecification.Stock}$old$", sql);
        Assert.Contains($"SET \"DefaultPrompt\" = $new${RewordReflectionRowToReadTheSpecification.Replaced}$new$", sql);

        Assert.DoesNotContain("\"Prompt\"", sql);
        Assert.DoesNotContain("UpdatedAt", sql);
        Assert.DoesNotContain("FromStatusId", sql);
        Assert.DoesNotContain("ToStatusId", sql);
        Assert.DoesNotContain("\"Types\"", sql);
        Assert.DoesNotContain("\"Shape\"", sql);
    }

    [Fact]
    public void Down_is_Up_mirrored()
    {
        var sql = string.Join("\0", new Probe().Backward.OfType<SqlOperation>().Select(o => o.Sql));

        Assert.Contains($"WHERE \"DefaultPrompt\" = $new${RewordReflectionRowToReadTheSpecification.Replaced}$new$", sql);
        Assert.Contains($"SET \"DefaultPrompt\" = $old${RewordReflectionRowToReadTheSpecification.Stock}$old$", sql);

        Assert.DoesNotContain("\"Prompt\"", sql);
        Assert.DoesNotContain("UpdatedAt", sql);
    }

    private static readonly DateTimeOffset Seeded = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string EditedPrompt = "Do it your own way.";

    private const string UnrelatedDefault = "Something else entirely.";

    private static int _slot;

    [SkippableFact]
    public async Task An_unedited_row_learns_the_new_default_and_keeps_Prompt_null()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: RewordReflectionRowToReadTheSpecification.Stock);

        await RunAsync(db, new Probe().Forward);

        var row = await ReadAsync(db, id);
        Assert.Null(row.Prompt);
        Assert.Equal(RewordReflectionRowToReadTheSpecification.Replaced, row.DefaultPrompt);
        Assert.Equal(Seeded, row.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_with_its_own_Prompt_keeps_it_byte_for_byte_and_still_learns_the_new_default()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: RewordReflectionRowToReadTheSpecification.Stock);

        await RunAsync(db, new Probe().Forward);

        var row = await ReadAsync(db, id);
        Assert.Equal(EditedPrompt, row.Prompt);
        Assert.Equal(RewordReflectionRowToReadTheSpecification.Replaced, row.DefaultPrompt);
        Assert.Equal(Seeded, row.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_whose_default_does_not_match_the_stock_text_is_left_alone()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);

        var row = await ReadAsync(db, id);
        Assert.Equal(UnrelatedDefault, row.DefaultPrompt);
        Assert.Equal(Seeded, row.UpdatedAt);
    }

    [SkippableFact]
    public async Task Running_Up_twice_leaves_the_state_running_it_once_did()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: RewordReflectionRowToReadTheSpecification.Stock);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: RewordReflectionRowToReadTheSpecification.Stock);
        var unrelated = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);
        var once = await SnapshotAsync(db, unedited, edited, unrelated);
        await RunAsync(db, new Probe().Forward);
        var twice = await SnapshotAsync(db, unedited, edited, unrelated);

        Assert.Equal(once, twice);
        Assert.Equal(
            new (string? Prompt, string? DefaultPrompt)[]
            {
                (null, RewordReflectionRowToReadTheSpecification.Replaced),
                (EditedPrompt, RewordReflectionRowToReadTheSpecification.Replaced),
                (null, UnrelatedDefault),
            },
            once);
    }

    [SkippableFact]
    public async Task Down_after_Up_returns_every_row_to_what_it_was_without_touching_UpdatedAt()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: RewordReflectionRowToReadTheSpecification.Stock);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: RewordReflectionRowToReadTheSpecification.Stock);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var uneditedRow = await ReadAsync(db, unedited);
        Assert.Null(uneditedRow.Prompt);
        Assert.Equal(RewordReflectionRowToReadTheSpecification.Stock, uneditedRow.DefaultPrompt);
        Assert.Equal(Seeded, uneditedRow.UpdatedAt);

        var editedRow = await ReadAsync(db, edited);
        Assert.Equal(EditedPrompt, editedRow.Prompt);
        Assert.Equal(RewordReflectionRowToReadTheSpecification.Stock, editedRow.DefaultPrompt);
        Assert.Equal(Seeded, editedRow.UpdatedAt);
    }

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

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\0", operations.OfType<SqlOperation>().Select(o => o.Sql));

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class Probe : RewordReflectionRowToReadTheSpecification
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
