using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization;

/// <summary>
/// Entry point of the Organization module: org units, positions, reporting lines, unit heads and assignments (Phase 1, ADR-0002).
/// This is the module's only public type besides its Contracts and its message handler adapters (ADR-0019).
/// </summary>
public static class OrganizationModule
{
    /// <summary>
    /// Registers the module's services, its persistence included, its permissions in the catalog with the reach of Phase 1 §3 (ADR-0007, ADR-0028),
    /// its request validators and its message handler adapters.
    /// </summary>
    public static IServiceCollection AddOrganizationModule(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddOrganizationPersistence(configuration)
            .AddPermissions(PermissionReach.EveryUser, OrganizationPermissions.Read)
            .AddPermissions(PermissionReach.OrgUnit, OrganizationPermissions.StructureManage, OrganizationPermissions.AssignmentsManage)
            .AddPermissions(PermissionReach.Tenant, OrganizationPermissions.Import)
            .AddRequestValidators(typeof(OrganizationModule).Assembly)
            .AddMessageHandlers(typeof(OrganizationModule).Assembly);

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host. Its migrations create the <c>organization</c> schema.
    /// </summary>
    public static IServiceCollection AddOrganizationPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<OrganizationDbContext>(configuration, OrganizationDbContext.Schema);

    /// <summary>Maps the module's HTTP endpoints, under <c>/api/v1/organization</c>. Tasks B2 to B8 add them.</summary>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapApiGroup("organization");
        return endpoints;
    }
}
