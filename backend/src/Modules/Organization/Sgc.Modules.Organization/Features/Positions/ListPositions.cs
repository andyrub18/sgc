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

namespace Sgc.Modules.Organization.Features.Positions;

/// <summary>
/// <c>GET /api/v1/organization/positions</c>: the request's tenant's positions, by title, a page at a time, each with its unit and its current holders
/// (Phase 1 task B5). Every signed-in user reads it (<c>organization.read</c>, EveryUser).
/// </summary>
/// <remarks>
/// <para>
/// Keyset paging, as every list of SGC (<c>.claude/rules/backend.md</c>, Lists): sorted by title, then id, and the cursor is the last position's.
/// A position created or renamed meanwhile never shifts a page: it lands before or after the cursor.
/// </para>
/// <para>
/// Every filter is SQL, before the page is cut: the unit, or its subtree through the units' <c>ltree</c> paths; vacant; and a search on title
/// and code that ignores case and accents (<c>unaccent</c>). One statement reads the page with its units and holders, and one call to Identity
/// names the holders.
/// </para>
/// </remarks>
internal static class ListPositions
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 100;

    /// <summary>The longest search: the title's longest is 150 characters, and a search is a part of one.</summary>
    public const int SearchMaxLength = 100;

    private const int IdLength = 36;

    public static RouteGroupBuilder MapListPositions(this RouteGroupBuilder positions)
    {
        positions.MapGet("/", HandleAsync)
            .RequirePermission(OrganizationPermissions.Read)
            .WithName("ListPositions")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return positions;
    }

    /// <summary>The cursor after <paramref name="position"/>: its id and its title, which no other position has together.</summary>
    public static string Cursor(PositionId position, string title) => PageCursor.Encode(position.Value.ToString("D") + title);

    /// <summary>
    /// Reads a cursor that <see cref="Cursor"/> wrote. Its title is one that a position could have, so a forged one never reaches Postgres
    /// with a NUL, which Postgres refuses in a parameter.
    /// </summary>
    public static bool TryParseCursor(string cursor, out PositionId position, out string title)
    {
        (position, title) = (default, string.Empty);
        if (!PageCursor.TryDecode(cursor, out var key)
            || key.Length is <= IdLength or > IdLength + Position.TitleMaxLength
            || !Guid.TryParseExact(key.AsSpan(0, IdLength), "D", out var id)
            || id == Guid.Empty
            || OrgTextRules.HasControlCharacter(key[IdLength..]))
        {
            return false;
        }

        (position, title) = (PositionId.From(id), key[IdLength..]);
        return true;
    }

    private static async Task<Ok<PositionPage>> HandleAsync(
        [AsParameters] ListPositionsRequest request,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        // The validator accepted the request, so every value it holds reads.
        var pageSize = request.PageSize ?? DefaultPageSize;
        var current = db.CurrentAssignments(clock.GetUtcNow());

        // The query filter and row-level security keep it to the request's tenant (ADR-0005): another tenant's unit filters everything out.
        var positions = db.Positions.AsNoTracking();
        if (request.UnitId is { } unitId)
        {
            if (request.IncludeSubUnits == true)
            {
                var subtree = db.Subtree(tenantContext.TenantId, unitId);
                positions = positions.Where(position => subtree.Any(unit => unit.Id == position.UnitId));
            }
            else
            {
                positions = positions.Where(position => position.UnitId == unitId);
            }
        }

        if (request.IncludeArchived != true)
        {
            positions = positions.Where(position => position.Status == PositionStatus.Active);
        }

        // Vacant: active, with no current holder. An archived position is no seat to fill.
        if (request.Vacant is { } vacant)
        {
            positions = vacant
                ? positions.Where(position => position.Status == PositionStatus.Active && !current.Any(assignment => assignment.PositionId == position.Id))
                : positions.Where(position => current.Any(assignment => assignment.PositionId == position.Id));
        }

        if (request.Search is { } search)
        {
            // A part of the title or the code, whatever the case and the accents: "peti" finds "Pétion-Ville". The search's own % and _ are literal.
            var pattern = $"%{Escape(search.Trim())}%";
            positions = positions.Where(position =>
                EF.Functions.ILike(EF.Functions.Unaccent(position.Title), EF.Functions.Unaccent(pattern), "\\")
                || EF.Functions.ILike(EF.Functions.Unaccent(position.Code), EF.Functions.Unaccent(pattern), "\\"));
        }

        if (request.Cursor is { } cursor)
        {
            // A row comparison, as ORDER BY sorts: (title, id) after the cursor's, in the database's collation.
            _ = TryParseCursor(cursor, out var afterId, out var afterTitle);
            positions = positions.Where(position =>
                EF.Functions.GreaterThan(ValueTuple.Create(position.Title, position.Id), ValueTuple.Create(afterTitle, afterId)));
        }

        // One more than the page, to know whether another page follows. Units and reporting lines are joins, holders a collection: one statement.
        var rows = await (
            from position in positions
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            join reportsTo in db.Positions on position.ReportsToId equals (PositionId?)reportsTo.Id into lines
            from line in lines.DefaultIfEmpty()
            orderby position.Title, position.Id
            select new
            {
                position.Id,
                position.Code,
                position.Title,
                Unit = new OrgUnitReference(unit.Id, unit.Code, unit.Name),
                IsHead = unit.HeadPositionId == position.Id,
                ReportsTo = line == null ? null : new PositionReference(line.Id, line.Code, line.Title),
                position.Status,
                Holders = current
                    .Where(assignment => assignment.PositionId == position.Id)
                    .OrderBy(assignment => assignment.StartsAt)
                    .ThenBy(assignment => assignment.Id)
                    .Select(assignment => new HolderRow(assignment.Id, assignment.UserId, assignment.Kind, assignment.StartsAt, assignment.EndsAt))
                    .ToList(),
            }).Take(pageSize + 1).ToListAsync(ct);

        var page = rows.Take(pageSize).ToList();
        var names = await HolderNames.FindAsync(identity, page.SelectMany(row => row.Holders), ct);
        var nextCursor = rows.Count > pageSize ? Cursor(page[^1].Id, page[^1].Title) : null;
        return TypedResults.Ok(new PositionPage(
            [.. page.Select(row => new PositionListItem(
                row.Id, row.Code, row.Title, row.Unit, row.IsHead, row.ReportsTo, row.Status, [.. row.Holders.Select(names.Holder)]))],
            nextCursor));
    }

    private static string Escape(string search) => search.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal)
        .Replace("_", "\\_", StringComparison.Ordinal);
}

/// <summary>A page of positions.</summary>
/// <param name="Items">The positions, sorted by title, then id.</param>
/// <param name="NextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
internal sealed record PositionPage(IReadOnlyList<PositionListItem> Items, string? NextCursor);

/// <summary>A position, with its unit and its current holders.</summary>
/// <param name="Id">The position.</param>
/// <param name="Code">Its code.</param>
/// <param name="Title">Its title.</param>
/// <param name="Unit">The unit it's in.</param>
/// <param name="IsHead">Whether it's its unit's head.</param>
/// <param name="ReportsTo">The position it reports to, in any unit, or <see langword="null"/>.</param>
/// <param name="Status">Whether the position is active or archived.</param>
/// <param name="Holders">Its current holders, by start: none when it's vacant.</param>
internal sealed record PositionListItem(
    PositionId Id,
    string Code,
    string Title,
    OrgUnitReference Unit,
    bool IsHead,
    PositionReference? ReportsTo,
    PositionStatus Status,
    IReadOnlyList<PositionHolder> Holders);
