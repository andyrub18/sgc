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

namespace Sgc.Modules.Organization.Features.Positions;

/// <summary>
/// <c>POST /api/v1/organization/positions/{id}/archive</c>: archives a position that nobody holds, now or later (task B4),
/// and that no active position reports to (Phase 1 task B3).
/// Nothing is deleted: assignments and later phases point to positions. It publishes <c>PositionArchived</c>, which the audit log records.
/// An archived head stops being its unit's head, which publishes <c>OrgUnitHeadChanged</c> too.
/// </summary>
internal static class ArchivePosition
{
    public static RouteGroupBuilder MapArchivePosition(this RouteGroupBuilder positions)
    {
        positions.MapPost("/{id}/archive", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("ArchivePosition")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return positions;
    }

    private static async Task<Results<Ok<PositionResponse>, ProblemHttpResult>> HandleAsync(
        PositionId id,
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

        var position = await db.Positions.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (position is null)
        {
            return OrganizationErrors.PositionNotFound.ToProblem();
        }

        var unit = await db.OrgUnits.SingleAsync(candidate => candidate.Id == position.UnitId, ct);
        if (await authorization.RefusalAsync(user, OrganizationPermissions.StructureManage, unit) is { } refusal)
        {
            return refusal.ToProblem();
        }

        var now = clock.GetUtcNow();
        var hasHolder = await db.HasHolderAsync(id, now, ct);
        var hasActiveReport = await db.HasActiveReportAsync(id, ct);
        if (position.Archive(unit, hasHolder, hasActiveReport, userId, now).Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(PositionResponse.From(position));
    }
}
