using Microsoft.AspNetCore.Mvc;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Features.Explain;

/// <summary>What to explain: a user, a permission, and, for a permission of OrgUnit reach, the org unit it's asked on.</summary>
/// <param name="UserId">The user: one of the request's tenant.</param>
/// <param name="Permission">The permission: one of the catalog.</param>
/// <param name="UnitId">
/// For an OrgUnit permission, the org unit to ask it on, as a resource check does; without it, the endpoint's question, any scope.
/// Ignored for a Tenant or EveryUser permission, which doesn't depend on a unit.
/// </param>
internal sealed record ExplainPermissionRequest(
    [FromQuery(Name = "userId")] UserId? UserId,
    [FromQuery(Name = "permission")] string? Permission,
    [FromQuery(Name = "unitId")] OrgUnitId? UnitId);

internal sealed class ExplainPermissionRequestValidator(PermissionCatalog catalog) : IRequestValidator<ExplainPermissionRequest>
{
    public void Validate(ExplainPermissionRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Required(nameof(request.UserId), request.UserId);
        errors.Required(nameof(request.Permission), request.Permission);
        if (!string.IsNullOrWhiteSpace(request.Permission) && catalog.Find(request.Permission) is null)
        {
            errors.Add(nameof(request.Permission), AccessErrors.PermissionUnknown);
        }
    }
}
