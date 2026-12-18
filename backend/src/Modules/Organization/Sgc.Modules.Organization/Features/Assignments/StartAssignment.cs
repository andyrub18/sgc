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
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features.Assignments;

/// <summary>
/// <c>POST /api/v1/organization/positions/{id}/assignments</c>: gives the position to a user of the tenant who isn't deactivated,
/// as primary or acting, from a start (now by default) to an optional end (Phase 1 task B4). It publishes <c>AssignmentStarted</c>,
/// which the audit log records, and <c>AssignmentEnded</c> for a primary assignment it replaces.
/// </summary>
internal static class StartAssignment
{
    public static RouteGroupBuilder MapStartAssignment(this RouteGroupBuilder positions)
    {
        positions.MapPost("/{id}/assignments", HandleAsync)
            .RequirePermission(OrganizationPermissions.AssignmentsManage)
            .WithName("StartAssignment")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return positions;
    }

    private static async Task<Results<Created<AssignmentResponse>, ProblemHttpResult>> HandleAsync(
        PositionId id,
        StartAssignmentRequest request,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        // The Identity module's query filter reads the request's tenant only, so another tenant's user is as missing as one that never existed.
        // Asked before the structure lock, which it doesn't need: a user deactivated meanwhile keeps their assignments anyway (Phase 1 §1).
        var holder = await identity.FindUserAsync(request.UserId, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(tenantContext.TenantId, ct);

        var position = await db.Positions.SingleOrDefaultAsync(candidate => candidate.Id == id, ct);
        if (position is null)
        {
            return OrganizationErrors.PositionNotFound.ToProblem();
        }

        if (holder is null)
        {
            return OrganizationErrors.AssignmentUserNotFound.ToProblem();
        }

        var unit = await db.OrgUnits.SingleAsync(candidate => candidate.Id == position.UnitId, ct);
        var now = clock.GetUtcNow();
        var start = Assignment.Instant(request.StartsAt ?? now);
        var held = await db.HeldPositionsAsync(holder.Id, start, ct);

        // The permission on the position's unit (C6), and, when it replaces the user's primary assignment, which it ends,
        // on that position's unit too, as a move needs both parents (project owner, 2026-12-18).
        IEnumerable<OrgUnit> replacedUnits = request is { Kind: AssignmentKind.Primary, ReplacePrimary: true }
            ? Assignment.OverlappingPrimaries(held, start, request.EndsAt is { } endsAt ? Assignment.Instant(endsAt) : null).Select(other => other.Unit)
            : [];
        if (await authorization.RefusalAsync(user, OrganizationPermissions.AssignmentsManage, [unit, .. replacedUnits]) is { } refusal)
        {
            return refusal.ToProblem();
        }

        var started = Assignment.Start(
            position, unit, holder.Id, holder.DisplayName, holder.IsDeactivated, request.Kind, request.StartsAt, request.EndsAt, request.ReplacePrimary,
            held, userId, now);
        if (started.Error is { } error)
        {
            return error.ToProblem();
        }

        // Saving publishes AssignmentStarted, and AssignmentEnded for a replaced assignment, through the outbox, in the same transaction (ADR-0010).
        db.Assignments.Add(started.Value);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Created($"/api/v1/organization/assignments/{started.Value.Id}", AssignmentResponse.From(started.Value));
    }
}

/// <summary>A user to give the position to.</summary>
/// <param name="UserId">The user, of the tenant, who isn't deactivated. An invited user can be given a position.</param>
/// <param name="Kind">
/// Primary or acting. A user has one primary assignment at a time, and any number of acting ones. They hold a position once at a time.
/// </param>
/// <param name="StartsAt">
/// When the user starts holding the position: ISO 8601 with an offset, in the past or the future. Now when left out or <see langword="null"/>.
/// The browser turns a day the user chose into an instant.
/// </param>
/// <param name="EndsAt">When they stop, excluded: after the start. No end when left out or <see langword="null"/>.</param>
/// <param name="ReplacePrimary">
/// For a primary assignment: whether it replaces the user's primary assignment that has started by then, which ends at this one's start,
/// in the same transaction. Without it, a primary assignment during this period is refused (409). One that has already ended can't be
/// replaced, so a start before its end is refused (409) even with it. Ignored for an acting one.
/// </param>
internal sealed record StartAssignmentRequest(
    UserId UserId, AssignmentKind Kind, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null, bool ReplacePrimary = false);
