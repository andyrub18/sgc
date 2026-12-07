using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sgc.Modules.Identity;

/// <summary>
/// Entry point of the Identity module: users, provisioned on first sign-in, and their preferences.
/// This is the module's only public type besides its Contracts (ADR-0002).
/// </summary>
public static class IdentityModule
{
    /// <summary>Registers the module's services, its persistence included.</summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddIdentityPersistence(configuration);

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host.
    /// </summary>
    public static IServiceCollection AddIdentityPersistence(this IServiceCollection services, IConfiguration configuration) => services;

    /// <summary>Maps the module's HTTP endpoints.</summary>
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints) => endpoints;
}
