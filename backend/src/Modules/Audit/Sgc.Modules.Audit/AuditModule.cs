using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Modules.Audit;

/// <summary>
/// Entry point of the Audit module: the tamper-evident, hash-chained audit log.
/// This is the module's only public type besides its Contracts (ADR-0002).
/// </summary>
public static class AuditModule
{
    /// <summary>Registers the module's services, its persistence included.</summary>
    public static IServiceCollection AddAuditModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddAuditPersistence(configuration);

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host. Its migrations create <c>audit.entries</c>, which the Host may only append to and read (F1).
    /// </summary>
    public static IServiceCollection AddAuditPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<AuditDbContext>(configuration, AuditDbContext.Schema);

    /// <summary>Maps the module's HTTP endpoints.</summary>
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints) => endpoints;
}
