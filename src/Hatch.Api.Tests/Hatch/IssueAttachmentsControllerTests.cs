using System.Text;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A file uploaded onto an issue: stored under the issue's project, linked at
/// the end of a text in the same save: a key's link ends the Specification, a
/// person's ends the description. Who may reach the route is held
/// by <c>AdminSurfaceTests</c> and the scope matrix, so these test the action.
/// </summary>
public class IssueAttachmentsControllerTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF\n");

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 1];

    private static readonly DateTimeOffset Now = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);

    // ---- What an upload does ----

    [Fact]
    public async Task APng_IsStoredUnderTheIssuesProject_AndLinkedAsAnImageAfterABlankLine()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("What this is about.");

        var dto = Value(await w.PostAsync(key, PngSignature, "shot.png"));

        var row = await w.Db.Attachments.SingleAsync();
        Assert.Equal(w.ProjectId, row.ProjectId);
        Assert.Equal(dto, AttachmentsController.ToDto(row));
        Assert.Equal("image/png", dto.ContentType);
        Assert.Equal($"What this is about.\n\n![shot.png](/api/images/{dto.Id})", await w.DescriptionAsync(key));
    }

    [Fact]
    public async Task APdf_IsLinkedAsADownload()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.");

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        Assert.Equal($"Text.\n\n[report.pdf](/api/attachments/{dto.Id})", await w.DescriptionAsync(key));
    }

    [Fact]
    public async Task BracketsInAName_AreEscapedInTheLink()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.");

        var dto = Value(await w.PostAsync(key, Pdf, "a [b] c.pdf", "application/pdf"));

        Assert.EndsWith($"[a \\[b\\] c.pdf](/api/attachments/{dto.Id})", await w.DescriptionAsync(key));
    }

    [Fact]
    public async Task AnEmptyDescription_BecomesTheLineAlone()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("");

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        Assert.Equal($"[report.pdf](/api/attachments/{dto.Id})", await w.DescriptionAsync(key));
    }

    [Fact]
    public async Task ADescriptionEndingInANewline_GetsOneBlankLine_NotTwo()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.\n");

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        Assert.Equal($"Text.\n\n[report.pdf](/api/attachments/{dto.Id})", await w.DescriptionAsync(key));
    }

    [Fact]
    public async Task TwoUploads_LeaveBothLinesInOrder()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.");

        var first = Value(await w.PostAsync(key, Pdf, "one.pdf", "application/pdf"));
        var second = Value(await w.PostAsync(key, PngSignature, "two.png"));

        Assert.Equal(
            $"Text.\n\n[one.pdf](/api/attachments/{first.Id})\n\n![two.png](/api/images/{second.Id})",
            await w.DescriptionAsync(key));
    }

    // ---- What it records ----

    [Fact]
    public async Task ARedescribedEvent_NamesTheCaller_CarriesFromAndTo_AndMovesUpdatedAt()
    {
        var w = await NewAsync(person: true);
        var key = await w.IssueAsync("Text.");
        w.Time.Advance(TimeSpan.FromHours(1));

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        var issue = await w.Db.Issues.SingleAsync();
        var evt = await w.Db.IssueEvents.SingleAsync();
        Assert.Equal(EfHatchIssueEvent.Redescribed, evt.Kind);
        Assert.Equal("Nathan", evt.Actor);
        Assert.Equal(Now.AddHours(1), evt.At);
        var payload = JsonDocument.Parse(evt.Payload!).RootElement;
        Assert.Equal("Text.", payload.GetProperty("from").GetString());
        Assert.Equal($"Text.\n\n[report.pdf](/api/attachments/{dto.Id})", payload.GetProperty("to").GetString());
        Assert.Equal(Now.AddHours(1), issue.UpdatedAt);
    }

    [Fact]
    public async Task AKeysEvent_NamesTheKey_AndItsUploadRecordsNoUploader()
    {
        var w = await NewAsync(person: false);
        var key = await w.IssueAsync("Text.");

        Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        var evt = await w.Db.IssueEvents.SingleAsync();
        Assert.Equal("hatch", evt.Actor);
        Assert.Equal(EfHatchIssueEvent.Respecified, evt.Kind);
        Assert.Null((await w.Db.Attachments.SingleAsync()).CreatedById);
    }

    [Fact]
    public async Task AKeysUpload_LinksFromTheSpecification_AndLeavesAPersonsDescriptionAlone()
    {
        var w = await NewAsync(person: false);
        var key = await w.IssueAsync("A person's words.");
        var row = await w.Db.Issues.SingleAsync();
        row.DescriptionWrittenBy = "Nathan";
        row.DescriptionWrittenByKind = "person";
        await w.Db.SaveChangesAsync();

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        var read = await w.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal("A person's words.", read.Description);
        Assert.Equal("Nathan", read.DescriptionWrittenBy);
        Assert.Equal("person", read.DescriptionWrittenByKind);
        Assert.Equal($"[report.pdf](/api/attachments/{dto.Id})", read.Specification);
        Assert.Equal("hatch", read.SpecificationWrittenBy);
        Assert.Equal("key", read.SpecificationWrittenByKind);
    }

    [Fact]
    public async Task AKeysUpload_OntoASpecification_AppendsAfterOneBlankLine_AndRecordsFromAndTo()
    {
        var w = await NewAsync(person: false);
        var key = await w.IssueAsync("Text.");
        var row = await w.Db.Issues.SingleAsync();
        row.Specification = "Hatch's words.";
        await w.Db.SaveChangesAsync();

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        var read = await w.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal($"Hatch's words.\n\n[report.pdf](/api/attachments/{dto.Id})", read.Specification);
        var payload = JsonDocument.Parse((await w.Db.IssueEvents.SingleAsync()).Payload!).RootElement;
        Assert.Equal("Hatch's words.", payload.GetProperty("from").GetString());
        Assert.Equal(read.Specification, payload.GetProperty("to").GetString());
    }

    [Fact]
    public async Task APersonsUpload_LeavesTheSpecificationAlone()
    {
        var w = await NewAsync(person: true);
        var key = await w.IssueAsync("Text.");
        var row = await w.Db.Issues.SingleAsync();
        row.Specification = "Hatch's words.";
        await w.Db.SaveChangesAsync();

        var dto = Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        var read = await w.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal($"Text.\n\n[report.pdf](/api/attachments/{dto.Id})", read.Description);
        Assert.Equal("Hatch's words.", read.Specification);
        Assert.Equal("person", read.DescriptionWrittenByKind);
        Assert.Equal(EfHatchIssueEvent.Redescribed, (await w.Db.IssueEvents.SingleAsync()).Kind);
    }

    [Fact]
    public async Task APersonsUpload_RecordsWhoMadeIt()
    {
        var w = await NewAsync(person: true);
        var key = await w.IssueAsync("Text.");

        Value(await w.PostAsync(key, Pdf, "report.pdf", "application/pdf"));

        Assert.Equal(w.Person!.Id, (await w.Db.Attachments.SingleAsync()).CreatedById);
    }

    // ---- Keys that name nothing, or nothing the caller can see ----

    [Theory]
    [InlineData("AER-999")]
    [InlineData("nonsense")]
    [InlineData("")]
    public async Task AnUnknownOrMalformedKey_Is404(string key)
    {
        var w = await NewAsync();
        await w.IssueAsync("Text.");

        var result = await w.PostAsync(key, Pdf, "report.pdf", "application/pdf");

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Empty(w.Db.Attachments);
    }

    [Fact]
    public async Task AnUnknownKey_Is404EvenWithNoFile()
    {
        var w = await NewAsync();

        var result = await w.Controller.PostIssueAttachment("AER-999", null, default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task AKeyScopedToA_UploadingOntoBsIssue_Is404_StoresNothing_AndLeavesTheDescriptionAlone()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        int projectA;
        await using (var seed = new HatchContext(options))
        {
            var a = new EfHatchProject { Key = "AAA", Name = "A", CreatedAt = Now };
            var b = new EfHatchProject { Key = "BBB", Name = "B", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
            seed.AddRange(a, b, status);
            await seed.SaveChangesAsync();
            projectA = a.Id;
            seed.Issues.Add(NewIssue(b.Id, status.Id, "B text."));
            await seed.SaveChangesAsync();
        }

        var scoped = ScopeSeed.Request(options, ScopeSeed.Only(projectA));
        var controller = NewController(scoped, new StubCaller { Key = KeyOf("hatch") });

        var result = await controller.PostIssueAttachment("BBB-1", FileOf(Pdf, "a.pdf", "application/pdf"), default);

        Assert.IsType<NotFoundResult>(result.Result);
        await using var db = new HatchContext(options);
        Assert.Empty(db.Attachments);
        Assert.Empty(db.IssueEvents);
        Assert.Equal("B text.", (await db.Issues.SingleAsync()).Description);
    }

    // ---- Refusals store nothing ----

    [Fact]
    public async Task NoFile_Is400WithItsSentence_AndNothingChanges()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.");

        var result = await w.Controller.PostIssueAttachment(key, null, default);

        await w.AssertRefusedAsync(result, "no file was uploaded", "Text.");
    }

    [Fact]
    public async Task AnEmptyFile_Is400WithItsSentence_AndNothingChanges()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.");

        var result = await w.PostAsync(key, [], "empty.txt", "text/plain");

        await w.AssertRefusedAsync(result, "that file is empty", "Text.");
    }

    [Fact]
    public async Task AFileOver25Mb_Is400WithItsSentence_AndNothingChanges()
    {
        var w = await NewAsync();
        var key = await w.IssueAsync("Text.");

        var result = await w.PostAsync(key, new byte[AttachmentsController.MaxBytes + 1], "big.bin", "application/octet-stream");

        await w.AssertRefusedAsync(result, "That file is larger than 25 MB.", "Text.");
    }

    [Fact]
    public async Task ADescriptionTheLinkWouldPushPastTheLimit_Is400WithItsSentence_AndNothingChanges()
    {
        var w = await NewAsync();
        var description = new string('x', EfHatchIssue.MaxDescriptionLength - 10);
        var key = await w.IssueAsync(description);

        var result = await w.PostAsync(key, Pdf, "report.pdf", "application/pdf");

        await w.AssertRefusedAsync(
            result,
            $"That file's link would make the description longer than {EfHatchIssue.MaxDescriptionLength} characters.",
            description);
    }

    [Fact]
    public async Task ASpecificationTheLinkWouldPushPastTheLimit_Is400WithItsSentence_AndNothingChanges()
    {
        var w = await NewAsync(person: false);
        var key = await w.IssueAsync("Text.");
        var specification = new string('x', EfHatchIssue.MaxSpecificationLength - 10);
        var row = await w.Db.Issues.SingleAsync();
        row.Specification = specification;
        await w.Db.SaveChangesAsync();

        var result = await w.PostAsync(key, Pdf, "report.pdf", "application/pdf");

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(
            $"That file's link would make the specification longer than {EfHatchIssue.MaxSpecificationLength} characters.",
            bad.Value);
        Assert.Empty(w.Db.Attachments);
        Assert.Empty(w.Db.IssueEvents);
        var read = await w.Db.Issues.AsNoTracking().SingleAsync();
        Assert.Equal(specification, read.Specification);
        Assert.Equal("Text.", read.Description);
    }

    // ---- Append ----

    [Theory]
    [InlineData("", "B", "B")]
    [InlineData("  \n", "B", "B")]
    [InlineData("A\n\n", "B", "A\n\nB")]
    [InlineData("A\n", "B", "A\n\nB")]
    [InlineData("A", "B", "A\n\nB")]
    public void Append_JoinsWithOneBlankLine(string value, string block, string expected) =>
        Assert.Equal(expected, IssueAttachmentsController.Append(value, block));

    // ---- Harness ----

    private sealed class World
    {
        public required HatchContext Db { get; init; }
        public required IssueAttachmentsController Controller { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required int StatusId { get; init; }
        public EfPerson? Person { get; init; }

        private int _next;

        /// <summary>Files an issue holding <paramref name="description"/> and answers its key.</summary>
        public async Task<string> IssueAsync(string description)
        {
            var issue = NewIssue(ProjectId, StatusId, description);
            issue.Number = ++_next;
            Db.Issues.Add(issue);
            await Db.SaveChangesAsync();
            return $"AER-{issue.Number}";
        }

        public Task<ActionResult<AttachmentDto>> PostAsync(string key, byte[] bytes, string name, string contentType = "application/octet-stream") =>
            Controller.PostIssueAttachment(key, FileOf(bytes, name, contentType), CancellationToken.None);

        public async Task<string> DescriptionAsync(string key) =>
            (await Db.Issues.AsNoTracking().SingleAsync(i => i.Number == NumberOf(key))).Description;

        private static int NumberOf(string key) => int.Parse(key[4..]);

        public async Task AssertRefusedAsync(ActionResult<AttachmentDto> result, string sentence, string description)
        {
            var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
            Assert.Equal(sentence, bad.Value);
            Assert.Empty(Db.Attachments);
            Assert.Empty(Db.IssueEvents);
            var issue = await Db.Issues.AsNoTracking().SingleAsync();
            Assert.Equal(description, issue.Description);
            Assert.Equal(Now, issue.UpdatedAt);
        }
    }

    private static async Task<World> NewAsync(bool person = true)
    {
        var db = new HatchContext(
            new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        var status = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        db.AddRange(project, status);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var who = person
            ? new EfPerson { Id = Guid.NewGuid(), Name = "Nathan", CreatedAt = Now, UpdatedAt = Now }
            : null;
        var caller = person ? new StubCaller { Person = who } : new StubCaller { Key = KeyOf("hatch") };

        return new World
        {
            Db = db,
            Controller = new IssueAttachmentsController(db, time, caller),
            Time = time,
            ProjectId = project.Id,
            StatusId = status.Id,
            Person = who,
        };
    }

    private static IssueAttachmentsController NewController(HatchContext db, StubCaller caller) =>
        new(db, new FakeTimeProvider(Now), caller)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static EfApiKey KeyOf(string name) =>
        new() { Name = name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now };

    private static EfHatchIssue NewIssue(int projectId, int statusId, string description) => new()
    {
        ProjectId = projectId,
        Number = 1,
        Type = "task",
        Title = "A thing",
        Description = description,
        StatusId = statusId,
        Rank = 1024,
        CreatedBy = "operator",
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private static FormFile FileOf(byte[] bytes, string name, string contentType) =>
        new(new MemoryStream(bytes), 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name}");

    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; init; }

        public EfApiKey? Key { get; init; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult<Actor?>(null);

        public Task<bool> IsProgramAsync(CancellationToken ct) => Task.FromResult(Key is not null);

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? CallerIdentity.Unattributed);
    }
}
