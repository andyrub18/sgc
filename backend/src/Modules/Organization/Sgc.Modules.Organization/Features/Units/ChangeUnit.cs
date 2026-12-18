using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Features.Units;

/// <summary>
/// <c>PUT /api/v1/organization/units/{id}</c>: changes an org unit's code, name and type (Phase 1 task B2). A change publishes
/// <c>OrgUnitChanged</c> with the values before and after, which the audit log records; values equal to the current ones publish nothing.
/// </summary>
internal static class ChangeUnit
{
    public static RouteGroupBuilder MapChangeUnit(this RouteGroupBuilder units)
    {
        units.MapPut("/{id}", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("ChangeOrgUnit")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return units;
    }

    private static async Task<Results<Ok<OrgUnitResponse>, ProblemHttpResult>> HandleAsync(
        OrgUnitId id,
        ChangeUnitRequest request,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(tenantContext.TenantId, ct);

        var unit = await db.OrgUnits.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (unit is null)
        {
            return OrganizationErrors.UnitNotFound.ToProblem();
        }

        if (await authorization.RefusalAsync(user, OrganizationPermissions.StructureManage, unit) is { } refusal)
        {
            return refusal.ToProblem();
        }

        var codeTaken = await db.IsCodeTakenAsync(request.Code, except: id, ct);
        if (unit.Change(request.Code, request.Name, request.Type, codeTaken, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(OrgUnitResponse.From(unit));
    }
}

/// <summary>The org unit's new code, name and type. All three are required: the request replaces them.</summary>
/// <param name="Code">1 to 32 letters, digits, <c>-</c> or <c>_</c>, kept as typed. No other active unit of the tenant may have it, whatever the case.</param>
/// <param name="Name">1 to 150 characters on one line, once the spaces around it are removed. It's stored trimmed.</param>
/// <param name="Type">1 to 50 characters on one line, stored trimmed.</param>
internal sealed record ChangeUnitRequest(string Code, string Name, string Type);

internal sealed class ChangeUnitRequestValidator : IRequestValidator<ChangeUnitRequest>
{
    public void Validate(ChangeUnitRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.ValidateDetails(request.Code, request.Name, request.Type);
    }
}
