using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Infrastructure.Authorization;

/// <summary>Reads a user's <see cref="EffectiveAssignments"/> (ADR-0007; Phase 1 task C5).</summary>
internal static class EffectiveAssignmentReads
{
    /// <summary>
    /// <paramref name="userId"/>'s effective assignments in the current tenant: their role assignments, and those of the positions they hold,
    /// primary or acting, that haven't ended by <paramref name="now"/>, future ones included, so that the result stays right as time passes.
    /// At most three statements, whatever the number of assignments: the user's positions, the role assignments with their roles, and the scope units' paths.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The authz versions cover all of it: Access's the role assignments and the roles' permissions (C4), Organization's the positions a user holds
    /// and the units' paths (B6). Read both versions before calling this, as <c>IOrganizationQueries</c> says.
    /// </para>
    /// <para>
    /// A role assignment made to a position counts while the user holds the position, so it gives them its role from the later of the two starts to
    /// the earlier of the two ends. A withdrawn role assignment, ended at its start, gives nothing and is left out.
    /// A scope unit keeps its path whatever its status: an archived unit keeps its place in the tree, and an assignment made on it before it was
    /// archived keeps giving its role there (project owner, 2026-12-18).
    /// </para>
    /// </remarks>
    /// <param name="db">The module's context.</param>
    /// <param name="organization">The Organization module's answers.</param>
    /// <param name="userId">The user.</param>
    /// <param name="now">The instant the assignments haven't ended by.</param>
    /// <param name="ct">Cancels the queries.</param>
    public static async Task<EffectiveAssignments> ReadEffectiveAssignmentsAsync(
        this AccessDbContext db, IOrganizationQueries organization, UserId userId, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(organization);

        // The positions the user holds now and later, each with when they hold it.
        var holdings = await organization.FindOpenAssignmentsAsync(userId, ct);
        return await db.ReadEffectiveAssignmentsAsync(organization, userId, holdings, now, ct);
    }

    /// <summary>
    /// As the overload without <paramref name="holdings"/>, from the user's open assignments to positions that the caller read
    /// (<see cref="IOrganizationQueries.FindOpenAssignmentsAsync"/>), and needs too: two statements.
    /// </summary>
    public static async Task<EffectiveAssignments> ReadEffectiveAssignmentsAsync(
        this AccessDbContext db, IOrganizationQueries organization, UserId userId, IReadOnlyList<OpenAssignment> holdings, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(holdings);

        Guid[] positionIds = [.. holdings.Select(holding => holding.PositionId.Value).Distinct()];

        var grants = await (
            from assignment in db.RoleAssignments.AsNoTracking()
            where ((assignment.PrincipalType == PrincipalType.User && assignment.PrincipalId == userId.Value)
                    || (assignment.PrincipalType == PrincipalType.Position && positionIds.Contains(assignment.PrincipalId)))
                && (assignment.ValidTo == null || (assignment.ValidTo > now && assignment.ValidTo != assignment.ValidFrom))
            join role in db.Roles on assignment.RoleId equals role.Id
            orderby assignment.ValidFrom, assignment.Id
            select new
            {
                assignment.Id,
                assignment.PrincipalType,
                assignment.PrincipalId,
                assignment.UnitId,
                assignment.IncludeSubUnits,
                assignment.ValidFrom,
                assignment.ValidTo,
                role.TemplateKey,
                role.Permissions,
            })
            .ToListAsync(ct);

        var units = await organization.FindUnitsAsync([.. grants.Where(grant => grant.UnitId is not null).Select(grant => grant.UnitId!.Value).Distinct()], ct);

        var effective = new List<EffectiveAssignment>();
        foreach (var grant in grants)
        {
            string? scopePath = null;
            if (grant.UnitId is { } unitId)
            {
                // A unit the tenant doesn't have gives nothing. Organization never deletes one, so this only fails closed.
                if (!units.TryGetValue(unitId, out var unit))
                {
                    continue;
                }

                scopePath = unit.Path;
            }

            // Tenant Admin stores no permission: it holds the catalog's, read at each check (ADR-0028). A copy, which no caller can change:
            // the cache hands the same instance to each of the user's requests.
            IReadOnlyList<string>? permissions = grant.TemplateKey == Role.TenantAdminKey ? null : [.. grant.Permissions];
            if (grant.PrincipalType == PrincipalType.User)
            {
                effective.Add(new EffectiveAssignment(permissions, scopePath, grant.IncludeSubUnits, grant.ValidFrom, grant.ValidTo) { Source = grant.Id });
                continue;
            }

            // A position may be held twice by the same user over time, such as an acting stint before a primary one: each counts for its own dates.
            foreach (var holding in holdings.Where(holding => holding.PositionId.Value == grant.PrincipalId))
            {
                if (EffectiveAssignment.ThroughPosition(
                        permissions, scopePath, grant.IncludeSubUnits, grant.ValidFrom, grant.ValidTo, holding.StartsAt, holding.EndsAt) is { } held)
                {
                    effective.Add(held with { Source = grant.Id, Through = holding.Id });
                }
            }
        }

        return new EffectiveAssignments([.. effective.OrderBy(assignment => assignment.From)]);
    }
}
