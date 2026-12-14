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

namespace Sgc.Modules.Organization.Features.Units;

/// <summary>
/// <c>GET /api/v1/organization/units</c>: the request's tenant's whole org chart in one SQL statement, every unit with its depth, its head,
/// and how many of its positions there are and are vacant (Phase 1 task B5). Every signed-in user reads it (<c>organization.read</c>, EveryUser).
/// </summary>
/// <remarks>
/// Not paged: the tree is read whole, to be drawn whole. The units come sorted by name, then id, so that a client that groups them by parent
/// gets each unit's sub-units in that order. Task C6 adds, for each unit, whether the user may manage it.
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
        [AsParameters] ListUnitsRequest request, TimeProvider clock, OrganizationDbContext db, CancellationToken ct)
    {
        var current = db.CurrentAssignments(clock.GetUtcNow());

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
            }).ToListAsync(ct);

        return TypedResults.Ok(new OrgUnitTree(
            [.. rows.Select(row => new OrgUnitTreeItem(
                row.Id, row.ParentId, row.Code, row.Name, row.Type, row.Status, row.Path.Depth - 1, row.Head, row.PositionCount, row.VacantPositionCount))]));
    }
}

/// <summary>Which units to read.</summary>
/// <param name="IncludeArchived">Whether archived units are read too: left out when not <see langword="true"/>.</param>
internal sealed record ListUnitsRequest([FromQuery(Name = "includeArchived")] bool? IncludeArchived);

/// <summary>A tenant's org chart: its units, each naming its parent.</summary>
/// <param name="Items">The units, sorted by name, then id.</param>
internal sealed record OrgUnitTree(IReadOnlyList<OrgUnitTreeItem> Items);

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
    int VacantPositionCount);
