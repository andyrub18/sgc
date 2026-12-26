using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Deactivation;

/// <summary>
/// <c>POST /api/v1/users/{id}/reactivate</c>: an administrator reactivates a user, who is active again, or invited again if they never signed in
/// (Phase 1 task D5). <c>UserReactivated</c>'s handler enables their account at the identity provider (<see cref="SyncProviderAccount"/>).
/// </summary>
internal static class ReactivateUser
{
    public static RouteGroupBuilder MapReactivateUser(this RouteGroupBuilder users)
    {
        users.MapPost("/{id}/reactivate", HandleAsync)
            .RequirePermission(IdentityPermissions.ManageUsers)
            .WithName("ReactivateUser")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return users;
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(
        UserId id, ClaimsPrincipal principal, ITenantContext tenantContext, TimeProvider clock, IdentityDbContext db, CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var reactivatedBy = principal.FindUserId() ?? throw new InvalidOperationException("The session has no SGC user id.");

        // The users lock, as every change of status. Not Access's roles lock: a user more can't leave the tenant without a Tenant Admin.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockUsersAsync(tenantContext.TenantId, ct);

        // The administrator may have been deactivated while this request waited for the lock: they hold nothing any more, and must not
        // undo it, or deactivate someone else.
        if (!await db.IsActiveUserAsync(reactivatedBy, ct))
        {
            return IdentityErrors.UserDeactivated.ToProblem();
        }

        // The query filter keeps it to the tenant's users: another tenant's is as unknown as one that never existed (ADR-0005).
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (user is null)
        {
            return IdentityErrors.UserUnknown.ToProblem();
        }

        if (user.Reactivate(reactivatedBy, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        // Stores UserReactivated in the outbox with the change (ADR-0010).
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }
}
