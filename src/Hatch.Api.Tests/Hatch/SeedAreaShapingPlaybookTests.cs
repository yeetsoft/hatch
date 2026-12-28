using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stock shaping playbook is seeded once, from Breakdown to the review
/// column as the board measures it - stepping back over a protected column -
/// where nothing already covers a shaping, and takes nothing back that
/// somebody has written.
/// </summary>
public class SeedAreaShapingPlaybookTests
{
    /// <summary>
    /// This test's own copy of the stock text, on purpose. A migration is frozen
    /// text: an edit to it that forgets the row's guard would fail a rollback,
    /// and an edit here that forgets the migration fails this instead.
    /// </summary>
    private const string Expected = """
        You are shaping one area of this ticket's project: drafting what its next levels should be, for
        a person to read. You write no code, you file nothing and you judge nothing.

        - Read this ticket's own comments and events first. A previous run may have been aborted
          partway; continue it rather than starting again, and if it ran to completion and only the
          status was left behind, say so and move it on.
        - Make one read: GET /api/issues/<KEY>/shaping, <KEY> being this ticket's own key. It answers
          area, the one you draft for, with its id, projectId, name, parentName, summary, note, level
          and goal; from, the level your drafts start above; capabilities, every one the area holds,
          lowest level first, each with its id, level, statement, howToTell, newest verdict and draft,
          true where a session placed it; levels, each level above from, with the name, meaning and
          proof that hold everywhere and, under ladder, what this project says of it; and events, what
          has happened to the area lately, newest first.
        - Then read as much of the repository as it takes to know what the area is today. The summary,
          the note and the capabilities say what people mean it to be; the code says what it does.
        - Draft the next two levels above from, or fewer where there is no honest case for more. Two
          to five capabilities a level. Never above 9.
        - Each draft has a short name, a statement, and a how-to-tell line another session could check.
        - Leave out what a level's ladder already lists as a standard capability. Raising the goal
          writes those.
        - Where the area already has drafts above from, work on those rather than beside them: change
          one, or remove it, instead of adding another that says nearly the same. Leave alone any whose
          words a person has changed. Where a draft's updatedAt is later than its createdAt, read
          GET /api/capabilities/<id>/events: a capability_edited or capability_named event by anyone
          but whoever added it marks its words as a person's.
        - Write a draft with POST /api/projects/<projectId>/capabilities, sending name, statement,
          howToTell, areaId and level. Change one with PATCH /api/capabilities/<id>, and remove one
          with DELETE /api/capabilities/<id>.
        - A refused write that says a level is within the area's goal means a person raised the goal
          meanwhile. Stop at that level and say so.
        - File no issue, ambition or pitch. Judge nothing: record no verdict. Change nothing at or
          below from.
        - Write this ticket's Specification, never its description: each draft and why, what was left
          out and why, and what the area would need from a person first.
        - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying how many drafts
          were written, then move this ticket to the column named at the end of this prompt.
        - Name no board, repository, domain or person: nothing said here may be true of only the
          installation this happens to run on.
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
        Assert.Equal(Expected, SeedAreaShapingPlaybook.Stock);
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
    public void It_seeds_a_shaping_row_with_opus_and_high_from_breakdown_by_name()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("'shaping', 'any'", sql);
        Assert.Contains("'opus', 'high'", sql);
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
    public void The_text_tells_the_session_each_thing_it_is_to_do()
    {
        var told = string.Join(' ', Expected.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

        Assert.Contains("comments and events first", told);
        Assert.Contains("GET /api/issues/<KEY>/shaping", told);
        Assert.Contains("read as much of the repository", told);
        Assert.Contains("the next two levels above from, or fewer", told);
        Assert.Contains("Two to five capabilities a level. Never above 9.", told);
        Assert.Contains("a short name, a statement, and a how-to-tell line another session could check", told);
        Assert.Contains("already lists as a standard capability. Raising the goal writes those", told);
        Assert.Contains("work on those rather than beside them", told);
        Assert.Contains("Leave alone any whose words a person has changed", told);
        Assert.Contains("POST /api/projects/<projectId>/capabilities", told);
        Assert.Contains("a person raised the goal meanwhile. Stop at that level and say so", told);
        Assert.Contains("File no issue, ambition or pitch. Judge nothing", told);
        Assert.Contains("Change nothing at or below from", told);
        Assert.Contains("Specification, never its description", told);
        Assert.Contains("each draft and why, what was left out and why, and what the area would need from a person first", told);
        Assert.Contains("hatch pr <KEY> --none", told);
        Assert.Contains("move this ticket to the column named at the end of this prompt", told);
    }

    [Fact]
    public void It_seeds_only_where_no_row_already_covers_a_shaping()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("AND NOT EXISTS", sql);
        Assert.Contains("p.\"FromStatusId\" = f.\"Id\" AND p.\"ToStatusId\" = r.\"Id\"", sql);
        Assert.Contains("(p.\"Types\" = '' OR 'shaping' = ANY(string_to_array(p.\"Types\", ',')))", sql);
    }

    [Fact]
    public void Down_removes_only_a_row_still_saying_the_stock_text()
    {
        var sql = Sql(Probe.Backward);

        Assert.Contains("f.\"Name\" = 'Breakdown'", sql);
        Assert.Contains("p.\"Types\" = 'shaping'", sql);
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
        Assert.Equal("shaping", seeded.Types);
        Assert.Equal("any", seeded.Shape);
        Assert.Equal("opus", seeded.Model);
        Assert.Equal("high", seeded.Effort);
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
    public async Task On_a_real_database_a_shaping_playbook_is_seeded_once_and_an_edited_one_is_left_alone()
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
        edited.Prompt = "Our own shaping wording.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        var after = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal("Our own shaping wording.", after.Prompt);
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
    [InlineData("shaping")]
    [InlineData("epic,shaping")]
    public async Task On_a_real_database_a_row_already_covering_a_shaping_on_that_move_means_nothing_is_seeded(string types)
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
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync(p => p.Types == "shaping"));
    }

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var sql in Sql(operations).Split("\u0000"))
            await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\u0000", operations.OfType<SqlOperation>().Select(o => o.Sql));

    private static SeedAreaShapingPlaybookProbe Probe => new();

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class SeedAreaShapingPlaybookProbe : SeedAreaShapingPlaybook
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
