using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// What the writes to a tenant's org structure need beyond EF Core's tracking: the structure lock, the stored state the rules read,
/// and the statement that moves a subtree (Phase 1 task B2).
/// </summary>
internal static class OrgStructure
{
    /// <summary>
    /// Takes the tenant's structure lock until the transaction ends. Every write to the structure takes it first, before it reads anything,
    /// so that no two of them interleave: two moves that are each fine alone would make a cycle, a unit created under a parent that is moving
    /// would keep the parent's old path, and a unit archived while a sub-unit is created under it would keep an active child.
    /// Org chart writes are rare, so serializing them per tenant costs little. Positions (B3) and the import (B7) take it too.
    /// </summary>
    /// <remarks>It needs a transaction (<c>Database.BeginTransactionAsync</c>): Postgres releases the lock when the transaction ends.</remarks>
    public static async Task LockAsync(this OrganizationDbContext db, TenantId tenant, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The structure lock lasts for a transaction: begin one first.");
        }

        // As the audit chain's lock (AppendAuditFact): one key per tenant, hashed to the 64 bits an advisory lock takes.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"organization.structure:" + tenant}, 0))", ct);
    }

    /// <summary>Whether another active unit of the tenant has <paramref name="code"/>, whatever the case.</summary>
    /// <param name="db">The module's context.</param>
    /// <param name="code">A valid code (<see cref="OrgUnit.IsValidCode"/>), whose letters are ASCII.</param>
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

    /// <summary>
    /// Rewrites the paths of the subtree at <paramref name="from"/>, the unit itself included, so that it hangs at <paramref name="to"/>:
    /// one statement, whatever the subtree's size. Run it in the transaction that saves the move.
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
