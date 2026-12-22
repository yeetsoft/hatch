using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hatch.Api.Services.Printing;
using Hatch.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <c>GET /api/readiness.pdf</c> says on the wire when it refuses (HA-3843): a 503 where nothing
/// can print and a 400 for an argument, each with the sentence as its plain-text body, which the page
/// shows beside its toolbar. The route is marked <c>[Produces("application/pdf")]</c>, and the
/// controller cases see only the result object, so this is the one place the framework's negotiation
/// is seen not to turn the sentence into a 406 or an empty body. The printer is a stub that cannot
/// print, so it runs wherever there is a database.
/// </summary>
public class ReadinessPdfWireTests
{
    private sealed class CannotPrint : IReportPrinter
    {
        public Task<PrintResult> RenderAsync(PrintedReport report, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PrintResult.Failed(ReportPrinter.NoBrowserSentence));

        public Task<PrintResult> RenderAsync(PrintJob job, string? timeZoneId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(PrintResult.Failed(ReportPrinter.NoBrowserSentence));

        public Task<PictureResult> RenderPictureAsync(PrintJob job, string? timeZoneId, int width, CancellationToken cancellationToken = default) =>
            Task.FromResult(PictureResult.Failed(ReportPrinter.NoBrowserSentence));
    }

    [SkippableFact]
    public async Task ARouteThatCannotPrint_AnswersA503_WhoseBodyIsTheSentence()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();

        var factory = new MinimalFactory(hatch, quartz, new CapturedLogs(),
            services: s => s.Replace(ServiceDescriptor.Singleton<IReportPrinter, CannotPrint>()));
        try
        {
            using var client = await Task.Run(() => factory.CreateClient());
            var projectId = await Seed.ProjectWithAreaAsync(client);

            using var response = await client.GetAsync($"/api/readiness.pdf?projectId={projectId}");
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(ReportPrinter.NoBrowserSentence, body);
            Assert.DoesNotContain("pdf", response.Content.Headers.ContentType?.MediaType ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Null(response.Content.Headers.ContentDisposition);
            Assert.NotEmpty(Encoding.UTF8.GetBytes(body));
        }
        finally
        {
            await FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>());
            await factory.DisposeAsync();
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    [SkippableFact]
    public async Task ARefusedArgument_AnswersA400_WhoseBodyIsTheSentence()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var (hatch, quartz) = await MinimalDatabases.CreateMigratedAsync();

        var factory = new MinimalFactory(hatch, quartz, new CapturedLogs());
        try
        {
            using var client = await Task.Run(() => factory.CreateClient());
            using var response = await client.GetAsync("/api/readiness.pdf?projectId=1&written=everyone");
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("written is client or team - not \"everyone\"", body);
            Assert.DoesNotContain("pdf", response.Content.Headers.ContentType?.MediaType ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Null(response.Content.Headers.ContentDisposition);
        }
        finally
        {
            await FirstFirings.SettleAsync(factory.Services.GetRequiredService<IScheduler>());
            await factory.DisposeAsync();
            await MinimalDatabases.DropAsync(hatch, quartz);
        }
    }

    /// <summary>A project with one area, over the wire, the minimal way: enough to leave an area to print.</summary>
    private static class Seed
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        public static async Task<int> ProjectWithAreaAsync(HttpClient client)
        {
            var project = await PostAsync<ProjectCreateRequest, ProjectDto>(client, "/api/projects", new("WIR", "Wire"));
            await PostAsync<AreaCreateRequest, AreaDto>(client, $"/api/projects/{project.Id}/areas", new("Area"));

            return project.Id;
        }

        private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient client, string path, TRequest body)
        {
            using var response = await client.PostAsJsonAsync(path, body, Web);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"POST {path} answered {(int)response.StatusCode}: {text}");

            return JsonSerializer.Deserialize<TResponse>(text, Web)!;
        }
    }
}
