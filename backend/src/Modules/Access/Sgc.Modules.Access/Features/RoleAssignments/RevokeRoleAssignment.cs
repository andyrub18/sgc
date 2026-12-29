using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Access.Features.RoleAssignments;

/// <summary>
/// <c>POST /api/v1/access/role-assignments/{id}/revoke</c>: ends a role assignment now; one that hasn't started yet ends at its start, so it never
/// gives the role (Phase 1 task C4). The row stays, for the history. It publishes <c>RoleAssignmentRevoked</c>, which the audit log records.
/// The tenant's last Tenant Admin assignment that counts can't be revoked (409, ADR-0028). "Now" counts from the next request: the end is excluded.
/// </summary>
internal static class RevokeRoleAssignment
{
    public static RouteGroupBuilder MapRevokeRoleAssignment(this RouteGroupBuilder roleAssignments)
    {
        roleAssignments.MapPost("/{id}/revoke", HandleAsync)
            .RequirePermission(AccessPermissions.AssignmentsManage)
            .WithName("RevokeRoleAssignment")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return roleAssignments;
    }

    private static async Task<Results<Ok<RoleAssignmentResponse>, ProblemHttpResult>> HandleAsync(
        RoleAssignmentId id,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        IOrganizationQueries organization,
        PermissionCatalog catalog,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        // Two administrators who revoke each other at the same moment: the lock makes the second wait for the first's commit,
        // and then see that its own target is the last one that counts.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        var now = clock.GetUtcNow();
        if (await ExistingRoleAssignment.FindAsync(db, id, identity, organization, now, ct) is not { } existing)
        {
            return AccessErrors.RoleAssignmentNotFound.ToProblem();
        }

        var (assignment, role, principal, unit, _, isLastAdmin) = existing;
        if (assignment.Revoke(role, principal.ToReference(), unit, isLastAdmin, userId, now).Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes RoleAssignmentRevoked through the outbox, and bumps the authz version, in the same transaction (ADR-0010, ADR-0007).
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(RoleAssignmentResponse.From(assignment, role, principal, unit, catalog, now));
    }
}
