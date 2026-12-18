using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.RoleAssignments;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Features.Explain;

/// <summary>
/// <c>GET /api/v1/access/explain</c>: "Why can Jean do this?" (Phase 1 task C8, ADR-0007, ADR-0028). Whether a user of the request's tenant holds
/// a permission now, on what basis, and the role assignments in force whose role holds it, made to the user or to a position they hold,
/// each with whether it gives the permission here and, if not, why. It needs <c>access.roles.read</c>.
/// </summary>
/// <remarks>
/// <para>
/// Without <c>unitId</c>, it answers the endpoint's question, as <c>GET /bff/user</c> does: an OrgUnit permission held in any scope,
/// a Tenant one at Tenant scope. With it, an OrgUnit permission is asked on that unit, as a handler's resource check asks (C6).
/// A Tenant or EveryUser permission doesn't depend on a unit, so the unit is ignored, not even looked up (project owner, 2026-12-18).
/// </para>
/// <para>
/// It always answers 200 with a basis (project owner, 2026-12-18): <c>deactivated</c>, a user who holds nothing, with the assignments that would
/// give the permission, none giving it; <c>everyUser</c>, an EveryUser permission, which no role holds; or <c>roleAssignments</c>.
/// It lists the assignments in force only, so that a role on an org unit shows what it doesn't give there (ADR-0028). Future ones are in the
/// role assignments' list. It reads the user's assignments itself, rather than the resolver's cache: it's an administrator's question, and rare.
/// </para>
/// </remarks>
internal static class ExplainPermission
{
    public static RouteGroupBuilder MapExplainPermission(this RouteGroupBuilder explain)
    {
        explain.MapGet("/", HandleAsync)
            .RequirePermission(AccessPermissions.RolesRead)
            .WithName("ExplainPermission")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return explain;
    }

    private static async Task<Results<Ok<PermissionExplanation>, ProblemHttpResult>> HandleAsync(
        [AsParameters] ExplainPermissionRequest request,
        PermissionCatalog catalog,
        IIdentityQueries identity,
        IOrganizationQueries organization,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        // The validator accepted the request: a user is given, and the permission is in the catalog.
        var permission = catalog.Find(request.Permission!)!;
        var userId = request.UserId!.Value;

        // The other modules' query filters read the request's tenant only, so another tenant's user or unit is as missing as one that never existed.
        if (await identity.FindUserAsync(userId, ct) is not { } user)
        {
            return AccessErrors.RoleAssignmentUserNotFound.ToProblem();
        }

        OrgUnitSummary? unit = null;
        if (permission.Reach == PermissionReach.OrgUnit && request.UnitId is { } unitId)
        {
            unit = (await organization.FindUnitsAsync([unitId], ct)).GetValueOrDefault(unitId);
            if (unit is null)
            {
                return AccessErrors.RoleAssignmentUnitNotFound.ToProblem();
            }
        }

        // No role holds an EveryUser permission (ADR-0028): every active user does, and a deactivated one doesn't. There's nothing to read.
        if (permission.Reach == PermissionReach.EveryUser)
        {
            return TypedResults.Ok(new PermissionExplanation(
                permission.Name,
                permission.Reach,
                Unit: null,
                Held: !user.IsDeactivated,
                user.IsDeactivated ? ExplanationBasis.Deactivated : ExplanationBasis.EveryUser,
                RoleAssignments: []));
        }

        // What the resolver decides from: the same read, and the same decision (EffectiveAssignments.Explain agrees with Holds and ScopeOf).
        var now = clock.GetUtcNow();
        var holdings = await organization.FindOpenAssignmentsAsync(userId, ct);
        var effective = await db.ReadEffectiveAssignmentsAsync(organization, userId, holdings, now, ct);
        var verdicts = effective.Explain(permission, unit is null ? null : OrgUnitResource.At(unit.Path), now);

        // A deactivated user holds nothing: what would give the permission says why it doesn't, and what wouldn't anyway keeps its own reason.
        if (user.IsDeactivated)
        {
            verdicts = [.. verdicts.Select(verdict => verdict.NotGiven is null ? verdict with { NotGiven = NotGivenReason.UserDeactivated } : verdict)];
        }

        // The role assignments with their roles in one statement, and their principals' and units' names once per module and kind.
        RoleAssignmentId[] sources = [.. verdicts.Select(verdict => verdict.Assignment.Source).Distinct()];
        var rows = await (
            from assignment in db.RoleAssignments.AsNoTracking()
            where sources.Contains(assignment.Id)
            join role in db.Roles.AsNoTracking() on assignment.RoleId equals role.Id
            select new { Assignment = assignment, Role = role }).ToDictionaryAsync(row => row.Assignment.Id, ct);
        var names = await RoleAssignmentNames.ReadAsync([.. rows.Values.Select(row => row.Assignment)], identity, organization, ct);

        var explained = verdicts
            .OrderBy(verdict => verdict.NotGiven is null ? 0 : 1)
            .ThenBy(verdict => verdict.Assignment.From)
            .ThenBy(verdict => verdict.Assignment.Source.Value)
            .Select(verdict =>
            {
                var row = rows[verdict.Assignment.Source];
                return new ExplainedRoleAssignment(
                    RoleAssignmentResponse.From(row.Assignment, row.Role, names.Principal(row.Assignment), names.Unit(row.Assignment), catalog, now),
                    verdict.Assignment.Through is { } through ? PositionAssignment(holdings.Single(holding => holding.Id == through), names) : null,
                    verdict.Assignment.From,
                    verdict.Assignment.To,
                    Gives: verdict.NotGiven is null,
                    verdict.NotGiven);
            })
            .ToList();

        return TypedResults.Ok(new PermissionExplanation(
            permission.Name,
            permission.Reach,
            unit is null ? null : new OrgUnitReference(unit.Id, unit.Code, unit.Name),
            Held: explained.Any(assignment => assignment.Gives),
            user.IsDeactivated ? ExplanationBasis.Deactivated : ExplanationBasis.RoleAssignments,
            explained));
    }

    // The user's assignment to a position, with the position's unit. Positions are never deleted, so the unit is there; its id stands in for it otherwise.
    private static PositionAssignmentResponse PositionAssignment(OpenAssignment holding, RoleAssignmentNames names) =>
        new(
            holding.Id,
            holding.Kind,
            names.PositionUnit(holding.PositionId) ?? new OrgUnitReference(holding.UnitId, holding.UnitId.ToString(), holding.UnitId.ToString()),
            holding.StartsAt,
            holding.EndsAt);
}
