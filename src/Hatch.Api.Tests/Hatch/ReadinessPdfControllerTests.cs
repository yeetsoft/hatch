using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/readiness.pdf</c> (HA-3843) through the controller, with the printer stubbed so it runs
/// on every machine: what it refuses, the narrowing and Client/Team stripping, the file it hands the
/// printer, its name and header, and the 503. That a real browser prints it is HA-3844's.
/// </summary>
public class ReadinessPdfControllerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Records what it was handed, and answers bytes or a sentence.</summary>
    private sealed class StubPrinter(string? sentence = null) : IReportPrinter
    {
        public List<(PrintedReadiness Readiness, string? Zone)> Handed { get; } = [];

        public Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default)
        {
            Handed.Add(((PrintedReadiness)job.Data, timeZoneId));

            return Task.FromResult(sentence is null ? PrintResult.Of(Encoding.ASCII.GetBytes("%PDF-stub")) : PrintResult.Failed(sentence));
        }

        public Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default) =>
            Task.FromResult(PictureResult.Failed("Not drawn by this stub."));
    }

    private sealed record Ran(ReadinessTests.Harness H, StubPrinter Printer, CapturedLogs Logs, ReadinessPdf Pdf, ILogger<ReadinessController> Logger);

    private static async Task<Ran> RanAsync(string? sentence = null)
    {
        var h = await ReadinessTests.NewAsync();
        var printer = new StubPrinter(sentence);
        var logs = new CapturedLogs();
        var logger = LoggerFactory.Create(b => b.AddProvider(logs)).CreateLogger<ReadinessController>();

        return new Ran(h, printer, logs, PdfOn(h, h.Db, printer), logger);
    }

    private static ReadinessPdf PdfOn(ReadinessTests.Harness h, HatchContext db, IReportPrinter printer) =>
        new(db, printer, h.Options, new StubActorDirectory(), h.Time);

    private static ReadinessController ControllerOn(ReadinessTests.Harness h, HatchContext db) =>
        new(db, new StubActorDirectory(), new StubCallerIdentity(), h.Time, RosterSeed.For(db, RosterSeed.NewAppDb()));

    private static Task<IActionResult> PdfAsync(
        Ran r, ReadinessController? controller = null, ReadinessPdf? pdf = null, bool withProject = true, int? projectId = null,
        string? since = null, int offsetMinutes = 0, string? written = null, List<long>? leaveOut = null) =>
        (controller ?? ControllerOn(r.H, r.H.Db)).GetReadinessPdf(
            pdf ?? r.Pdf, r.Logger, withProject ? projectId ?? r.H.A : null, since, offsetMinutes, written, leaveOut, default);

    /// <summary>The sentence of a refusal, which is plain text: see <see cref="ReadinessPdfWireTests"/> for why.</summary>
    private static (int Status, string Sentence) Refused(IActionResult result)
    {
        var refusal = Assert.IsType<ContentResult>(result);
        Assert.StartsWith("text/plain", refusal.ContentType);

        return (refusal.StatusCode!.Value, refusal.Content!);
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

    // ---- Refusals, in order ----

    [Theory]
    [InlineData("x")]
    [InlineData("")]
    [InlineData("clients")]
    public async Task WrittenThatIsNeitherClientNorTeam_Is400(string written)
    {
        var r = await RanAsync();

        var (status, sentence) = Refused(await PdfAsync(r, written: written));

        Assert.Equal(400, status);
        Assert.Equal($"written is client or team - not \"{written}\"", sentence);
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task NoProjectId_Is400()
    {
        var r = await RanAsync();

        var (status, sentence) = Refused(await PdfAsync(r, withProject: false));

        Assert.Equal(400, status);
        Assert.Equal("projectId is required", sentence);
    }

    [Theory]
    [InlineData(1441)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_Is400(int offsetMinutes)
    {
        var r = await RanAsync();

        var (status, sentence) = Refused(await PdfAsync(r, offsetMinutes: offsetMinutes));

        Assert.Equal(400, status);
        Assert.Equal($"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}", sentence);
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task AProjectTheCallerCannotSee_Is404()
    {
        var r = await RanAsync();

        Assert.IsType<NotFoundResult>(await PdfAsync(r, projectId: 9999));
    }

    [Fact]
    public async Task SinceThatIsNotATime_Is400()
    {
        var r = await RanAsync();

        var (status, sentence) = Refused(await PdfAsync(r, since: "yesterday"));

        Assert.Equal(400, status);
        Assert.Equal("since is not a time: send an ISO 8601 instant such as 2026-11-20T09:00:00Z", sentence);
    }

    [Fact]
    public async Task WrittenIsCheckedFirst_ThenProjectId_ThenOffset_ThenTheProject_ThenSince()
    {
        var r = await RanAsync();

        Assert.StartsWith("written is", Refused(await PdfAsync(r, withProject: false, offsetMinutes: 9999, since: "yesterday", written: "x")).Sentence);
        Assert.Equal("projectId is required", Refused(await PdfAsync(r, withProject: false, offsetMinutes: 9999, since: "yesterday")).Sentence);
        Assert.StartsWith("an offset", Refused(await PdfAsync(r, projectId: r.H.A, offsetMinutes: 9999, since: "yesterday")).Sentence);
        Assert.IsType<NotFoundResult>(await PdfAsync(r, projectId: 9999, since: "yesterday"));
        Assert.Equal("since is not a time: send an ISO 8601 instant such as 2026-11-20T09:00:00Z", Refused(await PdfAsync(r, since: "yesterday")).Sentence);
    }

    [Fact]
    public async Task ALeaveOutIdThatIsNotAnAreaOfTheProject_Is400()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        var other = await r.H.AreaAsync("Other area", project: r.H.B);

        var (status, sentence) = Refused(await PdfAsync(r, leaveOut: [other]));

        Assert.Equal(400, status);
        Assert.Equal($"leaveOut names an area that is not of the project: {other}", sentence);
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task LeavingOutEveryArea_Is400_NeverAnEmptyFile()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        var (status, sentence) = Refused(await PdfAsync(r, leaveOut: [area]));

        Assert.Equal(400, status);
        Assert.Equal(ReadinessPdf.NoAreaSentence, sentence);
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task AProjectWithNoArea_Is400_TheSameSentence()
    {
        var r = await RanAsync();

        var (status, sentence) = Refused(await PdfAsync(r));

        Assert.Equal(400, status);
        Assert.Equal(ReadinessPdf.NoAreaSentence, sentence);
    }

    [Fact]
    public async Task ASentenceFromThePrinter_Is503_WithThatBody_AndOneWarning()
    {
        var r = await RanAsync("Chromium is not installed for Playwright: run `make browsers`");
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        var (status, sentence) = Refused(await PdfAsync(r));

        Assert.Equal(503, status);
        Assert.Equal("Chromium is not installed for Playwright: run `make browsers`", sentence);
        Assert.Contains("Chromium is not installed", Assert.Single(r.Logs.AtLevel(LogLevel.Warning)));
    }

    [Fact]
    public async Task APrintedFile_LogsNothing()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        File(await PdfAsync(r));

        Assert.Empty(r.Logs.AtLevel(LogLevel.Warning));
    }

    // ---- The answer ----

    [Fact]
    public async Task TheAnswer_IsAPdf_AsAnAttachment_WithTheFileName()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        var file = File(await PdfAsync(r));
        var header = await HeaderOfAsync(file);

        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal("%PDF-stub", Encoding.ASCII.GetString(file.FileContents));
        Assert.Equal("attachment", header.DispositionType);
        Assert.Equal("Hatch readiness 2026-12-18.pdf", header.FileName?.Trim('"'));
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
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        File(await PdfAsync(r, written: written));

        Assert.Equal(reader, Assert.Single(r.Printer.Handed).Readiness.Written);
    }

    // ---- Narrowing ----

    [Fact]
    public async Task LeavingOutATopLevelArea_DropsItsChildren_OnlyTheKeptAreasReachThePage()
    {
        var r = await RanAsync();
        var kept = await r.H.AreaAsync("Kept");
        await r.H.CapabilityAsync(kept, 3, EfHatchCapabilityVerdict.Holds);
        var left = await r.H.AreaAsync("Left out");
        await r.H.CapabilityAsync(left, 3, EfHatchCapabilityVerdict.Holds);
        var child = await r.H.AreaAsync("Left out child", parent: left);
        await r.H.CapabilityAsync(child, 3, EfHatchCapabilityVerdict.Holds);

        File(await PdfAsync(r, leaveOut: [left]));

        var areas = Assert.Single(r.Printer.Handed).Readiness.Read.Projects.Single().Areas;
        Assert.Equal(["Kept"], areas.Select(a => a.Name));
    }

    // ---- The Client/Team split ----

    [Fact]
    public async Task ClientHoldsNoNoteNoStopsNoCapabilityDetailAndNoGoalBoard_TeamHoldsAll()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.NoteAsync(area, "Invite-only.", "operator", Start);
        await r.H.GoalAsync(area, 8, null);
        var ambition = await r.H.EpicAsync("the ambition", r.H.Doing, "ambition");
        await r.H.CapabilityAsync(area, 8, driver: ambition.Id);
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.DoesNotHold, driver: ambition.Id);
        var held = await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        var epic = await r.H.EpicAsync("serving epic", r.H.Doing);
        await r.H.LinkAsync(epic, held);

        File(await PdfAsync(r, written: "client"));
        var client = Assert.Single(r.Printer.Handed).Readiness;
        r.Printer.Handed.Clear();

        File(await PdfAsync(r, written: "team"));
        var team = Assert.Single(r.Printer.Handed).Readiness;

        var clientText = JsonSerializer.Serialize(client);
        var teamText = JsonSerializer.Serialize(team);

        Assert.DoesNotContain("AER-", clientText);
        Assert.DoesNotContain("operator", clientText);
        Assert.DoesNotContain("abc1234", clientText);
        Assert.DoesNotContain("Invite-only", clientText);

        Assert.Contains("AER-", teamText);
        Assert.Contains("operator", teamText);
        Assert.Contains("abc1234", teamText);
        Assert.Contains("Invite-only", teamText);

        var clientArea = client.Read.Projects.Single().Areas.Single();
        Assert.Null(clientArea.Note);
        Assert.Null(clientArea.NoteBy);
        Assert.Null(clientArea.NoteAt);
        Assert.False(clientArea.NoteStale);
        Assert.Null(clientArea.Stops);
        Assert.Null(clientArea.Goal!.Board);
        foreach (var capability in clientArea.Capabilities)
        {
            Assert.Equal("", capability.Statement);
            Assert.Equal("", capability.HowToTell);
            Assert.Null(capability.NewestVerdict);
            Assert.Null(capability.AmbitionKey);
            Assert.Null(capability.AmbitionTitle);
            Assert.Empty(capability.ServedBy);
        }

        var teamArea = team.Read.Projects.Single().Areas.Single();
        Assert.Equal("Invite-only.", teamArea.Note);
        Assert.NotNull(teamArea.Stops);
        Assert.NotNull(teamArea.Goal!.Board);
        Assert.Contains(teamArea.Capabilities, c => c.Statement != "");
        Assert.Contains(teamArea.Capabilities, c => c.NewestVerdict is not null);
        Assert.Contains(teamArea.Capabilities, c => c.ServedBy.Count > 0);
    }
}
