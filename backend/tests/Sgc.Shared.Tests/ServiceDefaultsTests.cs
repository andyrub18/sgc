using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Telemetry;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests;

public sealed class ServiceDefaultsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Task E1: Development validates the services anyway. Production must too, or the scoped tenant leaks across requests.
    [Fact]
    public void AddServiceDefaults_RefusesASingletonThatCapturesTheScopedTenant_InProduction()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.AddServiceDefaults();
        builder.Services.AddTenantContext().AddSingleton<TenantCache>();

        var error = Assert.Throws<AggregateException>(() => builder.Build());

        Assert.Contains(
            error.InnerExceptions,
            inner => inner.Message.Contains($"Cannot consume scoped service '{typeof(TenantContext).FullName}'", StringComparison.Ordinal));
    }

    // Task C7: spans from SGC's source, Wolverine and HttpClient are exported, and Npgsql's when they belong to one of them.
    // Wolverine's polling queries have no parent, and would otherwise be a trace each, every second.
    [Fact]
    public void AddServiceDefaults_ExportsTheSpansOfSgcWolverineAndHttpClient_AndNpgsqlsInsideThem()
    {
        // The provider hears these sources across the process, such as the HttpClient calls of other tests, on their threads:
        // keep this test's spans, in a queue that other threads may add to while the test reads it.
        var test = Guid.NewGuid().ToString("N");
        var exported = new ConcurrentQueue<string>();
        using var host = BuildHost(services => services.ConfigureOpenTelemetryTracerProvider(tracing =>
            tracing.AddProcessor(new SimpleActivityExportProcessor(new Capture<Activity>(activity => exported.Enqueue(activity.DisplayName))))));
        host.Services.GetRequiredService<TracerProvider>();
        using var npgsql = new ActivitySource("Npgsql");
        using var wolverine = new ActivitySource("Wolverine");
        using var http = new ActivitySource("System.Net.Http");
        using var unknown = new ActivitySource("Unknown");
        Activity.Current = null;

        using (SgcTelemetry.Source.StartActivity($"{test} migrate"))
        {
            using (npgsql.StartActivity($"{test} query in a span"))
            {
            }

            using (http.StartActivity($"{test} call in a span"))
            {
            }
        }

        using (wolverine.StartActivity($"{test} handle"))
        {
        }

        using (npgsql.StartActivity($"{test} poll"))
        {
        }

        using (unknown.StartActivity($"{test} unknown"))
        {
        }

        Assert.Equal(
            ["query in a span", "call in a span", "migrate", "handle"],
            exported.Where(name => name.StartsWith(test, StringComparison.Ordinal)).Select(name => name[(test.Length + 1)..]));
    }

    [Fact]
    public void AddServiceDefaults_ExportsTheMetricsOfTheRuntimeHttpClientNpgsqlAndWolverine()
    {
        var exported = new List<string>();
        using var host = BuildHost(services => services.ConfigureOpenTelemetryMeterProvider(metrics =>
            metrics.AddReader(new BaseExportingMetricReader(new Capture<Metric>(metric => exported.Add(metric.MeterName))))));
        var provider = host.Services.GetRequiredService<MeterProvider>();
        string[] meters = ["System.Runtime", "System.Net.Http", "System.Net.NameResolution", "Npgsql", "Wolverine:Sgc.Shared.Infrastructure", "Unknown"];

        foreach (var name in meters)
        {
            using var meter = new Meter(name);
            meter.CreateCounter<long>("probe").Add(1);
            provider.ForceFlush();
        }

        // In any order: the runtime's own meters also export what the other tests running now measure.
        Assert.Equal(meters[..^1].Order(StringComparer.Ordinal), exported.Where(meters.Contains).Distinct().Order(StringComparer.Ordinal));
    }

    // ADR-0005: logs carry tenant.id like traces. The span that has it may be an ancestor: the request's, or a handler's.
    [Fact]
    public void Logs_CarryTheTenantAndUserOfTheNearestSpanThatHasThem()
    {
        var exported = new List<(string Message, Dictionary<string, object?> Attributes)>();
        using var host = BuildHost(services => services.ConfigureOpenTelemetryLoggerProvider(logging =>
            logging.AddProcessor(new SimpleLogRecordExportProcessor(new Capture<LogRecord>(record => exported.Add((
                record.FormattedMessage ?? "",
                (record.Attributes ?? []).ToDictionary(attribute => attribute.Key, attribute => attribute.Value, StringComparer.Ordinal))))))));
        host.Services.GetRequiredService<TracerProvider>(); // which listens to the spans, as it does once the Host starts
        var logger = host.Services.GetRequiredService<ILogger<ServiceDefaultsTests>>();
        using var npgsql = new ActivitySource("Npgsql");
        Activity.Current = null;

        logger.LogInformation("Outside any span");
        using (var request = SgcTelemetry.Source.StartActivity("request")!)
        {
            request.SetTag(TelemetryAttributes.TenantId, "tenant-a").SetTag(TelemetryAttributes.UserId, "user-a");
            using (npgsql.StartActivity("query"))
            {
                logger.LogInformation("In a child span");
            }

            // A record that has its own tenant.id keeps it.
            KeyValuePair<string, object?>[] ownTenant = [new(TelemetryAttributes.TenantId, "tenant-b")];
            logger.Log(LogLevel.Information, default, ownTenant, null, (_, _) => "Its own tenant");
        }

        Assert.DoesNotContain(TelemetryAttributes.TenantId, exported.Single(entry => entry.Message == "Outside any span").Attributes.Keys);
        var child = exported.Single(entry => entry.Message == "In a child span").Attributes;
        Assert.Equal(("tenant-a", "user-a"), (child[TelemetryAttributes.TenantId], child[TelemetryAttributes.UserId]));
        Assert.Equal("tenant-b", exported.Single(entry => entry.Message == "Its own tenant").Attributes[TelemetryAttributes.TenantId]);
    }

    // ServiceDefaults doesn't reference Shared.Infrastructure, so it repeats these names.
    [Fact]
    public void ServiceDefaults_UsesSharedInfrastructuresTelemetryNames()
    {
        Assert.Equal([TelemetryAttributes.TenantId, TelemetryAttributes.UserId], SpanAttributesLogProcessor.Copied);
        Assert.Contains(SgcTelemetry.SourceName, ServiceDefaultsExtensions.Sources);
    }

    [Theory]
    [InlineData("/health/live", false)]
    [InlineData("/health/ready", false)]
    [InlineData("/HEALTH/ready", false)]
    [InlineData("/api/v1/tenant/branding", true)]
    [InlineData("/healthy", true)]
    public void HealthRequests_AreLeftOutOfTraces(string path, bool traced)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        Assert.Equal(traced, ServiceDefaultsExtensions.IsTraced(context));
    }

    // ADR-0022: the user agent is personal data. The audit log keeps it (IRequestOrigin), and the traces, kept outside its retention, don't.
    [Fact]
    public async Task ARequestsSpan_LeavesOutTheUserAgent()
    {
        // The provider hears the requests of tests running at the same time: keep this test's, by its path.
        var path = $"/api/v1/anything/{Guid.NewGuid():N}";
        var span = new TaskCompletionSource<Activity>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await StartAsync(services => services
            .AddSingleton<ITenantDirectory>(new CountingDirectory())
            .ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(new SimpleActivityExportProcessor(new Capture<Activity>(activity =>
            {
                if (Equals(activity.GetTagItem("url.path"), path))
                {
                    span.TrySetResult(activity);
                }
            })))));
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0");

        using var response = await client.SendAsync(request, Ct);

        var exported = await span.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.DoesNotContain(exported.TagObjects, tag => tag.Value?.ToString()?.Contains("Firefox", StringComparison.Ordinal) == true);
    }

    // Task E1, then C7: liveness and readiness don't depend on the tenant directory, although the Host resolves the tenant of every other request.
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpoints_AnswerBeforeTenantResolution(string path)
    {
        var directory = new CountingDirectory();
        await using var app = await StartAsync(services => services.AddSingleton<ITenantDirectory>(directory));
        using var client = Client(app);

        Assert.Equal("Healthy", await client.GetStringAsync(new Uri(path, UriKind.Relative), Ct));
        Assert.Equal(0, directory.Lookups);

        using var response = await client.GetAsync(new Uri("/api/v1/anything", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("tenancy.tenant.not_found", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(1, directory.Lookups);
    }

    // Task C7: readiness runs every registered check, such as the Host's database; liveness only the process itself.
    [Fact]
    public async Task HealthReady_RunsEveryCheck_WhileHealthLiveChecksOnlyTheProcess()
    {
        await using var app = await StartAsync(services => services
            .AddSingleton<ITenantDirectory>(new CountingDirectory())
            .AddHealthChecks().AddCheck("database", () => HealthCheckResult.Unhealthy("unreachable")));
        using var client = Client(app);

        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync(Ct));

        Assert.Equal("Healthy", await client.GetStringAsync(new Uri("/health/live", UriKind.Relative), Ct));
    }

    // Task I6: the image's HEALTHCHECK runs `dotnet Sgc.Host.dll --health-check`, which asks the running Host's liveness endpoint.
    [Fact]
    public async Task HealthCheckCommand_Exits0_WhileTheHostIsLive_Then1_OnceItStopped()
    {
        await using var app = await StartAsync(services => services.AddSingleton<ITenantDirectory>(new CountingDirectory()));
        var port = PortOf(app);

        Assert.Equal(0, await HealthCheckCommand.RunAsync(port, Ct));
        Assert.Equal(0, await HealthCheckCommand.RunAsync($"{port};1", Ct)); // the first port

        await app.StopAsync(Ct);
        Assert.Equal(1, await HealthCheckCommand.RunAsync(port, Ct));
    }

    [Fact]
    public async Task HealthCheckCommand_Exits1_WhenLivenessDoesntAnswer200()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.MapGet("/health/live", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
        await app.StartAsync(Ct);

        Assert.Equal(1, await HealthCheckCommand.RunAsync(PortOf(app), Ct));
    }

    [Theory]
    [InlineData(null, 8080)] // the .NET images set the variable to 8080
    [InlineData("", 8080)]
    [InlineData("5000", 5000)]
    [InlineData("5000;5001", 5000)]
    [InlineData(" 5000 ; 5001", 5000)]
    [InlineData(";5000", 5000)]
    [InlineData("http", 8080)]
    [InlineData("-1", 8080)]
    [InlineData("0", 8080)]
    [InlineData("65536", 8080)]
    public void HealthCheckCommand_AsksTheLoopbackOnTheFirstHttpPort(string? httpPorts, int port)
    {
        Assert.Equal(new Uri($"http://127.0.0.1:{port}/health/live"), HealthCheckCommand.LivenessUri(httpPorts));
    }

    [Fact]
    public void HealthCheckCommand_NeverGoesThroughAProxy()
    {
        using var handler = HealthCheckCommand.CreateHandler();

        Assert.False(handler.UseProxy);
    }

    [Theory]
    [InlineData(new[] { "--health-check" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--health-check", "--urls=http://+:5000" }, false)]
    [InlineData(new[] { "--write-openapi-document", "--health-check" }, false)]
    public void HealthCheckCommand_RunsOnlyWhenItsTheOnlyArgument(string[] args, bool requested)
    {
        Assert.Equal(requested, HealthCheckCommand.IsRequested(args));
    }

    private static IHost BuildHost(Action<IServiceCollection> configureServices)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.AddServiceDefaults();
        configureServices(builder.Services);
        return builder.Build();
    }

    // The Host's pipeline (Program.cs), on a free port.
    private static async Task<WebApplication> StartAsync(Action<IServiceCollection> configureServices)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection([new("Tenancy:DefaultTenantSlug", "demo")]);
        builder.AddServiceDefaults();
        builder.Logging.ClearProviders();
        builder.Services.AddErrorHandling().AddTenantResolution(builder.Configuration);
        configureServices(builder.Services);

        var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.MapDefaultEndpoints();
        app.MapGet("/api/v1/anything", () => "reached");
        await app.StartAsync(Ct);
        return app;
    }

    private static HttpClient Client(WebApplication app) => new() { BaseAddress = AddressOf(app) };

    private static string PortOf(WebApplication app) => AddressOf(app).Port.ToString(CultureInfo.InvariantCulture);

    private static Uri AddressOf(WebApplication app) =>
        new(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());

    // Hands each exported item to the test as it's exported: log records are reused afterwards.
    private sealed class Capture<T>(Action<T> record) : BaseExporter<T>
        where T : class
    {
        public override ExportResult Export(in Batch<T> batch)
        {
            foreach (var item in batch)
            {
                record(item);
            }

            return ExportResult.Success;
        }
    }

    private sealed class TenantCache(TenantContext tenant)
    {
        public TenantContext Tenant { get; } = tenant;
    }

    // Knows no tenant, and counts the lookups.
    private sealed class CountingDirectory : ITenantDirectory
    {
        private int _lookups;

        public int Lookups => _lookups;

        public ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct)
        {
            Interlocked.Increment(ref _lookups);
            return ValueTask.FromResult<TenantId?>(null);
        }
    }
}
