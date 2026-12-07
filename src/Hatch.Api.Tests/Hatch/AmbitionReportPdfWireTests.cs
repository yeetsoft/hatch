using System.Net;
using System.Text;
using Hatch.Api.Services.Printing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quartz;
using QuartzLogProvider = Quartz.Logging.LogProvider;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <c>GET /api/ambitions/report.pdf</c> says on the wire when it refuses (HA-2895): a 503 where nothing
/// can print and a 400 for an argument, each with the sentence as its plain-text body, which the page shows
/// beside its toolbar. The route
/// is marked <c>[Produces("application/pdf")]</c>, and the controller cases see only the result object,
/// so this is the one place the framework's negotiation is seen not to turn the sentence into a 406 or
/// an empty body. The printer is a stub that cannot print, so it runs wherever there is a database.
/// </summary>
[Collection(Jobs.QuartzSchedulerCollection.Name)]
public class AmbitionReportPdfWireTests
{
    private sealed class CannotPrint : IReportPrinter
    {
        public Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PrintResult.Failed(ReportPrinter.NoBrowserSentence));

        public Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PrintResult.Failed(ReportPrinter.NoBrowserSentence));
    }

    [SkippableFact]
    public async Task ARouteThatCannotPrint_AnswersA503_WhoseBodyIsTheSentence() =>
        await OnTheWireAsync(
            "/api/ambitions/report.pdf?from=2026-11-17T00:00:00Z&to=2026-11-30T12:00:00Z",
            HttpStatusCode.ServiceUnavailable, ReportPrinter.NoBrowserSentence);

    [SkippableFact]
    public async Task ARefusedArgument_AnswersA400_WhoseBodyIsTheSentence() =>
        await OnTheWireAsync(
            "/api/ambitions/report.pdf?written=everyone", HttpStatusCode.BadRequest, "written is client or team - not \"everyone\"");

    private static async Task OnTheWireAsync(string address, HttpStatusCode status, string sentence)
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateAsync();
        await MinimalDatabases.MigrateAsync(hatch);
        QuartzLogProvider.SetCurrentLogProvider(null);

        var factory = new MinimalFactory(hatch, quartz, new CapturedLogs(),
            services: s => s.Replace(ServiceDescriptor.Singleton<IReportPrinter, CannotPrint>()));
        try
        {
            using var client = await Task.Run(() => factory.CreateClient());
            using var response = await client.GetAsync(address);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(status, response.StatusCode);
            Assert.Equal(sentence, body);
            Assert.DoesNotContain("pdf", response.Content.Headers.ContentType?.MediaType ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Null(response.Content.Headers.ContentDisposition);
            Assert.NotEmpty(Encoding.UTF8.GetBytes(body));
        }
        finally
        {
            await FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>());
            await factory.DisposeAsync();
            QuartzLogProvider.SetCurrentLogProvider(null);
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }
}
