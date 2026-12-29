using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Internal;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The model's shape, asserted where it is cheap to assert. Most of what these
/// pin - the schema, the unique indexes, the delete behaviours - is invisible
/// until it is wrong in production, and each one encodes a decision from
/// docs/hatch.md that a later refactor could quietly reverse.
/// </summary>
public class HatchContextTests
{
    [Fact]
    public void EverythingHatchOwns_LivesInTheHatchSchema()
    {
        using var db = NewContext();

        var strays = db.Model.GetEntityTypes()
            .Where(e => e.GetSchema() != HatchContext.Schema)
            .Select(e => e.ClrType.Name)
            .ToList();

        Assert.Empty(strays);
        Assert.Equal("hatch", HatchContext.Schema);
    }

    [Fact]
    public void TheModuleOwnsOneHundredAndThirteenTables()
    {
        using var db = NewContext();

        Assert.Equal(
            ["AreaClimbIssues", "AreaClimbs", "AreaLevels", "AreaNumbers", "AreaShapings", "Areas", "Attachments", "AwayReturnDecisions", "BuildChecks", "Capabilities", "CapabilityLinks", "CapabilityVerdicts", "ChangeOutcomes", "ChangelogFiles", "ChangelogTasks", "ChatConversationAnswers", "ChatConversations", "ChatFiledThreads", "ChatFilingReplies", "ChatHeldMessages", "ChatLeftChannels", "ChatLinkSends", "ChatLinks", "ChatMessageFiles", "ChatMessages", "ChatProblems", "ChatRoomFlowSchedules", "ChatRoomProjects", "ChatRoomReadinessAreas", "ChatRoomReadinessPosts", "ChatRoomReadinessSchedules", "ChatRoomReportPosts", "ChatRoomReportSchedules", "ChatRooms", "ChatSubjects", "ChatTakeoverMessages", "ChatWaitingRunItems", "ChatWaitingRuns", "ChatWorkspaceProjects", "ChatWorkspaces", "Comments", "ContractSteps", "Contributions", "ConversationEvents", "ConversationTurns", "Conversations", "DependencyFiles", "DreamRemands", "DreamThreads", "Dreams", "GooseFindings", "GooseRuns", "GooseSightings", "IssueBreakdowns", "IssueDependencies", "IssueEvents", "IssueRunnerOmissions", "Issues", "LadderProposals", "Landings", "LegacyRunners", "ListAgents", "ListTodayLines", "LocalModels", "MergeChecks", "PartLevels", "PartLooks", "PartPasses", "PartProposals", "PartThreads", "Parts", "PersonAways", "PersonClocks", "PersonHomes", "PersonReadinessOpens", "PersonReadinessViews", "PersonRoundings", "PersonScopeProjects", "PersonScopes", "PersonVisits", "PitchSeeds", "PitchVerdicts", "Pitches", "PlaybookFiles", "PlaybookProposalChanges", "PlaybookProposals", "Playbooks", "ProjectEvents", "ProjectKnownFailures", "ProjectLadders", "ProjectLogos", "ProjectMembers", "ProjectReportNotes", "ProjectRepositories", "ProjectRunnerAsides", "Projects", "RunnerConfigs", "RunnerFailureIssues", "RunnerFailures", "RunnerIdleReasons", "RunnerSessions", "RunnerStates", "RunnerTakeovers", "ScreeningPitches", "SecondTries", "ServingBuilds", "Statuses", "TodoChanges", "TodoTimes", "TrunkBuilds", "Verdicts", "WaitWeeks", "WipLimits", "WorkLogEntries", "WorkSessionEntries", "WorkSessions"],
            db.Model.GetEntityTypes().Select(TableName).OrderBy(n => n, StringComparer.Ordinal));
    }

    // ---- Round trips ----

    [Fact]
    public async Task AnIssue_RoundTripsWithItsProjectStatusCommentsAndEvents()
    {
        using var db = NewContext();
        var (project, status) = await SeedAsync(db);

        var issue = new EfHatchIssue
        {
            ProjectId = project.Id,
            Number = 1,
            Type = "story",
            Title = "Hatch the board",
            Description = "# heading\n\nmarkdown, stored raw",
            StatusId = status.Id,
            Rank = 1024,
            CreatedBy = "operator",
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        db.Issues.Add(issue);
        await db.SaveChangesAsync();

        db.Comments.Add(new EfHatchComment { IssueId = issue.Id, Author = "operator", Body = "started", CreatedAt = Now });
        db.IssueEvents.Add(new EfHatchIssueEvent
        {
            IssueId = issue.Id,
            Actor = "operator",
            Kind = EfHatchIssueEvent.Created,
            Payload = """{"to":"story"}""",
            At = Now,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var loaded = await db.Issues
            .Include(i => i.Project)
            .Include(i => i.Status)
            .Include(i => i.Comments)
            .Include(i => i.Events)
            .SingleAsync();

        Assert.Equal("AER", loaded.Project!.Key);
        Assert.Equal("inbox", loaded.Status!.Name);
        Assert.Equal("# heading\n\nmarkdown, stored raw", loaded.Description);
        Assert.Equal("started", Assert.Single(loaded.Comments).Body);
        Assert.Equal(EfHatchIssueEvent.Created, Assert.Single(loaded.Events).Kind);
    }

    /// <summary>
    /// The display key is computed, never stored - so nothing in the model may
    /// hold a column that could disagree with <c>Project.Key + "-" + Number</c>.
    /// </summary>
    [Fact]
    public void AnIssue_StoresNoKeyColumn()
    {
        using var db = NewContext();

        var names = db.Model.FindEntityType(typeof(EfHatchIssue))!.GetProperties().Select(p => p.Name);

        Assert.DoesNotContain("Key", names);
    }

    /// <summary>
    /// An epic and a story may both be parented; a task may hang under a story.
    /// The self-reference has to be a real relationship in the model, not a
    /// bare column, or the cycle walk in the controller has nothing to follow.
    /// </summary>
    [Fact]
    public async Task AnIssue_MayParentAnotherIssueInTheSameTable()
    {
        using var db = NewContext();
        var (project, status) = await SeedAsync(db);

        var epic = NewIssue(project.Id, status.Id, 1, "epic", "The plan");
        db.Issues.Add(epic);
        await db.SaveChangesAsync();

        var story = NewIssue(project.Id, status.Id, 2, "story", "Phase 0");
        story.ParentId = epic.Id;
        db.Issues.Add(story);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reloaded = await db.Issues.Include(i => i.Children).SingleAsync(i => i.Number == 1);
        Assert.Equal("Phase 0", Assert.Single(reloaded.Children).Title);
    }

    // ---- Constraints the plan named ----

    [Theory]
    [InlineData(typeof(EfHatchProject), new[] { nameof(EfHatchProject.Key) })]
    [InlineData(typeof(EfHatchStatus), new[] { nameof(EfHatchStatus.Name) })]
    [InlineData(typeof(EfHatchIssue), new[] { nameof(EfHatchIssue.ProjectId), nameof(EfHatchIssue.Number) })]
    [InlineData(typeof(EfHatchIssueDependency),
        new[] { nameof(EfHatchIssueDependency.IssueId), nameof(EfHatchIssueDependency.DependsOnId) })]
    public void TheUniquenessTheBoardDependsOn_IsInTheDatabase(Type entity, string[] properties)
    {
        using var db = NewContext();

        var indexes = db.Model.FindEntityType(entity)!.GetIndexes()
            .Where(i => i.IsUnique)
            .Select(i => i.Properties.Select(p => p.Name).ToArray());

        Assert.Contains(indexes, i => i.SequenceEqual(properties));
    }

    /// <summary>
    /// The numbering safety net. The retry loop in the create path is the
    /// first line of defence and this index is the second - without it a lost
    /// race writes a second AER-12 and nobody finds out until two links point
    /// at different tickets.
    /// </summary>
    [Fact]
    public void NextIssueNumber_IsAConcurrencyToken()
    {
        using var db = NewContext();

        var property = db.Model.FindEntityType(typeof(EfHatchProject))!
            .FindProperty(nameof(EfHatchProject.NextIssueNumber))!;

        Assert.True(property.IsConcurrencyToken);
    }

    /// <summary>
    /// Two requests that both read an issue in one column and both write it
    /// to the next must not both succeed: the second one's <c>UPDATE</c>
    /// carries the column it read, matches no row, and is refused whole.
    /// Only this column, so a heartbeat or a rank write never refuses a move.
    /// </summary>
    [Fact]
    public void IssueStatusId_IsAConcurrencyToken()
    {
        using var db = NewContext();

        var issue = db.Model.FindEntityType(typeof(EfHatchIssue))!;

        Assert.True(issue.FindProperty(nameof(EfHatchIssue.StatusId))!.IsConcurrencyToken);
        Assert.Equal(
            [nameof(EfHatchIssue.StatusId)],
            issue.GetProperties().Where(p => p.IsConcurrencyToken).Select(p => p.Name));
    }

    /// <summary>
    /// A project or a status is deleted through an endpoint that refuses while
    /// issues still hold it. Cascade here would make that guard the only thing
    /// standing between a mis-click and an emptied board.
    /// </summary>
    [Theory]
    [InlineData(nameof(EfHatchIssue.ProjectId), DeleteBehavior.Restrict)]
    [InlineData(nameof(EfHatchIssue.StatusId), DeleteBehavior.Restrict)]
    [InlineData(nameof(EfHatchIssue.ParentId), DeleteBehavior.SetNull)]
    public void AnIssuesForeignKeys_RefuseOrOutdentRatherThanCascade(string foreignKey, DeleteBehavior expected)
    {
        using var db = NewContext();

        Assert.Equal(expected, ForeignKeyOn(db, typeof(EfHatchIssue), foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// The accepted MVP gap, written down as a test so it stays a decision: a
    /// deleted issue takes its comments, its audit trail and its work log with
    /// it.
    /// </summary>
    [Theory]
    [InlineData(typeof(EfHatchComment), nameof(EfHatchComment.IssueId))]
    [InlineData(typeof(EfHatchIssueEvent), nameof(EfHatchIssueEvent.IssueId))]
    [InlineData(typeof(EfHatchWorkLogEntry), nameof(EfHatchWorkLogEntry.IssueId))]
    public void CommentsAndEvents_CascadeWithTheirIssue(Type entity, string foreignKey)
    {
        using var db = NewContext();

        Assert.Equal(DeleteBehavior.Cascade, ForeignKeyOn(db, entity, foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// An edge has no meaning without either issue, so deleting either takes
    /// it - in both directions. Pinned as model metadata rather than exercised,
    /// because the in-memory provider does not enforce a foreign key and every
    /// other delete behaviour in this file is pinned the same way.
    /// </summary>
    [Theory]
    [InlineData(nameof(EfHatchIssueDependency.IssueId))]
    [InlineData(nameof(EfHatchIssueDependency.DependsOnId))]
    public void DependencyEdges_CascadeWithEitherIssue(string foreignKey)
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchIssueDependency), foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// An edge has no meaning without either issue or dream, so deleting
    /// either takes it - in both directions. Pinned as model metadata rather
    /// than exercised, for the reason <see cref="DependencyEdges_CascadeWithEitherIssue"/> is.
    /// </summary>
    [Theory]
    [InlineData(nameof(EfHatchDreamThread.DreamId))]
    [InlineData(nameof(EfHatchDreamThread.IssueId))]
    public void DreamThreadEdges_CascadeWithEitherSide(string foreignKey)
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchDreamThread), foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// A capability belongs to its project, and an ambition only drives it, so deleting the
    /// issue leaves its rows where they are, with no ambition. Pinned as model metadata, as
    /// <see cref="DreamThreadEdges_CascadeWithEitherSide"/> is, since the in-memory provider's
    /// cascade is not Postgres's.
    /// </summary>
    [Fact]
    public void ACapability_SurvivesItsIssue_AndGoesWithItsProject()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.SetNull,
            ForeignKeyOn(db, typeof(EfHatchCapability), nameof(EfHatchCapability.IssueId)).DeleteBehavior);
        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchCapability), nameof(EfHatchCapability.ProjectId)).DeleteBehavior);
    }

    /// <summary>
    /// A project's history goes with the project and with nothing narrower: the capability
    /// and area it names are plain ids, so a removed capability's events stay.
    /// </summary>
    [Fact]
    public void AProjectEvent_GoesWithItsProject_AndNamesTheRestWithNoKey()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchProjectEvent), nameof(EfHatchProjectEvent.ProjectId)).DeleteBehavior);
        var foreignKeys = db.Model.FindEntityType(typeof(EfHatchProjectEvent))!.GetForeignKeys().Select(f => f.Properties.Single().Name);
        Assert.Equal([nameof(EfHatchProjectEvent.ProjectId)], foreignKeys);
    }

    /// <summary>
    /// A link has no meaning without its epic or its capability, so deleting
    /// either takes the row alone. Pinned as model metadata, as
    /// <see cref="ACapability_CascadesWithItsIssue"/> is, since the in-memory
    /// provider's cascade is not Postgres's.
    /// </summary>
    [Theory]
    [InlineData(nameof(EfHatchCapabilityLink.CapabilityId))]
    [InlineData(nameof(EfHatchCapabilityLink.IssueId))]
    public void ACapabilityLink_CascadesWithEitherSide(string foreignKey)
    {
        using var db = NewContext();

        Assert.Equal(DeleteBehavior.Cascade, ForeignKeyOn(db, typeof(EfHatchCapabilityLink), foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// A verdict has no meaning without the capability it judges, so removing
    /// the capability takes its verdicts. Pinned as model metadata, as
    /// <see cref="ACapability_CascadesWithItsIssue"/> is, since the
    /// in-memory provider's cascade is not Postgres's.
    /// </summary>
    [Fact]
    public void ACapabilityVerdict_CascadesWithItsCapability()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchCapabilityVerdict), nameof(EfHatchCapabilityVerdict.CapabilityId)).DeleteBehavior);
    }

    /// <summary>
    /// An outcome has no meaning without the ambition it changed or the epic
    /// it is about, so deleting either takes it. Pinned as model metadata, as
    /// <see cref="ACapability_CascadesWithItsIssue"/> is, since the in-memory
    /// provider's cascade is not Postgres's.
    /// </summary>
    [Theory]
    [InlineData(nameof(EfHatchChangeOutcome.IssueId))]
    [InlineData(nameof(EfHatchChangeOutcome.EpicId))]
    public void AChangeOutcome_CascadesWithEitherIssue(string foreignKey)
    {
        using var db = NewContext();

        Assert.Equal(DeleteBehavior.Cascade, ForeignKeyOn(db, typeof(EfHatchChangeOutcome), foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// A remand has no meaning without either issue or dream, so deleting
    /// either takes its row - and neither delete moves or removes the other
    /// side. Pinned as model metadata, as <see cref="DreamThreadEdges_CascadeWithEitherSide"/> is.
    /// </summary>
    [Theory]
    [InlineData(nameof(EfHatchDreamRemand.DreamId))]
    [InlineData(nameof(EfHatchDreamRemand.IssueId))]
    public void DreamRemandEdges_CascadeWithEitherSide(string foreignKey)
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchDreamRemand), foreignKey).DeleteBehavior);
    }

    /// <summary>
    /// A project can only be deleted empty of issues, and its bindings are not
    /// a reason to keep it around - they go with it rather than blocking the
    /// delete the way an issue does.
    /// </summary>
    [Fact]
    public void AProjectsRepositories_CascadeWithTheProject()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Cascade,
            ForeignKeyOn(db, typeof(EfHatchProjectRepository), nameof(EfHatchProjectRepository.ProjectId)).DeleteBehavior);
    }

    /// <summary>
    /// A column a project points at for auto-heal refuses to delete out from
    /// under it, the same reason <see cref="EfHatchPlaybook.FromStatusId"/> and
    /// <see cref="EfHatchPlaybook.ToStatusId"/> do. Pinned as model metadata
    /// rather than exercised, for the reason <see cref="DependencyEdges_CascadeWithEitherIssue"/> is.
    /// </summary>
    [Fact]
    public void AProjectsAutoHealBugStatusId_Restricts()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.Restrict,
            ForeignKeyOn(db, typeof(EfHatchProject), nameof(EfHatchProject.AutoHealBugStatusId)).DeleteBehavior);
    }

    [Fact]
    public void AProjectsReflectNowIssueId_SetsNull()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.SetNull,
            ForeignKeyOn(db, typeof(EfHatchProject), nameof(EfHatchProject.ReflectNowIssueId)).DeleteBehavior);
    }

    [Fact]
    public void ADreamsProjectId_SetsNull()
    {
        using var db = NewContext();

        Assert.Equal(
            DeleteBehavior.SetNull,
            ForeignKeyOn(db, typeof(EfHatchDream), nameof(EfHatchDream.ProjectId)).DeleteBehavior);
    }

    [Fact]
    public void AnEventsPayload_IsJsonb()
    {
        using var db = NewContext();

        var payload = db.Model.FindEntityType(typeof(EfHatchIssueEvent))!
            .FindProperty(nameof(EfHatchIssueEvent.Payload))!;

        Assert.Equal("jsonb", payload.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value);
    }

    /// <summary>
    /// SearchVector is a Postgres-only computed column (HatchContext's own
    /// provider guard, next to Storage's precedent) - proves the Ignore branch
    /// actually ran rather than InMemory silently mapping a tsvector it has no
    /// support for.
    /// </summary>
    [Theory]
    [InlineData(typeof(EfHatchIssue))]
    [InlineData(typeof(EfHatchComment))]
    [InlineData(typeof(EfHatchWorkLogEntry))]
    public void SearchVector_IsIgnoredUnderInMemory(Type entity)
    {
        using var db = NewContext();
        Assert.Null(db.Model.FindEntityType(entity)!.FindProperty("SearchVector"));
    }

    [Fact]
    public void AWorkLogEntry_IsUniquePerSessionAndIssue()
    {
        using var db = NewContext();

        var entry = db.Model.FindEntityType(typeof(EfHatchWorkLogEntry))!;

        // What makes the dispatcher's post idempotent rather than a second row
        // every time a run is re-run. The endpoint reads first and updates in
        // place; this is the backstop under it.
        var unique = entry.GetIndexes().Single(i => i.IsUnique);
        Assert.Equal(
            [nameof(EfHatchWorkLogEntry.IssueId), nameof(EfHatchWorkLogEntry.SessionId)],
            unique.Properties.Select(p => p.Name));

        // And the page's one query, which is this issue's entries newest first.
        Assert.Contains(
            entry.GetIndexes(),
            i => !i.IsUnique
                 && i.Properties.Select(p => p.Name)
                     .SequenceEqual([nameof(EfHatchWorkLogEntry.IssueId), nameof(EfHatchWorkLogEntry.EndedAt)]));
    }

    [Fact]
    public void AWorkLogEntry_KeepsEightPlacesOfDollarsAndItsBreakdownAsJsonb()
    {
        using var db = NewContext();

        var entry = db.Model.FindEntityType(typeof(EfHatchWorkLogEntry))!;

        // Two places would round a night of cheap sessions to nothing.
        var cost = entry.FindProperty(nameof(EfHatchWorkLogEntry.CostUsd))!;
        Assert.Equal(18, cost.GetPrecision());
        Assert.Equal(8, cost.GetScale());

        // Null is an agent that reported no price, which is not a free one.
        Assert.True(cost.IsNullable);

        var models = entry.FindProperty(nameof(EfHatchWorkLogEntry.ModelUsage))!;
        Assert.Equal("jsonb", models.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value);
    }

    // ---- Key format ----

    [Theory]
    [InlineData("AER", true)]
    [InlineData("OPS2", true)]
    [InlineData("ABCDEF", true)]
    [InlineData("A", false)]           // one character is not a namespace
    [InlineData("ABCDEFG", false)]     // seven is past the column
    [InlineData("aer", false)]         // keys are shouted
    [InlineData("1AB", false)]         // must start with a letter
    [InlineData("AE-R", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AProjectKey_IsShortShoutedAndLetterLed(string? key, bool valid)
    {
        Assert.Equal(valid, EfHatchProject.IsValidKey(key));
    }

    // ---- Colour and icon format ----

    [Theory]
    [InlineData("#ab12ef", true)]
    [InlineData("#AB12EF", true)]
    [InlineData("red", false)]
    [InlineData("#ab1", false)]
    [InlineData("6b7280", false)]
    [InlineData("#gggggg", false)]
    [InlineData("rgb(1,2,3)", false)]
    [InlineData(null, false)]
    public void AProjectColour_IsASixDigitHexValue(string? color, bool valid)
    {
        Assert.Equal(valid, EfHatchProject.IsValidColor(color));
    }

    [Fact]
    public void AProjectColour_IsStoredInOneCase()
    {
        Assert.Equal("#ab12ef", EfHatchProject.NormalizeColor("#AB12EF"));
    }

    [Theory]
    [InlineData("ui-flask", true)]
    [InlineData("a", true)]
    [InlineData("UI-Flask", false)]   // icons are not shouted
    [InlineData("ui flask", false)]   // no spaces
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AProjectIcon_IsALowerCaseSlug(string? icon, bool valid)
    {
        Assert.Equal(valid, EfHatchProject.IsValidIcon(icon));
    }

    [Theory]
    [InlineData("epic", true)]
    [InlineData("story", true)]
    [InlineData("task", true)]
    [InlineData("bug", true)]
    [InlineData("Epic", false)]
    [InlineData("chore", false)]
    [InlineData(null, false)]
    public void AnIssueType_IsOneOfFour(string? type, bool valid)
    {
        Assert.Equal(valid, EfHatchIssue.IsValidType(type));
    }

    // ---- Helpers ----

    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The table an entity maps to, read off its <c>[Table]</c> attribute
    /// rather than through <c>GetTableName()</c>: these tests run on the
    /// in-memory provider, which has no relational model to ask and answers
    /// with the CLR type name instead.
    /// </summary>
    private static string TableName(IReadOnlyEntityType entity) =>
        entity.ClrType.GetCustomAttribute<TableAttribute>()!.Name!;

    private static IForeignKey ForeignKeyOn(HatchContext db, Type entity, string property) =>
        db.Model.FindEntityType(entity)!.GetForeignKeys()
            .Single(fk => fk.Properties.Count == 1 && fk.Properties[0].Name == property);

    internal static EfHatchIssue NewIssue(int projectId, int statusId, int number, string type, string title) => new()
    {
        ProjectId = projectId,
        Number = number,
        Type = type,
        Title = title,
        StatusId = statusId,
        Rank = number * 1024L,
        CreatedBy = "operator",
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private static async Task<(EfHatchProject Project, EfHatchStatus Status)> SeedAsync(HatchContext db)
    {
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        db.Projects.Add(project);
        db.Statuses.Add(status);
        await db.SaveChangesAsync();
        return (project, status);
    }

    private static HatchContext NewContext() =>
        new(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
