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
/// <c>POST /api/v1/organization/positions</c>: creates an active position in an org unit, reporting to a position or to none (Phase 1 task B3).
/// It publishes <c>PositionCreated</c>, which the audit log records.
/// </summary>
internal static class CreatePosition
{
    public static RouteGroupBuilder MapCreatePosition(this RouteGroupBuilder positions)
    {
        positions.MapPost("/", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("CreatePosition")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return positions;
    }

    private static async Task<Results<Created<PositionResponse>, ProblemHttpResult>> HandleAsync(
        CreatePositionRequest request,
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

        // The query filter reads the request's tenant only, so another tenant's unit or position is as missing as one that never existed (ADR-0005).
        var unit = await db.OrgUnits.SingleOrDefaultAsync(candidate => candidate.Id == request.UnitId, ct);
        if (unit is null)
        {
            return OrganizationErrors.UnitNotFound.ToProblem();
        }

        Position? reportsTo = null;
        if (request.ReportsToId is { } reportsToId)
        {
            reportsTo = await db.Positions.SingleOrDefaultAsync(candidate => candidate.Id == reportsToId, ct);
            if (reportsTo is null)
            {
                return OrganizationErrors.ReportsToNotFound.ToProblem();
            }
        }

        if (await authorization.RefusalAsync(user, OrganizationPermissions.StructureManage, unit) is { } refusal)
        {
            return refusal.ToProblem();
        }

        var codeTaken = await db.IsPositionCodeTakenAsync(request.Code, except: null, ct);
        var created = Position.Create(unit, request.Code, request.Title, reportsTo, codeTaken, userId, clock.GetUtcNow());
        if (created.Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes PositionCreated through the outbox, in the same transaction (ADR-0010).
        db.Positions.Add(created.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Created($"/api/v1/organization/positions/{created.Value.Id}", PositionResponse.From(created.Value));
    }
}

/// <summary>A new position.</summary>
/// <param name="UnitId">The unit to create it in. An archived unit takes no new position.</param>
/// <param name="Code">1 to 32 letters, digits, <c>-</c> or <c>_</c>, kept as typed. No other active position of the tenant may have it, whatever the case.</param>
/// <param name="Title">1 to 150 characters on one line, once the spaces around it are removed. It's stored trimmed.</param>
/// <param name="ReportsToId">The position it reports to, in any unit, or <see langword="null"/> (or left out) for none. Not an archived position.</param>
internal sealed record CreatePositionRequest(OrgUnitId UnitId, string Code, string Title, PositionId? ReportsToId = null);

internal sealed class CreatePositionRequestValidator : IRequestValidator<CreatePositionRequest>
{
    public void Validate(CreatePositionRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.ValidateDetails(request.UnitId, request.Code, request.Title);
    }
}
