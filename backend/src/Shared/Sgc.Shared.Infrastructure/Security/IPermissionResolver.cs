using System.Security.Claims;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Decides whether a signed-in user holds a permission in any scope (ADR-0007): the endpoint-level check behind
/// <see cref="PermissionAuthorization.RequirePermission{TBuilder}"/>. Resource-level checks, scoped to an org unit, come with the Access module (Phase 1).
/// </summary>
/// <remarks>
/// One implementation is registered, with <see cref="PermissionAuthorization.AddPermissionAuthorization{TResolver}"/>.
/// It runs in the request's scope, so it may read the request's tenant and the module's DbContext.
/// </remarks>
public interface IPermissionResolver
{
    /// <summary>Whether <paramref name="user"/> holds <paramref name="permission"/>, such as <c>tenancy.branding.manage</c>.</summary>
    /// <param name="user">The request's user. A user who isn't signed in holds no permission.</param>
    /// <param name="permission">A permission constant from a module's Contracts.</param>
    /// <param name="ct">The request's cancellation token.</param>
    ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct);
}
