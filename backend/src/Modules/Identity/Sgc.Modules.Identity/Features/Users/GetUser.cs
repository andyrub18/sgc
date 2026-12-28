using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>
/// <c>GET /api/v1/users/{id}</c>: a user, with their last sign-in, their invitation while it's pending (D9), and the positions they hold now
/// (Phase 1 task D6). Their past and future assignments are Organization's (<c>GET /organization/assignments?userId=</c>),
/// and their role assignments Access's (<c>GET /access/role-assignments</c>).
/// </summary>
internal static class GetUser
{
    public static RouteGroupBuilder MapGetUser(this RouteGroupBuilder users)
    {
        users.MapGet("/{id}", HandleAsync)
            .RequirePermission(IdentityPermissions.ReadUsers)
            .WithName("GetUser")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return users;
    }

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> HandleAsync(
        UserId id, IOrganizationQueries organization, TimeProvider clock, IdentityDbContext db, CancellationToken ct)
    {
        // The query filter keeps it to the tenant's users: another tenant's is as unknown as one that never existed (ADR-0005).
        var user = await db.Users.AsNoTracking()
            .Where(candidate => candidate.Id == id)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.DisplayName,
                candidate.Email,
                candidate.Status,
                candidate.LastSignedInAt,
                candidate.InvitationRequestedAt,
                candidate.InvitationEmailSentAt,
            })
            .SingleOrDefaultAsync(ct);
        if (user is null)
        {
            return IdentityErrors.UserUnknown.ToProblem();
        }

        var positions = await organization.FindCurrentPositionsAsync([id], ct);
        return TypedResults.Ok(new UserResponse(
            user.Id,
            user.DisplayName,
            user.Email,
            user.Status,
            user.LastSignedInAt,
            PendingInvitation.Of(user.Status, user.InvitationRequestedAt, user.InvitationEmailSentAt, clock.GetUtcNow()),
            positions.GetValueOrDefault(id, [])));
    }
}

/// <summary>A user, with their last sign-in, their pending invitation and the positions they hold now.</summary>
/// <param name="Id">The user.</param>
/// <param name="DisplayName">Their name, as the UI shows it.</param>
/// <param name="Email">Their address, or <see langword="null"/> when the identity provider sent none.</param>
/// <param name="Status">Whether they're invited, active or deactivated.</param>
/// <param name="LastSignedInAt">When they last signed in, or <see langword="null"/> when they never did.</param>
/// <param name="Invitation">Their invitation, or <see langword="null"/> when they aren't invited: active or deactivated.</param>
/// <param name="Positions">Their current positions, the primary one first: none when they hold none. A deactivated user keeps theirs.</param>
internal sealed record UserResponse(
    UserId Id,
    string DisplayName,
    string? Email,
    UserStatus Status,
    DateTimeOffset? LastSignedInAt,
    PendingInvitation? Invitation,
    IReadOnlyList<CurrentPosition> Positions);
