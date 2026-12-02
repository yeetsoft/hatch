using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The upgrade's step over old issues (HA-2968), against real rows: each case a
/// history can come to is seeded in the real database, the step is run, and the
/// issue is read back. The people and keys are seeded in the core tables, the
/// way <see cref="IssueTextWriterDirectoryTests"/> does, with the wall off and
/// the local person named.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class IssueTextSplitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    // ---- One case each ----

    [SkippableFact]
    public async Task APersonsTextAKeyThenRewrote_IsSplit_AndTheEventHoldsBothTextsAsTheyWere()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ada", "person words", [("Claude", "key rewrite")])).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("person words", issue.Description);
        Assert.Equal(("Ada", "person"), (issue.DescriptionWrittenBy, issue.DescriptionWrittenByKind));
        Assert.Equal("key rewrite", issue.Specification);
        Assert.Equal(("Claude", "key"), (issue.SpecificationWrittenBy, issue.SpecificationWrittenByKind));
        Assert.Null(issue.LeftWholeReason);

        var split = Assert.Single(await h.EventsAsync(id, EfHatchIssueEvent.TextsSplit));
        Assert.Equal(ReflectionCadenceJob.Actor, split.Actor);
        Assert.Equal(Now, split.At);
        using var doc = JsonDocument.Parse(split.Payload!);
        Assert.Equal("key rewrite", doc.RootElement.GetProperty("from").GetProperty("description").GetString());
        Assert.Equal("", doc.RootElement.GetProperty("from").GetProperty("specification").GetString());
        Assert.Equal("person words", doc.RootElement.GetProperty("to").GetProperty("description").GetString());
        Assert.Equal("key rewrite", doc.RootElement.GetProperty("to").GetProperty("specification").GetString());

        Assert.Empty(await h.EventsAsync(id, EfHatchIssueEvent.Respecified));
        Assert.Single(await h.EventsAsync(id, EfHatchIssueEvent.Redescribed));
    }

    [SkippableFact]
    public async Task ATextOnlyAKeyWrote_BecomesTheSpecification_NamingTheKey()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Claude", "key text")).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("", issue.Description);
        Assert.Null(issue.DescriptionWrittenBy);
        Assert.Null(issue.DescriptionWrittenByKind);
        Assert.Equal("key text", issue.Specification);
        Assert.Equal(("Claude", "key"), (issue.SpecificationWrittenBy, issue.SpecificationWrittenByKind));

        var row = await h.RowAsync(id);
        Assert.NotNull(row);
        Assert.Equal("", row.Description);
        Assert.Equal("key text", row.Specification);
        Assert.False(row.ChangedByPerson);
        Assert.Single(await h.EventsAsync(id, EfHatchIssueEvent.TextsSplit));
    }

    [SkippableFact]
    public async Task ANameThatIsNobodys_LeavesTheTicketWhole_WithTheName()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ghost", "old words", [("Claude", "newer words")])).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("newer words", issue.Description);
        Assert.Equal("", issue.Specification);
        Assert.Equal((LeftWholeReasons.UnknownWriter, "Ghost"), (issue.LeftWholeReason, issue.LeftWholeName));
        Assert.Null(issue.DescriptionWrittenBy);
        await h.AssertNothingElseAsync(id);
    }

    /// <summary>A person and a key both go by the name in the directory here, and neither is asked.</summary>
    [SkippableTheory]
    [InlineData("operator", null, "typed words")]
    [InlineData("operator", "Claude", "newer words")]
    [InlineData("Ada", "operator", "newer words")]
    public async Task ATicketUnderTheUnattributedName_IsLeftWhole_WithTheName(string createdBy, string? editor, string held)
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync(createdBy, "typed words", editor is null ? null : [(editor, "newer words")])).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal(held, issue.Description);
        Assert.Equal("", issue.Specification);
        Assert.Equal((LeftWholeReasons.UnknownWriter, "operator"), (issue.LeftWholeReason, issue.LeftWholeName));
        Assert.Null(issue.DescriptionWrittenBy);
        await h.AssertNothingElseAsync(id);
        Assert.Equal(editor is null ? 0 : 1, (await h.EventsAsync(id, EfHatchIssueEvent.Redescribed)).Count);
    }

    [SkippableFact]
    public async Task ANameThatIsAPersonsAndAKeys_LeavesTheTicketWhole_WithTheName()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Dual", "words")).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("words", issue.Description);
        Assert.Equal((LeftWholeReasons.SharedName, "Dual"), (issue.LeftWholeReason, issue.LeftWholeName));
        await h.AssertNothingElseAsync(id);
    }

    [SkippableFact]
    public async Task ATextOnlyAPersonWrote_NamesThePerson_AndChangesNothingElse()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ada", "first", [("Lou", "second")])).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("second", issue.Description);
        Assert.Equal(("Lou", "person"), (issue.DescriptionWrittenBy, issue.DescriptionWrittenByKind));
        Assert.Equal("", issue.Specification);
        Assert.Null(issue.LeftWholeReason);
        await h.AssertNothingElseAsync(id);
    }

    [SkippableFact]
    public async Task ATicketThatHoldsASpecification_KeepsItWithItsWriter_AndItsRowFollowsTheDescription()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ada", "person words", [("Claude", "key rewrite")], specification: "held spec",
            tweak: i =>
            {
                i.SpecificationWrittenBy = "Dual";
                i.SpecificationWrittenByKind = "key";
            })).Id;
        await h.AddRowAsync(id, "key rewrite", "held spec", changedByPerson: true);

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("person words", issue.Description);
        Assert.Equal(("Ada", "person"), (issue.DescriptionWrittenBy, issue.DescriptionWrittenByKind));
        Assert.Equal("held spec", issue.Specification);
        Assert.Equal(("Dual", "key"), (issue.SpecificationWrittenBy, issue.SpecificationWrittenByKind));

        var row = await h.RowAsync(id);
        Assert.NotNull(row);
        Assert.Equal("person words", row.Description);
        Assert.Equal("held spec", row.Specification);
        Assert.True(row.ChangedByPerson);
        Assert.Single(await h.EventsAsync(id, EfHatchIssueEvent.TextsSplit));
    }

    [SkippableFact]
    public async Task APersonsEditAfterARewrite_LeavesTheTicketWhole()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ada", "one", [("Claude", "two"), ("Ada", "three")])).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("three", issue.Description);
        Assert.Equal((LeftWholeReasons.PersonAfterSession, (string?)null), (issue.LeftWholeReason, issue.LeftWholeName));
        await h.AssertNothingElseAsync(id);
    }

    [SkippableFact]
    public async Task AHistoryThatDoesNotJoinUp_LeavesTheTicketWhole()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ada", "one", [("Claude", "two")], description: "something else")).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("something else", issue.Description);
        Assert.Equal((LeftWholeReasons.BrokenHistory, (string?)null), (issue.LeftWholeReason, issue.LeftWholeName));
        await h.AssertNothingElseAsync(id);
    }

    [SkippableTheory]
    [InlineData("the board")]
    [InlineData("Hatch")]
    public async Task ATicketUnderABoardName_IsReadAsAKeys_UnderThatName(string name)
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync(name, "the board's words")).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Equal("", issue.Description);
        Assert.Equal("the board's words", issue.Specification);
        Assert.Equal((name, "key"), (issue.SpecificationWrittenBy, issue.SpecificationWrittenByKind));
    }

    [SkippableFact]
    public async Task AWhitespaceOnlyDescription_IsNeverRead()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ghost", " \t\r\n  ")).Id;

        await h.RunAsync();

        var issue = await h.IssueAsync(id);
        Assert.Null(issue.LeftWholeReason);
        Assert.Equal(" \t\r\n  ", issue.Description);
        Assert.Contains("nothing to read", Assert.Single(h.Logger.Information));
    }

    [SkippableFact]
    public async Task ATicketThatAlreadyNamesAPerson_IsNotRead()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ghost", "one", [("Ada", "two")],
            tweak: i =>
            {
                i.DescriptionWrittenBy = "Ada";
                i.DescriptionWrittenByKind = "person";
            })).Id;

        await h.RunAsync();

        Assert.Null((await h.IssueAsync(id)).LeftWholeReason);
        Assert.Contains("nothing to read", Assert.Single(h.Logger.Information));
    }

    // ---- The whole board ----

    [SkippableFact]
    public async Task ASecondRun_ChangesNoRow_AndATicketFiledAfterTheFirst_IsLeftAsItWas()
    {
        await using var h = await NewAsync();
        await h.SeedEveryCaseAsync();

        await h.RunAsync();
        var afterFirst = await h.SnapshotAsync();

        var later = (await h.FileAsync("Ada", "filed later", tweak: i =>
        {
            i.DescriptionWrittenBy = "Ada";
            i.DescriptionWrittenByKind = "person";
        })).Id;
        var noText = (await h.FileAsync("Claude", "")).Id;
        var beforeSecond = await h.SnapshotAsync();

        h.Logger.Lines.Clear();
        await h.RunAsync();

        Assert.NotEqual(afterFirst, beforeSecond);
        Assert.Equal(beforeSecond, await h.SnapshotAsync());
        Assert.Contains("nothing to read", Assert.Single(h.Logger.Information));
        Assert.Equal("filed later", (await h.IssueAsync(later)).Description);
        Assert.Equal("", (await h.IssueAsync(noText)).Description);
    }

    [SkippableFact]
    public async Task EveryCase_LeavesUpdatedAtAsItWas_AndTheBriefASessionIsHandedTheSame()
    {
        await using var h = await NewAsync();
        await h.SeedEveryCaseAsync();
        var before = await h.BriefsAsync();

        await h.RunAsync();

        var after = await h.BriefsAsync();
        Assert.Equal(before.Count, after.Count);
        foreach (var (id, was) in before)
        {
            Assert.Equal(was.UpdatedAt, after[id].UpdatedAt);
            Assert.Equal(was.Brief, after[id].Brief);
        }
    }

    [SkippableFact]
    public async Task ASplitTickets_RowHoldsItsNewDescription_SoTheNextBreakdownShowsNoChange_AndAPersonsLaterEditStillShows()
    {
        await using var h = await NewAsync();
        var id = (await h.FileAsync("Ada", "person words", [("Claude", "key rewrite")])).Id;

        await h.RunAsync();

        var row = (await h.RowAsync(id))!;
        var issue = await h.IssueAsync(id);
        Assert.Equal(row.Description, issue.Description);
        Assert.Null(SinceBreakdown.Compare(row.Description, row.Specification, row.ChangedByPerson, issue.Description, issue.Specification));
        Assert.Null(await SinceBreakdown.ReadAsync(h.Db, issue, default));

        // A person's edit after the upgrade is news, as it is on any ticket.
        issue.Description = "what is asked now";
        var since = await SinceBreakdown.ReadAsync(h.Db, issue, default);
        Assert.Equal("person words", since?.DescriptionWas);
    }

    [SkippableFact]
    public async Task TheLog_IsOneLineOfCounts_NamingNoTicketAndPrintingNoText()
    {
        await using var h = await NewAsync();
        await h.SeedEveryCaseAsync();

        await h.RunAsync();

        var line = Assert.Single(h.Logger.Information);
        Assert.Contains("read 13, split 2, key's text alone 3, named a person 1, left whole for "
            + "4 unknown writer, 1 shared name, 1 person after session, 1 broken history", line);
        foreach (var secret in new[] { "SP-", "person words", "key rewrite", "key text", "old words", "typed words", "Ghost", "Dual", "Ada", "operator", "held spec", "newer words" })
            Assert.DoesNotContain(secret, line);
    }

    [SkippableFact]
    public async Task AnEmptyBoard_LogsTheOneLineSayingThereIsNothingToRead()
    {
        await using var h = await NewAsync();

        await h.RunAsync();

        Assert.Equal("Splitting old issue texts: there was nothing to read.", Assert.Single(h.Logger.Information));
    }

    [SkippableFact]
    public async Task ManyTickets_AreTakenInBatches_AndAFailurePartWayKeepsTheSavedBatchesForTheNextRun()
    {
        await using var h = await NewAsync();
        for (var n = 0; n < 230; n++) h.Db.Issues.Add(h.NewIssue("Claude", $"key text {n}"));
        await h.Db.SaveChangesAsync();
        h.Db.ChangeTracker.Clear();

        var failing = new FailingContext(h.Options, failOn: 2);
        var directory = await h.DirectoryAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => IssueTextSplit.RunAsync(failing, directory, Now, h.Logger, default));
        await failing.DisposeAsync();

        var error = Assert.Single(h.Logger.Lines, l => l.Level == LogLevel.Error).Message;
        Assert.Contains("batch 2", error);
        Assert.Contains("issue ids 101 to 200", error);
        Assert.DoesNotContain("key text", error);

        h.Db.ChangeTracker.Clear();
        Assert.Equal(100, await h.Db.Issues.CountAsync(i => i.Description == ""));

        h.Logger.Lines.Clear();
        await h.RunAsync();

        Assert.Equal(230, await h.Db.Issues.CountAsync(i => i.Description == ""));
        Assert.Contains("read 130", Assert.Single(h.Logger.Information));
        Assert.Equal(230, await h.Db.IssueEvents.CountAsync(e => e.Kind == EfHatchIssueEvent.TextsSplit));
    }

    [Fact]
    public void TheHatchModule_RegistersTheStep_AsAMigrationStep()
    {
        var services = new ServiceCollection().AddHatchModule(new ConfigurationBuilder().Build());

        var step = Assert.Single(services, d => d.ServiceType == typeof(IModuleMigrationStep));
        Assert.Equal(typeof(IssueTextSplitStep), step.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, step.Lifetime);
    }

    // ---- Harness ----

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;
        var db = new HatchContext(options);

        var project = new EfHatchProject { Key = "SP", Name = "Split", CreatedAt = T0 };
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
        db.AddRange(project, todo);
        await db.SaveChangesAsync();

        return new Harness { Db = db, Options = options, ProjectId = project.Id, StatusId = todo.Id };
    }

    private sealed class FailingContext(DbContextOptions<HatchContext> options, int failOn) : HatchContext(options)
    {
        private int saves;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            ++saves == failOn ? throw new InvalidOperationException("the save failed") : base.SaveChangesAsync(cancellationToken);
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IEnumerable<string> Information => Lines.Where(l => l.Level == LogLevel.Information).Select(l => l.Message);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }

    private sealed class Harness : IAsyncDisposable
    {
        private int next;

        public required HatchContext Db { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required int ProjectId { get; init; }
        public required int StatusId { get; init; }
        public CapturingLogger Logger { get; } = new();

        /// <summary>
        /// The people and keys the histories name: Ada and Lou are people, Claude is a key, Dual is both. A
        /// person and a key hold <c>operator</c> too, which the directory never asks them about.
        /// </summary>
        public async Task<IssueTextWriterDirectory> DirectoryAsync()
        {
            var core = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            core.Add(new EfPerson { Id = Guid.NewGuid(), Name = "Ada", CreatedAt = T0, UpdatedAt = T0 });
            core.Add(new EfPerson { Id = Guid.NewGuid(), Name = "Dual", CreatedAt = T0, UpdatedAt = T0 });
            core.Add(Key("Claude"));
            core.Add(Key("Dual"));
            core.Add(new EfPerson { Id = Guid.NewGuid(), Name = CallerIdentity.Unattributed, CreatedAt = T0, UpdatedAt = T0 });
            core.Add(Key(CallerIdentity.Unattributed));
            await core.SaveChangesAsync();

            var options = Wrap(new AuthOptions { Enabled = false, LocalPerson = new LocalPersonOptions { Name = "" } });
            return await IssueTextWriterDirectory.BuildAsync(core, new StubSiteSettings(localPersonName: "Lou"), options, default);
        }

        private static IOptions<T> Wrap<T>(T value) where T : class => Microsoft.Extensions.Options.Options.Create(value);

        private static EfApiKey Key(string name) => new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Prefix = "hatch_ak_abc",
            Hash = Guid.NewGuid().ToByteArray(),
            CreatedAt = T0,
        };

        public async Task RunAsync()
        {
            Db.ChangeTracker.Clear();
            await IssueTextSplit.RunAsync(Db, await DirectoryAsync(), Now, Logger, default);
            Db.ChangeTracker.Clear();
        }

        public EfHatchIssue NewIssue(string createdBy, string description, string specification = "")
        {
            var number = ++next;
            return new EfHatchIssue
            {
                ProjectId = ProjectId,
                Number = number,
                Type = "task",
                Title = $"issue {number}",
                Description = description,
                Specification = specification,
                StatusId = StatusId,
                Rank = number * 1024,
                CreatedBy = createdBy,
                CreatedAt = T0,
                UpdatedAt = T0.AddDays(number),
            };
        }

        /// <summary>
        /// Files an issue as <paramref name="createdBy"/> wrote <paramref name="first"/>, then writes one
        /// <c>redescribed</c> event for each edit, oldest first. The issue holds the last text, or
        /// <paramref name="description"/> where a case wants a history that does not end there.
        /// </summary>
        public async Task<EfHatchIssue> FileAsync(
            string createdBy, string first, (string Actor, string To)[]? edits = null, string specification = "",
            string? description = null, Action<EfHatchIssue>? tweak = null)
        {
            edits ??= [];
            var issue = NewIssue(createdBy, description ?? (edits.Length == 0 ? first : edits[^1].To), specification);
            tweak?.Invoke(issue);
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();

            var from = first;
            for (var i = 0; i < edits.Length; i++)
            {
                Db.IssueEvents.Add(new EfHatchIssueEvent
                {
                    IssueId = issue.Id,
                    Actor = edits[i].Actor,
                    Kind = EfHatchIssueEvent.Redescribed,
                    Payload = JsonSerializer.Serialize(new { from, to = edits[i].To }),
                    At = T0.AddMinutes(i + 1),
                });
                from = edits[i].To;
            }

            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
            return issue;
        }

        public async Task AddRowAsync(long issueId, string description, string specification, bool changedByPerson)
        {
            Db.IssueBreakdowns.Add(new EfHatchIssueBreakdown
            {
                IssueId = issueId,
                Description = description,
                Specification = specification,
                ChangedByPerson = changedByPerson,
            });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>One of each case a history can come to, and three the step must not read.</summary>
        public async Task SeedEveryCaseAsync()
        {
            await FileAsync("Ada", "person words", [("Claude", "key rewrite")]);
            await FileAsync("Claude", "key text");
            await FileAsync("Ghost", "old words", [("Claude", "newer words")]);
            await FileAsync("Dual", "shared words");
            await FileAsync("Ada", "first", [("Lou", "second")]);

            var held = await FileAsync("Ada", "held person words", [("Claude", "held key rewrite")], specification: "held spec",
                tweak: i =>
                {
                    i.SpecificationWrittenBy = "Dual";
                    i.SpecificationWrittenByKind = "key";
                });
            await AddRowAsync(held.Id, "held key rewrite", "held spec", changedByPerson: true);

            await FileAsync("Ada", "one", [("Claude", "two"), ("Ada", "three")]);
            await FileAsync("Ada", "one", [("Claude", "two")], description: "something else");
            await FileAsync(ReflectionCadenceJob.Actor, "the board's words");
            await FileAsync("Hatch", "Hatch's words");

            // Under the name of a caller nobody could identify: left whole, all three.
            await FileAsync(CallerIdentity.Unattributed, "typed words");
            await FileAsync(CallerIdentity.Unattributed, "typed words", [("Claude", "newer words")]);
            await FileAsync("Ada", "person words", [(CallerIdentity.Unattributed, "typed words")]);

            // Not read: white space alone, a person already named, and no text.
            await FileAsync("Ghost", " \t\r\n ");
            await FileAsync("Ghost", "one", [("Ada", "two")], tweak: i =>
            {
                i.DescriptionWrittenBy = "Ada";
                i.DescriptionWrittenByKind = "person";
            });
            await FileAsync("Ghost", "");
        }

        public async Task<EfHatchIssue> IssueAsync(long id)
        {
            Db.ChangeTracker.Clear();
            return await Db.Issues.AsNoTracking().SingleAsync(i => i.Id == id);
        }

        public async Task<EfHatchIssueBreakdown?> RowAsync(long id)
        {
            Db.ChangeTracker.Clear();
            return await Db.IssueBreakdowns.AsNoTracking().SingleOrDefaultAsync(b => b.IssueId == id);
        }

        public async Task<List<EfHatchIssueEvent>> EventsAsync(long id, string kind)
        {
            Db.ChangeTracker.Clear();
            return await Db.IssueEvents.AsNoTracking().Where(e => e.IssueId == id && e.Kind == kind).ToListAsync();
        }

        /// <summary>A ticket left whole, or one a person's text only named, gets no row and no event of the upgrade's.</summary>
        public async Task AssertNothingElseAsync(long id)
        {
            Assert.Null(await RowAsync(id));
            Assert.Empty(await EventsAsync(id, EfHatchIssueEvent.TextsSplit));
        }

        public async Task<Dictionary<long, (DateTimeOffset UpdatedAt, string Brief)>> BriefsAsync()
        {
            Db.ChangeTracker.Clear();
            return (await Db.Issues.AsNoTracking().ToListAsync())
                .ToDictionary(i => i.Id, i => (i.UpdatedAt, IssueBrief.Text(i)));
        }

        /// <summary>Everything the step could have changed, as one string, so two states compare with one assertion.</summary>
        public async Task<string> SnapshotAsync()
        {
            Db.ChangeTracker.Clear();
            var issues = (await Db.Issues.AsNoTracking().OrderBy(i => i.Id).ToListAsync()).Select(i => new
            {
                i.Id, i.Description, i.Specification, i.DescriptionWrittenBy, i.DescriptionWrittenByKind,
                i.SpecificationWrittenBy, i.SpecificationWrittenByKind, i.LeftWholeReason, i.LeftWholeName, i.UpdatedAt,
            });
            var events = (await Db.IssueEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync())
                .Select(e => new { e.Id, e.IssueId, e.Actor, e.Kind, e.Payload, e.At });
            var rows = await Db.IssueBreakdowns.AsNoTracking().OrderBy(b => b.IssueId).ToListAsync();
            return JsonSerializer.Serialize(new { issues, events, rows = rows.Select(b => new { b.IssueId, b.Description, b.Specification, b.ChangedByPerson }) });
        }

        public async ValueTask DisposeAsync() => await Db.DisposeAsync();
    }
}
