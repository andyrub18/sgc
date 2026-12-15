using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Modules.Organization.Features.Assignments;
using Sgc.Modules.Organization.Features.Import;
using Sgc.Modules.Organization.Features.Positions;
using Sgc.Modules.Organization.Features.Units;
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
    /// <see cref="IOrganizationQueries"/> for the other modules (task B6), its request validators and its message handler adapters.
    /// </summary>
    public static IServiceCollection AddOrganizationModule(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddOrganizationPersistence(configuration)
            .AddPermissions(PermissionReach.EveryUser, OrganizationPermissions.Read)
            .AddPermissions(PermissionReach.OrgUnit, OrganizationPermissions.StructureManage, OrganizationPermissions.AssignmentsManage)
            .AddPermissions(PermissionReach.Tenant, OrganizationPermissions.Import)
            .AddScoped<IOrganizationQueries, OrganizationQueries>()
            .AddRequestValidators(typeof(OrganizationModule).Assembly)
            .AddMessageHandlers(typeof(OrganizationModule).Assembly);

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host. Its migrations create the <c>organization</c> schema.
    /// </summary>
    public static IServiceCollection AddOrganizationPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<OrganizationDbContext>(configuration, OrganizationDbContext.Schema);

    /// <summary>
    /// Maps the module's HTTP endpoints, under <c>/api/v1/organization</c>: the org units' writes, <c>/units</c> (task B2),
    /// the positions' writes and unit heads, <c>/positions</c> and <c>/units/{id}/head</c> (B3), the assignments' writes,
    /// <c>/positions/{id}/assignments</c> and <c>/assignments</c> (B4), the org chart's reads on the same three resources (B5),
    /// and the import from CSV files, <c>/import</c> (B7).
    /// </summary>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var organization = endpoints.MapApiGroup("organization");
        organization.MapImportOrgChart();
        organization.MapGroup("/units")
            .MapListUnits()
            .MapGetUnit()
            .MapCreateUnit()
            .MapChangeUnit()
            .MapMoveUnit()
            .MapArchiveUnit()
            .MapSetUnitHead();
        organization.MapGroup("/positions")
            .MapListPositions()
            .MapGetPosition()
            .MapCreatePosition()
            .MapChangePosition()
            .MapArchivePosition()
            .MapStartAssignment();
        organization.MapGroup("/assignments")
            .MapListAssignments()
            .MapGetAssignment()
            .MapEndAssignment();
        return endpoints;
    }
}
