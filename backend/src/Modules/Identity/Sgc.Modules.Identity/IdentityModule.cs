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
    /// <summary>Registers the module's services.</summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration) => services;

    /// <summary>Maps the module's HTTP endpoints.</summary>
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints) => endpoints;
}
