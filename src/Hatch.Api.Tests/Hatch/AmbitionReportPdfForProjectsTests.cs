using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ReportPdf.ForProjectsAsync"/> (HA-2896), the report's file with no request behind it,
/// with the printer stubbed so it runs on every machine: the report it hands the printer, that it is
/// the one the route hands over for the same projects, that nothing from another project is in it,
/// and the sentences it answers instead of a file. That a real browser prints it is
/// <c>AmbitionReportPdfRouteTests</c>'.
/// </summary>
public class AmbitionReportPdfForProjectsTests
{
    private static readonly DateTimeOffset Now = AmbitionProgressControllerTests.Now;

    private static readonly DateTimeOffset From = Now.AddDays(-13);

    /// <summary>Records what it was handed, and answers bytes or a sentence.</summary>
    private sealed class StubPrinter(string? sentence = null) : IReportPrinter
    {
        public List<(PrintedReport Report, string? Zone)> Handed { get; } = [];

        public Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default)
        {
            Handed.Add((report, timeZoneId));

            return Task.FromResult(sentence is null ? PrintResult.Of(Encoding.ASCII.GetBytes("%PDF-stub")) : PrintResult.Failed(sentence));
        }

        public Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
            RenderAsync(job.Data as PrintedReport, timeZoneId, cancellationToken);

        public Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default) =>
            Task.FromResult(PictureResult.Failed("Not drawn by this stub."));
    }

    private sealed record Ran(AmbitionProgressControllerTests.Harness H, StubPrinter Printer, ReportPdf Pdf);

    /// <summary>The service as a job has it: a context with no request behind it, which reads every project.</summary>
    private static async Task<Ran> RanAsync(string? sentence = null)
    {
        var h = await AmbitionProgressControllerTests.NewAsync();
        var printer = new StubPrinter(sentence);

        return new Ran(h, printer, new ReportPdf(h.Db, printer, h.Options, new StubActorDirectory(), h.Time));
    }

    private static Task<ReportFile> FileAsync(
        Ran r, IReadOnlyList<int> projects, DateTimeOffset? from = null, DateTimeOffset? to = null, int offsetMinutes = 0,
        string written = "client") =>
        r.Pdf.ForProjectsAsync(projects, from ?? From, to ?? Now, offsetMinutes, written, default);

    private static async Task<EfHatchProject> ProjectAsync(Ran r, string key, string name)
    {
        var project = new EfHatchProject { Key = key, Name = name, CreatedAt = Now };
        r.H.Db.Projects.Add(project);
        await r.H.Db.SaveChangesAsync();
        return project;
    }

    // ---- What the file holds ----

    [Fact]
    public async Task TheReportHandedToThePrinter_NamesTheProjects_TheirNotes_TheReader_AndThePeriod()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("in", statusId: r.H.Doing, startedAt: Now.AddDays(-5));
        await r.H.FileAmbitionAsync("out", statusId: r.H.Doing, startedAt: Now.AddDays(-5), project: r.H.Other, rank: 2);
        await r.H.NoteAsync(r.H.ProjectId, "look at the import", Now.AddDays(-1));
        await r.H.NoteAsync(r.H.Other, "long ago", Now.AddDays(-60));

        var file = await FileAsync(r, [r.H.Other, r.H.ProjectId], offsetMinutes: 60, written: "TEAM");

        Assert.True(file.Made);
        Assert.Null(file.Sentence);
        Assert.Equal("%PDF-stub", Encoding.ASCII.GetString(file.Pdf!));
        Assert.Equal("Hatch and Operations progress 2026-11-30.pdf", file.FileName);

        var (handed, zone) = Assert.Single(r.Printer.Handed);
        Assert.Equal(["Hatch", "Operations"], handed.Projects.Select(p => p.Name));
        Assert.Equal(["AER", "OPS"], handed.ScopeKeys);
        Assert.True(handed.IsScoped);
        Assert.Equal("team", handed.Reader);
        Assert.Equal(Now.ToString("O"), handed.Written);
        Assert.Equal("dates", handed.Covering);
        Assert.Equal(new PrintedDates(From.ToString("O"), Now.ToString("O")), handed.Dates);
        Assert.Equal(60, handed.OffsetMinutes);
        Assert.Equal(TimeSpan.FromMinutes(60), TimeZoneInfo.FindSystemTimeZoneById(zone!).GetUtcOffset(Now));

        var rows = handed.Report.Ambitions;
        Assert.Equal("look at the import", rows.Single(x => x.Progress.Title == "in").Progress.ProjectNote?.Note);
        Assert.Null(rows.Single(x => x.Progress.Title == "out").Progress.ProjectNote);
    }

    [Fact]
    public async Task TheFile_IsTheOneTheRouteMakes_ForAReaderScopedToTheSameProjects()
    {
        var r = await RanAsync();
        var third = await ProjectAsync(r, "ZED", "Zed");

        var running = await r.H.FileAmbitionAsync(
            "running", statusId: r.H.Doing, startedAt: Now.AddDays(-5), budgetUsd: 50, description: "A customer pays by card.");
        var held = await r.H.AddAsync(running, "a card is charged");
        var served = await r.H.AddAsync(running, "a refund goes back");
        await r.H.JudgeAsync(running, held, "holds");
        var open = await r.H.FileEpicAsync(running, "refunds", r.H.Doing);
        await r.H.LinkAsync(open, served);
        var closed = await r.H.FileEpicAsync(running, "charges", r.H.Done, closedAt: Now.AddDays(-2), rank: 2);
        await r.H.FileEpicAsync(closed, "the card form", r.H.Done, closedAt: Now.AddDays(-3), type: "story");
        await r.H.LogAsync(open, 4.5m);
        await r.H.FileAmbitionAsync(
            "finished", statusId: r.H.Done, project: r.H.Other, rank: 2, startedAt: Now.AddDays(-9), closedAt: Now.AddDays(-4));
        var coming = await r.H.FileAmbitionAsync("coming", project: r.H.Other, rank: 3);
        await r.H.AddAsync(coming, "a receipt is sent");
        await r.H.FileAmbitionAsync("elsewhere", statusId: r.H.Doing, project: third.Id, rank: 4, startedAt: Now.AddDays(-5));
        await r.H.NoteAsync(r.H.ProjectId, "look at the import", Now.AddDays(-1));
        r.H.Db.ProjectLogos.Add(new EfHatchProjectLogo
        {
            ProjectId = r.H.ProjectId, Bytes = [1, 2, 3], ContentType = "image/png", UpdatedAt = Now,
        });
        await r.H.Db.SaveChangesAsync();
        List<int> projects = [r.H.ProjectId, r.H.Other];

        var file = await FileAsync(r, projects, offsetMinutes: 120);

        var routePrinter = new StubPrinter();
        await using var scoped = ScopeSeed.Request(r.H.Options, ScopeSeed.Only([.. projects]));
        var controller = new AmbitionsController(scoped, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), r.H.Time);
        var routePdf = new ReportPdf(scoped, routePrinter, r.H.Options, new StubActorDirectory(), r.H.Time);
        var route = Assert.IsType<FileContentResult>(await controller.GetReportPdf(
            routePdf, NullLogger<AmbitionsController>.Instance, projects, From.ToString("O"), Now.ToString("O"), 120, "client", default));

        var made = Assert.Single(r.Printer.Handed);
        var routed = Assert.Single(routePrinter.Handed);
        Assert.Equal(JsonSerializer.Serialize(routed.Report), JsonSerializer.Serialize(made.Report));
        Assert.Equal(routed.Zone, made.Zone);
        Assert.Equal(route.FileDownloadName, file.FileName);

        // The seed reaches every part of the report, so the two are not equal for being empty.
        Assert.Equal(["running", "finished"], made.Report.Report.Ambitions.Select(a => a.Progress.Title));
        Assert.Equal(["coming"], made.Report.Report.ComingUp.Select(a => a.Title));
        Assert.NotNull(made.Report.Report.Summary);
    }

    [Fact]
    public async Task NothingFromAnotherProject_IsInTheFile()
    {
        var r = await RanAsync();
        var ambition = await r.H.FileAmbitionAsync("ours", statusId: r.H.Doing, startedAt: Now.AddDays(-5));
        var capability = await r.H.AddAsync(ambition, "a card is charged");
        var open = await r.H.FileEpicAsync(ambition, "their open epic", r.H.Doing, project: r.H.Other);
        await r.H.LinkAsync(open, capability);
        var closed = await r.H.FileEpicAsync(
            ambition, "their closed epic", r.H.Done, closedAt: Now.AddDays(-2), rank: 2, project: r.H.Other);
        await r.H.FileEpicAsync(closed, "their story", r.H.Done, closedAt: Now.AddDays(-3), type: "story", project: r.H.Other);
        await r.H.FileAmbitionAsync("their ambition", statusId: r.H.Doing, project: r.H.Other, rank: 2, startedAt: Now.AddDays(-5));
        await r.H.NoteAsync(r.H.Other, "their note", Now.AddDays(-1));

        await FileAsync(r, [r.H.ProjectId]);

        // Read with no bound, the same board does tell them.
        var everything = JsonSerializer.Serialize(await r.H.ReportAsync([r.H.ProjectId], From.ToString("O"), Now.ToString("O")));
        Assert.Contains("their open epic", everything);
        Assert.Contains("their closed epic", everything);

        var text = JsonSerializer.Serialize(Assert.Single(r.Printer.Handed).Report);
        Assert.Contains("ours", text);
        Assert.DoesNotContain("their", text);
        Assert.DoesNotContain("OPS", text);
        Assert.DoesNotContain("Operations", text);
    }

    [Fact]
    public async Task TheCallersOwnScope_NeitherWidensNorNarrowsTheFile()
    {
        var r = await RanAsync();
        await using var scoped = ScopeSeed.Request(r.H.Options, ScopeSeed.Only(r.H.Other));
        var pdf = new ReportPdf(scoped, r.Printer, r.H.Options, new StubActorDirectory(), r.H.Time);

        await pdf.ForProjectsAsync([r.H.ProjectId], From, Now, 0, "client", default);

        Assert.Equal(["AER"], Assert.Single(r.Printer.Handed).Report.ScopeKeys);
        Assert.Equal(["OPS"], scoped.Projects.Select(p => p.Key));
    }

    [Fact]
    public async Task ThePeriod_KeepsFractionsOfASecond_AndIsSaidInUtc()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("running", statusId: r.H.Doing, startedAt: Now.AddDays(-5));
        var from = From.AddTicks(1_234_567);
        var to = Now.AddTicks(-7_654_321);

        await FileAsync(r, [r.H.ProjectId], from.ToOffset(TimeSpan.FromHours(2)), to.ToOffset(TimeSpan.FromHours(-5)));

        var handed = Assert.Single(r.Printer.Handed).Report;
        Assert.Equal(new PrintedDates(from.ToString("O"), to.ToString("O")), handed.Dates);
        Assert.Equal(to, handed.Report.To);
        var row = Assert.Single(handed.Report.Ambitions).Progress;
        Assert.Equal(from, row.From);
        Assert.Equal(TimeSpan.Zero, row.From.Offset);
        Assert.Equal(TimeSpan.Zero, handed.Report.To.Offset);
    }

    // ---- Pictures (HA-2910) ----

    /// <summary>Stores a file as an attachment of <paramref name="project"/> and answers its id.</summary>
    internal static async Task<Guid> AttachAsync(
        AmbitionProgressControllerTests.Harness h, int? project, string contentType = "image/png", byte[]? bytes = null)
    {
        bytes ??= [137, 80, 78, 71];
        var attachment = new EfHatchAttachment
        {
            Id = Guid.NewGuid(), Bytes = bytes, ContentType = contentType, FileName = "image.png", Size = bytes.Length,
            ProjectId = project, CreatedAt = Now,
        };
        h.Db.Attachments.Add(attachment);
        await h.Db.SaveChangesAsync();

        return attachment.Id;
    }

    /// <summary>A landed epic under a fresh ambition of <paramref name="project"/>, whose release note is <paramref name="note"/>.</summary>
    internal static async Task LandedWithNoteAsync(
        AmbitionProgressControllerTests.Harness h, string title, int project, int rank, string note)
    {
        var ambition = await h.FileAmbitionAsync(title, statusId: h.Doing, project: project, rank: rank, startedAt: Now.AddDays(-5));
        var epic = await h.FileEpicAsync(ambition, $"{title} epic", h.Done, closedAt: Now.AddDays(-2), project: project);
        epic.ReleaseNote = note;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task OnlyThePicturesAReleaseNoteNames_AndTheReaderMaySee_AreHandedToThePrinter()
    {
        var r = await RanAsync();
        var mine = await AttachAsync(r.H, r.H.ProjectId);
        var theirs = await AttachAsync(r.H, r.H.Other);
        var text = await AttachAsync(r.H, r.H.ProjectId, "text/plain", [104, 105]);
        var onlyInANote = await AttachAsync(r.H, r.H.ProjectId);
        var nobody = Guid.NewGuid();
        await LandedWithNoteAsync(r.H, "ours", r.H.ProjectId, 1, $"![x](/api/images/{mine}) ![y](/api/images/{theirs}) ![z](/api/images/{text}) ![w](/api/images/{nobody})");
        await LandedWithNoteAsync(r.H, "theirs", r.H.Other, 2, $"![x](/api/images/{theirs})");
        await r.H.NoteAsync(r.H.ProjectId, $"![n](/api/images/{onlyInANote})", Now.AddDays(-1));

        await FileAsync(r, [r.H.ProjectId]);

        var handed = Assert.Single(r.Printer.Handed).Report;
        Assert.Equal([mine], handed.Images!.Keys.ToArray());
        Assert.Equal("image/png", handed.Images[mine].ContentType);
        Assert.Equal<byte[]>([137, 80, 78, 71], handed.Images[mine].Bytes);
        // The page is told nothing of them: they are for the sandbox to answer from.
        var json = ReportPrinter.Serialize(handed);
        Assert.DoesNotContain("\"images\"", json);
        Assert.DoesNotContain("\"bytes\"", json);
    }

    [Fact]
    public async Task AReportNamingNoPicture_HandsNone()
    {
        var r = await RanAsync();
        await LandedWithNoteAsync(r.H, "ours", r.H.ProjectId, 1, "no picture here");

        await FileAsync(r, [r.H.ProjectId]);

        Assert.Empty(Assert.Single(r.Printer.Handed).Report.Images!);
    }

    [Fact]
    public void ReleaseNotes_NameAPictureOnce_WhateverTimesTheyDo_AndNeverAnOutsideOne()
    {
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        var epic = new AmbitionLandedEpicDto(
            "AER-2", "an epic", Now, $"![a](/api/images/{id}) and again ![b](/api/images/{id.ToString().ToUpperInvariant()})", [], []);
        var story = new AmbitionLandedStoryDto("AER-3", "a story", Now, "AER-2", $"![c](/api/images/{other})");
        var outside = new AmbitionLandedEpicDto("AER-4", "away", Now, $"![d](https://example.invalid/api/images/{Guid.NewGuid()}) ![e](/api/images/not-a-guid)", [], []);

        var report = ReportOf(epic, story, outside);

        Assert.Equal([id, other], PrintedImages.NamedIn(report));
        Assert.Empty(PrintedImages.NamedIn(ReportOf(outside)));
        Assert.Empty(PrintedImages.NamedIn(ReportOf()));
    }

    private static AmbitionReportDto ReportOf(params object[] landed)
    {
        var counts = new AmbitionCapabilityCountsDto(0, 0, 0, 0, 0);
        var figures = new AmbitionNowDto(0, 0, 0, null, 0, null, null, null);
        var progress = new AmbitionProgressDto(
            "AER-1", "AER", "an ambition", null, From, Now, figures, figures, null, [],
            new AmbitionPeriodDto([], [.. landed.OfType<AmbitionLandedEpicDto>()], [.. landed.OfType<AmbitionLandedStoryDto>()]),
            [], [], [], [], "", Now);

        return new AmbitionReportDto(
            Now, Now, [new AmbitionReportRowDto(progress, null, counts, new IssueBudgetDto(null, 0, 0, false), "running")],
            new AmbitionReportTotalsDto(counts, 0, 0, 0, 0, null, 0, 0, 0, 0), []);
    }

    [Fact]
    public async Task AnIdNamingNoProject_IsLeftOut()
    {
        var r = await RanAsync();

        var file = await FileAsync(r, [r.H.Other, 9999]);

        Assert.Equal("Operations progress 2026-11-30.pdf", file.FileName);
        Assert.Equal(["OPS"], Assert.Single(r.Printer.Handed).Report.ScopeKeys);
    }

    // ---- A sentence instead of a file ----

    private static void AssertRefused(Ran r, ReportFile file, string sentence)
    {
        Assert.False(file.Made);
        Assert.Null(file.Pdf);
        Assert.Null(file.FileName);
        Assert.Equal(sentence, file.Sentence);
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task AnEmptyList_IsASentence_NeverEveryProjectsReport()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("running", statusId: r.H.Doing, startedAt: Now.AddDays(-5));

        AssertRefused(r, await FileAsync(r, []), "The report was not printed: it names no project.");
    }

    [Fact]
    public async Task OnlyUnknownIds_AreASentence()
    {
        var r = await RanAsync();

        AssertRefused(r, await FileAsync(r, [9998, 9999]), "The report was not printed: it names no project.");
    }

    [Fact]
    public async Task AWordingThatIsNeitherClientNorTeam_IsTheRoutesSentence()
    {
        var r = await RanAsync();

        AssertRefused(r, await FileAsync(r, [r.H.ProjectId], written: "clients"), "written is client or team - not \"clients\"");
    }

    [Theory]
    [InlineData(1441)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_IsTheRoutesSentence(int offsetMinutes)
    {
        var r = await RanAsync();

        var report = await r.H.Ambitions.GetReport(null, null, null, offsetMinutes, default);

        AssertRefused(
            r, await FileAsync(r, [r.H.ProjectId], offsetMinutes: offsetMinutes),
            Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(report.Result).Value));
    }

    [Fact]
    public async Task APeriodThatEndsBeforeItBegins_IsTheRoutesSentence()
    {
        var r = await RanAsync();

        AssertRefused(r, await FileAsync(r, [r.H.ProjectId], from: Now, to: Now.AddTicks(-1)), "a range ends before it begins");
    }

    [Fact]
    public async Task ASentenceFromThePrinter_ComesBackAsItIs()
    {
        var r = await RanAsync(ReportPrinter.NoBrowserSentence);

        var file = await FileAsync(r, [r.H.ProjectId]);

        Assert.False(file.Made);
        Assert.Null(file.Pdf);
        Assert.Null(file.FileName);
        Assert.Equal(ReportPrinter.NoBrowserSentence, file.Sentence);
        Assert.Single(r.Printer.Handed);
    }
}
