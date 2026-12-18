using System.ComponentModel;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Organization.Contracts;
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
    /// Where the assignments give <paramref name="permission"/> at <paramref name="now"/> (ADR-0007; Phase 1 task C6), for a resource check and SQL:
    /// an OrgUnit permission where the assignments in force that give it reach, the whole tenant if one is at Tenant scope;
    /// a Tenant one at Tenant scope or nowhere, as <see cref="Holds"/> says; an EveryUser one everywhere.
    /// </summary>
    public PermissionScope ScopeOf(PermissionDefinition permission, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(permission);
        if (permission.Reach != PermissionReach.OrgUnit)
        {
            return Holds(permission, now) ? PermissionScope.Tenant : PermissionScope.None;
        }

        var giving = Assignments.Where(assignment => assignment.IsCurrentAt(now) && assignment.Gives(permission.Name)).ToList();
        return giving.Any(assignment => assignment.IsTenantWide)
            ? PermissionScope.Tenant
            : PermissionScope.OnUnits(
                giving.Where(assignment => assignment.IncludeSubUnits).Select(assignment => assignment.ScopePath!),
                giving.Where(assignment => !assignment.IncludeSubUnits).Select(assignment => assignment.ScopePath!));
    }

    /// <summary>
    /// Why the user holds <paramref name="permission"/> or not at <paramref name="now"/> (Phase 1 task C8): each assignment in force whose role holds it,
    /// with the reason it gives nothing here, or <see langword="null"/> when it gives it. Here is the endpoint's question when <paramref name="on"/> is
    /// <see langword="null"/>, as <see cref="Holds"/> answers it, and a resource check's on that unit otherwise, as <see cref="ScopeOf"/> covers it:
    /// so one of them gives it exactly when those say the user holds it. An EveryUser permission is in no role (ADR-0028): none is listed.
    /// </summary>
    /// <param name="permission">The permission.</param>
    /// <param name="on">The org unit asked about, for an OrgUnit permission; <see langword="null"/> for the endpoint's question. Ignored for other reaches.</param>
    /// <param name="now">The instant of the question.</param>
    public IReadOnlyList<AssignmentVerdict> Explain(PermissionDefinition permission, OrgUnitResource? on, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(permission);
        if (permission.Reach == PermissionReach.EveryUser)
        {
            return [];
        }

        return
        [
            .. Assignments
                .Where(assignment => assignment.IsCurrentAt(now) && assignment.Gives(permission.Name))
                .Select(assignment => new AssignmentVerdict(assignment, permission.Reach switch
                {
                    PermissionReach.Tenant when !assignment.IsTenantWide => NotGivenReason.TenantScopeRequired,
                    // The tenant's top level is in no unit's scope: only Tenant scope covers it, as the resource check logs it (C6).
                    PermissionReach.OrgUnit when on is not null && !assignment.Scope.Covers(on) =>
                        on.Path is null ? NotGivenReason.TenantScopeRequired : NotGivenReason.OutsideScope,
                    _ => (NotGivenReason?)null,
                })),
        ];
    }

    /// <summary>The permissions of <paramref name="catalog"/> that <see cref="Holds"/> grants at <paramref name="now"/>, in the catalog's ordinal order.</summary>
    public IReadOnlyList<string> HeldPermissions(PermissionCatalog catalog, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return [.. catalog.Permissions.Where(permission => Holds(permission, now)).Select(permission => permission.Name)];
    }
}

/// <summary>One role assignment as it counts for a user: what it gives, its scope, and when it's in force, and where it comes from.</summary>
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
    /// <summary>The role assignment it comes from.</summary>
    public RoleAssignmentId Source { get; init; }

    /// <summary>
    /// For a role assignment made to a position, the user's assignment to that position that it counts through; <see langword="null"/> for one made
    /// to the user directly.
    /// </summary>
    public AssignmentId? Through { get; init; }

    /// <summary>Whether its scope is the tenant.</summary>
    public bool IsTenantWide => ScopePath is null;

    /// <summary>Its scope alone: the tenant, or its unit with or without the unit's sub-units.</summary>
    public PermissionScope Scope =>
        ScopePath is not { } path ? PermissionScope.Tenant
        : IncludeSubUnits ? PermissionScope.OnUnits([path], [])
        : PermissionScope.OnUnits([], [path]);

    /// <summary>Whether it's in force at <paramref name="now"/>: started, and not ended, the end excluded.</summary>
    public bool IsCurrentAt(DateTimeOffset now) => From <= now && (To is null || now < To);

    /// <summary>Whether its role gives <paramref name="permission"/>. Names are compared exactly, case included.</summary>
    public bool Gives(string permission) => Permissions is null || Permissions.Contains(permission, StringComparer.Ordinal);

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

/// <summary>An assignment in force whose role holds a permission, and the reason it gives nothing where the question asks (<see cref="EffectiveAssignments.Explain"/>).</summary>
/// <param name="Assignment">The assignment.</param>
/// <param name="NotGiven">Why it gives nothing there, or <see langword="null"/> when it gives the permission.</param>
internal sealed record AssignmentVerdict(EffectiveAssignment Assignment, NotGivenReason? NotGiven);

/// <summary>Why a role assignment whose role holds a permission gives the user nothing where the question asks (Phase 1 task C8).</summary>
internal enum NotGivenReason
{
    /// <summary>
    /// The assignment is on an org unit, where the question needs Tenant scope: a Tenant-reach permission (ADR-0028), or an OrgUnit one asked on the tenant's top level.
    /// </summary>
    TenantScopeRequired = 1,

    /// <summary>An OrgUnit-reach permission, and the assignment's scope doesn't cover the unit asked about.</summary>
    OutsideScope = 2,

    /// <summary>The user is deactivated, and holds nothing: the reason of an assignment that would give the permission otherwise.</summary>
    UserDeactivated = 3,
}
