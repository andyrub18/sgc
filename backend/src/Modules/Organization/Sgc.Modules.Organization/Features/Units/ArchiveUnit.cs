using System.Security.Claims;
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
/// <c>POST /api/v1/organization/units/{id}/archive</c>: archives an org unit that has no active sub-unit (Phase 1 task B2).
/// Nothing is deleted: later phases point to units. It publishes <c>OrgUnitArchived</c>, which the audit log records.
/// </summary>
internal static class ArchiveUnit
{
    public static RouteGroupBuilder MapArchiveUnit(this RouteGroupBuilder units)
    {
        // Task C6 checks the permission on the unit.
        units.MapPost("/{id}/archive", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("ArchiveOrgUnit")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return units;
    }

    private static async Task<Results<Ok<OrgUnitResponse>, ProblemHttpResult>> HandleAsync(
        OrgUnitId id,
        ClaimsPrincipal user,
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

        // B3 adds the unit's active positions to what keeps it from being archived.
        var hasActiveSubUnit = await db.HasActiveSubUnitAsync(id, ct);
        if (unit.Archive(hasActiveSubUnit, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(OrgUnitResponse.From(unit));
    }
}
