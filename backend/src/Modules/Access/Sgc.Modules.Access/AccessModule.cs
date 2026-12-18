using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Queries;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.DefaultRoles;
using Sgc.Modules.Access.Features.Explain;
using Sgc.Modules.Access.Features.Permissions;
using Sgc.Modules.Access.Features.RoleAssignments;
using Sgc.Modules.Access.Features.Roles;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access;

/// <summary>
/// Entry point of the Access module: the permission catalog, roles, scoped role assignments and the evaluation of a user's permissions (Phase 1, ADR-0002, ADR-0007).
/// This is the module's only public type besides its Contracts and its message handler adapters (ADR-0019).
/// </summary>
public static class AccessModule
{
    /// <summary>
    /// Registers the module's services, its persistence included, its permissions in the catalog with the reach of Phase 1 §3 (ADR-0007, ADR-0028),
    /// the Host's permission resolver (<see cref="AccessPermissionResolver"/>, C5, C7), which decides every permission check from users' role assignments,
    /// its request validators, its message handler adapters, the step that gives a tenant its default roles (task C3),
    /// which runs for the development tenant at each start in Development with the development administrator's Tenant Admin (C7),
    /// its answers to other modules (<see cref="IAccessQueries"/>, C4), and the cache of users' effective assignments (HybridCache, ADR-0007),
    /// which its permission resolver reads (C5).
    /// </summary>
    public static IServiceCollection AddAccessModule(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddAccessPersistence(configuration)
            .AddPermissions(PermissionReach.Tenant, AccessPermissions.RolesRead, AccessPermissions.RolesManage, AccessPermissions.AssignmentsManage)
            .AddPermissionAuthorization<AccessPermissionResolver>()
            .AddRequestValidators(typeof(AccessModule).Assembly)
            .AddMessageHandlers(typeof(AccessModule).Assembly);

        services.TryAddSingleton(RoleTemplates.Default);
        services.AddScoped<DefaultRoles>();
        services.AddScoped<IAccessQueries, AccessQueries>();
        services.AddHybridCache();
        return services.AddDevelopmentTenantSeeder<DevelopmentRolesSeeder>();
    }

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host. Its migrations create the <c>access</c> schema.
    /// </summary>
    public static IServiceCollection AddAccessPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<AccessDbContext>(configuration, AccessDbContext.Schema);

    /// <summary>
    /// Maps the module's HTTP endpoints, under <c>/api/v1/access</c>: the permission catalog, <c>/permissions</c> (task C1),
    /// the roles, <c>/roles</c> (C2), the role assignments, <c>/role-assignments</c> (C4), and why a user holds a permission, <c>/explain</c> (C8).
    /// </summary>
    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var access = endpoints.MapApiGroup("access");
        access.MapGroup("/permissions")
            .MapListPermissions();
        access.MapGroup("/roles")
            .MapListRoles()
            .MapGetRole()
            .MapCreateRole()
            .MapChangeRole()
            .MapDeleteRole();
        access.MapGroup("/role-assignments")
            .MapListRoleAssignments()
            .MapCreateRoleAssignment()
            .MapChangeRoleAssignmentEnd()
            .MapRevokeRoleAssignment();
        access.MapGroup("/explain")
            .MapExplainPermission();
        return endpoints;
    }
}
