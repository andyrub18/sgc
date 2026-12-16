using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Sgc.Modules.Access.Contracts;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Features.Permissions;

/// <summary>
/// <c>GET /api/v1/access/permissions</c>: the permission catalog, every permission the modules registered, with its module and its reach
/// (Phase 1 task C1, ADR-0007, ADR-0028). The role editor (E9) lists them, with <c>access.roles.read</c>.
/// </summary>
/// <remarks>
/// Not paged: the catalog is fixed in code, the same for every tenant, and holds a few dozen names. The permissions come in the ordinal order
/// of their names. A permission's label and description are web messages, keyed by its name.
/// </remarks>
internal static class ListPermissions
{
    public static RouteGroupBuilder MapListPermissions(this RouteGroupBuilder permissions)
    {
        permissions.MapGet("/", Handle)
            .RequirePermission(AccessPermissions.RolesRead)
            .WithName("ListPermissions")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return permissions;
    }

    private static Ok<PermissionCatalogResponse> Handle(PermissionCatalog catalog) =>
        TypedResults.Ok(new PermissionCatalogResponse(
            [.. catalog.Permissions.Select(permission => new PermissionResponse(permission.Name, permission.Module, permission.Reach))]));
}

/// <summary>The permission catalog.</summary>
/// <param name="Items">Every permission, in the ordinal order of the names.</param>
internal sealed record PermissionCatalogResponse(IReadOnlyList<PermissionResponse> Items);

/// <summary>A permission of the catalog.</summary>
/// <param name="Name">Its name, such as <c>organization.structure.manage</c>, which roles store.</param>
/// <param name="Module">The module that owns it: the name's first segment, such as <c>organization</c>.</param>
/// <param name="Reach">
/// What its resources belong to, and so how a user holds it (ADR-0028): <c>orgUnit</c>, through a role assignment in any scope, checked against
/// the resource's unit; <c>tenant</c>, through one at Tenant scope only; <c>everyUser</c>, by every signed-in, active user, and by no role.
/// </param>
internal sealed record PermissionResponse(string Name, string Module, PermissionReach Reach);
