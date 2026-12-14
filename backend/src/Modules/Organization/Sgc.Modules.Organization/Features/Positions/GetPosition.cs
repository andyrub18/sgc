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

namespace Sgc.Modules.Organization.Features.Positions;

/// <summary>
/// <c>GET /api/v1/organization/positions/{id}</c>: a position, archived or not, with its holders, current, future and past (Phase 1 task B5).
/// Every signed-in user reads it (<c>organization.read</c>, EveryUser). A withdrawn assignment isn't listed: the user never held the position,
/// and the audit log keeps it (owner's decision, 2026-12-14).
/// </summary>
/// <remarks>One statement reads the position with all its holders, and one call to Identity names them (B5: no query per row).</remarks>
internal static class GetPosition
{
    public static RouteGroupBuilder MapGetPosition(this RouteGroupBuilder positions)
    {
        positions.MapGet("/{id}", HandleAsync)
            .RequirePermission(OrganizationPermissions.Read)
            .WithName("GetPosition")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return positions;
    }

    private static async Task<Results<Ok<PositionWithHolders>, ProblemHttpResult>> HandleAsync(
        PositionId id, IIdentityQueries identity, TimeProvider clock, OrganizationDbContext db, CancellationToken ct)
    {
        var held = db.HeldAssignments();

        // The query filter and row-level security keep it to the request's tenant (ADR-0005): another tenant's position is not found.
        var position = await (
            from candidate in db.Positions.AsNoTracking()
            where candidate.Id == id
            join unit in db.OrgUnits on candidate.UnitId equals unit.Id
            join reportsTo in db.Positions on candidate.ReportsToId equals (PositionId?)reportsTo.Id into lines
            from line in lines.DefaultIfEmpty()
            select new
            {
                candidate.Code,
                candidate.Title,
                Unit = new OrgUnitReference(unit.Id, unit.Code, unit.Name),
                IsHead = unit.HeadPositionId == candidate.Id,
                ReportsTo = line == null ? null : new PositionReference(line.Id, line.Code, line.Title),
                candidate.Status,
                Holders = held
                    .Where(assignment => assignment.PositionId == candidate.Id)
                    .OrderBy(assignment => assignment.StartsAt)
                    .ThenBy(assignment => assignment.Id)
                    .Select(assignment => new HolderRow(assignment.Id, assignment.UserId, assignment.Kind, assignment.StartsAt, assignment.EndsAt))
                    .ToList(),
            }).SingleOrDefaultAsync(ct);
        if (position is null)
        {
            return OrganizationErrors.PositionNotFound.ToProblem();
        }

        // Every holder the position ever had is read, sorted by start; each goes to its group as the clock says now.
        var now = clock.GetUtcNow();
        var names = await HolderNames.FindAsync(identity, position.Holders, ct);
        var holders = position.Holders.ToLookup(row => Assignment.StateAt(row.StartsAt, row.EndsAt, now), names.Holder);
        return TypedResults.Ok(new PositionWithHolders(
            id,
            position.Code,
            position.Title,
            position.Unit,
            position.IsHead,
            position.ReportsTo,
            position.Status,
            [.. holders[AssignmentState.Current]],
            [.. holders[AssignmentState.Future]],
            [.. holders[AssignmentState.Past].OrderByDescending(holder => holder.EndsAt)]));
    }
}

/// <summary>A position with its holders.</summary>
/// <param name="Id">The position.</param>
/// <param name="Code">Its code.</param>
/// <param name="Title">Its title.</param>
/// <param name="Unit">The unit it's in.</param>
/// <param name="IsHead">Whether it's its unit's head.</param>
/// <param name="ReportsTo">The position it reports to, in any unit, or <see langword="null"/>.</param>
/// <param name="Status">Whether the position is active or archived.</param>
/// <param name="Current">Those who hold it now, by start: none when it's vacant.</param>
/// <param name="Future">Those who will hold it, by start.</param>
/// <param name="Past">Those who held it, the latest to leave first.</param>
internal sealed record PositionWithHolders(
    PositionId Id,
    string Code,
    string Title,
    OrgUnitReference Unit,
    bool IsHead,
    PositionReference? ReportsTo,
    PositionStatus Status,
    IReadOnlyList<PositionHolder> Current,
    IReadOnlyList<PositionHolder> Future,
    IReadOnlyList<PositionHolder> Past);
