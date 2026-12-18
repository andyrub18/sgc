using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features;

/// <summary>
/// The org unit checks of Organization's writes (ADR-0007; Phase 1 task C6): the endpoint required the permission in some scope,
/// and the handler checks it on each unit the write touches, the top level included.
/// </summary>
internal static class UnitAuthorization
{
    /// <summary>
    /// Checks <paramref name="permission"/> on each of <paramref name="units"/> in turn, where <see langword="null"/> is the top level,
    /// which needs the permission at Tenant scope. Returns the first refusal (403, <c>authorization.permission_missing</c>), or <see langword="null"/>.
    /// </summary>
    /// <remarks>Call it once the units are read, and before the first write (<see cref="ResourceAuthorization.AuthorizeOnUnitAsync"/>).</remarks>
    public static async Task<Error?> RefusalAsync(
        this IAuthorizationService authorization, ClaimsPrincipal user, string permission, params IEnumerable<OrgUnit?> units)
    {
        foreach (var unit in units.DistinctBy(unit => unit?.Id))
        {
            var resource = unit is null ? OrgUnitResource.TopLevel : OrgUnitResource.At(unit.Path.Value);
            if ((await authorization.AuthorizeOnUnitAsync(user, permission, resource)).Error is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }
}
