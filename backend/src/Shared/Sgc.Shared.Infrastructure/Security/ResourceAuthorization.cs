using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// A handler's check of a resource (ADR-0007; Phase 1 task C6), after the endpoint's coarse check (<see cref="PermissionAuthorization.RequirePermission{TBuilder}"/>):
/// whether the user holds the permission where the resource is.
/// </summary>
public static class ResourceAuthorization
{
    /// <summary>
    /// Whether <paramref name="user"/> holds <paramref name="permission"/> on <paramref name="unit"/>, through <see cref="IAuthorizationService"/>
    /// and the registered <see cref="IPermissionResolver"/>'s scope (<see cref="PermissionScope.Covers"/>).
    /// A refusal is the endpoint check's own 403, <c>authorization.permission_missing</c>; its reason is logged, and not audited.
    /// </summary>
    /// <remarks>
    /// Call it before the handler's first write: with the Access module's resolver, the endpoint's check read the user's assignments
    /// before the handler's transaction began (C5), and this check reuses that read.
    /// </remarks>
    /// <param name="authorization">The request's authorization service.</param>
    /// <param name="user">The request's user.</param>
    /// <param name="permission">A permission constant from a module's Contracts, usually the endpoint's own.</param>
    /// <param name="unit">The resource's unit, or the top level.</param>
    /// <exception cref="ArgumentException">The permission isn't lowercase segments separated by dots.</exception>
    public static async Task<Result> AuthorizeOnUnitAsync(this IAuthorizationService authorization, ClaimsPrincipal user, string permission, OrgUnitResource unit)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(unit);
        PermissionAuthorization.ThrowIfNotAPermission(permission, nameof(permission));

        // IAuthorizationService's own AuthorizeAsync(user, resource, string) takes a policy's name, not a permission: hence a requirement, and this method's name.
        var result = await authorization.AuthorizeAsync(user, unit, [new PermissionRequirement(permission)]);
        return result.Succeeded ? Result.Success() : PermissionDeniedResultHandler.PermissionMissing;
    }
}
