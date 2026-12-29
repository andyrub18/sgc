using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access.Features.RoleAssignments;

/// <summary>
/// <c>GET /api/v1/access/role-assignments</c>: the request's tenant's role assignments, current, future and past, the latest start first,
/// a page at a time, filtered by role, principal, unit or whether they have ended (Phase 1 tasks C4 and E10). One revoked before it started isn't listed: it never gave the role.
/// </summary>
/// <remarks>
/// Keyset paging, as every list of SGC (<c>.claude/rules/backend.md</c>, Lists): sorted by start, then id, both descending, and every filter in SQL.
/// The principal filter finds the assignments made to that user or that position directly; the unit filter, those made on that unit.
/// </remarks>
internal static class ListRoleAssignments
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 100;

    public static RouteGroupBuilder MapListRoleAssignments(this RouteGroupBuilder roleAssignments)
    {
        roleAssignments.MapGet("/", HandleAsync)
            .RequirePermission(AccessPermissions.RolesRead)
            .WithName("ListRoleAssignments")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return roleAssignments;
    }

    /// <summary>The cursor after an assignment: its start, in ticks since year 1 in UTC, and its id.</summary>
    public static string Cursor(DateTimeOffset validFrom, RoleAssignmentId assignment) =>
        PageCursor.Encode(string.Create(CultureInfo.InvariantCulture, $"{validFrom.UtcTicks}~{assignment.Value:D}"));

    /// <summary>Reads a cursor that <see cref="Cursor"/> wrote.</summary>
    public static bool TryParseCursor(string cursor, out DateTimeOffset validFrom, out RoleAssignmentId assignment)
    {
        (validFrom, assignment) = (default, default);
        if (!PageCursor.TryDecode(cursor, out var key)
            || key.Split('~') is not [var ticksText, var idText]
            || !long.TryParse(ticksText, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTimeOffset.MaxValue.UtcTicks
            || !Guid.TryParseExact(idText, "D", out var id)
            || id == Guid.Empty)
        {
            return false;
        }

        (validFrom, assignment) = (new DateTimeOffset(ticks, TimeSpan.Zero), RoleAssignmentId.From(id));
        return true;
    }

    /// <summary>A principal type as JSON writes it, <c>user</c> or <c>position</c>, and nothing else: not a number, not another case.</summary>
    public static bool TryParsePrincipalType(string text, out PrincipalType type)
    {
        (var parsed, type) = text switch
        {
            "user" => (true, PrincipalType.User),
            "position" => (true, PrincipalType.Position),
            _ => (false, default),
        };
        return parsed;
    }

    private static async Task<Ok<RoleAssignmentPage>> HandleAsync(
        [AsParameters] ListRoleAssignmentsRequest request,
        PermissionCatalog catalog,
        IIdentityQueries identity,
        IOrganizationQueries organization,
        TimeProvider clock,
        AccessDbContext db,
        CancellationToken ct)
    {
        // The validator accepted the request, so every value it holds reads.
        var pageSize = request.PageSize ?? DefaultPageSize;

        // The query filter and row-level security keep it to the request's tenant (ADR-0005). A withdrawn one ends at its start.
        var assignments = db.RoleAssignments.AsNoTracking().Where(assignment => assignment.ValidTo == null || assignment.ValidTo != assignment.ValidFrom);
        if (request.RoleId is { } roleId)
        {
            assignments = assignments.Where(assignment => assignment.RoleId == roleId);
        }

        if (request.PrincipalType is { } typeText && request.PrincipalId is { } principalId)
        {
            _ = TryParsePrincipalType(typeText, out var principalType);
            assignments = assignments.Where(assignment => assignment.PrincipalType == principalType && assignment.PrincipalId == principalId);
        }

        if (request.UnitId is { } unitId)
        {
            assignments = assignments.Where(assignment => assignment.UnitId == unitId);
        }

        // As RoleAssignment.StateAt tells the past ones, at the same instant as the answer's states.
        var now = clock.GetUtcNow();
        if (request.Ended is { } ended)
        {
            assignments = ended
                ? assignments.Where(assignment => assignment.ValidTo <= now)
                : assignments.Where(assignment => assignment.ValidTo == null || assignment.ValidTo > now);
        }

        if (request.Cursor is { } cursor)
        {
            // A row comparison, as ORDER BY sorts: (start, id) before the cursor's.
            _ = TryParseCursor(cursor, out var beforeStart, out var beforeId);
            assignments = assignments.Where(assignment =>
                EF.Functions.LessThan(ValueTuple.Create(assignment.ValidFrom, assignment.Id), ValueTuple.Create(beforeStart, beforeId)));
        }

        // One more than the page, to know whether another page follows. The role is a join: one statement.
        var rows = await (
            from assignment in assignments
            join role in db.Roles.AsNoTracking() on assignment.RoleId equals role.Id
            orderby assignment.ValidFrom descending, assignment.Id descending
            select new { Assignment = assignment, Role = role }).Take(pageSize + 1).ToListAsync(ct);

        var page = rows.Take(pageSize).ToList();
        var names = await RoleAssignmentNames.ReadAsync([.. page.Select(row => row.Assignment)], identity, organization, ct);
        var nextCursor = rows.Count > pageSize ? Cursor(page[^1].Assignment.ValidFrom, page[^1].Assignment.Id) : null;
        return TypedResults.Ok(new RoleAssignmentPage(
            [.. page.Select(row => RoleAssignmentResponse.From(
                row.Assignment, row.Role, names.Principal(row.Assignment), names.Unit(row.Assignment), catalog, now))],
            nextCursor));
    }
}

/// <summary>Which role assignments to read, and which page. The filters combine: an assignment must match each one given.</summary>
/// <param name="RoleId">Only those that give this role.</param>
/// <param name="PrincipalType">With <paramref name="PrincipalId"/>, only those made directly to this principal: <c>user</c> or <c>position</c>.</param>
/// <param name="PrincipalId">With <paramref name="PrincipalType"/>, the user's id or the position's.</param>
/// <param name="UnitId">Only those made on this org unit, with or without its sub-units.</param>
/// <param name="Ended">
/// Only those that have ended, with <see langword="true"/>, or only those that haven't, the future ones included, with <see langword="false"/>.
/// </param>
/// <param name="PageSize">How many assignments a page holds, from 1 to 100: 50 when it isn't given.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>, to read the page after it; the first page without it. Opaque to clients.</param>
internal sealed record ListRoleAssignmentsRequest(
    [FromQuery(Name = "roleId")] RoleId? RoleId,
    [FromQuery(Name = "principalType")] string? PrincipalType,
    [FromQuery(Name = "principalId")] Guid? PrincipalId,
    [FromQuery(Name = "unitId")] OrgUnitId? UnitId,
    [FromQuery(Name = "ended")] bool? Ended,
    [FromQuery(Name = "pageSize")] int? PageSize,
    [FromQuery(Name = "cursor")] string? Cursor);

internal sealed class ListRoleAssignmentsRequestValidator : IRequestValidator<ListRoleAssignmentsRequest>
{
    public void Validate(ListRoleAssignmentsRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        // A principal is its type and its id: one without the other is incomplete.
        if (request.PrincipalType is { } type && !ListRoleAssignments.TryParsePrincipalType(type, out _))
        {
            errors.Add(nameof(request.PrincipalType), ValidationCodes.Format);
        }

        if (request.PrincipalType is null && request.PrincipalId is not null)
        {
            errors.Add(nameof(request.PrincipalType), ValidationCodes.Required);
        }

        if (request.PrincipalType is not null && (request.PrincipalId is null || request.PrincipalId == Guid.Empty))
        {
            errors.Add(nameof(request.PrincipalId), ValidationCodes.Required);
        }

        errors.Range(nameof(request.PageSize), request.PageSize ?? ListRoleAssignments.DefaultPageSize, 1, ListRoleAssignments.MaxPageSize);

        // Opaque to clients, so whatever is wrong with it, it has the wrong format.
        if (request.Cursor is { } cursor && !ListRoleAssignments.TryParseCursor(cursor, out _, out _))
        {
            errors.Add(nameof(request.Cursor), ValidationCodes.Format);
        }
    }
}

/// <summary>A page of role assignments.</summary>
/// <param name="Items">The role assignments, the latest start first.</param>
/// <param name="NextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
internal sealed record RoleAssignmentPage(IReadOnlyList<RoleAssignmentResponse> Items, string? NextCursor);
