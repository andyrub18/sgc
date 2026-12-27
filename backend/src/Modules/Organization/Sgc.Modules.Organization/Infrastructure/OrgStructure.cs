using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// What the writes to a tenant's org structure need beyond EF Core's tracking: the structure lock, the stored state the rules read,
/// and the statements that move a subtree and follow a reporting line (Phase 1 tasks B2 to B4).
/// </summary>
internal static class OrgStructure
{
    /// <summary>
    /// Takes the tenant's structure lock until the transaction ends. Every write to the structure takes it first, before it reads anything,
    /// so that no two of them interleave: two moves that are each fine alone would make a cycle, a unit created under a parent that is moving
    /// would keep the parent's old path, and a unit archived while a sub-unit is created under it would keep an active child.
    /// Org chart writes are rare, so serializing them per tenant costs little. Positions and unit heads (B3) take it too, and so do
    /// assignments (B4), and so does the import (B7): two reporting lines changed at once could loop, a head could move away from its unit,
    /// two primary assignments of one user could overlap, and a position could be archived while a user is given it.
    /// </summary>
    /// <remarks>It needs a transaction (<c>Database.BeginTransactionAsync</c>): Postgres releases the lock when the transaction ends.</remarks>
    public static Task LockAsync(this OrganizationDbContext db, TenantId tenant, CancellationToken ct) =>
        db.LockTenantAsync("organization.structure", tenant, ct);

    /// <summary>Whether another active unit of the tenant has <paramref name="code"/>, whatever the case.</summary>
    /// <param name="db">The module's context.</param>
    /// <param name="code">A valid code (<see cref="OrgTextRules.IsValidCode"/>), whose letters are ASCII.</param>
    /// <param name="except">The unit whose own code doesn't count, when it changes its code.</param>
    /// <param name="ct">Cancels the query.</param>
    public static Task<bool> IsCodeTakenAsync(this OrganizationDbContext db, string code, OrgUnitId? except, CancellationToken ct)
    {
        // lower(code), as the unique index on (tenant_id, lower(code)) has it, so the index answers. ASCII letters make it exact.
        // Npgsql translates ToLower() to lower(), and not ToLowerInvariant(), so the analyzers' culture rules don't apply: it never runs in .NET.
        var key = code.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862
        return db.OrgUnits.AnyAsync(
            unit => unit.Status == OrgUnitStatus.Active && unit.Id != except && unit.Code.ToLower() == key, ct);
#pragma warning restore CA1304, CA1311, CA1862
    }

    /// <summary>Whether an active unit has <paramref name="unit"/> as its parent.</summary>
    public static Task<bool> HasActiveSubUnitAsync(this OrganizationDbContext db, OrgUnitId unit, CancellationToken ct) =>
        db.OrgUnits.AnyAsync(child => child.ParentId == unit && child.Status == OrgUnitStatus.Active, ct);

    /// <summary>Whether an active position is in <paramref name="unit"/> (B3).</summary>
    public static Task<bool> HasActivePositionAsync(this OrganizationDbContext db, OrgUnitId unit, CancellationToken ct) =>
        db.Positions.AnyAsync(position => position.UnitId == unit && position.Status == PositionStatus.Active, ct);

    /// <summary>Whether another active position of the tenant has <paramref name="code"/>, whatever the case (B3).</summary>
    /// <param name="db">The module's context.</param>
    /// <param name="code">A valid code (<see cref="OrgTextRules.IsValidCode"/>), whose letters are ASCII.</param>
    /// <param name="except">The position whose own code doesn't count, when it changes its code.</param>
    /// <param name="ct">Cancels the query.</param>
    public static Task<bool> IsPositionCodeTakenAsync(this OrganizationDbContext db, string code, PositionId? except, CancellationToken ct)
    {
        // As IsCodeTakenAsync: lower(code), which the unique index on (tenant_id, lower(code)) answers.
        var key = code.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862
        return db.Positions.AnyAsync(
            position => position.Status == PositionStatus.Active && position.Id != except && position.Code.ToLower() == key, ct);
#pragma warning restore CA1304, CA1311, CA1862
    }

    /// <summary>Whether an active position reports to <paramref name="position"/> (B3).</summary>
    public static Task<bool> HasActiveReportAsync(this OrganizationDbContext db, PositionId position, CancellationToken ct) =>
        db.Positions.AnyAsync(report => report.ReportsToId == position && report.Status == PositionStatus.Active, ct);

    /// <summary>
    /// Whether a user holds <paramref name="position"/> now or later: an assignment that hasn't ended by <paramref name="now"/>
    /// and wasn't withdrawn (B4).
    /// </summary>
    public static Task<bool> HasHolderAsync(this OrganizationDbContext db, PositionId position, DateTimeOffset now, CancellationToken ct) =>
        db.Assignments.AnyAsync(
            assignment => assignment.PositionId == position
                && (assignment.EndsAt == null || (assignment.EndsAt > now && assignment.EndsAt > assignment.StartsAt)),
            ct);

    /// <summary>
    /// <paramref name="user"/>'s assignments that haven't ended by <paramref name="since"/>, tracked, each with its position and unit:
    /// those a new assignment from <paramref name="since"/> may overlap (B4). A user has few, so the query reads them all.
    /// </summary>
    public static async Task<IReadOnlyCollection<HeldPosition>> HeldPositionsAsync(
        this OrganizationDbContext db, UserId user, DateTimeOffset since, CancellationToken ct)
    {
        var held = await (
            from assignment in db.Assignments
            where assignment.UserId == user && (assignment.EndsAt == null || assignment.EndsAt > since)
            join position in db.Positions on assignment.PositionId equals position.Id
            join unit in db.OrgUnits on position.UnitId equals unit.Id
            select new { assignment, position, unit }).ToListAsync(ct);
        return [.. held.Select(row => new HeldPosition(row.assignment, row.position, row.unit))];
    }

    /// <summary>
    /// <paramref name="start"/> and every position above it, by following the reporting lines up: what a position that would report to
    /// <paramref name="start"/> must not be, or the line would loop (B3). One query, whatever the chain's length.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">The tenant, matched as well as row-level security matches it: the statement bypasses EF Core's query filter.</param>
    /// <param name="start">The position to start from.</param>
    /// <param name="ct">Cancels the query.</param>
    public static async Task<IReadOnlyCollection<PositionId>> ReportingChainAsync(
        this OrganizationDbContext db, TenantId tenant, PositionId start, CancellationToken ct)
    {
        // UNION, not UNION ALL: a row met twice ends the walk, so even a loop in the data can't make it run forever.
        var ids = await db.Database.SqlQuery<Guid>(
            $"""
            WITH RECURSIVE chain (id, reports_to_id) AS (
                SELECT id, reports_to_id FROM organization.positions WHERE tenant_id = {tenant.Value} AND id = {start.Value}
                UNION
                SELECT above.id, above.reports_to_id
                FROM organization.positions above JOIN chain ON above.id = chain.reports_to_id
                WHERE above.tenant_id = {tenant.Value}
            )
            SELECT id AS "Value" FROM chain
            """).ToListAsync(ct);
        return ids.Select(PositionId.From).ToHashSet();
    }

    /// <summary>
    /// How many levels of sub-units the unit at <paramref name="unit"/> has under it, archived ones included: 0 without any.
    /// What a move checks against <see cref="OrgUnit.MaxDepth"/>, under the structure lock.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">The tenant, matched as well as row-level security matches it: the statement bypasses EF Core's query filter.</param>
    /// <param name="unit">The unit's stored path.</param>
    /// <param name="ct">Cancels the query.</param>
    public static Task<int> LevelsBelowAsync(this OrganizationDbContext db, TenantId tenant, OrgUnitPath unit, CancellationToken ct) =>
        db.Database.SqlQuery<int>(
            $"""
            SELECT max(nlevel(path)) - nlevel({unit.Value}::ltree) AS "Value"
            FROM organization.org_units
            WHERE tenant_id = {tenant.Value} AND path <@ {unit.Value}::ltree
            """).SingleAsync(ct);

    /// <summary>
    /// Rewrites the paths of the subtree at <paramref name="from"/>, the unit itself included, so that it hangs at <paramref name="to"/>:
    /// one statement, whatever the subtree's size. Run it in the transaction that saves the move: saving the unit's own new path bumps the authz version
    /// (<see cref="AuthzVersioning"/>), which this statement doesn't.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">The tenant, matched as well as row-level security matches it: the statement bypasses EF Core's query filter.</param>
    /// <param name="from">The unit's path before the move.</param>
    /// <param name="to">The unit's path after the move.</param>
    /// <param name="ct">Cancels the statement.</param>
    /// <returns>How many units moved, the unit itself included.</returns>
    public static Task<int> MoveSubtreeAsync(this OrganizationDbContext db, TenantId tenant, OrgUnitPath from, OrgUnitPath to, CancellationToken ct) =>
        // subpath() refuses an offset equal to the path's length, so the unit's own row takes the new path whole.
        db.Database.ExecuteSqlAsync(
            $"""
            UPDATE organization.org_units
            SET path = CASE WHEN path = {from.Value}::ltree THEN {to.Value}::ltree
                            ELSE {to.Value}::ltree || subpath(path, nlevel({from.Value}::ltree)) END
            WHERE tenant_id = {tenant.Value} AND path <@ {from.Value}::ltree
            """,
            ct);
}
