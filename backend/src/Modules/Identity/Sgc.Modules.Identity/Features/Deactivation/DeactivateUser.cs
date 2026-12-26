using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Queries;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Deactivation;

/// <summary>
/// <c>POST /api/v1/users/{id}/deactivate</c>: an administrator deactivates a user, or withdraws an invitation (Phase 1 task D5, ADR-0027).
/// The user's sessions end at their next request (<c>SessionCookieEvents</c>), and <c>UserDeactivated</c>'s handler disables their account at the
/// identity provider (<see cref="SyncProviderAccount"/>). Refused for the administrator themselves, and for the user who holds the tenant's last
/// Tenant Admin assignment that counts (ADR-0028). Their assignments and role assignments stay.
/// </summary>
internal static class DeactivateUser
{
    public static RouteGroupBuilder MapDeactivateUser(this RouteGroupBuilder users)
    {
        users.MapPost("/{id}/deactivate", HandleAsync)
            .RequirePermission(IdentityPermissions.ManageUsers)
            .WithName("DeactivateUser")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return users;
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(
        UserId id,
        ClaimsPrincipal principal,
        ITenantContext tenantContext,
        IAccessQueries access,
        TimeProvider clock,
        IdentityDbContext db,
        CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var deactivatedBy = principal.FindUserId() ?? throw new InvalidOperationException("The session has no SGC user id.");

        // The users lock: two administrators who deactivate each other, or an invited user's first sign-in (D4). Then Access's roles lock: a revoke of
        // the other administrator's Tenant Admin. Each of them waits for this commit, then decides on what it left. Always in this order.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockUsersAsync(tenantContext.TenantId, ct);
        await db.LockTenantAsync(AccessLocks.Roles, tenantContext.TenantId, ct);

        // The administrator may have been deactivated while this request waited for the lock: they hold nothing any more, and must not
        // undo it, or deactivate someone else.
        if (!await db.IsActiveUserAsync(deactivatedBy, ct))
        {
            return IdentityErrors.UserDeactivated.ToProblem();
        }

        // The query filter keeps it to the tenant's users: another tenant's is as unknown as one that never existed (ADR-0005).
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (user is null)
        {
            return IdentityErrors.UserUnknown.ToProblem();
        }

        var isLastTenantAdmin = await access.HoldsLastTenantAdminAssignmentAsync(id, ct);
        if (user.Deactivate(isLastTenantAdmin, deactivatedBy, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        // Stores UserDeactivated in the outbox with the change (ADR-0010).
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }
}
