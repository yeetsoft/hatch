using Hatch.Api.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;

namespace Hatch.Api.Tests;

/// <summary>
/// HA-3897: the metrics export is off unless an endpoint is given, and names the service
/// <c>hatch-api</c> unless <c>OTEL_SERVICE_NAME</c> says otherwise. No database: the
/// extension is called on a bare service collection.
/// </summary>
public class MetricsExportTests
{
    private static ServiceCollection Registered(params (string Key, string? Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddHatchMetricsExport(configuration);
        return services;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAnEndpoint_NothingIsRegistered(string? endpoint)
    {
        var services = Registered((MetricsExport.EndpointSetting, endpoint));

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(MeterProvider));
        Assert.DoesNotContain(services, d => d.ServiceType.FullName?.StartsWith("OpenTelemetry", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void WithNoSettingAtAll_NothingIsRegistered()
    {
        Assert.DoesNotContain(Registered(), d => d.ServiceType == typeof(MeterProvider));
    }

    [Fact]
    public void WithAnEndpoint_TheExporterIsGivenIt()
    {
        var services = Registered((MetricsExport.EndpointSetting, "http://collector.example:4317"));
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<OtlpExporterOptions>>().Get(Options.DefaultName);

        Assert.Equal(new Uri("http://collector.example:4317"), options.Endpoint);
    }

    [Fact]
    public void TheServiceIsHatchApi_ByDefault()
    {
        var services = Registered((MetricsExport.EndpointSetting, "http://collector.example:4317"));
        using var provider = services.BuildServiceProvider();

        Assert.Equal("hatch-api", ServiceName(provider.GetRequiredService<MeterProvider>()));
    }

    [Fact]
    public void TheServiceNameVariable_WinsOverTheDefault()
    {
        var services = Registered(
            (MetricsExport.EndpointSetting, "http://collector.example:4317"),
            ("OTEL_SERVICE_NAME", "my-hatch"));
        using var provider = services.BuildServiceProvider();

        Assert.Equal("my-hatch", ServiceName(provider.GetRequiredService<MeterProvider>()));
    }

    private static string? ServiceName(MeterProvider meters) =>
        meters.GetResource().Attributes.FirstOrDefault(a => a.Key == "service.name").Value as string;
}
