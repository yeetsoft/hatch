using System.Text;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the work answer says changed since an issue was last broken down: the
/// earlier description, and the earlier Specification where a person changed it,
/// on a move that starts left of the column where code is written.
/// </summary>
/// <remarks>
/// The record is written through the real issue and attachment routes, so each
/// test reads what those routes leave behind rather than a row it planted.
/// </remarks>
public class WorkSinceBreakdownTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    // ---- What changed ----

    [Fact]
    public async Task APersonsChangeToTheDescription_CarriesTheEarlierDescriptionAlone()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, description: "what is asked now");

        var since = (await h.WorkAsync(key)).SinceBreakdown;

        Assert.NotNull(since);
        Assert.Equal("what was asked", since.DescriptionWas);
        Assert.Null(since.SpecificationWas);
    }

    [Fact]
    public async Task LaterEdits_KeepTheSameEarlierText_AndChangingItBackClearsIt()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, description: "second thoughts");
        await h.PersonPatchesAsync(key, description: "third thoughts");
        await h.PersonPatchesAsync(key, description: "fourth thoughts");

        Assert.Equal("what was asked", (await h.WorkAsync(key)).SinceBreakdown!.DescriptionWas);

        await h.PersonPatchesAsync(key, description: "what was asked");

        Assert.Null((await h.WorkAsync(key)).SinceBreakdown);
    }

    [Fact]
    public async Task NothingIsCarried_ForAnUnchangedDescription_NoSpecification_OrNoRecord()
    {
        var h = await NewAsync();

        var unchanged = await h.BrokenDownAsync("what was asked", "the breakdown");

        var noSpecification = await h.FileAsync("what was asked");
        await h.PersonPatchesAsync(noSpecification, description: "what is asked now");

        // A person's first Specification leaves no record behind.
        var noRecord = await h.FileAsync("what was asked");
        await h.PersonPatchesAsync(noRecord, specification: "a person's brief");
        await h.PersonPatchesAsync(noRecord, description: "what is asked now");

        Assert.NotNull(await h.RecordAsync(unchanged));
        Assert.Null(await h.RecordAsync(noRecord));
        Assert.Null((await h.WorkAsync(unchanged)).SinceBreakdown);
        Assert.Null((await h.WorkAsync(noSpecification)).SinceBreakdown);
        Assert.Null((await h.WorkAsync(noRecord)).SinceBreakdown);
    }

    [Fact]
    public async Task AnEmptyEarlierDescription_IsCarriedAsEmptyRatherThanNull()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("", "the breakdown");
        await h.PersonPatchesAsync(key, description: "now there are words");

        Assert.Equal("", (await h.WorkAsync(key)).SinceBreakdown!.DescriptionWas);
    }

    [Fact]
    public async Task AKeyBreakingItDownAgain_LeavesNothingToCarry()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, description: "what is asked now", specification: "a person's rewrite");
        Assert.NotNull((await h.WorkAsync(key)).SinceBreakdown);

        await h.KeyPatchesAsync(key, specification: "the new breakdown");

        Assert.Null((await h.WorkAsync(key)).SinceBreakdown);
    }

    // ---- A write that did not see the change ----

    [Fact]
    public async Task ANoteAddedWhereCodeIsWritten_LeavesTheDescriptionChangeStanding()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, description: "what is asked now");

        await h.MoveAsync(key, h.Doing);
        await h.KeyPatchesAsync(key, specification: "the breakdown, and a note");
        await h.MoveAsync(key, h.Todo);

        Assert.Equal("what was asked", (await h.WorkAsync(key)).SinceBreakdown?.DescriptionWas);
    }

    [Fact]
    public async Task AFileAKeyAttaches_LeavesTheDescriptionChangeStanding()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, description: "what is asked now");

        await h.MoveAsync(key, h.Doing);
        await h.KeyAttachesAsync(key);
        await h.MoveAsync(key, h.Todo);

        Assert.Equal("what was asked", (await h.WorkAsync(key)).SinceBreakdown?.DescriptionWas);
    }

    [Fact]
    public async Task ADescriptionChangedDuringAClaim_IsStillCarriedAfterThatKeyWritesTheSpecification()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.ClaimAsync(key);

        await h.PersonPatchesAsync(key, description: "what is asked now");
        await h.KeyPatchesAsync(key, specification: "written from what was asked");

        Assert.Equal("what was asked", (await h.WorkAsync(key)).SinceBreakdown?.DescriptionWas);
    }

    // ---- The Specification ----

    [Fact]
    public async Task APersonsChangeToTheSpecification_CarriesTheRecordedOne()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, specification: "a person's rewrite");

        var since = (await h.WorkAsync(key)).SinceBreakdown;

        Assert.NotNull(since);
        Assert.Equal("the breakdown", since.SpecificationWas);
        Assert.Null(since.DescriptionWas);
    }

    [Fact]
    public async Task ANoteOnlyAKeyAdded_IsNotCarriedAsAChange()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");

        await h.MoveAsync(key, h.Doing);
        await h.KeyPatchesAsync(key, specification: "the breakdown, and a note");
        await h.MoveAsync(key, h.Todo);

        Assert.NotEqual((await h.RecordAsync(key))!.Specification, (await h.WorkAsync(key)).Issue.Specification);
        Assert.Null((await h.WorkAsync(key)).SinceBreakdown?.SpecificationWas);
    }

    [Fact]
    public async Task AFileOnlyAKeyAttached_IsNotCarriedAsAChange()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");

        await h.MoveAsync(key, h.Doing);
        await h.KeyAttachesAsync(key);
        await h.MoveAsync(key, h.Todo);

        Assert.NotEqual((await h.RecordAsync(key))!.Specification, (await h.WorkAsync(key)).Issue.Specification);
        Assert.Null((await h.WorkAsync(key)).SinceBreakdown?.SpecificationWas);
    }

    [Fact]
    public async Task APersonsChangeToTheSpecification_OutlivesAKeysLaterNote()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, specification: "a person's rewrite");

        await h.MoveAsync(key, h.Doing);
        await h.KeyPatchesAsync(key, specification: "a person's rewrite, and a note");
        await h.MoveAsync(key, h.Todo);

        Assert.Equal("the breakdown", (await h.WorkAsync(key)).SinceBreakdown?.SpecificationWas);
    }

    [Fact]
    public async Task BothTextsChanged_BothAreCarried()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        await h.PersonPatchesAsync(key, description: "what is asked now", specification: "a person's rewrite");

        var since = (await h.WorkAsync(key)).SinceBreakdown;

        Assert.Equal(new WorkSinceBreakdownDto("what was asked", "the breakdown"), since);
    }

    // ---- Which dispatches carry it ----

    [Fact]
    public async Task WhereCodeIsWritten_NothingIsCarried()
    {
        var h = await NewAsync();
        var key = await h.ChangedAsync();

        await h.MoveAsync(key, h.Doing);

        Assert.Null((await h.WorkAsync(key)).SinceBreakdown);
    }

    [Fact]
    public async Task InReview_NothingIsCarried()
    {
        var h = await NewAsync();
        var key = await h.ChangedAsync();

        await h.MoveAsync(key, h.Review);

        Assert.Null((await h.WorkAsync(key)).SinceBreakdown);
    }

    [Fact]
    public async Task AHop_CarriesNothing()
    {
        var h = await NewAsync();
        var parent = await h.FileAsync("the story", type: "story");
        await h.MoveAsync(parent, h.Doing);
        var key = await h.ChangedAsync(type: "task", parentKey: parent);
        Assert.NotNull((await h.WorkAsync(key)).SinceBreakdown);

        await h.TickParentPullsAsync(h.Todo);
        var work = await h.WorkAsync(key);

        Assert.True(work.Hop);
        Assert.Null(work.SinceBreakdown);
    }

    [Fact]
    public async Task NextCarriesIt_AndNoRowOfTheQueueDoes()
    {
        var h = await NewAsync();
        var key = await h.ChangedAsync();
        h.BecomeAKey();

        var next = Value(await h.Work.GetNextWork(0, null, null, default));
        var queue = Value(await h.Work.GetQueue(0, null, default));

        Assert.Equal(key, next.Issue.Key);
        Assert.Equal(new WorkSinceBreakdownDto("what was asked", null), next.SinceBreakdown);
        Assert.Contains(queue, r => r.Issue.Key == key);
        var rows = JsonSerializer.Serialize(queue);
        Assert.DoesNotContain("SinceBreakdown", rows, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("what was asked", rows);
    }

    [Fact]
    public async Task WithoutTheDeclaration_EveryOtherFieldIsAsBefore()
    {
        var h = await NewAsync();
        var key = await h.BrokenDownAsync("what was asked", "the breakdown");
        h.BecomeAKey();

        // The Specification under `description` is not a change to the description.
        Assert.Null(Value(await h.Work.GetWork(key, null, default)).SinceBreakdown);

        await h.PersonPatchesAsync(key, description: "what is asked now");
        h.BecomeAKey();

        var older = Value(await h.Work.GetWork(key, null, default));
        var declared = Value(await h.Work.GetWork(key, null, default, specification: true));

        Assert.Equal("the breakdown", older.Issue.Description);
        Assert.Equal("what is asked now", declared.Issue.Description);
        Assert.Equal("what was asked", older.SinceBreakdown?.DescriptionWas);
        Assert.Equal(declared.SinceBreakdown, older.SinceBreakdown);

        var reshaped = declared with
        {
            Issue = declared.Issue with
            {
                Description = declared.Issue.Specification,
                DescriptionWrittenBy = declared.Issue.SpecificationWrittenBy,
                DescriptionWrittenByKind = declared.Issue.SpecificationWrittenByKind,
            },
        };
        Assert.Equal(JsonSerializer.Serialize(reshaped), JsonSerializer.Serialize(older));
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required HatchContext Db { get; init; }
        public required WorkControllerTests.StubCallerIdentity Caller { get; init; }
        public required IssuesController Issues { get; init; }
        public required IssueAttachmentsController Attachments { get; init; }
        public required WorkController Work { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int Todo { get; init; }
        public required int Doing { get; init; }
        public required int Review { get; init; }

        private const string RunnerName = "a-runner";

        public void BecomeAKey()
        {
            Caller.Person = null;
            Caller.Key = new EfApiKey { Name = RunnerName, Prefix = "hatch_ak_", Hash = [], CreatedAt = Now };
        }

        public void BecomeAPerson()
        {
            Caller.Key = null;
            Caller.Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now };
        }

        /// <summary>A person files an issue in the to-do column, with no Specification.</summary>
        public async Task<string> FileAsync(string description, string type = "story", string? parentKey = null)
        {
            BecomeAPerson();
            var created = Created(await Issues.CreateIssue(
                new IssueCreateRequest(ProjectId, type, "a thing", description, parentKey, null, null), default));
            Db.ChangeTracker.Clear();
            return created.Key;
        }

        /// <summary>A person files an issue and a key writes its Specification, which records the breakdown.</summary>
        public async Task<string> BrokenDownAsync(
            string description, string specification, string type = "story", string? parentKey = null)
        {
            var key = await FileAsync(description, type, parentKey);
            await KeyPatchesAsync(key, specification: specification);
            return key;
        }

        /// <summary>A broken-down issue whose description a person has changed since.</summary>
        public async Task<string> ChangedAsync(string type = "story", string? parentKey = null)
        {
            var key = await BrokenDownAsync("what was asked", "the breakdown", type, parentKey);
            await PersonPatchesAsync(key, description: "what is asked now");
            return key;
        }

        public Task KeyPatchesAsync(string key, string? specification = null)
        {
            BecomeAKey();
            return PatchAsync(key, null, specification);
        }

        public Task PersonPatchesAsync(string key, string? description = null, string? specification = null)
        {
            BecomeAPerson();
            return PatchAsync(key, description, specification);
        }

        private async Task PatchAsync(string key, string? description, string? specification)
        {
            Value(await Issues.PatchIssue(
                key, new IssuePatchRequest(null, description, null, null, null, null, null, null, null, null, Specification: specification), default));
            Db.ChangeTracker.Clear();
        }

        public async Task KeyAttachesAsync(string key)
        {
            BecomeAKey();
            var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF\n");
            var file = new FormFile(new MemoryStream(pdf), 0, pdf.Length, "file", "notes.pdf")
            {
                Headers = new HeaderDictionary(),
                ContentType = "application/pdf",
            };
            Value(await Attachments.PostIssueAttachment(key, file, default));
            Db.ChangeTracker.Clear();
        }

        /// <summary>The work answer for one issue, asked by a runner that reads the Specification.</summary>
        public async Task<WorkDto> WorkAsync(string key)
        {
            BecomeAKey();
            Db.ChangeTracker.Clear();
            return Value(await Work.GetWork(key, null, default, specification: true));
        }

        private static int NumberOf(string key) => int.Parse(key[(key.IndexOf('-') + 1)..]);

        public async Task<EfHatchIssueBreakdown?> RecordAsync(string key)
        {
            Db.ChangeTracker.Clear();
            var id = (await Db.Issues.AsNoTracking().SingleAsync(i => i.Number == NumberOf(key))).Id;
            return await Db.IssueBreakdowns.AsNoTracking().SingleOrDefaultAsync(b => b.IssueId == id);
        }

        public async Task MoveAsync(string key, int statusId)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.StatusId = statusId;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>A live claim held by the key, taken a minute ago.</summary>
        public async Task ClaimAsync(string key)
        {
            var issue = await Db.Issues.SingleAsync(i => i.Number == NumberOf(key));
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = RunnerName;
            issue.ClaimRunner = "a-machine";
            issue.ClaimedAt = Time.GetUtcNow().AddMinutes(-1);
            issue.ClaimHeartbeatAt = Time.GetUtcNow();
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task TickParentPullsAsync(int statusId)
        {
            var status = await Db.Statuses.SingleAsync(s => s.Id == statusId);
            status.ParentPulls = true;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var todo = new EfHatchStatus { Name = "to do", SortOrder = 10 };
        var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(project, todo, doing, review, done);
        await db.SaveChangesAsync();

        db.Add(new EfHatchPlaybook
        {
            FromStatusId = todo.Id,
            ToStatusId = doing.Id,
            Types = "",
            Shape = "any",
            Prompt = "do the thing",
            Model = "sonnet",
            Effort = "high",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new WorkControllerTests.StubCallerIdentity();
        var actors = new StubActorDirectory();
        var ranks = new RankService(db);

        var runners = new Runners(
            Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(
            coreDb, Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), time, NullLogger<AuthService>.Instance);

        return new Harness
        {
            Db = db,
            Caller = caller,
            Issues = new IssuesController(db, ranks, actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Attachments = new IssueAttachmentsController(db, time, caller),
            Work = new WorkController(
                db, actors, TestClaims.With(), time, Options.Create(new HatchOptions()), ranks, caller, runners, keys,
                new RunnerSessions(runners),
                new ChangelogMessages(new ChatOutbox(db, time), new ChatLinks(Options.Create(new HatchOptions())), db)),
            Time = time,
            ProjectId = project.Id,
            Todo = todo.Id,
            Doing = doing.Id,
            Review = review.Id,
        };
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
