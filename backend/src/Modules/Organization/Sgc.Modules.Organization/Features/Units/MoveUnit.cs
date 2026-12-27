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
/// <c>POST /api/v1/organization/units/{id}/move</c>: moves an org unit, with its whole subtree, under another parent or to the top
/// (Phase 1 task B2). A move publishes <c>OrgUnitMoved</c> with the parent before and after, which the audit log records;
/// a move under the current parent publishes nothing.
/// </summary>
internal static class MoveUnit
{
    public static RouteGroupBuilder MapMoveUnit(this RouteGroupBuilder units)
    {
        // A move changes paths, so saving it bumps Organization's authz version (OrganizationDbContext, task B6).
        units.MapPost("/{id}/move", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("MoveOrgUnit")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return units;
    }

    private static async Task<Results<Ok<OrgUnitResponse>, ProblemHttpResult>> HandleAsync(
        OrgUnitId id,
        MoveUnitRequest request,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");
        var tenant = tenantContext.TenantId;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(tenant, ct);

        var unit = await db.OrgUnits.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (unit is null)
        {
            return OrganizationErrors.UnitNotFound.ToProblem();
        }

        OrgUnit? newParent = null;
        if (request.ParentId is { } parentId)
        {
            newParent = await db.OrgUnits.SingleOrDefaultAsync(candidate => candidate.Id == parentId, ct);
            if (newParent is null)
            {
                return OrganizationErrors.ParentNotFound.ToProblem();
            }
        }

        // The foreign key keeps a unit's parent in the table, and the query filter in the tenant.
        var currentParent = unit.ParentId is { } currentParentId
            ? await db.OrgUnits.SingleAsync(candidate => candidate.Id == currentParentId, ct)
            : null;

        // The permission on the unit and on both parents, and at Tenant scope for a move from or to the top (C6; project owner, 2026-12-18:
        // the unit too, so that a role on two units without their sub-units doesn't carry a sub-unit it can't change from one to the other).
        if (await authorization.RefusalAsync(user, OrganizationPermissions.StructureManage, unit, currentParent, newParent) is { } refusal)
        {
            return refusal.ToProblem();
        }

        var from = unit.Path;
        var levelsBelow = await db.LevelsBelowAsync(tenant, from, ct);
        if (unit.MoveUnder(newParent, currentParent, levelsBelow, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        if (unit.Path != from)
        {
            // The subtree's paths, the unit's included, in one statement; then the unit's parent and its fact, in the same transaction.
            await db.MoveSubtreeAsync(tenant, from, unit.Path, ct);
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);

        return TypedResults.Ok(OrgUnitResponse.From(unit));
    }
}

/// <summary>Where to move the org unit.</summary>
/// <param name="ParentId">
/// The unit to move it under, or <see langword="null"/> to make it a top-level unit. Not the unit itself or one of its sub-units, and not an archived unit.
/// The unit and its sub-units must stay within <see cref="OrgUnit.MaxDepth"/> levels.
/// Required: a body that leaves it out is refused, so that <c>{}</c> never moves a unit to the top.
/// </param>
internal sealed record MoveUnitRequest(OrgUnitId? ParentId);
