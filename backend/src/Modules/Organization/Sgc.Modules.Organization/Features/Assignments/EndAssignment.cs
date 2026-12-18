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

namespace Sgc.Modules.Organization.Features.Assignments;

/// <summary>
/// <c>POST /api/v1/organization/assignments/{id}/end</c>: ends an assignment now, or at the instant the body gives, which only brings its end closer.
/// One that hasn't started yet is withdrawn (Phase 1 task B4). It publishes <c>AssignmentEnded</c>, which the audit log records.
/// "End now" counts from the next request: the end is excluded, so the assignment gives nothing after the instant this request is handled.
/// </summary>
internal static class EndAssignment
{
    public static RouteGroupBuilder MapEndAssignment(this RouteGroupBuilder assignments)
    {
        assignments.MapPost("/{id}/end", HandleAsync)
            .RequirePermission(OrganizationPermissions.AssignmentsManage)
            .WithName("EndAssignment")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return assignments;
    }

    private static async Task<Results<Ok<AssignmentResponse>, ProblemHttpResult>> HandleAsync(
        AssignmentId id,
        EndAssignmentRequest? request,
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

        var assignment = await db.Assignments.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (assignment is null)
        {
            return OrganizationErrors.AssignmentNotFound.ToProblem();
        }

        var position = await db.Positions.SingleAsync(candidate => candidate.Id == assignment.PositionId, ct);
        var unit = await db.OrgUnits.SingleAsync(candidate => candidate.Id == position.UnitId, ct);
        if (await authorization.RefusalAsync(user, OrganizationPermissions.AssignmentsManage, unit) is { } refusal)
        {
            return refusal.ToProblem();
        }


        // Users are never deleted, so the name is there; the id stands in for it rather than keep the assignment from ending.
        var userName = await identity.FindDisplayNameAsync(assignment.UserId, ct) ?? assignment.UserId.ToString();
        if (assignment.End(position, unit, userName, request?.EndsAt, userId, clock.GetUtcNow()).Error is { } error)
        {
            return error.ToProblem();
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(AssignmentResponse.From(assignment));
    }
}

/// <summary>When to end the assignment. The body may be left out, to end it now.</summary>
/// <param name="EndsAt">
/// The end, excluded: ISO 8601 with an offset, in the past or the future, after the start and before the current end. Now when left out or
/// <see langword="null"/>. For an assignment that hasn't started yet, an end at or before its start withdraws it.
/// </param>
internal sealed record EndAssignmentRequest(DateTimeOffset? EndsAt = null);
