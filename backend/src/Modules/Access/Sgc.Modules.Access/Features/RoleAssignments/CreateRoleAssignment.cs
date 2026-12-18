using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Features.RoleAssignments;

/// <summary>
/// <c>POST /api/v1/access/role-assignments</c>: gives a role to a user or a position of the tenant, at Tenant scope or on an org unit with or without
/// its sub-units, from a start (now by default) to an optional end (Phase 1 task C4). It publishes <c>RoleAssignmentGranted</c>, which the audit log
/// records. Tenant Admin is assigned at Tenant scope only (ADR-0028).
/// </summary>
/// <remarks>
/// A role given on a unit gives nothing there of its Tenant-reach permissions: the assignment is accepted, and the response lists them (ADR-0028).
/// No endpoint reads one role assignment by id, so the response has no <c>Location</c>: the list finds it.
/// </remarks>
internal static class CreateRoleAssignment
{
    public static RouteGroupBuilder MapCreateRoleAssignment(this RouteGroupBuilder roleAssignments)
    {
        roleAssignments.MapPost("/", HandleAsync)
            .RequirePermission(AccessPermissions.AssignmentsManage)
            .WithName("CreateRoleAssignment")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return roleAssignments;
    }

    private static async Task<Results<Created<RoleAssignmentResponse>, ProblemHttpResult>> HandleAsync(
        CreateRoleAssignmentRequest request,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        IOrganizationQueries organization,
        PermissionCatalog catalog,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        // The other modules' query filters read the request's tenant only, so another tenant's user, position or unit is as missing as one that
        // never existed. Asked before the roles lock, which they don't need: a principal deactivated or archived meanwhile keeps its role
        // assignments anyway, as a user keeps their assignments (Phase 1 §1).
        var (principal, principalInactive) = await FindPrincipalAsync(request.PrincipalType, request.PrincipalId, identity, organization, ct);
        if (principal is null)
        {
            return (request.PrincipalType == PrincipalType.User ? AccessErrors.RoleAssignmentUserNotFound : AccessErrors.RoleAssignmentPositionNotFound)
                .ToProblem();
        }

        OrgUnitSummary? unit = null;
        if (request.UnitId is { } unitId)
        {
            unit = (await organization.FindUnitsAsync([unitId], ct)).GetValueOrDefault(unitId);
            if (unit is null)
            {
                return AccessErrors.RoleAssignmentUnitNotFound.ToProblem();
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockRolesAsync(tenantContext.TenantId, ct);

        // The query filter reads the request's tenant only, so another tenant's role is as missing as one that never existed (ADR-0005).
        var role = await db.Roles.SingleOrDefaultAsync(candidate => candidate.Id == request.RoleId, ct);
        if (role is null)
        {
            return AccessErrors.RoleNotFound.ToProblem();
        }

        var unitReference = unit is null ? null : new OrgUnitReference(unit.Id, unit.Code, unit.Name);
        var sameGrants = await db.SameGrantsAsync(role.Id, principal, request.UnitId, request.IncludeSubUnits, ct);
        var now = clock.GetUtcNow();
        var granted = RoleAssignment.Grant(
            role, principal, principalInactive, unitReference, unit?.IsArchived ?? false, request.IncludeSubUnits, request.ValidFrom, request.ValidTo,
            sameGrants, userId, now);
        if (granted.Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes RoleAssignmentGranted through the outbox, and bumps the authz version, in the same transaction (ADR-0010, ADR-0007).
        db.RoleAssignments.Add(granted.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Created((string?)null, RoleAssignmentResponse.From(granted.Value, role, principal, unitReference, catalog, now));
    }

    // The principal with its current name, and whether it's deactivated (a user) or archived (a position); no principal when the tenant has none.
    private static async Task<(PrincipalReference? Principal, bool Inactive)> FindPrincipalAsync(
        PrincipalType type, Guid id, IIdentityQueries identity, IOrganizationQueries organization, CancellationToken ct)
    {
        if (type == PrincipalType.User)
        {
            return await identity.FindUserAsync(UserId.From(id), ct) is { } found
                ? (new PrincipalReference(PrincipalType.User, id, found.DisplayName, Code: null), found.IsDeactivated)
                : (null, false);
        }

        var positionId = PositionId.From(id);
        return (await organization.FindPositionsAsync([positionId], ct)).GetValueOrDefault(positionId) is { } position
            ? (new PrincipalReference(PrincipalType.Position, id, position.Title, position.Code), position.IsArchived)
            : (null, false);
    }
}

/// <summary>A new role assignment.</summary>
/// <param name="RoleId">The role to give, one of the tenant's.</param>
/// <param name="PrincipalType">Whether to give it to a user or to a position.</param>
/// <param name="PrincipalId">The user's id or the position's, of the tenant. A user mustn't be deactivated, nor a position archived.</param>
/// <param name="UnitId">
/// The org unit to give it on, of the tenant and not archived, or <see langword="null"/> for Tenant scope. Required, so that the scope is always said:
/// send <see langword="null"/> for the tenant.
/// </param>
/// <param name="IncludeSubUnits">Whether it gives the role on the unit's sub-units too. Only with a unit: <see langword="false"/> when left out.</param>
/// <param name="ValidFrom">When it starts: ISO 8601 with an offset, in the past or the future. Now when left out or <see langword="null"/>.</param>
/// <param name="ValidTo">
/// When it stops, excluded: ISO 8601 with an offset, after the start and not in the past. No end when left out or <see langword="null"/>.
/// </param>
internal sealed record CreateRoleAssignmentRequest(
    RoleId RoleId,
    PrincipalType PrincipalType,
    Guid PrincipalId,
    OrgUnitId? UnitId,
    bool IncludeSubUnits = false,
    DateTimeOffset? ValidFrom = null,
    DateTimeOffset? ValidTo = null);

internal sealed class CreateRoleAssignmentRequestValidator : IRequestValidator<CreateRoleAssignmentRequest>
{
    public void Validate(CreateRoleAssignmentRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        if (request.PrincipalId == Guid.Empty)
        {
            errors.Add(nameof(request.PrincipalId), ValidationCodes.Required);
        }

        // Tenant scope covers every unit already.
        if (request.IncludeSubUnits && request.UnitId is null)
        {
            errors.Add(nameof(request.IncludeSubUnits), AccessErrors.RoleAssignmentSubUnitsWithoutUnit);
        }
    }
}
