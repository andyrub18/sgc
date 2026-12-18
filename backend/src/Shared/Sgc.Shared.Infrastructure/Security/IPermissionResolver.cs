using System.Security.Claims;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Decides what a signed-in user holds (ADR-0007), as each permission's reach says (ADR-0028): a permission in any scope, the endpoint-level check behind
/// <see cref="PermissionAuthorization.RequirePermission{TBuilder}"/>, and where the user holds it, which a handler's check on an org unit
/// and a query's filter in SQL read (Phase 1 task C6).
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

    /// <summary>
    /// The catalog's permissions that <paramref name="user"/> holds, in the catalog's ordinal order: those <see cref="HasPermissionAsync"/> grants,
    /// worked out in one pass rather than once per permission, so that <c>GET /bff/user</c> costs the same whatever the catalog's size
    /// (Phase 0 follow-up, Phase 1 task C5).
    /// </summary>
    /// <param name="user">The request's user. A user who isn't signed in holds no permission.</param>
    /// <param name="ct">The request's cancellation token.</param>
    ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct);

    /// <summary>
    /// Where <paramref name="user"/> holds <paramref name="permission"/> now (ADR-0007; Phase 1 task C6): what a handler's check on an org unit decides on
    /// (<see cref="ResourceAuthorization.AuthorizeOnUnitAsync"/>), and what a query computes in SQL from the scope's paths.
    /// </summary>
    /// <remarks>
    /// It agrees with <see cref="HasPermissionAsync"/>, which grants a permission whose scope isn't <see cref="PermissionScope.None"/>:
    /// an OrgUnit permission is held where the role assignments that give it reach, the whole tenant or some units;
    /// a Tenant one at Tenant scope or nowhere; an EveryUser one everywhere.
    /// </remarks>
    /// <param name="user">The request's user. A user who isn't signed in holds no permission.</param>
    /// <param name="permission">A permission constant from a module's Contracts.</param>
    /// <param name="ct">The request's cancellation token.</param>
    ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct);
}
