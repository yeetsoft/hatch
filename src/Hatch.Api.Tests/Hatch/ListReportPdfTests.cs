using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Printing;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3096: <c>GET /lists/{key}/report.pdf</c>, on the same ground <see cref="ListReportTests"/> runs
/// on, with the printer stubbed so it runs on every machine. The period under test is the week of 23
/// November; the server's clock is <see cref="TodoTestClock.Now"/>, 5 December.
/// </summary>
public class ListReportPdfTests
{
    private const string From = "2026-11-23T00:00:00Z";
    private const string To = "2026-11-30T00:00:00Z";

    private static ListReportPdf PdfOn(TodoSession s, IReportPrinter printer) =>
        new(s.Db, printer, s.Actors, s.Time);

    private static Task<IActionResult> PdfAsync(
        TodoSession s, IReportPrinter printer, string key = "TODO",
        string? from = From, string? to = To, int offsetMinutes = 0, bool includeHours = false, string? period = null) =>
        s.Lists.GetReportPdf(PdfOn(s, printer), key, from, to, offsetMinutes, includeHours, period, default);

    private static FileContentResult File(IActionResult result) => Assert.IsType<FileContentResult>(result);

    private static ContentResult BadRequest(IActionResult result)
    {
        var refusal = Assert.IsType<ContentResult>(result);
        Assert.Equal(400, refusal.StatusCode);
        return refusal;
    }

    // ---- Who may read it ----

    [Fact]
    public async Task ANonMember_AnAdmin_AndAKey_Read404()
    {
        var w = await TodoWorld.NewAsync();
        var joe = await w.OpenAsync(w.Joe);
        var admin = await w.OpenAsync(w.Admin);
        var key = await w.OpenKeyAsync();
        var printer = new StubReportPrinter();

        foreach (var session in new[] { joe, admin, key })
            Assert.IsType<NotFoundResult>(await PdfAsync(session, printer));

        Assert.Empty(printer.HandedJobs);
    }

    [Fact]
    public async Task AMember_WhoIsNotTheOwner_ReadsIt()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var printer = new StubReportPrinter();

        File(await PdfAsync(await w.OpenAsync(w.Joe), printer));

        Assert.Single(printer.HandedJobs);
    }

    [Theory]
    [InlineData(null, To, "a report needs both from and to")]
    [InlineData(From, null, "a report needs both from and to")]
    [InlineData("last week", To, "not \"last week\"")]
    public async Task ABadRange_IsTheSame400TheReportGives(string? from, string? to, string sentence)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        var report = await mary.Lists.GetReport("TODO", from, to);
        var pdf = BadRequest(await PdfAsync(mary, printer, from: from, to: to));

        Assert.Contains(sentence, Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(report.Result).Value));
        Assert.Contains(sentence, pdf.Content);
        Assert.StartsWith("text/plain", pdf.ContentType);
        Assert.Empty(printer.HandedJobs);
    }

    // ---- The answer ----

    [Fact]
    public async Task TheAnswer_IsAPdf_AsAnAttachment_WithTheFileName()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        var file = File(await PdfAsync(mary, printer));

        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal("TODO report 2026-11-29.pdf", file.FileDownloadName);
    }

    [Fact]
    public async Task ASentenceFromThePrinter_Is503_WithThatBody()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter { Sentence = "Chromium is not installed for Playwright: run `make browsers`" };

        var result = Assert.IsType<ContentResult>(await PdfAsync(mary, printer));

        Assert.Equal(503, result.StatusCode);
        Assert.Equal("Chromium is not installed for Playwright: run `make browsers`", result.Content);
        Assert.StartsWith("text/plain", result.ContentType);
    }

    // ---- The file's name ----

    [Fact]
    public async Task ACharacterAFileSystemRefuses_BecomesAHyphen()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddListAsync("ODD", w.Mary);
        var mary = await w.OpenAsync(w.Mary);
        await using (var db = new HatchContext(w.Options))
        {
            (await db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Key == "ODD")).Name = "A/B\\C:D*E?F\"G<H>I|J";
            await db.SaveChangesAsync();
        }
        var printer = new StubReportPrinter();

        var file = File(await PdfAsync(mary, printer, key: "ODD"));

        Assert.Equal("A-B-C-D-E-F-G-H-I-J report 2026-11-29.pdf", file.FileDownloadName);
    }

    [Fact]
    public async Task TheDay_IsTheLastDayOfThePeriod_InTheCallersOffset()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        // The exclusive bound is midnight UTC on the 30th; at +120 that is already the 30th locally.
        var file = File(await PdfAsync(mary, printer, offsetMinutes: 120));

        Assert.Equal("TODO report 2026-11-30.pdf", file.FileDownloadName);
    }

    // ---- What the file holds ----

    [Fact]
    public async Task TheReportHandedToThePrinter_IsTheClientRead_WithTheListNameAndOwner()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer));
        var client = await mary.Lists.GetReport("TODO", From, To, 0, "client");

        var (job, zone) = Assert.Single(printer.HandedJobs);
        var handed = Assert.IsType<PrintedClientReport>(job.Data);
        Assert.Equal("UTC", zone);
        Assert.Equal("TODO", handed.ListName);
        Assert.Equal("Mary", handed.OwnerName);
        Assert.False(handed.Hours);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(Assert.IsType<ListReportDto>(Assert.IsType<OkObjectResult>(client.Result).Value) with
            {
                Time = new ListReportTimeDto(0, [], []),
            }),
            System.Text.Json.JsonSerializer.Serialize(handed.Report));
    }

    [Fact]
    public async Task ALeftOutTodosKeyAndTitle_AreNowhereInWhatThePrinterIsHanded()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = Assert.IsType<IssueDto>(
            Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Repaint the vestry door", null, null, null, null, null), default)).Result).Value).Key;
        await w.EditRowAsync(key, row => row.LeftOutOfReport = true);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer, from: "2026-11-01T00:00:00Z", to: "2026-12-08T00:00:00Z"));

        var (job, _) = Assert.Single(printer.HandedJobs);
        var text = ReportPrinter.Serialize(job.Data);
        Assert.DoesNotContain(key, text);
        Assert.DoesNotContain("Repaint the vestry door", text);
    }

    [Fact]
    public async Task NoTime_IsHandedWithoutHours_AndTheRealCountedSeconds_With()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var key = Assert.IsType<IssueDto>(
            Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Timed", null, null, null, null, null), default)).Result).Value).Key;
        await w.KeepTimeAsync(key, w.Mary, new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero), 600, 600);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer, includeHours: false));
        var withoutHours = Assert.IsType<PrintedClientReport>(Assert.Single(printer.HandedJobs).Job.Data);
        Assert.Equal(0, withoutHours.Report.Time.CountedSeconds);
        Assert.Empty(withoutHours.Report.Time.People);
        Assert.Empty(withoutHours.Report.Time.Todos);
        Assert.False(withoutHours.Hours);

        File(await PdfAsync(mary, printer, includeHours: true));
        var withHours = Assert.IsType<PrintedClientReport>(printer.HandedJobs[1].Job.Data);
        Assert.Equal(600, withHours.Report.Time.CountedSeconds);
        Assert.Empty(withHours.Report.Time.People);
        Assert.Empty(withHours.Report.Time.Todos);
        Assert.True(withHours.Hours);
    }

    [Fact]
    public async Task TheMedianAndLeftOut_AreAlwaysZeroed()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var done = Assert.IsType<IssueDto>(
            Assert.IsType<CreatedResult>((await mary.Lists.AddTodo("TODO", new TodoCreateRequest("Done one", null, null, null, null, null), default)).Result).Value).Key;
        Assert.NotNull((await mary.Todos.PutTodoState(done, new TodoStateRequest(TodoStates.Done), default)).Value);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer));

        var handed = Assert.IsType<PrintedClientReport>(Assert.Single(printer.HandedJobs).Job.Data);
        Assert.Null(handed.Report.Totals.MedianSecondsToDone);
        Assert.Equal(new ListReportLeftOutDto(0, 0), handed.Report.LeftOut);
    }

    // ---- The period ----

    [Theory]
    [InlineData("week", From, To, "week")]
    [InlineData("WEEK", From, To, "week")]
    [InlineData("month", "2026-11-01T00:00:00Z", "2026-12-01T00:00:00Z", "month")]
    [InlineData("week", "2026-11-24T00:00:00Z", To, "range")]
    [InlineData(null, From, To, "range")]
    [InlineData("month", From, To, "range")]
    public async Task ThePeriodKind_IsReadWhereTheDaysFitIt_ElseRange(string? period, string from, string to, string kind)
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer, from: from, to: to, period: period));

        var handed = Assert.IsType<PrintedClientReport>(Assert.Single(printer.HandedJobs).Job.Data);
        Assert.Equal(kind, handed.Period.Kind);
    }

    [Fact]
    public async Task ThePeriodsFirstAndLast_AreTheDaysInTheReadersOffset()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer));

        var handed = Assert.IsType<PrintedClientReport>(Assert.Single(printer.HandedJobs).Job.Data);
        Assert.Equal("2026-11-23", handed.Period.First);
        Assert.Equal("2026-11-29", handed.Period.Last);
    }

    // ---- The zone ----

    [Fact]
    public async Task TheZone_MatchesTheOffset()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        var printer = new StubReportPrinter();

        File(await PdfAsync(mary, printer, offsetMinutes: 60));

        var (_, zone) = Assert.Single(printer.HandedJobs);
        Assert.Equal(TimeSpan.FromMinutes(60), TimeZoneInfo.FindSystemTimeZoneById(zone!).GetUtcOffset(TodoTestClock.Now));
    }
}
