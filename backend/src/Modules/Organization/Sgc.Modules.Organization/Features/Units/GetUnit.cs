using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Organization.Features.Units;

/// <summary>
/// <c>GET /api/v1/organization/units/{id}</c>: a unit, archived or not, with its positions and their current holders (Phase 1 task B5).
/// Every signed-in user reads it (<c>organization.read</c>, EveryUser).
/// </summary>
/// <remarks>
/// Two statements and one call to Identity, however many positions and holders: the unit, then its positions with their holders
/// in one statement, then the holders' names (B5: no query per row).
/// </remarks>
internal static class GetUnit
{
    public static RouteGroupBuilder MapGetUnit(this RouteGroupBuilder units)
    {
        units.MapGet("/{id}", HandleAsync)
            .RequirePermission(OrganizationPermissions.Read)
            .WithName("GetUnit")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return units;
    }

    private static async Task<Results<Ok<OrgUnitWithPositions>, ProblemHttpResult>> HandleAsync(
        OrgUnitId id, [AsParameters] GetUnitRequest request, IIdentityQueries identity, TimeProvider clock, OrganizationDbContext db, CancellationToken ct)
    {
        // The query filter and row-level security keep it to the request's tenant (ADR-0005): another tenant's unit is not found.
        var unit = await (
            from candidate in db.OrgUnits.AsNoTracking()
            where candidate.Id == id
            join position in db.Positions on candidate.HeadPositionId equals (PositionId?)position.Id into heads
            from head in heads.DefaultIfEmpty()
            select new
            {
                candidate.ParentId,
                candidate.Code,
                candidate.Name,
                candidate.Type,
                candidate.Status,
                candidate.Path,
                Head = head == null ? null : new PositionReference(head.Id, head.Code, head.Title),
            }).SingleOrDefaultAsync(ct);
        if (unit is null)
        {
            return OrganizationErrors.UnitNotFound.ToProblem();
        }

        var positions = db.Positions.AsNoTracking().Where(position => position.UnitId == id);
        if (request.IncludeArchived != true)
        {
            positions = positions.Where(position => position.Status == PositionStatus.Active);
        }

        var current = db.CurrentAssignments(clock.GetUtcNow());
        var rows = await (
            from position in positions
            join reportsTo in db.Positions on position.ReportsToId equals (PositionId?)reportsTo.Id into lines
            from line in lines.DefaultIfEmpty()
            orderby position.Title, position.Id
            select new
            {
                position.Id,
                position.Code,
                position.Title,
                ReportsTo = line == null ? null : new PositionReference(line.Id, line.Code, line.Title),
                position.Status,
                Holders = current
                    .Where(assignment => assignment.PositionId == position.Id)
                    .OrderBy(assignment => assignment.StartsAt)
                    .ThenBy(assignment => assignment.Id)
                    .Select(assignment => new HolderRow(assignment.Id, assignment.UserId, assignment.Kind, assignment.StartsAt, assignment.EndsAt))
                    .ToList(),
            }).ToListAsync(ct);

        var names = await HolderNames.FindAsync(identity, rows.SelectMany(row => row.Holders), ct);
        return TypedResults.Ok(new OrgUnitWithPositions(
            id,
            unit.ParentId,
            unit.Code,
            unit.Name,
            unit.Type,
            unit.Status,
            unit.Path.Depth - 1,
            unit.Head,
            [.. rows.Select(row => new UnitPosition(row.Id, row.Code, row.Title, row.ReportsTo, row.Status, [.. row.Holders.Select(names.Holder)]))]));
    }
}

/// <summary>Which of the unit's positions to read.</summary>
/// <param name="IncludeArchived">Whether its archived positions are read too: left out when not <see langword="true"/>.</param>
internal sealed record GetUnitRequest([FromQuery(Name = "includeArchived")] bool? IncludeArchived);

/// <summary>A unit with its positions.</summary>
/// <param name="Id">The unit.</param>
/// <param name="ParentId">The unit directly above, or <see langword="null"/> for a top-level unit.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type, a label the tenant writes.</param>
/// <param name="Status">Whether the unit is active or archived.</param>
/// <param name="Depth">How many units are above it: 0 for a top-level unit.</param>
/// <param name="Head">Its head, one of its own positions, or <see langword="null"/>.</param>
/// <param name="Positions">Its own positions, its sub-units' left out, sorted by title, then id.</param>
internal sealed record OrgUnitWithPositions(
    OrgUnitId Id,
    OrgUnitId? ParentId,
    string Code,
    string Name,
    string Type,
    OrgUnitStatus Status,
    int Depth,
    PositionReference? Head,
    IReadOnlyList<UnitPosition> Positions);

/// <summary>A position of the unit, with its current holders.</summary>
/// <param name="Id">The position.</param>
/// <param name="Code">Its code.</param>
/// <param name="Title">Its title.</param>
/// <param name="ReportsTo">The position it reports to, in any unit, or <see langword="null"/>.</param>
/// <param name="Status">Whether the position is active or archived.</param>
/// <param name="Holders">Its current holders, by start: none when it's vacant.</param>
internal sealed record UnitPosition(
    PositionId Id, string Code, string Title, PositionReference? ReportsTo, PositionStatus Status, IReadOnlyList<PositionHolder> Holders);
