using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Features.AppendFact;
using Sgc.Modules.Audit.Features.ListEntries;
using Sgc.Modules.Audit.Features.VerifyChain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Audit;

/// <summary>
/// Entry point of the Audit module: the tamper-evident, hash-chained audit log.
/// This is the module's only public type besides its Contracts (ADR-0002).
/// </summary>
public static class AuditModule
{
    /// <summary>
    /// Registers the module's services, its persistence included, its permissions in the catalog with their reach (D5, ADR-0007, ADR-0028), its request validators,
    /// and its message handler, which appends every audited event to its tenant's chain (F2b, ADR-0022).
    /// </summary>
    public static IServiceCollection AddAuditModule(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddAuditPersistence(configuration)
            .AddPermissions(PermissionReach.Tenant, AuditPermissions.Read, AuditPermissions.Verify)
            .AddRequestValidators(typeof(AuditModule).Assembly)
            .AddScoped<AppendAuditFact>()
            .AddMessageHandlers(typeof(AuditModule).Assembly);

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host. Its migrations create <c>audit.entries</c>, which the Host may only append to and read (F1).
    /// </summary>
    public static IServiceCollection AddAuditPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<AuditDbContext>(configuration, AuditDbContext.Schema);

    /// <summary>Maps the module's HTTP endpoints: <c>/api/v1/audit/entries</c> (task F4) and <c>/api/v1/audit/verify</c> (task F3).</summary>
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapApiGroup("audit")
            .MapListEntries()
            .MapVerifyChain();
        return endpoints;
    }
}
