using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Sgc.ServiceDefaults;

/// <summary>Service defaults shared by every SGC process.</summary>
public static class ServiceDefaultsExtensions
{
    private const string LiveTag = "live";

    /// <summary>
    /// Adds the shared defaults: service provider validation and a liveness health check. Task C7 adds OpenTelemetry and the readiness checks.
    /// </summary>
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        // In every environment, not only Development: a singleton that captures a scoped service, such as the request's tenant
        // (TenantContext), would serve one tenant's value to every other tenant. It fails at startup instead,
        // or when first resolved if a factory delegate builds it.
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag]);

        return builder;
    }

    /// <summary>
    /// Maps <c>/health/live</c>, which reports whether the process is running. It short-circuits: it answers as soon as routing matches it,
    /// before the Host's middleware (tenant resolution, authentication), so that liveness depends on nothing but the process.
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(LiveTag),
        })
            .ShortCircuit();

        return app;
    }
}
