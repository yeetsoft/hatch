using System.Text;
using Hatch.Api.Services.Printing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A printer for a host that has no browser: it answers the text of the report it was handed as the
/// file, so a test of the route reads exactly what a file would carry.
/// </summary>
internal sealed class SerializingReportPrinter : IReportPrinter
{
    public Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(PrintResult.Of(Encoding.UTF8.GetBytes(ReportPrinter.Serialize(report))));

    public Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(PrintResult.Of(Encoding.UTF8.GetBytes(ReportPrinter.Serialize(job.Data))));

    public Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default) =>
        Task.FromResult(PictureResult.Of(Encoding.UTF8.GetBytes(ReportPrinter.Serialize(job.Data))));
}
