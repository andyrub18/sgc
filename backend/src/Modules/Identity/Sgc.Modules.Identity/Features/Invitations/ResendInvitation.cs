using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Invitations;

/// <summary>
/// <c>POST /api/v1/users/{id}/invitation/resend</c>: an administrator sends an invited user a new link (Phase 1 task D3, ADR-0027).
/// The earlier links work until they expire. The identity provider sends the email afterwards: <c>UserInvitationResent</c>'s handler asks it to.
/// </summary>
internal static class ResendInvitation
{
    public static RouteGroupBuilder MapResendInvitation(this RouteGroupBuilder users)
    {
        users.MapPost("/{id}/invitation/resend", HandleAsync)
            .RequirePermission(IdentityPermissions.ManageUsers)
            .WithName("ResendInvitation")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return users;
    }

    private static async Task<Results<Accepted, ProblemHttpResult>> HandleAsync(
        UserId id, ClaimsPrincipal principal, UserInvitations invitations, CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var resentBy = principal.FindUserId() ?? throw new InvalidOperationException("The session has no SGC user id.");

        var resent = await invitations.ResendAsync(id, resentBy, ct);
        return resent.Error is { } error ? error.ToProblem() : TypedResults.Accepted((string?)null);
    }
}
