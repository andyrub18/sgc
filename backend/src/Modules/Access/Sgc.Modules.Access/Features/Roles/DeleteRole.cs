using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Features.Roles;

/// <summary>
/// <c>DELETE /api/v1/access/roles/{id}</c>: deletes a role (Phase 1 task C2). It publishes <c>RoleDeleted</c>, which the audit log records.
/// Tenant Admin can't be deleted (409), nor can a role that a role assignment points to, ended ones included (409, task C4).
/// </summary>
internal static class DeleteRole
{
    public static RouteGroupBuilder MapDeleteRole(this RouteGroupBuilder roles)
    {
        roles.MapDelete("/{id}", HandleAsync)
            .RequirePermission(AccessPermissions.RolesManage)
            .WithName("DeleteRole")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return roles;
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(
        RoleId id,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        // The query filter reads the request's tenant only, so another tenant's role is as missing as one that never existed (ADR-0005).
        var role = await db.Roles.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (role is null)
        {
            return AccessErrors.RoleNotFound.ToProblem();
        }

        // Read under the roles lock, which every grant takes too: no assignment can be made to the role before it's gone.
        // The foreign key from the assignments backs the rule.
        var hasAssignments = await db.RoleAssignments.AnyAsync(assignment => assignment.RoleId == id, ct);
        if (role.Delete(hasAssignments, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving deletes the row and publishes RoleDeleted through the outbox, in the same transaction (ADR-0010).
        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.NoContent();
    }
}
