using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Modules.Tenancy.Features.Branding;
using Sgc.Modules.Tenancy.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Tenancy;

/// <summary>
/// Entry point of the Tenancy module: tenants and their branding.
/// This is the module's only public type besides its Contracts (ADR-0002).
/// </summary>
public static class TenancyModule
{
    /// <summary>
    /// Registers the module's services, its persistence included:
    /// <list type="bullet">
    /// <item>the tenant resolution of requests (<c>Tenancy</c> settings, ADR-0005), which finds tenants through this module.
    /// The Host adds the middleware with <c>UseTenantResolution()</c>;</item>
    /// <item>its permissions, each with its reach, in the catalog (D5, ADR-0007, ADR-0028);</item>
    /// <item><see cref="ITenancyQueries"/>, for the other modules: the current tenant's branding (D5).</item>
    /// </list>
    /// </summary>
    public static IServiceCollection AddTenancyModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTenancyPersistence(configuration);
        services.TryAddScoped<ITenantDirectory, TenantDirectory>();
        services.AddScoped<ITenancyQueries, TenancyQueries>();
        services
            .AddPermissions(PermissionReach.EveryUser, TenancyPermissions.BrandingRead)
            .AddPermissions(PermissionReach.Tenant, TenancyPermissions.BrandingManage);
        services.AddRequestValidators(typeof(TenancyModule).Assembly);
        return services.AddTenantResolution(configuration);
    }

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host.
    /// </summary>
    public static IServiceCollection AddTenancyPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddModuleDbContext<TenancyDbContext>(configuration, TenancyDbContext.Schema)
            .AddDevelopmentSeeder<DemoTenantSeeder>();

    /// <summary>Maps the module's HTTP endpoints: the request's tenant's branding, <c>/api/v1/tenant/branding</c> (task E2).</summary>
    public static IEndpointRouteBuilder MapTenancyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapApiGroup("tenant")
            .MapGetBranding()
            .MapUpdateBranding();
        return endpoints;
    }
}
