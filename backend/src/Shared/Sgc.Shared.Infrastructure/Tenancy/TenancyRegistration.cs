using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>Registers the tenant context and the request tenant resolution (ADR-0005).</summary>
public static class TenancyRegistration
{
    /// <summary>
    /// Registers what a request's or a message's scope knows of where it comes from: the scoped <see cref="TenantContext"/>, also as
    /// <see cref="ITenantContext"/>, and the scoped <see cref="RequestOrigin"/>, also as <see cref="IRequestOrigin"/> (ADR-0022).
    /// </summary>
    public static IServiceCollection AddTenantContext(this IServiceCollection services)
    {
        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(provider => provider.GetRequiredService<TenantContext>());
        services.TryAddScoped<RequestOrigin>();
        services.TryAddScoped<IRequestOrigin>(provider => provider.GetRequiredService<RequestOrigin>());
        return services;
    }

    /// <summary>
    /// Registers the resolution strategy chosen by <c>Tenancy:Mode</c>, with options checked at startup.
    /// The application must also register an <see cref="ITenantDirectory"/>.
    /// </summary>
    public static IServiceCollection AddTenantResolution(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<TenancyOptions>()
            .Bind(configuration.GetSection(TenancyOptions.SectionName))
            .Validate(
                options => options.Mode != TenancyMode.Single || !string.IsNullOrWhiteSpace(options.DefaultTenantSlug),
                "Tenancy:DefaultTenantSlug is required when Tenancy:Mode is Single.")
            .Validate(
                options => options.Mode != TenancyMode.Host || !string.IsNullOrWhiteSpace(options.SaasDomain),
                "Tenancy:SaasDomain is required when Tenancy:Mode is Host.")
            .Validate(
                options => options.Mode != TenancyMode.Host,
                "Tenancy:Mode=Host comes with SaaS in Phase 5: it first needs the check that the signed-in user belongs to the resolved tenant (ADR-0005).")
            .ValidateOnStart();

        services.TryAddSingleton<ITenantResolutionStrategy>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<TenancyOptions>>().Value;
            return options.Mode switch
            {
                TenancyMode.Single => new SingleTenantStrategy(options.DefaultTenantSlug!),
                TenancyMode.Host => new HostTenantStrategy(options.SaasDomain!),
                _ => throw new InvalidOperationException($"Unknown tenancy mode '{options.Mode}'."),
            };
        });

        return services.AddTenantContext();
    }

    /// <summary>
    /// Adds the tenant resolution middleware, which also records the request's origin (<see cref="IRequestOrigin"/>).
    /// Place it before authentication, so that sign-in already knows the tenant.
    /// </summary>
    public static IApplicationBuilder UseTenantResolution(this IApplicationBuilder app) =>
        app.UseMiddleware<TenantResolutionMiddleware>();
}
