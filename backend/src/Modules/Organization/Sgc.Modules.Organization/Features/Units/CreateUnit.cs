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
/// <c>POST /api/v1/organization/units</c>: creates an active org unit under a parent, or at the top (Phase 1 task B2).
/// It publishes <c>OrgUnitCreated</c>, which the audit log records.
/// </summary>
internal static class CreateUnit
{
    public static RouteGroupBuilder MapCreateUnit(this RouteGroupBuilder units)
    {
        units.MapPost("/", HandleAsync)
            .RequirePermission(OrganizationPermissions.StructureManage)
            .WithName("CreateOrgUnit")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return units;
    }

    private static async Task<Results<Created<OrgUnitResponse>, ProblemHttpResult>> HandleAsync(
        CreateUnitRequest request,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(tenantContext.TenantId, ct);

        OrgUnit? parent = null;
        if (request.ParentId is { } parentId)
        {
            // The query filter reads the request's tenant only, so another tenant's unit is as missing as one that never existed (ADR-0005).
            parent = await db.OrgUnits.SingleOrDefaultAsync(unit => unit.Id == parentId, ct);
            if (parent is null)
            {
                return OrganizationErrors.ParentNotFound.ToProblem();
            }
        }

        // The permission on the parent, or at Tenant scope for a top-level unit (C6).
        if (await authorization.RefusalAsync(user, OrganizationPermissions.StructureManage, parent) is { } refusal)
        {
            return refusal.ToProblem();
        }

        var codeTaken = await db.IsCodeTakenAsync(request.Code, except: null, ct);
        var created = OrgUnit.Create(parent, request.Code, request.Name, request.Type, codeTaken, userId, clock.GetUtcNow());
        if (created.Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes OrgUnitCreated through the outbox, in the same transaction (ADR-0010).
        db.OrgUnits.Add(created.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Created($"/api/v1/organization/units/{created.Value.Id}", OrgUnitResponse.From(created.Value));
    }
}

/// <summary>A new org unit.</summary>
/// <param name="Code">1 to 32 letters, digits, <c>-</c> or <c>_</c>, kept as typed. No other active unit of the tenant may have it, whatever the case.</param>
/// <param name="Name">1 to 150 characters on one line, once the spaces around it are removed. It's stored trimmed.</param>
/// <param name="Type">A short label the tenant writes (Direction, Agence…): 1 to 50 characters on one line, stored trimmed.</param>
/// <param name="ParentId">The unit to create it under, or <see langword="null"/> (or left out) for a top-level unit.
/// An archived unit can't be a parent, nor can one on the tree's last level (<see cref="OrgUnit.MaxDepth"/>).</param>
internal sealed record CreateUnitRequest(string Code, string Name, string Type, OrgUnitId? ParentId = null);

internal sealed class CreateUnitRequestValidator : IRequestValidator<CreateUnitRequest>
{
    public void Validate(CreateUnitRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.ValidateDetails(request.Code, request.Name, request.Type);
    }
}
