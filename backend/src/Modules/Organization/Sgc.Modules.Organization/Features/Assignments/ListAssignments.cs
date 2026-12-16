using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features.Assignments;

/// <summary>
/// <c>GET /api/v1/organization/assignments?userId=</c>: a user's assignments, current, future and past, the latest start first, a page at a time,
/// each with its position, its unit and its state (Phase 1 task B5; owner's decision, 2026-12-14). Every signed-in user reads it
/// (<c>organization.read</c>, EveryUser). A withdrawn assignment isn't listed: the user never held the position.
/// </summary>
/// <remarks>
/// Keyset paging, as every list of SGC (<c>.claude/rules/backend.md</c>, Lists): sorted by start, then id, both descending. A user of another
/// tenant, or one that doesn't exist, has none. Assignments of archived positions are listed: they're the user's history.
/// </remarks>
internal static class ListAssignments
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 100;

    public static RouteGroupBuilder MapListAssignments(this RouteGroupBuilder assignments)
    {
        assignments.MapGet("/", HandleAsync)
            .RequirePermission(OrganizationPermissions.Read)
            .WithName("ListAssignments")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return assignments;
    }

    /// <summary>The cursor after an assignment: its start, in ticks since year 1 in UTC, and its id.</summary>
    public static string Cursor(DateTimeOffset startsAt, AssignmentId assignment) =>
        PageCursor.Encode(string.Create(CultureInfo.InvariantCulture, $"{startsAt.UtcTicks}~{assignment.Value:D}"));

    /// <summary>Reads a cursor that <see cref="Cursor"/> wrote.</summary>
    public static bool TryParseCursor(string cursor, out DateTimeOffset startsAt, out AssignmentId assignment)
    {
        (startsAt, assignment) = (default, default);
        if (!PageCursor.TryDecode(cursor, out var key)
            || key.Split('~') is not [var ticksText, var idText]
            || !long.TryParse(ticksText, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTimeOffset.MaxValue.UtcTicks
            || !Guid.TryParseExact(idText, "D", out var id)
            || id == Guid.Empty)
        {
            return false;
        }

        (startsAt, assignment) = (new DateTimeOffset(ticks, TimeSpan.Zero), AssignmentId.From(id));
        return true;
    }

    private static async Task<Ok<AssignmentPage>> HandleAsync(
        [AsParameters] ListAssignmentsRequest request, TimeProvider clock, OrganizationDbContext db, CancellationToken ct)
    {
        // The validator accepted the request, so every value it holds reads.
        var pageSize = request.PageSize ?? DefaultPageSize;

        // The query filter and row-level security keep it to the request's tenant (ADR-0005).
        var userId = request.UserId!.Value;
        var assignments = db.HeldAssignments().Where(assignment => assignment.UserId == userId);
        if (request.Cursor is { } cursor)
        {
            // A row comparison, as ORDER BY sorts: (start, id) before the cursor's.
            _ = TryParseCursor(cursor, out var beforeStart, out var beforeId);
            assignments = assignments.Where(assignment =>
                EF.Functions.LessThan(ValueTuple.Create(assignment.StartsAt, assignment.Id), ValueTuple.Create(beforeStart, beforeId)));
        }

        // One more than the page, to know whether another page follows. Positions and units are joins: one statement.
        var rows = await (
            from assignment in assignments
            join position in db.Positions on assignment.PositionId equals position.Id
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            orderby assignment.StartsAt descending, assignment.Id descending
            select new
            {
                assignment.Id,
                Position = new PositionReference(position.Id, position.Code, position.Title),
                Unit = new OrgUnitReference(unit.Id, unit.Code, unit.Name),
                assignment.Kind,
                assignment.StartsAt,
                assignment.EndsAt,
            }).Take(pageSize + 1).ToListAsync(ct);

        var now = clock.GetUtcNow();
        var page = rows.Take(pageSize).ToList();
        var nextCursor = rows.Count > pageSize ? Cursor(page[^1].StartsAt, page[^1].Id) : null;
        return TypedResults.Ok(new AssignmentPage(
            [.. page.Select(row => new UserAssignment(
                row.Id, row.Position, row.Unit, row.Kind, row.StartsAt, row.EndsAt, Assignment.StateAt(row.StartsAt, row.EndsAt, now)))],
            nextCursor));
    }
}

/// <summary>Whose assignments to read, and which page.</summary>
/// <param name="UserId">
/// The user: required, which the validator checks, so that a request without it gets <c>validation.required</c> after the CSRF check
/// rather than a binding failure before it.
/// </param>
/// <param name="PageSize">How many assignments a page holds, from 1 to 100: 50 when it isn't given.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>, to read the page after it; the first page without it. Opaque to clients.</param>
internal sealed record ListAssignmentsRequest(
    [FromQuery(Name = "userId")] UserId? UserId,
    [FromQuery(Name = "pageSize")] int? PageSize,
    [FromQuery(Name = "cursor")] string? Cursor);

internal sealed class ListAssignmentsRequestValidator : IRequestValidator<ListAssignmentsRequest>
{
    public void Validate(ListAssignmentsRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Required(nameof(request.UserId), request.UserId);
        errors.Range(nameof(request.PageSize), request.PageSize ?? ListAssignments.DefaultPageSize, 1, ListAssignments.MaxPageSize);

        // Opaque to clients, so whatever is wrong with it, it has the wrong format.
        if (request.Cursor is { } cursor && !ListAssignments.TryParseCursor(cursor, out _, out _))
        {
            errors.Add(nameof(request.Cursor), ValidationCodes.Format);
        }
    }
}

/// <summary>A page of a user's assignments.</summary>
/// <param name="Items">The assignments, the latest start first.</param>
/// <param name="NextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
internal sealed record AssignmentPage(IReadOnlyList<UserAssignment> Items, string? NextCursor);

/// <summary>One of the user's assignments.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="Position">The position it gives.</param>
/// <param name="Unit">The position's unit.</param>
/// <param name="Kind">Primary or acting.</param>
/// <param name="StartsAt">When the user starts holding the position, in UTC.</param>
/// <param name="EndsAt">When they stop, excluded, in UTC, or <see langword="null"/> when the assignment has no end.</param>
/// <param name="State">Where it stands now: current, future or past.</param>
internal sealed record UserAssignment(
    AssignmentId Id,
    PositionReference Position,
    OrgUnitReference Unit,
    AssignmentKind Kind,
    DateTimeOffset StartsAt,
    DateTimeOffset? EndsAt,
    AssignmentState State);
