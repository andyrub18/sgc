using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// The pieces of query that the org chart's reads compose (Phase 1 task B5). Each is an <see cref="IQueryable{T}"/> that a read nests in its own,
/// so that the whole read stays one SQL statement: a filter or a count per row is a subquery, never a query per row.
/// </summary>
internal static class OrgChartQueries
{
    /// <summary>
    /// The assignments that give their position at <paramref name="now"/>: started, and not ended, the end excluded.
    /// A withdrawn one never does, since it ends at its start. A position without any is vacant.
    /// </summary>
    public static IQueryable<Assignment> CurrentAssignments(this OrganizationDbContext db, DateTimeOffset now) =>
        db.Assignments.AsNoTracking().Where(assignment => assignment.StartsAt <= now && (assignment.EndsAt == null || assignment.EndsAt > now));

    /// <summary>The assignments that weren't withdrawn: those a holder had, has or will have (owner's decision, 2026-12-14: reads hide the others).</summary>
    public static IQueryable<Assignment> HeldAssignments(this OrganizationDbContext db) =>
        db.Assignments.AsNoTracking().Where(assignment => assignment.EndsAt == null || assignment.EndsAt != assignment.StartsAt);

    /// <summary>
    /// <paramref name="top"/> and every unit under it, at any depth, archived ones too: <c>path &lt;@</c> the top's path, which the GiST index answers.
    /// Empty when the tenant has no such unit.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">
    /// The tenant, matched as well as row-level security and the query filter match it: the path is read in SQL, where EF Core's filter doesn't reach.
    /// </param>
    /// <param name="top">The unit at the top of the subtree.</param>
    public static IQueryable<OrgUnit> Subtree(this OrganizationDbContext db, TenantId tenant, OrgUnitId top) =>
        // OrgUnitPath is converted to ltree, so LINQ can't reach ltree's operators: the subtree is SQL, and the rest composes on it.
        db.OrgUnits.FromSql(
            $"""
            SELECT * FROM organization.org_units
            WHERE tenant_id = {tenant.Value}
              AND path <@ (SELECT path FROM organization.org_units WHERE tenant_id = {tenant.Value} AND id = {top.Value})
            """).AsNoTracking();

    /// <summary>
    /// The units <paramref name="scope"/> covers (ADR-0007; Phase 1 task C6), archived ones too, as <see cref="PermissionScope.Covers"/> decides it:
    /// every unit for the tenant, none for no scope, otherwise <c>path &lt;@ ANY(@subtrees) OR path = ANY(@units)</c>, which the GiST index answers.
    /// A read nests it to tell, row by row in SQL, what the user may do on each unit.
    /// </summary>
    /// <param name="db">The module's context.</param>
    /// <param name="tenant">The tenant, matched as well as row-level security and the query filter match it, as in <see cref="Subtree"/>.</param>
    /// <param name="scope">Where the user holds a permission.</param>
    public static IQueryable<OrgUnit> UnitsWithin(this OrganizationDbContext db, TenantId tenant, PermissionScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.IsTenantWide)
        {
            return db.OrgUnits.AsNoTracking();
        }

        if (scope.IsNone)
        {
            return db.OrgUnits.AsNoTracking().Where(_ => false);
        }

        string[] subtrees = [.. scope.Subtrees];
        string[] units = [.. scope.Units];
        return db.OrgUnits.FromSql(
            $"""
            SELECT * FROM organization.org_units
            WHERE tenant_id = {tenant.Value}
              AND (path <@ ANY ({subtrees}::ltree[]) OR path = ANY ({units}::ltree[]))
            """).AsNoTracking();
    }
}
