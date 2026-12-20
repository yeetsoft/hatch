using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/ambitions/report.pdf</c> (HA-2894) through the controller, with the printer stubbed so
/// it runs on every machine: what it refuses, the report it hands the printer, the file's name and
/// header, and the 503. That a real browser prints it is <c>AmbitionReportPdfRouteTests</c>'.
/// </summary>
public class AmbitionReportPdfControllerTests
{
    private static readonly DateTimeOffset Now = AmbitionProgressControllerTests.Now;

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

    private sealed record Ran(
        AmbitionProgressControllerTests.Harness H, StubPrinter Printer, CapturedLogs Logs, ReportPdf Pdf, ILogger<AmbitionsController> Logger);

    private static async Task<Ran> RanAsync(string? sentence = null)
    {
        var h = await AmbitionProgressControllerTests.NewAsync();
        var printer = new StubPrinter(sentence);
        var logs = new CapturedLogs();
        var logger = LoggerFactory.Create(b => b.AddProvider(logs)).CreateLogger<AmbitionsController>();

        return new Ran(h, printer, logs, PdfOn(h, h.Db, printer), logger);
    }

    private static ReportPdf PdfOn(AmbitionProgressControllerTests.Harness h, HatchContext db, IReportPrinter printer) =>
        new(db, printer, h.Options, new StubActorDirectory(), h.Time);

    private static Task<IActionResult> PdfAsync(
        Ran r, AmbitionsController? controller = null, ReportPdf? pdf = null, List<int>? projectId = null,
        string? from = null, string? to = null, int offsetMinutes = 0, string? written = null) =>
        (controller ?? r.H.Ambitions).GetReportPdf(pdf ?? r.Pdf, r.Logger, projectId, from, to, offsetMinutes, written, default);

    /// <summary>The sentence of a 400, which is plain text: see <see cref="AmbitionReportPdfWireTests"/> for why.</summary>
    private static string BadRequest(IActionResult result)
    {
        var refusal = Assert.IsType<ContentResult>(result);

        Assert.Equal(400, refusal.StatusCode);
        Assert.StartsWith("text/plain", refusal.ContentType);

        return refusal.Content!;
    }

    private static FileContentResult File(IActionResult result) => Assert.IsType<FileContentResult>(result);

    /// <summary>The Content-Disposition header the framework writes for the file, as a browser reads it.</summary>
    private static async Task<ContentDispositionHeaderValue> HeaderOfAsync(FileContentResult file)
    {
        var services = new ServiceCollection().AddLogging().AddControllers().Services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();

        await file.ExecuteResultAsync(new ActionContext(context, new RouteData(), new ActionDescriptor()));

        return ContentDispositionHeaderValue.Parse(context.Response.Headers.ContentDisposition.ToString());
    }

    // ---- Refusals ----

    [Theory]
    [InlineData("x")]
    [InlineData("")]
    [InlineData("clients")]
    public async Task WrittenThatIsNeitherClientNorTeam_IsRefused(string written)
    {
        var r = await RanAsync();

        Assert.Equal($"written is client or team - not \"{written}\"", BadRequest(await PdfAsync(r, written: written)));
        Assert.Empty(r.Printer.Handed);
    }

    [Theory]
    [InlineData(null, "client")]
    [InlineData("client", "client")]
    [InlineData("CLIENT", "client")]
    [InlineData("team", "team")]
    [InlineData("Team", "team")]
    [InlineData("TEAM", "team")]
    public async Task Written_IsClientOrTeam_InAnyCase_AndClientWhenAbsent(string? written, string reader)
    {
        var r = await RanAsync();

        File(await PdfAsync(r, written: written));

        Assert.Equal(reader, Assert.Single(r.Printer.Handed).Report.Reader);
    }

    [Theory]
    [InlineData("yesterday", null, "a range bound is an instant (2026-09-12T17:00:00Z) - not \"yesterday\"")]
    [InlineData(null, "tomorrow-ish", "a range bound is an instant (2026-09-12T17:00:00Z) - not \"tomorrow-ish\"")]
    [InlineData("2026-11-20T00:00:00Z", "2026-11-10T00:00:00Z", "a range ends before it begins")]
    public async Task ABadRange_IsTheSame400TheReportGives(string? from, string? to, string sentence)
    {
        var r = await RanAsync();

        var report = await r.H.Ambitions.GetReport(null, from, to, 0, default);

        Assert.Equal(sentence, BadRequest(await PdfAsync(r, from: from, to: to)));
        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(report.Result).Value);
        Assert.Empty(r.Printer.Handed);
    }

    [Theory]
    [InlineData(1441)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_IsTheSame400TheReportGives(int offsetMinutes)
    {
        var r = await RanAsync();

        var report = await r.H.Ambitions.GetReport(null, null, null, offsetMinutes, default);

        Assert.Equal(Assert.IsType<BadRequestObjectResult>(report.Result).Value, BadRequest(await PdfAsync(r, offsetMinutes: offsetMinutes)));
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task WrittenIsCheckedFirst_ThenTheReadsOwnRefusals()
    {
        var r = await RanAsync();

        Assert.StartsWith("written is", BadRequest(await PdfAsync(r, from: "yesterday", written: "x")));
    }

    // ---- The answer ----

    [Fact]
    public async Task TheAnswer_IsAPdf_AsAnAttachment_WithTheFileName()
    {
        var r = await RanAsync();

        var file = File(await PdfAsync(r, projectId: [r.H.ProjectId]));
        var header = await HeaderOfAsync(file);

        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal("%PDF-stub", Encoding.ASCII.GetString(file.FileContents));
        Assert.Equal("attachment", header.DispositionType);
        Assert.Equal("Hatch progress 2026-11-30.pdf", header.FileName?.Trim('"'));
    }

    [Fact]
    public async Task ASentenceFromThePrinter_Is503_WithThatBody_AndOneWarning()
    {
        var r = await RanAsync("Chromium is not installed for Playwright: run `make browsers`");

        var result = Assert.IsType<ContentResult>(await PdfAsync(r));

        Assert.Equal(503, result.StatusCode);
        Assert.Equal("Chromium is not installed for Playwright: run `make browsers`", result.Content);
        Assert.StartsWith("text/plain", result.ContentType);
        Assert.Contains("Chromium is not installed", Assert.Single(r.Logs.AtLevel(LogLevel.Warning)));
    }

    [Fact]
    public async Task APrintedFile_LogsNothing()
    {
        var r = await RanAsync();

        File(await PdfAsync(r));

        Assert.Empty(r.Logs.AtLevel(LogLevel.Warning));
    }

    // ---- The file's name ----

    private static async Task<string> NameAsync(Ran r, params int[] projects) =>
        File(await PdfAsync(r, projectId: [.. projects])).FileDownloadName;

    [Fact]
    public async Task TheName_IsTheOneProjectsName_ForOne()
    {
        var r = await RanAsync();

        Assert.Equal("Operations progress 2026-11-30.pdf", await NameAsync(r, r.H.Other));
    }

    [Fact]
    public async Task TheName_ListsTwoWithAnd_AndThreeWithCommas()
    {
        var r = await RanAsync();
        var third = new EfHatchProject { Key = "ZED", Name = "Zed", CreatedAt = Now };
        r.H.Db.Projects.Add(third);
        await r.H.Db.SaveChangesAsync();

        Assert.Equal("Hatch and Operations progress 2026-11-30.pdf", await NameAsync(r, r.H.ProjectId, r.H.Other));
        Assert.Equal("Hatch, Operations and Zed progress 2026-11-30.pdf", await NameAsync(r, r.H.ProjectId, r.H.Other, third.Id));
    }

    [Fact]
    public async Task TheName_IsEveryProject_WhereNoneIsChosenAndSeveralAreVisible()
    {
        var r = await RanAsync();

        Assert.Equal("Every project progress 2026-11-30.pdf", await NameAsync(r));
    }

    [Fact]
    public async Task TheName_IsTheProjectsName_WhereOnlyOneIsVisible_AndNoneIsChosen()
    {
        var r = await RanAsync();
        await using var scoped = ScopeSeed.Request(r.H.Options, ScopeSeed.Only(r.H.Other));
        var controller = new AmbitionsController(scoped, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), r.H.Time);

        var file = File(await PdfAsync(r, controller, PdfOn(r.H, scoped, r.Printer)));

        Assert.Equal("Operations progress 2026-11-30.pdf", file.FileDownloadName);
        Assert.False(Assert.Single(r.Printer.Handed).Report.IsScoped);
    }

    [Fact]
    public async Task ACharacterAFileSystemRefuses_BecomesAHyphen()
    {
        var r = await RanAsync();
        var odd = new EfHatchProject { Key = "ODD", Name = "A/B\\C:D*E?F\"G<H>I|J\tK", CreatedAt = Now };
        r.H.Db.Projects.Add(odd);
        await r.H.Db.SaveChangesAsync();

        Assert.Equal("A-B-C-D-E-F-G-H-I-J-K progress 2026-11-30.pdf", await NameAsync(r, odd.Id));
    }

    [Fact]
    public async Task ANonAsciiName_IsKept_AndBothHeaderFormsParse()
    {
        var r = await RanAsync();
        var odd = new EfHatchProject { Key = "ODD", Name = "Café Ünï", CreatedAt = Now };
        r.H.Db.Projects.Add(odd);
        await r.H.Db.SaveChangesAsync();

        var file = File(await PdfAsync(r, projectId: [odd.Id]));
        var header = await HeaderOfAsync(file);

        Assert.Equal("Café Ünï progress 2026-11-30.pdf", file.FileDownloadName);
        Assert.Equal("Café Ünï progress 2026-11-30.pdf", header.FileNameStar);
        Assert.False(string.IsNullOrEmpty(header.FileName));
    }

    [Theory]
    [InlineData(120, "2026-11-30")]
    [InlineData(720, "2026-12-01")]
    [InlineData(-720, "2026-11-30")]
    public async Task TheDay_IsTheLastDayOfThePeriod_InTheCallersOffset(int offsetMinutes, string day)
    {
        var r = await RanAsync();

        var file = File(await PdfAsync(r, projectId: [r.H.ProjectId], offsetMinutes: offsetMinutes));

        Assert.Equal($"Hatch progress {day}.pdf", file.FileDownloadName);
    }

    [Fact]
    public async Task TheDay_IsWhereToFalls_NotWhereTheReadWas()
    {
        var r = await RanAsync();

        var file = File(await PdfAsync(r, projectId: [r.H.ProjectId], to: "2026-11-20T23:30:00Z", offsetMinutes: 60));

        Assert.Equal("Hatch progress 2026-11-21.pdf", file.FileDownloadName);
    }

    // ---- What the file holds ----

    [Fact]
    public async Task TheReportHandedToThePrinter_IsWhatTheReportRouteAnswers()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("running", statusId: r.H.Doing, startedAt: Now.AddDays(-5));
        var from = Now.AddDays(-13).ToString("O");
        var to = Now.ToString("O");

        File(await PdfAsync(r, projectId: [r.H.ProjectId], from: from, to: to, offsetMinutes: 60));
        var report = await r.H.Ambitions.GetReport([r.H.ProjectId], from, to, 60, default);

        var (handed, zone) = Assert.Single(r.Printer.Handed);
        Assert.Equal(JsonSerializer.Serialize(report.Value), JsonSerializer.Serialize(handed.Report));
        Assert.Equal(Now.ToString("O"), handed.Written);
        Assert.Equal(60, handed.OffsetMinutes);
        Assert.Equal(TimeSpan.FromMinutes(60), TimeZoneInfo.FindSystemTimeZoneById(zone!).GetUtcOffset(Now));
        Assert.Equal("running", Assert.Single(handed.Report.Ambitions).Progress.Title);
        Assert.Equal(["todo", "doing", "review", "done"], handed.Statuses.Select(s => s.Name));
    }

    [Fact]
    public async Task WithNeitherBound_ThePeriodIsThePagesTwoWeeks_FromTheStartOfTheReadersDay()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("running", statusId: r.H.Doing, startedAt: Now.AddDays(-5));

        // 12:00 UTC is 14:00 at +120, so the period starts at 00:00 at +120 thirteen days back.
        File(await PdfAsync(r, offsetMinutes: 120));

        var handed = Assert.Single(r.Printer.Handed).Report;
        var row = Assert.Single(handed.Report.Ambitions);
        Assert.Equal("2w", handed.Covering);
        Assert.Null(handed.Dates);
        Assert.Equal(Now, handed.Report.To);
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 22, 0, 0, TimeSpan.Zero), row.Progress.From);
    }

    [Fact]
    public async Task FromStart_IsCoveringStart_WithNoDates()
    {
        var r = await RanAsync();

        File(await PdfAsync(r, from: "START"));

        var handed = Assert.Single(r.Printer.Handed).Report;
        Assert.Equal("start", handed.Covering);
        Assert.Null(handed.Dates);
    }

    [Fact]
    public async Task ExplicitBounds_AreCoveringDates_NamedByTheTwoInstants()
    {
        var r = await RanAsync();

        File(await PdfAsync(r, from: "2026-11-01T00:00:00Z", to: "2026-11-10T00:00:00Z"));

        var handed = Assert.Single(r.Printer.Handed).Report;
        Assert.Equal("dates", handed.Covering);
        Assert.Equal(new PrintedDates(Iso(2026, 11, 1), Iso(2026, 11, 10)), handed.Dates);
    }

    [Fact]
    public async Task OnlyTo_IsCoveringDates_WithTheReadsOwnFourteenDays()
    {
        var r = await RanAsync();

        File(await PdfAsync(r, to: "2026-11-20T00:00:00Z"));

        var handed = Assert.Single(r.Printer.Handed).Report;
        Assert.Equal("dates", handed.Covering);
        Assert.Equal(new PrintedDates(Iso(2026, 11, 6), Iso(2026, 11, 20)), handed.Dates);
    }

    private static string Iso(int year, int month, int day) => new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero).ToString("O");

    [Fact]
    public async Task ANoteWrittenInsideThePeriod_IsOnARow_AndOneOutsideIsNot()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("in", statusId: r.H.Doing, startedAt: Now.AddDays(-5));
        await r.H.FileAmbitionAsync("out", statusId: r.H.Doing, startedAt: Now.AddDays(-5), project: r.H.Other, rank: 2);
        await r.H.NoteAsync(r.H.ProjectId, "look at the import", Now.AddDays(-1));
        await r.H.NoteAsync(r.H.Other, "long ago", Now.AddDays(-60));

        File(await PdfAsync(r));

        var rows = Assert.Single(r.Printer.Handed).Report.Report.Ambitions;
        Assert.Equal("look at the import", rows.Single(x => x.Progress.Title == "in").Progress.ProjectNote?.Note);
        Assert.Null(rows.Single(x => x.Progress.Title == "out").Progress.ProjectNote);
    }

    [Fact]
    public async Task AProjectWithALogo_HasADataUrl_AndOneWithoutHasNone()
    {
        var r = await RanAsync();
        r.H.Db.ProjectLogos.Add(new EfHatchProjectLogo
        {
            ProjectId = r.H.ProjectId, Bytes = [1, 2, 3], ContentType = "image/png", UpdatedAt = Now,
        });
        await r.H.Db.SaveChangesAsync();

        File(await PdfAsync(r));

        var projects = Assert.Single(r.Printer.Handed).Report.Projects;
        Assert.Equal("data:image/png;base64,AQID", projects.Single(p => p.Key == "AER").Logo);
        Assert.Null(projects.Single(p => p.Key == "OPS").Logo);
    }

    [Fact]
    public async Task TheProjects_AreInKeyOrder_AndTheChosenOnesAreScoped()
    {
        var r = await RanAsync();

        File(await PdfAsync(r));
        File(await PdfAsync(r, projectId: [r.H.Other, r.H.ProjectId]));
        File(await PdfAsync(r, projectId: [r.H.Other]));

        var (everyone, both, one) = (r.Printer.Handed[0].Report, r.Printer.Handed[1].Report, r.Printer.Handed[2].Report);
        Assert.False(everyone.IsScoped);
        Assert.Equal(["AER", "OPS"], everyone.Projects.Select(p => p.Key));
        Assert.True(both.IsScoped);
        Assert.Equal(["AER", "OPS"], both.ScopeKeys);
        Assert.True(one.IsScoped);
        Assert.Equal(["OPS"], one.ScopeKeys);
    }

    [Fact]
    public async Task ACallerWhoseScopeHidesAProject_GetsAFileThatDoesNotNameIt()
    {
        var r = await RanAsync();
        await r.H.FileAmbitionAsync("visible", statusId: r.H.Doing, startedAt: Now.AddDays(-5));
        await r.H.FileAmbitionAsync("hidden ambition", statusId: r.H.Doing, startedAt: Now.AddDays(-5), project: r.H.Other, rank: 2);

        await using var scoped = ScopeSeed.Request(r.H.Options, ScopeSeed.Only(r.H.ProjectId));
        var controller = new AmbitionsController(scoped, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), r.H.Time);
        var pdf = PdfOn(r.H, scoped, r.Printer);

        // Asking for the hidden one by id changes nothing: it is not there to be named.
        var file = File(await PdfAsync(r, controller, pdf, projectId: [r.H.ProjectId, r.H.Other]));

        var handed = Assert.Single(r.Printer.Handed).Report;
        var text = JsonSerializer.Serialize(handed);
        Assert.Equal(["AER"], handed.Projects.Select(p => p.Key));
        Assert.Equal(["AER"], handed.ScopeKeys);
        Assert.Equal(["visible"], handed.Report.Ambitions.Select(a => a.Progress.Title));
        Assert.DoesNotContain("Operations", file.FileDownloadName);
        Assert.DoesNotContain("OPS", text);
        Assert.DoesNotContain("hidden ambition", text);
    }

    [Fact]
    public async Task ACallerWhoseScopeHidesAProject_IsNotHandedItsPicture()
    {
        var r = await RanAsync();
        var mine = await AmbitionReportPdfForProjectsTests.AttachAsync(r.H, r.H.ProjectId);
        var theirs = await AmbitionReportPdfForProjectsTests.AttachAsync(r.H, r.H.Other);
        await AmbitionReportPdfForProjectsTests.LandedWithNoteAsync(
            r.H, "visible", r.H.ProjectId, 1, $"![a](/api/images/{mine}) ![b](/api/images/{theirs})");

        await using var scoped = ScopeSeed.Request(r.H.Options, ScopeSeed.Only(r.H.ProjectId));
        var controller = new AmbitionsController(scoped, new StubActorDirectory(), new MeScopeTests.StubCaller(null, null, null), r.H.Time);

        File(await PdfAsync(r, controller, PdfOn(r.H, scoped, r.Printer), projectId: [r.H.ProjectId, r.H.Other]));

        Assert.Equal([mine], Assert.Single(r.Printer.Handed).Report.Images!.Keys.ToArray());
    }
}
