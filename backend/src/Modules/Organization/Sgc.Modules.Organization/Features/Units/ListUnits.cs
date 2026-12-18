using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;

namespace Sgc.Modules.Organization.Features.Units;

/// <summary>
/// <c>GET /api/v1/organization/units</c>: the request's tenant's whole org chart in one SQL statement, every unit with its depth, its head,
/// and how many of its positions there are and are vacant (Phase 1 task B5). Every signed-in user reads it (<c>organization.read</c>, EveryUser).
/// </summary>
/// <remarks>
/// Not paged: the tree is read whole, to be drawn whole. The units come sorted by name, then id, so that a client that groups them by parent
/// gets each unit's sub-units in that order.
/// <para>
/// Each unit tells whether the user may manage its structure and its assignments, and the tree whether they may manage the top level (Phase 1 task C6):
/// what the writes' checks on units would allow, computed in the same statement from the user's scopes (<see cref="IPermissionResolver.FindScopeAsync"/>).
/// </para>
/// </remarks>
internal static class ListUnits
{
    public static RouteGroupBuilder MapListUnits(this RouteGroupBuilder units)
    {
        units.MapGet("/", HandleAsync)
            .RequirePermission(OrganizationPermissions.Read)
            .WithName("ListUnits")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return units;
    }

    private static async Task<Ok<OrgUnitTree>> HandleAsync(
        [AsParameters] ListUnitsRequest request,
        ClaimsPrincipal user,
        IPermissionResolver resolver,
        ITenantContext tenantContext,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        var current = db.CurrentAssignments(clock.GetUtcNow());

        // Where the user may change the structure and the assignments: each unit's flags are an EXISTS on the units these cover, so the SQL decides them.
        var structure = await resolver.FindScopeAsync(user, OrganizationPermissions.StructureManage, ct);
        var assignments = await resolver.FindScopeAsync(user, OrganizationPermissions.AssignmentsManage, ct);
        var structureUnits = db.UnitsWithin(tenantContext.TenantId, structure);
        var assignmentUnits = db.UnitsWithin(tenantContext.TenantId, assignments);

        // The query filter and row-level security keep it to the request's tenant (ADR-0005).
        var units = db.OrgUnits.AsNoTracking();
        if (request.IncludeArchived != true)
        {
            units = units.Where(unit => unit.Status == OrgUnitStatus.Active);
        }

        // One statement: the head is a left join, and each count a subquery. An archived position is neither counted nor vacant.
        var rows = await (
            from unit in units
            join position in db.Positions on unit.HeadPositionId equals (PositionId?)position.Id into heads
            from head in heads.DefaultIfEmpty()
            orderby unit.Name, unit.Id
            select new
            {
                unit.Id,
                unit.ParentId,
                unit.Code,
                unit.Name,
                unit.Type,
                unit.Status,
                unit.Path,
                Head = head == null ? null : new PositionReference(head.Id, head.Code, head.Title),
                PositionCount = db.Positions.Count(position => position.UnitId == unit.Id && position.Status == PositionStatus.Active),
                VacantPositionCount = db.Positions.Count(position => position.UnitId == unit.Id
                    && position.Status == PositionStatus.Active
                    && !current.Any(assignment => assignment.PositionId == position.Id)),
                CanManageStructure = structureUnits.Any(covered => covered.Id == unit.Id),
                CanManageAssignments = assignmentUnits.Any(covered => covered.Id == unit.Id),
            }).ToListAsync(ct);

        return TypedResults.Ok(new OrgUnitTree(
            [.. rows.Select(row => new OrgUnitTreeItem(
                row.Id,
                row.ParentId,
                row.Code,
                row.Name,
                row.Type,
                row.Status,
                row.Path.Depth - 1,
                row.Head,
                row.PositionCount,
                row.VacantPositionCount,
                row.CanManageStructure,
                row.CanManageAssignments))],
            CanManageTopLevel: structure.Covers(OrgUnitResource.TopLevel)));
    }
}

/// <summary>Which units to read.</summary>
/// <param name="IncludeArchived">Whether archived units are read too: left out when not <see langword="true"/>.</param>
internal sealed record ListUnitsRequest([FromQuery(Name = "includeArchived")] bool? IncludeArchived);

/// <summary>A tenant's org chart: its units, each naming its parent.</summary>
/// <param name="Items">The units, sorted by name, then id.</param>
/// <param name="CanManageTopLevel">
/// Whether the user may create a top-level unit, and move a unit to or from the top: <c>organization.structure.manage</c> at Tenant scope.
/// </param>
internal sealed record OrgUnitTree(IReadOnlyList<OrgUnitTreeItem> Items, bool CanManageTopLevel);

/// <summary>A unit of the org chart.</summary>
/// <param name="Id">The unit.</param>
/// <param name="ParentId">The unit directly above, or <see langword="null"/> for a top-level unit.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type, a label the tenant writes.</param>
/// <param name="Status">Whether the unit is active or archived.</param>
/// <param name="Depth">How many units are above it: 0 for a top-level unit.</param>
/// <param name="Head">Its head, one of its own positions, or <see langword="null"/>.</param>
/// <param name="PositionCount">How many active positions it has, its sub-units' left out.</param>
/// <param name="VacantPositionCount">How many of those have no current holder.</param>
/// <param name="CanManageStructure">
/// Whether the user holds <c>organization.structure.manage</c> on the unit: may change, archive or give a head to it, create, change or archive its positions,
/// and create a unit under it. A move needs it on the unit and on both parents, and a position that changes unit on both units.
/// </param>
/// <param name="CanManageAssignments">
/// Whether the user holds <c>organization.assignments.manage</c> on the unit: may start and end assignments to its positions.
/// Replacing a user's primary assignment also needs it on that position's unit.
/// </param>
internal sealed record OrgUnitTreeItem(
    OrgUnitId Id,
    OrgUnitId? ParentId,
    string Code,
    string Name,
    string Type,
    OrgUnitStatus Status,
    int Depth,
    PositionReference? Head,
    int PositionCount,
    int VacantPositionCount,
    bool CanManageStructure,
    bool CanManageAssignments);
