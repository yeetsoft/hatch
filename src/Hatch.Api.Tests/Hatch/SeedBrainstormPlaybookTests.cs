using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stock brainstorm playbook is seeded once, from Breakdown to the review
/// column as the board measures it - stepping back over a protected column -
/// where nothing already covers a brainstorm, and takes nothing back that
/// somebody has written.
/// </summary>
public class SeedBrainstormPlaybookTests
{
    /// <summary>
    /// This test's own copy of the stock text, on purpose. A migration is frozen
    /// text: an edit to it that forgets the row's guard would fail a rollback,
    /// and an edit here that forgets the migration fails this instead.
    /// </summary>
    private const string Expected = """
        You are brainstorming new ideas for this ticket's project: top-level epics, filed
        for a person to read and approve. You write no code.

        - Read this ticket's own comments and events first. A previous run may have been
          aborted partway; continue it rather than starting again, and if it ran to
          completion and only the status was left behind, say so and move it on.
        - Read GET /api/issues/<KEY>/brainstorm, <KEY> being this ticket's own key. It
          answers in one read: brief, what to ask for; asked, how many ideas in all;
          filed, the keys this ticket has already filed; fileInto, the drafting column;
          openEpics, the project's top-level epics not yet finished or set aside; and
          decisions, the last three earlier brainstorms, each with the epics it filed and
          whether a person pre-approved each, marked it for design or moved it to a
          deferred column, with that person's latest comment on it.
        - Read what the project has shipped with hatch changelog --project <KEY>, here
          the letters of this ticket's key before the dash. Then read openEpics: an idea
          already there is not a new one.
        - Read the decisions as taste. An epic a person pre-approved or marked for design
          shows the kind of idea to bring more of; one moved to a deferred column, or
          answered with a comment, shows what to leave alone. Do not file again what a
          person set aside.
        - File asked minus filed new ideas, none if that is not above zero. Each is a
          top-level epic: POST /api/issues with type epic, this project's id, no
          parentKey, statusId set to fileInto's id, filedFromKey set to this ticket's key,
          a title of a handful of words, and a specification that opens with one short
          summary and says why the idea is worth doing. Set no pre-approval and no design
          mark: both are a person's to give.
        - Write this ticket's Specification, never its description: the keys filed, one
          line on each, and anything left out and why.
        - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying what
          was filed, then move this ticket to the column named at the end of this prompt.
        - Name no board, repository, domain or person: nothing said here may be true of
          only the installation this happens to run on.
        """;

    private const string ExpectedDeniedTools =
        """["Edit","Write","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)"]""";

    private static readonly string[] ExpectedRules =
    [
        "Edit", "Write", "NotebookEdit",
        "Bash(git add *)", "Bash(git commit *)", "Bash(git push *)", "Bash(git checkout *)",
        "Bash(git switch *)", "Bash(git reset *)", "Bash(git restore *)", "Bash(git stash *)",
        "Bash(git merge *)", "Bash(git rebase *)", "Bash(git cherry-pick *)", "Bash(git clean *)",
    ];

    [Fact]
    public void The_migration_seeds_the_text_this_test_holds()
    {
        Assert.Equal(Expected, SeedBrainstormPlaybook.Stock);
        Assert.Contains($"$prompt${Expected}$prompt$", Sql(Probe.Forward));
        Assert.True(Expected.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_text_names_no_board_repository_domain_or_person()
    {
        Assert.DoesNotContain("http", Expected);
        Assert.DoesNotContain("github", Expected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".com", Expected);
        Assert.DoesNotContain(".net", Expected);
    }

    [Fact]
    public void It_seeds_the_default_prompt_and_leaves_the_operators_prompt_null()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("\"Prompt\", \"DefaultPrompt\"", sql);
        Assert.Contains($"'any', NULL, $prompt${Expected}$prompt$", sql);
    }

    [Fact]
    public void It_seeds_a_brainstorm_row_with_fable_and_max_from_breakdown_by_name()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("'brainstorm', 'any'", sql);
        Assert.Contains("'fable', 'max'", sql);
        Assert.Contains("f.\"Name\" = 'Breakdown'", sql);
    }

    [Fact]
    public void It_ends_in_the_review_column_by_stepping_back_over_a_protected_one()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("WHERE NOT \"IsDeferred\"", sql);
        Assert.Contains("MIN(n) FROM board WHERE \"IsTerminal\") - 1", sql);
        Assert.Contains("NOT x.\"IsProtected\"", sql);
    }

    [Fact]
    public void It_denies_the_tools_that_edit_the_tree_and_the_git_commands_that_move_it()
    {
        Assert.Contains($"'{ExpectedDeniedTools}'::jsonb", Sql(Probe.Forward));

        var rules = EfHatchPlaybook.ReadDeniedTools(ExpectedDeniedTools);
        Assert.Equal(ExpectedRules, rules);
        Assert.True(rules!.Count <= EfHatchPlaybook.MaxDeniedTools);
        Assert.All(rules, rule => Assert.True(rule.Length <= EfHatchPlaybook.MaxToolRuleLength));
    }

    [Fact]
    public void It_seeds_only_where_no_row_already_covers_a_brainstorm()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("AND NOT EXISTS", sql);
        Assert.Contains("p.\"FromStatusId\" = f.\"Id\" AND p.\"ToStatusId\" = r.\"Id\"", sql);
        Assert.Contains("(p.\"Types\" = '' OR 'brainstorm' = ANY(string_to_array(p.\"Types\", ',')))", sql);
    }

    [Fact]
    public void Down_removes_only_a_row_still_saying_the_stock_text()
    {
        var sql = Sql(Probe.Backward);

        Assert.Contains("f.\"Name\" = 'Breakdown'", sql);
        Assert.Contains("p.\"Types\" = 'brainstorm'", sql);
        Assert.Contains($"p.\"DefaultPrompt\" = $prompt${Expected}$prompt$", sql);
    }

    [SkippableFact]
    public async Task On_a_real_database_the_row_ends_in_review_when_a_protected_column_stands_between_review_and_done()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var backlog = new EfHatchStatus { Name = "Backlog", SortOrder = 30 };
        var review = new EfHatchStatus { Name = "In Review", SortOrder = 40 };
        // A deferred column and a protected one, both right of review: neither is where the row may end.
        var parked = new EfHatchStatus { Name = "Parked", SortOrder = 45, IsDeferred = true };
        var approved = new EfHatchStatus { Name = "Approved", SortOrder = 50, IsProtected = true };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 60, IsTerminal = true };
        db.AddRange(breakdown, backlog, review, parked, approved, done);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var seeded = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal(breakdown.Id, seeded.FromStatusId);
        Assert.Equal(review.Id, seeded.ToStatusId);
        Assert.Equal(Expected, seeded.DefaultPrompt);
        Assert.Null(seeded.Prompt);
        Assert.Equal("brainstorm", seeded.Types);
        Assert.Equal("any", seeded.Shape);
        Assert.Equal("fable", seeded.Model);
        Assert.Equal("max", seeded.Effort);
        Assert.False(seeded.IsCheck);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(seeded.DeniedTools));

        // The board's own measure of the review column says the same.
        var statuses = await db.Statuses.ToListAsync();
        Assert.Equal(seeded.ToStatusId, Columns.AwaitingReview(statuses)!.Id);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_board_with_no_terminal_column_ends_the_row_in_its_last_one()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var last = new EfHatchStatus { Name = "Last", SortOrder = 30 };
        db.AddRange(breakdown, last);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var seeded = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal(last.Id, seeded.ToStatusId);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_brainstorm_playbook_is_seeded_once_and_an_edited_one_is_left_alone()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        db.AddRange(
            new EfHatchStatus { Name = "Breakdown", SortOrder = 20 },
            new EfHatchStatus { Name = "Review", SortOrder = 40 },
            new EfHatchStatus { Name = "Done", SortOrder = 60, IsTerminal = true });
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        // Run again: the guard leaves it alone - no duplicate.
        await RunAsync(db, Probe.Forward);
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync());

        // An operator's own wording is not overwritten by a re-run.
        db.ChangeTracker.Clear();
        var edited = await db.Set<EfHatchPlaybook>().SingleAsync();
        edited.Prompt = "Our own brainstorm wording.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        var after = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal("Our own brainstorm wording.", after.Prompt);
        Assert.Equal(Expected, after.DefaultPrompt);

        // Down leaves a row whose stock text has been edited: that is somebody's wording.
        after.DefaultPrompt = "Edited.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync());

        // And removes one that still says it.
        var restored = await db.Set<EfHatchPlaybook>().SingleAsync();
        restored.DefaultPrompt = Expected;
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    [SkippableTheory]
    [InlineData("")]
    [InlineData("brainstorm")]
    [InlineData("epic,brainstorm")]
    public async Task On_a_real_database_a_row_already_covering_a_brainstorm_on_that_move_means_nothing_is_seeded(string types)
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var review = new EfHatchStatus { Name = "Review", SortOrder = 40 };
        db.AddRange(breakdown, review, new EfHatchStatus { Name = "Done", SortOrder = 60, IsTerminal = true });
        await db.SaveChangesAsync();
        db.Add(new EfHatchPlaybook
        {
            FromStatusId = breakdown.Id,
            ToStatusId = review.Id,
            Types = types,
            Shape = EfHatchPlaybook.AnyShape,
            Prompt = "Ours.",
            Model = "opus",
            Effort = "high",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var only = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal("Ours.", only.Prompt);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_row_for_another_type_on_that_move_does_not_stop_the_seed()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var review = new EfHatchStatus { Name = "Review", SortOrder = 40 };
        db.AddRange(breakdown, review, new EfHatchStatus { Name = "Done", SortOrder = 60, IsTerminal = true });
        await db.SaveChangesAsync();
        db.Add(new EfHatchPlaybook
        {
            FromStatusId = breakdown.Id,
            ToStatusId = review.Id,
            Types = "epic",
            Shape = EfHatchPlaybook.AnyShape,
            Prompt = "Break it down.",
            Model = "opus",
            Effort = "high",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.Set<EfHatchPlaybook>().CountAsync());
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Types == "brainstorm"));
    }

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var sql in Sql(operations).Split("\u0000"))
            await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\u0000", operations.OfType<SqlOperation>().Select(o => o.Sql));

    private static SeedBrainstormPlaybookProbe Probe => new();

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class SeedBrainstormPlaybookProbe : SeedBrainstormPlaybook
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
