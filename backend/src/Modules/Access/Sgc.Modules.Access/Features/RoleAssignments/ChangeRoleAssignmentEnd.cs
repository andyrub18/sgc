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
/// <c>PUT /api/v1/access/role-assignments/{id}/end</c>: gives a role assignment that hasn't ended a new end, later or earlier, or none
/// (Phase 1 task C4; owner's decision, 2026-12-16). It publishes <c>RoleAssignmentChanged</c> with the end before and after, which the audit log
/// records; the current end publishes nothing. The tenant's last Tenant Admin assignment that counts can't get an end (409, ADR-0028),
/// and a later end, or none, can't make it overlap another grant of the same role, principal and scope (409).
/// </summary>
internal static class ChangeRoleAssignmentEnd
{
    public static RouteGroupBuilder MapChangeRoleAssignmentEnd(this RouteGroupBuilder roleAssignments)
    {
        roleAssignments.MapPut("/{id}/end", HandleAsync)
            .RequirePermission(AccessPermissions.AssignmentsManage)
            .WithName("ChangeRoleAssignmentEnd")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return roleAssignments;
    }

    private static async Task<Results<Ok<RoleAssignmentResponse>, ProblemHttpResult>> HandleAsync(
        RoleAssignmentId id,
        ChangeRoleAssignmentEndRequest request,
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

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        // Now, once the lock is held: a request that waited for another reads what that one committed, at the instant it decides.
        var now = clock.GetUtcNow();
        if (await ExistingRoleAssignment.FindAsync(db, id, identity, organization, now, ct) is not { } existing)
        {
            return AccessErrors.RoleAssignmentNotFound.ToProblem();
        }

        var (assignment, role, principal, unit, sameGrants, isLastAdmin) = existing;
        if (assignment.ChangeEnd(role, principal.ToReference(), unit, request.ValidTo, sameGrants, isLastAdmin, userId, now).Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes RoleAssignmentChanged through the outbox, and bumps the authz version, in the same transaction (ADR-0010, ADR-0007).
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(RoleAssignmentResponse.From(assignment, role, principal, unit, catalog, now));
    }
}

/// <summary>The role assignment's new end.</summary>
/// <param name="ValidTo">
/// The end, excluded: ISO 8601 with an offset, after the start and not in the past. Required: send <see langword="null"/> to remove the end.
/// </param>
internal sealed record ChangeRoleAssignmentEndRequest(DateTimeOffset? ValidTo);
