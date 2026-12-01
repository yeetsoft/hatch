using System.Globalization;
using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The brief is the Specification where an issue has one and the description where
/// it has none (HA-2921), and every place that measures it reads that one rule:
/// the gate that blocks a brief over its playbook's limit, the send-back beside
/// it, and the scan that counts the length in the database and loads the text
/// only for a row that could be over.
///
/// <para>The scan tests are on Postgres, because the thing under test is the SQL.
/// They point at <c>HATCH_TEST_DATABASE_URL</c>, which is dropped and recreated.</para>
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class BriefIsTheSpecificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private const string SkipReason =
        "HATCH_TEST_DATABASE_URL is unset - the counts come from a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.";

    private const int Limit = 1000;

    private static string Sentence(int length) =>
        $"its brief is {length.ToString("N0", CultureInfo.InvariantCulture)} characters, " +
        $"and this move is spawned on at most {Limit.ToString("N0", CultureInfo.InvariantCulture)} - cut it into tasks first";

    // ---- The rule, in memory ----

    private static EfHatchIssue Bare(string description, string specification) => new()
    {
        ProjectId = 1, Number = 1, Type = "story", Title = "t", StatusId = 1, Rank = 1, CreatedBy = "bo", CreatedAt = Now, UpdatedAt = Now,
        Description = description, Specification = specification,
    };

    [Fact]
    public void TheBrief_IsTheSpecification_WhereThereIsOne()
    {
        var issue = Bare(new string('d', 50), new string('s', 7));

        Assert.Equal(new string('s', 7), IssueBrief.Text(issue));
        Assert.Equal(7, IssueBrief.Length(issue));
    }

    [Fact]
    public void TheBrief_IsTheDescription_WhereThereIsNoSpecification()
    {
        var issue = Bare(new string('d', 50), "");

        Assert.Equal(new string('d', 50), IssueBrief.Text(issue));
        Assert.Equal(50, IssueBrief.Length(issue));
    }

    // ---- The gate and the send-back, through a scan ----

    [SkippableFact]
    public async Task ALongDescriptionWithAShortSpecification_IsNotBlocked_AndNotSentBack()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var connectionString = await SeedAsync();

        Scan? scan = null;
        await ReadCounter.MeasureAsync(connectionString, async db => scan = await ScanAsync(db));
        var byTitle = scan!.Rows.ToDictionary(r => r.Issue.Title);

        Assert.Null(byTitle["long description, short specification"].Blocked);
        Assert.False(byTitle["long description, short specification, doing"].Hop);
        Assert.Null(byTitle["description only"].Blocked);
    }

    [SkippableFact]
    public async Task AShortDescriptionWithALongSpecification_IsBlocked_AndSentBackWhereTheBoardSendsBack()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var connectionString = await SeedAsync();

        Scan? scan = null;
        await ReadCounter.MeasureAsync(connectionString, async db => scan = await ScanAsync(db));
        var byTitle = scan!.Rows.ToDictionary(r => r.Issue.Title);

        // The sentence carries the Specification's length, not the description's.
        Assert.Equal(Sentence(1001), byTitle["short description, long specification"].Blocked);
        Assert.Equal(BlockedKinds.Other, byTitle["short description, long specification"].BlockedKind);

        var sentBack = byTitle["short description, long specification, doing"];
        Assert.True(sentBack.Hop);
        Assert.Equal(HopKinds.SendBack, sentBack.HopKind);
    }

    // ---- What a scan loads ----

    [SkippableFact]
    public async Task AScan_ReadsTheBriefsLengthForRowsFarUnderTheLimit_AndLoadsNeitherText()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var connectionString = await SeedAsync(onlyFarUnder: true);

        var measured = await ReadCounter.MeasureAsync(connectionString, async db => await ScanAsync(db));

        // A long description under a short Specification is a short brief: two rows, no text read.
        Assert.DoesNotContain(measured.Statements, SelectsText);
    }

    [SkippableFact]
    public async Task AScan_LoadsTheTextOnlyOfTheRowsWhoseBriefCouldBeOver()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var connectionString = await SeedAsync();

        var measured = await ReadCounter.MeasureAsync(connectionString, async db => await ScanAsync(db));

        // The two long Specifications, in one statement. The long descriptions under short ones are not read.
        var reader = Assert.Single(measured.Statements, SelectsText);
        Assert.Equal(2, reader.Rows);
        foreach (var statement in measured.Statements) Assert.DoesNotContain("SearchVector", statement.Sql);
    }

    /// <summary>A statement that selects either text: a column outside <c>length()</c>.</summary>
    private static bool SelectsText(ReadCounter.Statement s)
    {
        var stripped = Regex.Replace(
            s.Sql, @"length\(\w+\.""(Description|Specification)""\)", "", RegexOptions.IgnoreCase);
        return stripped.Contains("\"Description\"", StringComparison.Ordinal)
            || stripped.Contains("\"Specification\"", StringComparison.Ordinal);
    }

    private static Task<Scan> ScanAsync(HatchContext db) =>
        new Dispatch(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now))
            .ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);

    /// <summary>
    /// A board with a playbook of limit <see cref="Limit"/> on to do and on doing, and the issues the tests name.
    /// With <paramref name="onlyFarUnder"/>, only the two whose briefs are tiny.
    /// </summary>
    private static async Task<string> SeedAsync(bool onlyFarUnder = false)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35, IsWip = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(todo, doing, review, done);

        var project = new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now.AddDays(-90) };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        EfHatchPlaybook Playbook(int from, int to) => new()
        {
            FromStatusId = from, ToStatusId = to, Types = "", Shape = "any", Prompt = "do the thing", Model = "sonnet", Effort = "high",
            BriefLimit = Limit, DeniedTools = EfHatchPlaybook.WriteDeniedTools(null), CreatedAt = Now, UpdatedAt = Now,
        };
        db.Playbooks.AddRange(Playbook(todo.Id, doing.Id), Playbook(doing.Id, review.Id));

        var number = 0;
        var rank = 0L;
        void File(string title, string description, string specification, EfHatchStatus status) =>
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = ++number, Type = "story", Title = title,
                Description = description, Specification = specification, StatusId = status.Id,
                Rank = 1024L * ++rank, CreatedBy = "bo", CreatedAt = Now.AddDays(-30), UpdatedAt = Now.AddDays(-1),
            });

        var longText = new string('a', 5000);
        File("long description, short specification", longText, new string('b', 10), todo);
        File("description only", new string('c', 10), "", todo);
        if (!onlyFarUnder)
        {
            File("short description, long specification", new string('d', 10), new string('e', 1001), todo);
            File("long description, short specification, doing", longText, new string('b', 10), doing);
            File("short description, long specification, doing", new string('d', 10), new string('e', 1001), doing);
        }

        await db.SaveChangesAsync();
        return connectionString;
    }
}
