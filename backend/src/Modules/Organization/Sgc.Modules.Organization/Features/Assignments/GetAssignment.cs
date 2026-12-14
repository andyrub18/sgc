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

namespace Sgc.Modules.Organization.Features.Assignments;

/// <summary>
/// <c>GET /api/v1/organization/assignments/{id}</c>: an assignment, withdrawn ones too, with its position, its unit, its holder and its state
/// (Phase 1 task B5). It's the <c>Location</c> of a new assignment (B4). Every signed-in user reads it (<c>organization.read</c>, EveryUser).
/// </summary>
internal static class GetAssignment
{
    public static RouteGroupBuilder MapGetAssignment(this RouteGroupBuilder assignments)
    {
        assignments.MapGet("/{id}", HandleAsync)
            .RequirePermission(OrganizationPermissions.Read)
            .WithName("GetAssignment")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return assignments;
    }

    private static async Task<Results<Ok<AssignmentDetails>, ProblemHttpResult>> HandleAsync(
        AssignmentId id, IIdentityQueries identity, TimeProvider clock, OrganizationDbContext db, CancellationToken ct)
    {
        // The query filter and row-level security keep it to the request's tenant (ADR-0005): another tenant's assignment is not found.
        var row = await (
            from assignment in db.Assignments.AsNoTracking()
            where assignment.Id == id
            join position in db.Positions on assignment.PositionId equals position.Id
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            select new
            {
                Holder = new HolderRow(assignment.Id, assignment.UserId, assignment.Kind, assignment.StartsAt, assignment.EndsAt),
                Position = new PositionReference(position.Id, position.Code, position.Title),
                Unit = new OrgUnitReference(unit.Id, unit.Code, unit.Name),
            }).SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return OrganizationErrors.AssignmentNotFound.ToProblem();
        }

        var names = await HolderNames.FindAsync(identity, [row.Holder], ct);
        var holder = row.Holder;
        return TypedResults.Ok(new AssignmentDetails(
            id,
            row.Position,
            row.Unit,
            names.User(holder.UserId),
            holder.Kind,
            holder.StartsAt,
            holder.EndsAt,
            Assignment.StateAt(holder.StartsAt, holder.EndsAt, clock.GetUtcNow())));
    }
}

/// <summary>An assignment with its position, its unit and its holder.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="Position">The position it gives.</param>
/// <param name="Unit">The position's unit.</param>
/// <param name="User">The user it gives the position to.</param>
/// <param name="Kind">Primary or acting.</param>
/// <param name="StartsAt">When the user starts holding the position, in UTC.</param>
/// <param name="EndsAt">
/// When they stop, excluded, in UTC, or <see langword="null"/> when the assignment has no end. Equal to <paramref name="StartsAt"/> when it was
/// withdrawn before it started.
/// </param>
/// <param name="State">Where it stands now: current, future, past or withdrawn.</param>
internal sealed record AssignmentDetails(
    AssignmentId Id,
    PositionReference Position,
    OrgUnitReference Unit,
    HolderUser User,
    AssignmentKind Kind,
    DateTimeOffset StartsAt,
    DateTimeOffset? EndsAt,
    AssignmentState State);
