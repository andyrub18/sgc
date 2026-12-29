using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Features.Roles;

/// <summary><c>GET /api/v1/access/roles/{id}</c>: a role of the request's tenant, with the permissions it gives (Phase 1 task C2).</summary>
internal static class GetRole
{
    public static RouteGroupBuilder MapGetRole(this RouteGroupBuilder roles)
    {
        roles.MapGet("/{id}", HandleAsync)
            .RequirePermission(AccessPermissions.RolesRead)
            .WithName("GetRole")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return roles;
    }

    private static async Task<Results<Ok<RoleResponse>, ProblemHttpResult>> HandleAsync(
        RoleId id, PermissionCatalog catalog, AccessDbContext db, CancellationToken ct)
    {
        // The query filter and row-level security keep it to the request's tenant: another tenant's role is missing (ADR-0005).
        var found = await db.Roles.AsNoTracking().Where(role => role.Id == id).WithVersions().SingleOrDefaultAsync(ct);
        return found is null ? AccessErrors.RoleNotFound.ToProblem() : TypedResults.Ok(RoleResponse.From(found.Role, found.Version, catalog.ForRoles()));
    }
}
