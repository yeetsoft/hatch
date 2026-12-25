using System.Text;
using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="ReadinessPdf.ForProjectAsync"/> (HA-3828), the readiness file with no request behind it,
/// with the printer stubbed so it runs on every machine: the file it hands the printer, that it is the
/// one the route hands over for the same project, that nothing from another project is in it, and its
/// own refusal of a bad offset. That a real browser prints it is HA-3844's.
/// </summary>
public class ReadinessPdfForProjectTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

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

    private sealed record Ran(ReadinessTests.Harness H, StubPrinter Printer, ReadinessPdf Pdf);

    /// <summary>The service as a job has it: a context with no request behind it, which reads every project.</summary>
    private static async Task<Ran> RanAsync(string? sentence = null)
    {
        var h = await ReadinessTests.NewAsync();
        var printer = new StubPrinter(sentence);

        return new Ran(h, printer, new ReadinessPdf(h.Db, printer, h.Options, new StubActorDirectory(), h.Time));
    }

    private static Task<ReportFile> FileAsync(
        Ran r, int projectId, int offsetMinutes = 0, string? written = "client", List<long>? leaveOut = null) =>
        r.Pdf.ForProjectAsync(projectId, Since, offsetMinutes, written, leaveOut ?? [], default);

    // ---- What the file holds ----

    [Fact]
    public async Task TheFileHandedToThePrinter_NamesTheProject_TheReaderAndTheOffset()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        var file = await FileAsync(r, r.H.A, offsetMinutes: 60, written: "TEAM");

        Assert.True(file.Made);
        Assert.Null(file.Sentence);
        Assert.Equal("%PDF-stub", Encoding.ASCII.GetString(file.Pdf!));
        Assert.Equal("Hatch readiness 2026-12-18.pdf", file.FileName);

        var (handed, zone) = Assert.Single(r.Printer.Handed);
        Assert.Equal("AER", handed.Project.Key);
        Assert.Equal("Hatch", handed.Project.Name);
        Assert.Equal("team", handed.Written);
        Assert.Equal(60, handed.OffsetMinutes);
        Assert.Equal(TimeSpan.FromMinutes(60), TimeZoneInfo.FindSystemTimeZoneById(zone!).GetUtcOffset(r.H.Time.GetUtcNow()));
    }

    [Fact]
    public async Task TheFile_IsTheOneTheRouteMakes_ForTheSameProject()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.NoteAsync(area, "look at this", "ada", Since);
        var held = await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        var epic = await r.H.EpicAsync("serving epic", r.H.Doing);
        await r.H.LinkAsync(epic, held);

        var file = await FileAsync(r, r.H.A, offsetMinutes: 120, written: "team");

        var routePrinter = new StubPrinter();
        var routePdf = new ReadinessPdf(r.H.Db, routePrinter, r.H.Options, new StubActorDirectory(), r.H.Time);
        var controller = new ReadinessController(r.H.Db, new StubActorDirectory(), new StubCallerIdentity(), r.H.Time, RosterSeed.For(r.H.Db, RosterSeed.NewAppDb()));
        var route = Assert.IsType<FileContentResult>(await controller.GetReadinessPdf(
            routePdf, NullLogger<ReadinessController>.Instance, r.H.A, Since.ToString("O"), 120, "team", null, default));

        var made = Assert.Single(r.Printer.Handed);
        var routed = Assert.Single(routePrinter.Handed);
        Assert.Equal(JsonSerializer.Serialize(routed.Readiness), JsonSerializer.Serialize(made.Readiness));
        Assert.Equal(routed.Zone, made.Zone);
        Assert.Equal(route.FileDownloadName, file.FileName);
        Assert.Contains("look at this", JsonSerializer.Serialize(made.Readiness));
    }

    [Fact]
    public async Task NothingFromAnotherProject_IsInTheFile()
    {
        var r = await RanAsync();
        var ours = await r.H.AreaAsync("Ours");
        await r.H.CapabilityAsync(ours, 3, EfHatchCapabilityVerdict.Holds, name: "our capability");
        var theirs = await r.H.AreaAsync("Theirs", project: r.H.B);
        await r.H.CapabilityAsync(theirs, 3, EfHatchCapabilityVerdict.Holds, name: "their capability");

        var file = await FileAsync(r, r.H.A);

        Assert.True(file.Made);
        var text = JsonSerializer.Serialize(Assert.Single(r.Printer.Handed).Readiness);
        Assert.Contains("Ours", text);
        Assert.Contains("our capability", text);
        Assert.DoesNotContain("Theirs", text);
        Assert.DoesNotContain("their capability", text);
        Assert.DoesNotContain("OPS", text);
    }

    [Fact]
    public async Task TheCallersOwnScope_NeitherWidensNorNarrowsTheFile()
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area", project: r.H.B);
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);
        await using var scoped = ScopeSeed.Request(r.H.Options, ScopeSeed.Only(r.H.A));
        var pdf = new ReadinessPdf(scoped, r.Printer, r.H.Options, new StubActorDirectory(), r.H.Time);

        var file = await pdf.ForProjectAsync(r.H.B, Since, 0, "client", [], default);

        Assert.True(file.Made);
        Assert.Equal("Ops", Assert.Single(r.Printer.Handed).Readiness.Project.Name);
    }

    // ---- Its own refusal ----

    [Theory]
    [InlineData(1441)]
    [InlineData(-1441)]
    public async Task AnOffsetOutsideADay_IsItsOwnSentence_WithNoControllerToCatchIt(int offsetMinutes)
    {
        var r = await RanAsync();
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        var file = await FileAsync(r, r.H.A, offsetMinutes: offsetMinutes);

        Assert.False(file.Made);
        Assert.Equal($"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}", file.Sentence);
        Assert.Empty(r.Printer.Handed);
    }

    [Fact]
    public async Task ASentenceFromThePrinter_ComesBackAsItIs()
    {
        var r = await RanAsync("Chromium is not installed for Playwright: run `make browsers`");
        var area = await r.H.AreaAsync("Area");
        await r.H.CapabilityAsync(area, 3, EfHatchCapabilityVerdict.Holds);

        var file = await FileAsync(r, r.H.A);

        Assert.False(file.Made);
        Assert.Null(file.Pdf);
        Assert.Null(file.FileName);
        Assert.Equal("Chromium is not installed for Playwright: run `make browsers`", file.Sentence);
        Assert.Single(r.Printer.Handed);
    }

    [Fact]
    public async Task AProjectWithNoArea_IsTheFixedSentence()
    {
        var r = await RanAsync();

        var file = await FileAsync(r, r.H.A);

        Assert.False(file.Made);
        Assert.Equal(ReadinessPdf.NoAreaSentence, file.Sentence);
    }
}
