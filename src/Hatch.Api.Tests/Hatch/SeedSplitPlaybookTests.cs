using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stock row that splits is seeded once, flagged, from Breakdown to Backlog,
/// for every type in shape leaf, with the model and effort the stock breakdown
/// row for stories has. It is seeded where no row already splits and none already
/// fills that edge for every type in shape leaf, and it takes nothing back that
/// somebody has written. A board without either column, or without a story row to
/// copy from, gets nothing.
/// </summary>
public class SeedSplitPlaybookTests
{
    /// <summary>
    /// This test's own copy of the stock text, on purpose. A migration is frozen
    /// text: an edit to it that forgets the row's guard would fail a rollback,
    /// and an edit here that forgets the migration fails this instead.
    /// </summary>
    private const string Expected = """
        You are cutting one ticket in two. It has stopped on a question, and only part of what it asks is blocked until the answer comes. Cut it so that what can be done is finished now and the rest waits, rather than all of it waiting.

        - Read the ticket, its comments, its answered questions, its branch and its pull request first. Then run `hatch split <key> --plan`, which prints the acceptance criteria with their numbers and writes nothing.
        - Put on the parked side only what cannot be met without the answer. Keep the rest. A criterion both halves need may go on both sides.
        - Write each half as a whole Specification that somebody could work from alone, without the other half and without this conversation, with its criteria under `## Acceptance criteria`. Lose nothing the plan prints under "also said": carry each line to the half it belongs to. Write each to a file.
        - Say in one sentence why what stays is worth landing alone, and pass it as `--alone "..."`. Name any code already on the branch that belongs to the parked half with `--left-on-branch "..."`.
        - Cut with `hatch split <key> --waits-for "<the question>" --keep <numbers> --keep-file <file> --park <numbers> --park-file <file> --park-title "<title>" --alone "<why>"`. Where the question is already open on the ticket, give `--question <id>` in place of `--waits-for`.
        - Where nothing that stays is worth landing alone, say so with `hatch split <key> --not-alone "<why>"`, and split nothing.
        - Write no code, push nothing, move nothing and ask nothing else. The command asks the one question.
        - Name no board, repository, domain or person: nothing said here may be true of only the installation this happens to run on.
        """;

    /// <summary>The question-answering row's list, less Write: the command takes its two texts from files.</summary>
    private const string ExpectedDeniedTools =
        """["Edit","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)"]""";

    [Fact]
    public void The_migration_seeds_the_text_this_test_holds()
    {
        Assert.Equal(Expected, SeedSplitPlaybook.Stock);
        Assert.Contains($"$prompt${Expected}$prompt$", Sql(Probe.Forward));
        Assert.True(Expected.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_stock_text_names_no_ticket_board_repository_domain_or_person()
    {
        Assert.DoesNotMatch(@"\b[A-Z]{2,}-\d+\b", Expected);
        Assert.DoesNotContain("http", Expected);
        Assert.DoesNotContain("Breakdown", Expected);
        Assert.DoesNotContain("Backlog", Expected);
        Assert.DoesNotContain("github", Expected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"[A-Za-z0-9-]+\.(com|net|org|io|dev)\b", Expected);
    }

    [Fact]
    public void The_stock_text_says_the_things_in_order()
    {
        var lines = new[]
        {
            "You are cutting one ticket in two.",
            "Read the ticket, its comments, its answered questions, its branch and its pull request first.",
            "`hatch split <key> --plan`",
            "Put on the parked side only what cannot be met without the answer. Keep the rest.",
            "Write each half as a whole Specification that somebody could work from alone",
            "under `## Acceptance criteria`",
            "Lose nothing the plan prints under \"also said\"",
            "Say in one sentence why what stays is worth landing alone",
            "`--alone \"...\"`",
            "Name any code already on the branch that belongs to the parked half",
            "`--left-on-branch \"...\"`",
            "Cut with `hatch split <key> --waits-for",
            "Where nothing that stays is worth landing alone, say so with `hatch split <key> --not-alone \"<why>\"`, and split nothing.",
            "Write no code, push nothing, move nothing and ask nothing else.",
            "Name no board, repository, domain or person:",
        };

        var last = -1;
        foreach (var line in lines)
        {
            var at = Expected.IndexOf(line, StringComparison.Ordinal);
            Assert.True(at >= 0, $"missing: {line}");
            Assert.True(at > last, $"out of order: {line}");
            last = at;
        }
    }

    [Fact]
    public void It_seeds_the_default_prompt_and_leaves_the_operators_prompt_null()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("\"Prompt\", \"DefaultPrompt\"", sql);
        Assert.Contains($"'leaf', NULL, $prompt${Expected}$prompt$", sql);
    }

    [Fact]
    public void It_seeds_a_flagged_leaf_row_for_every_type_from_breakdown_to_backlog_by_name()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("f.\"Id\", t.\"Id\", '', 'leaf'", sql);
        Assert.Contains("\"DeniedTools\", \"Splits\", \"CreatedAt\"", sql);
        Assert.Contains("true, now(), now()", sql);
        Assert.Contains("f.\"Name\" = 'Breakdown'", sql);
        Assert.Contains("t.\"Name\" = 'Backlog'", sql);
    }

    [Fact]
    public void It_takes_its_model_and_effort_from_the_unflagged_story_row_on_the_edge_board_row_first()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("s.\"Model\", s.\"Effort\"", sql);
        Assert.Contains("CROSS JOIN LATERAL", sql);
        Assert.Contains("NOT (q.\"AnswersQuestions\" OR q.\"WorksOutChanges\" OR q.\"ShapesAmbition\" OR q.\"Designs\" OR q.\"Splits\")", sql);
        Assert.Contains("'story' = ANY(string_to_array(q.\"Types\", ','))", sql);
        Assert.Contains("ORDER BY (q.\"ProjectId\" IS NOT NULL), q.\"Id\"", sql);
        Assert.DoesNotContain("'fable'", sql);
    }

    [Fact]
    public void It_denies_the_edit_tools_and_git_writes_and_leaves_Write_allowed()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains($"'{ExpectedDeniedTools}'::jsonb", sql);
        Assert.DoesNotContain("\"Write\"", sql);
    }

    [Fact]
    public void It_seeds_only_where_no_row_splits_and_no_row_already_fills_the_edge_for_every_type_in_leaf()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("WHERE c.\"Splits\" AND c.\"ProjectId\" IS NULL", sql);
        Assert.Contains("c.\"FromStatusId\" = f.\"Id\" AND c.\"ToStatusId\" = t.\"Id\"", sql);
        Assert.Contains("c.\"Types\" = '' AND c.\"Shape\" = 'leaf' AND c.\"ProjectId\" IS NULL", sql);
    }

    [Fact]
    public void Down_removes_only_a_row_still_saying_the_stock_text_with_no_prompt_of_its_own()
    {
        var sql = Sql(Probe.Backward);

        Assert.Contains("f.\"Name\" = 'Breakdown' AND t.\"Name\" = 'Backlog'", sql);
        Assert.Contains("p.\"FromStatusId\" = f.\"Id\" AND p.\"ToStatusId\" = t.\"Id\"", sql);
        Assert.Contains("p.\"Types\" = ''", sql);
        Assert.Contains("p.\"Shape\" = 'leaf'", sql);
        Assert.Contains("p.\"Splits\"", sql);
        Assert.Contains("p.\"Prompt\" IS NULL", sql);
        Assert.Contains($"p.\"DefaultPrompt\" = $prompt${Expected}$prompt$", sql);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_splitting_row_is_seeded_once_and_an_edited_one_is_left_alone()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        db.Add(Row(breakdown, backlog, "story", model: "opus", effort: "high"));
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var seeded = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Splits);
        Assert.Equal(breakdown.Id, seeded.FromStatusId);
        Assert.Equal(backlog.Id, seeded.ToStatusId);
        Assert.Equal("", seeded.Types);
        Assert.Equal("leaf", seeded.Shape);
        Assert.Null(seeded.ProjectId);
        Assert.Null(seeded.Prompt);
        Assert.Equal(Expected, seeded.DefaultPrompt);
        Assert.Equal("opus", seeded.Model);
        Assert.Equal("high", seeded.Effort);
        Assert.Equal(
            ["Edit", "NotebookEdit", "Bash(git add *)", "Bash(git commit *)", "Bash(git push *)", "Bash(git checkout *)", "Bash(git switch *)", "Bash(git reset *)", "Bash(git restore *)", "Bash(git stash *)", "Bash(git merge *)", "Bash(git rebase *)", "Bash(git cherry-pick *)", "Bash(git clean *)"],
            EfHatchPlaybook.ReadDeniedTools(seeded.DeniedTools));
        Assert.False(seeded.IsCheck);
        Assert.False(seeded.AnswersQuestions);
        Assert.False(seeded.WorksOutChanges);
        Assert.False(seeded.ShapesAmbition);
        Assert.False(seeded.Designs);

        // Run again: the guard leaves it alone - no duplicate.
        await RunAsync(db, Probe.Forward);
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Splits));
        Assert.Equal(2, await db.Set<EfHatchPlaybook>().CountAsync());

        // Down leaves a row with a prompt of its own.
        db.ChangeTracker.Clear();
        var edited = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Splits);
        edited.Prompt = "Our own split wording.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Splits));

        // And one whose stock text has been edited.
        var reworded = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Splits);
        reworded.Prompt = null;
        reworded.DefaultPrompt = "Edited.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Splits));

        // But removes one that is untouched, and only that one.
        var restored = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Splits);
        restored.DefaultPrompt = Expected;
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Splits));
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    [SkippableFact]
    public async Task On_a_real_database_the_model_and_effort_are_the_board_story_rows_before_a_projects()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        var project = new EfHatchProject { Key = "PRJ", Name = "A project", CreatedAt = DateTimeOffset.UtcNow };
        db.Add(project);
        await db.SaveChangesAsync();
        db.Add(Row(breakdown, backlog, "story", model: "haiku", effort: "low", projectId: project.Id));
        db.Add(Row(breakdown, backlog, "story", model: "opus", effort: "high"));
        var flagged = Row(breakdown, backlog, "story,task", model: "fable", effort: "max");
        flagged.Designs = true;
        db.Add(flagged);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var seeded = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Splits);
        Assert.Equal("opus", seeded.Model);
        Assert.Equal("high", seeded.Effort);
    }

    [SkippableTheory]
    [InlineData("")]
    [InlineData("epic")]
    [InlineData("story,task")]
    public async Task On_a_real_database_a_row_that_splits_already_means_nothing_is_seeded(string types)
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        db.Add(Row(breakdown, backlog, "story", model: "opus", effort: "high"));
        var own = Row(breakdown, backlog, types, model: "opus", effort: "high", shape: "parent");
        own.Splits = true;
        db.Add(own);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var only = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Splits);
        Assert.Equal(types, only.Types);
        Assert.Equal("Our own wording.", only.Prompt);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_row_for_every_type_in_leaf_already_on_the_edge_means_nothing_is_seeded()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        db.Add(Row(breakdown, backlog, "story", model: "opus", effort: "high"));
        db.Add(Row(breakdown, backlog, "", model: "opus", effort: "high", shape: "leaf"));
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Splits));
        Assert.Equal(2, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    [SkippableFact]
    public async Task On_a_real_database_other_rows_on_the_same_edge_do_not_block_the_seed()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        db.Add(Row(breakdown, backlog, "story", model: "opus", effort: "high"));
        db.Add(Row(breakdown, backlog, "", model: "opus", effort: "high", shape: "any"));
        var designs = Row(breakdown, backlog, "ambition", model: "fable", effort: "max", shape: "leaf");
        designs.Designs = true;
        db.Add(designs);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToListAsync();
        Assert.Equal(4, rows.Count);
        Assert.Single(rows, p => p.Splits && p.DefaultPrompt == Expected);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_board_missing_a_column_or_the_story_row_gets_nothing()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        // Both columns, and no story row to copy from.
        var (breakdown, backlog) = await AddColumnsAsync(db);
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync());

        // A story row, and no breakdown column.
        db.Add(Row(breakdown, backlog, "story", model: "opus", effort: "high"));
        await db.SaveChangesAsync();
        db.Remove(await db.Set<EfHatchPlaybook>().SingleAsync());
        db.Remove(await db.Set<EfHatchStatus>().SingleAsync(s => s.Name == "Breakdown"));
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    private static async Task<(EfHatchStatus Breakdown, EfHatchStatus Backlog)> AddColumnsAsync(HatchContext db)
    {
        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var backlog = new EfHatchStatus { Name = "Backlog", SortOrder = 30 };
        db.AddRange(breakdown, backlog);
        await db.SaveChangesAsync();
        return (breakdown, backlog);
    }

    private static EfHatchPlaybook Row(
        EfHatchStatus from, EfHatchStatus to, string types, string model, string effort,
        string shape = EfHatchPlaybook.AnyShape, int? projectId = null) => new()
    {
        FromStatusId = from.Id,
        ToStatusId = to.Id,
        Types = types,
        Shape = shape,
        ProjectId = projectId,
        Prompt = "Our own wording.",
        Model = model,
        Effort = effort,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var sql in Sql(operations).Split("\0"))
            await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\0", operations.OfType<SqlOperation>().Select(o => o.Sql));

    private static SeedSplitPlaybookProbe Probe => new();

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class SeedSplitPlaybookProbe : SeedSplitPlaybook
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
