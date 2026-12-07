using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sgc.Modules.Tenancy;

/// <summary>
/// Entry point of the Tenancy module: tenants and their branding.
/// This is the module's only public type besides its Contracts (ADR-0002).
/// </summary>
public static class TenancyModule
{
    /// <summary>Registers the module's services.</summary>
    public static IServiceCollection AddTenancyModule(this IServiceCollection services, IConfiguration configuration) => services;

    /// <summary>Maps the module's HTTP endpoints.</summary>
    public static IEndpointRouteBuilder MapTenancyEndpoints(this IEndpointRouteBuilder endpoints) => endpoints;
}
