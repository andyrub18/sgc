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

namespace Sgc.Modules.Organization.Features.Positions;

/// <summary>
/// <c>PUT /api/v1/organization/positions/{id}</c>: changes a position's unit, code, title and reporting line (Phase 1 task B3).
/// It publishes <c>PositionChanged</c> with the values before and after, which the audit log records; values equal to the current ones publish nothing.
/// A unit's head moved to another unit stops being its head, which publishes <c>OrgUnitHeadChanged</c> too (owner's decision, 2026-12-14).
/// </summary>
internal static class ChangePosition
{
    public static RouteGroupBuilder MapChangePosition(this RouteGroupBuilder positions)
    {
        positions.MapPut("/{id}", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("ChangePosition")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return positions;
    }

    private static async Task<Results<Ok<PositionResponse>, ProblemHttpResult>> HandleAsync(
        PositionId id,
        ChangePositionRequest request,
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

        var position = await db.Positions.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (position is null)
        {
            return OrganizationErrors.PositionNotFound.ToProblem();
        }

        var newUnit = await db.OrgUnits.SingleOrDefaultAsync(candidate => candidate.Id == request.UnitId, ct);
        if (newUnit is null)
        {
            return OrganizationErrors.UnitNotFound.ToProblem();
        }

        Position? newReportsTo = null;
        if (request.ReportsToId is { } reportsToId)
        {
            newReportsTo = await db.Positions.SingleOrDefaultAsync(candidate => candidate.Id == reportsToId, ct);
            if (newReportsTo is null)
            {
                return OrganizationErrors.ReportsToNotFound.ToProblem();
            }
        }

        // The foreign keys keep the current unit and reporting line in the table, and the query filter in the tenant.
        // EF Core hands back the instances it already tracks, so a unit or a position loaded twice is one object.
        var currentUnit = await db.OrgUnits.SingleAsync(candidate => candidate.Id == position.UnitId, ct);
        var currentReportsTo = position.ReportsToId is { } currentReportsToId
            ? await db.Positions.SingleAsync(candidate => candidate.Id == currentReportsToId, ct)
            : null;

        // The permission on the position's unit, and on the new one when it moves (C6).
        if (await authorization.RefusalAsync(user, OrganizationPermissions.StructureManage, currentUnit, newUnit) is { } refusal)
        {
            return refusal.ToProblem();
        }

        // The chain is read only when the reporting line changes: it's what a cycle would go through.
        IReadOnlyCollection<PositionId> newReportsToChain = newReportsTo is not null && newReportsTo.Id != position.ReportsToId
            ? await db.ReportingChainAsync(tenant, newReportsTo.Id, ct)
            : [];

        var codeTaken = await db.IsPositionCodeTakenAsync(request.Code, except: id, ct);
        var changed = position.Change(
            currentUnit, newUnit, request.Code, request.Title, currentReportsTo, newReportsTo, newReportsToChain, codeTaken, userId, clock.GetUtcNow());
        if (changed.Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(PositionResponse.From(position));
    }
}

/// <summary>The position's new unit, code, title and reporting line. All are sent: the request replaces them.</summary>
/// <param name="UnitId">The unit it's in, or another to move it there. An archived unit takes no position.</param>
/// <param name="Code">1 to 32 letters, digits, <c>-</c> or <c>_</c>, kept as typed. No other active position of the tenant may have it, whatever the case.</param>
/// <param name="Title">1 to 150 characters on one line, once the spaces around it are removed. It's stored trimmed.</param>
/// <param name="ReportsToId">
/// The position it reports to, in any unit, or <see langword="null"/> for none. Required, as every value the request replaces: a body that leaves
/// it out is refused. Not the position itself, one that reports to it directly or not, or an archived position.
/// </param>
internal sealed record ChangePositionRequest(OrgUnitId UnitId, string Code, string Title, PositionId? ReportsToId);

internal sealed class ChangePositionRequestValidator : IRequestValidator<ChangePositionRequest>
{
    public void Validate(ChangePositionRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.ValidateDetails(request.UnitId, request.Code, request.Title);
    }
}
