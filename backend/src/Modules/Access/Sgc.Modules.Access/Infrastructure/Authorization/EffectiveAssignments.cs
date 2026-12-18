using System.ComponentModel;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Infrastructure.Authorization;

/// <summary>
/// A user's effective assignments (ADR-0007; Phase 1 task C5): the role assignments that give them permissions now or later, made to them directly
/// or to a position they hold, each with what it gives, where, and when. <see cref="AccessPermissionResolver"/> caches it under the tenant's
/// authz versions, and decides from it against the clock, so an assignment that starts or ends at its date needs no write.
/// </summary>
/// <remarks>
/// <para>
/// It decides what role assignments give. EveryUser permissions are every active user's, whatever their assignments (ADR-0028):
/// the resolver gives a user who isn't active no <see cref="EffectiveAssignments"/> at all.
/// </para>
/// <para>
/// It holds values only, so the cache keeps the instance as it is (<see cref="ImmutableObjectAttribute"/>), and a distributed cache would keep it as JSON.
/// </para>
/// </remarks>
/// <param name="Assignments">The assignments, in the order they start.</param>
[ImmutableObject(true)]
internal sealed record EffectiveAssignments(IReadOnlyList<EffectiveAssignment> Assignments)
{
    /// <summary>
    /// Whether the assignments give <paramref name="permission"/> at <paramref name="now"/>, at an endpoint (ADR-0028): an OrgUnit permission
    /// in any scope, a Tenant one at Tenant scope only. An EveryUser permission is always held.
    /// </summary>
    public bool Holds(PermissionDefinition permission, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(permission);
        return permission.Reach switch
        {
            PermissionReach.EveryUser => true,
            PermissionReach.Tenant => Assignments.Any(assignment => assignment.IsTenantWide && assignment.IsCurrentAt(now) && assignment.Gives(permission.Name)),
            PermissionReach.OrgUnit => Assignments.Any(assignment => assignment.IsCurrentAt(now) && assignment.Gives(permission.Name)),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the assignments give <paramref name="permission"/> on the org unit at <paramref name="unitPath"/> at <paramref name="now"/>
    /// (ADR-0007), for a resource check (task C6): an OrgUnit permission needs an assignment whose scope covers the unit. A Tenant permission,
    /// whose resources belong to no unit, needs one at Tenant scope, and an EveryUser one is always held, as at an endpoint.
    /// </summary>
    /// <param name="permission">The permission.</param>
    /// <param name="unitPath">The unit's path, as <c>IOrganizationQueries</c> writes it.</param>
    /// <param name="now">The instant of the check.</param>
    public bool HoldsOn(PermissionDefinition permission, string unitPath, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(permission);
        ArgumentNullException.ThrowIfNull(unitPath);
        return permission.Reach == PermissionReach.OrgUnit
            ? Assignments.Any(assignment => assignment.IsCurrentAt(now) && assignment.Gives(permission.Name) && assignment.Covers(unitPath))
            : Holds(permission, now);
    }

    /// <summary>The permissions of <paramref name="catalog"/> that <see cref="Holds"/> grants at <paramref name="now"/>, in the catalog's ordinal order.</summary>
    public IReadOnlyList<string> HeldPermissions(PermissionCatalog catalog, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return [.. catalog.Permissions.Where(permission => Holds(permission, now)).Select(permission => permission.Name)];
    }
}

/// <summary>One role assignment as it counts for a user: what it gives, its scope, and when it's in force.</summary>
/// <param name="Permissions">
/// The permissions its role gives, or <see langword="null"/> for Tenant Admin, which holds every permission of the catalog (ADR-0028): read from the
/// catalog at each check, never cached, so a permission a deployment adds is Tenant Admin's at once.
/// </param>
/// <param name="ScopePath">Its scope unit's path, or <see langword="null"/> at Tenant scope.</param>
/// <param name="IncludeSubUnits">Whether its scope covers the unit's sub-units too.</param>
/// <param name="From">When it starts giving them, included.</param>
/// <param name="To">When it stops, excluded, or <see langword="null"/> for no end.</param>
[ImmutableObject(true)]
internal sealed record EffectiveAssignment(IReadOnlyList<string>? Permissions, string? ScopePath, bool IncludeSubUnits, DateTimeOffset From, DateTimeOffset? To)
{
    /// <summary>Whether its scope is the tenant.</summary>
    public bool IsTenantWide => ScopePath is null;

    /// <summary>Whether it's in force at <paramref name="now"/>: started, and not ended, the end excluded.</summary>
    public bool IsCurrentAt(DateTimeOffset now) => From <= now && (To is null || now < To);

    /// <summary>Whether its role gives <paramref name="permission"/>. Names are compared exactly, case included.</summary>
    public bool Gives(string permission) => Permissions is null || Permissions.Contains(permission, StringComparer.Ordinal);

    /// <summary>
    /// Whether its scope covers the unit at <paramref name="unitPath"/>: the tenant covers every unit, a unit itself, and its sub-units when
    /// <see cref="IncludeSubUnits"/>. A unit lies within another when its path starts with the other's followed by a dot (<c>IOrganizationQueries</c>).
    /// </summary>
    public bool Covers(string unitPath) =>
        ScopePath is null
        || string.Equals(unitPath, ScopePath, StringComparison.Ordinal)
        || (IncludeSubUnits
            && unitPath.Length > ScopePath.Length
            && unitPath[ScopePath.Length] == '.'
            && unitPath.StartsWith(ScopePath, StringComparison.Ordinal));

    /// <summary>
    /// What a role assignment made to a position gives one of its holders: the role's permissions while both run, from the later start to the
    /// earlier end, or <see langword="null"/> when the two never overlap.
    /// </summary>
    /// <param name="permissions">The role's permissions, <see langword="null"/> for Tenant Admin.</param>
    /// <param name="scopePath">The role assignment's scope unit's path, or <see langword="null"/> at Tenant scope.</param>
    /// <param name="includeSubUnits">Whether that scope covers the unit's sub-units.</param>
    /// <param name="validFrom">When the role assignment starts.</param>
    /// <param name="validTo">When it ends, or <see langword="null"/>.</param>
    /// <param name="holdsFrom">When the user starts holding the position.</param>
    /// <param name="holdsTo">When they stop, or <see langword="null"/>.</param>
    public static EffectiveAssignment? ThroughPosition(
        IReadOnlyList<string>? permissions,
        string? scopePath,
        bool includeSubUnits,
        DateTimeOffset validFrom,
        DateTimeOffset? validTo,
        DateTimeOffset holdsFrom,
        DateTimeOffset? holdsTo)
    {
        var from = validFrom > holdsFrom ? validFrom : holdsFrom;
        var to = validTo is null ? holdsTo
            : holdsTo is null ? validTo
            : validTo < holdsTo ? validTo : holdsTo;

        return to is { } end && end <= from ? null : new EffectiveAssignment(permissions, scopePath, includeSubUnits, from, to);
    }
}
