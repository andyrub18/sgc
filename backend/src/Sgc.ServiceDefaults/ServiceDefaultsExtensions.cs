using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Sgc.ServiceDefaults;

/// <summary>Service defaults shared by every SGC process.</summary>
public static class ServiceDefaultsExtensions
{
    /// <summary>The variable that names the OTLP collector. The AppHost sets it to the Aspire dashboard; without it, nothing is exported.</summary>
    public const string OtlpEndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    private const string LiveTag = "live";
    private const string HealthPath = "/health";

    /// <summary>The liveness endpoint, which the container's health check asks (<see cref="HealthCheckCommand"/>).</summary>
    internal const string LivenessPath = HealthPath + "/live";

    // OpenTelemetry's semantic convention for the User-Agent header, which the ASP.NET Core instrumentation tags each request span with.
    private const string UserAgentAttribute = "user_agent.original";

    /// <summary>
    /// The activity sources recorded besides ASP.NET Core's, which comes through its instrumentation: SGC's own (<c>SgcTelemetry.Source</c>
    /// in Shared.Infrastructure), Npgsql's commands, Wolverine's messages, and HttpClient's calls, which .NET publishes itself.
    /// </summary>
    internal static readonly string[] Sources = ["Sgc", BackgroundQueryFilter.NpgsqlSource, "Wolverine", "System.Net.Http"];

    /// <summary>
    /// The meters recorded besides ASP.NET Core's: the .NET runtime, HttpClient and name resolution, Npgsql's connections and commands,
    /// and Wolverine's, which is named after the application assembly (<c>Wolverine:Sgc.Shared.Infrastructure</c>).
    /// </summary>
    internal static readonly string[] Meters = ["System.Runtime", "System.Net.Http", "System.Net.NameResolution", "Npgsql", "Wolverine:*"];

    /// <summary>
    /// Adds the shared defaults: service provider validation, OpenTelemetry (logs, metrics and traces, exported over OTLP when
    /// <see cref="OtlpEndpointSetting"/> is set) and the liveness health check.
    /// </summary>
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        // In every environment, not only Development: a singleton that captures a scoped service, such as the request's tenant
        // (TenantContext), would serve one tenant's value to every other tenant. It fails at startup instead,
        // or when first resolved if a factory delegate builds it.
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));

        builder.ConfigureOpenTelemetry();

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag]);

        return builder;
    }

    /// <summary>
    /// Maps the health endpoints. Both short-circuit: they answer as soon as routing matches them, before the Host's middleware
    /// (tenant resolution, authentication), so that they need neither a tenant nor a user.
    /// <list type="bullet">
    /// <item><c>/health/live</c> reports whether the process runs. Nothing else.</item>
    /// <item><c>/health/ready</c> runs every registered check: the process, and what the Host adds, such as its database (C7).</item>
    /// </list>
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks(LivenessPath, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(LiveTag),
        })
            .ShortCircuit();

        app.MapHealthChecks($"{HealthPath}/ready").ShortCircuit();

        return app;
    }

    /// <summary>Whether a request's span is recorded. The health endpoints are polled every few seconds, so they would drown the rest.</summary>
    internal static bool IsTraced(HttpContext context) => !context.Request.Path.StartsWithSegments(HealthPath, StringComparison.OrdinalIgnoreCase);

    private static void ConfigureOpenTelemetry(this IHostApplicationBuilder builder)
    {
        // Registered before the exporter, so that each log record has its span's tenant.id and user.id when it's exported.
        var telemetry = builder.Services.AddOpenTelemetry()
            .WithLogging(
                logging => logging.AddProcessor<SpanAttributesLogProcessor>(),
                options =>
                {
                    options.IncludeFormattedMessage = true;
                    options.IncludeScopes = true;
                })
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddMeter(Meters))
            .WithTracing(tracing => tracing
                .AddSource(Sources)
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.Filter = IsTraced;

                    // The user agent is personal data (ADR-0022): the audit log keeps it, the traces don't. This runs after the instrumentation's own tags.
                    options.EnrichWithHttpRequest = (span, _) => span.SetTag(UserAgentAttribute, null);
                })
                .AddProcessor<BackgroundQueryFilter>());

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointSetting]))
        {
            telemetry.UseOtlpExporter();
        }
    }
}
