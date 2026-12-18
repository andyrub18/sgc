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

namespace Sgc.Modules.Organization.Features.Units;

/// <summary>
/// <c>PUT /api/v1/organization/units/{id}/head</c>: makes one of the unit's own active positions its head, or clears the head (Phase 1 task B3).
/// It publishes <c>OrgUnitHeadChanged</c> with the head before and after, which the audit log records; setting the current head publishes nothing.
/// </summary>
internal static class SetUnitHead
{
    public static RouteGroupBuilder MapSetUnitHead(this RouteGroupBuilder units)
    {
        units.MapPut("/{id}/head", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("SetOrgUnitHead")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return units;
    }

    private static async Task<Results<Ok<OrgUnitResponse>, ProblemHttpResult>> HandleAsync(
        OrgUnitId id,
        SetUnitHeadRequest request,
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

        Position? head = null;
        if (request.PositionId is { } positionId)
        {
            head = await db.Positions.SingleOrDefaultAsync(candidate => candidate.Id == positionId, ct);
            if (head is null)
            {
                return OrganizationErrors.PositionNotFound.ToProblem();
            }
        }

        // The foreign key keeps the head in the table, and the query filter in the tenant.
        var currentHead = unit.HeadPositionId is { } currentHeadId
            ? (await db.Positions.SingleAsync(candidate => candidate.Id == currentHeadId, ct)).Reference()
            : null;

        if (unit.SetHead(head, currentHead, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(OrgUnitResponse.From(unit));
    }
}

/// <summary>The unit's head.</summary>
/// <param name="PositionId">
/// One of the unit's own active positions, or <see langword="null"/> to clear the head. Required: a body that leaves it out is refused,
/// so that <c>{}</c> never clears a head.
/// </param>
internal sealed record SetUnitHeadRequest(PositionId? PositionId);
