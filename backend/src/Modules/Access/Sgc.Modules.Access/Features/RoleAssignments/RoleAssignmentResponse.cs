using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.Roles;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Features.RoleAssignments;

/// <summary>A role assignment, as the API returns it (Phase 1 task C4).</summary>
/// <param name="Id">The role assignment.</param>
/// <param name="Role">The role it gives, with its current name.</param>
/// <param name="Principal">The user or the position it gives the role to, as it is now.</param>
/// <param name="Unit">The org unit it gives the role on, with its current code and name, or <see langword="null"/> at Tenant scope.</param>
/// <param name="IncludeSubUnits">Whether it gives the role on the unit's sub-units too. Always <see langword="false"/> at Tenant scope.</param>
/// <param name="ValidFrom">When it starts giving the role, in UTC.</param>
/// <param name="ValidTo">When it stops, excluded, in UTC, or <see langword="null"/> when it has no end.</param>
/// <param name="State">Where it stands now: future, current, past, or withdrawn (revoked before it started).</param>
/// <param name="IneffectivePermissions">
/// On an org unit, the role's permissions of Tenant reach, in the ordinal order of their names: they give nothing there, and the UI says so (ADR-0028).
/// Empty at Tenant scope.
/// </param>
internal sealed record RoleAssignmentResponse(
    RoleAssignmentId Id,
    RoleReference Role,
    RoleAssignmentPrincipal Principal,
    OrgUnitReference? Unit,
    bool IncludeSubUnits,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    RoleAssignmentState State,
    IReadOnlyList<string> IneffectivePermissions)
{
    public static RoleAssignmentResponse From(
        RoleAssignment assignment, Role role, RoleAssignmentPrincipal principal, OrgUnitReference? unit, PermissionCatalog catalog, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(principal);
        var details = assignment.Details(role, principal.ToReference(), unit);
        return new(
            assignment.Id,
            details.Role,
            principal,
            details.Unit,
            details.IncludeSubUnits,
            details.ValidFrom,
            assignment.ValidTo,
            RoleAssignment.StateAt(assignment.ValidFrom, assignment.ValidTo, now),
            unit is null ? [] : IneffectiveOnAUnit(role, catalog));
    }

    /// <summary>The permissions of <paramref name="role"/> that give nothing on an org unit: those of Tenant reach (ADR-0028).</summary>
    public static IReadOnlyList<string> IneffectiveOnAUnit(Role role, PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(catalog);

        // A stored permission that a later release removed from the catalog gives nothing anywhere, and isn't listed.
        return [.. role.HeldPermissions(catalog.ForRoles()).Where(permission => catalog.Find(permission)?.Reach == PermissionReach.Tenant)];
    }
}

/// <summary>A role assignment's user or position, as it is now (Phase 1 task E10).</summary>
/// <param name="Type">Whether it's a user or a position.</param>
/// <param name="Id">The user's id or the position's.</param>
/// <param name="Name">The user's display name or the position's title.</param>
/// <param name="Code">The position's code, or <see langword="null"/> for a user.</param>
/// <param name="Unit">
/// The org unit of the position, which tells it from another of the same title, or <see langword="null"/> for a user. The unit the role is given on
/// is the assignment's own.
/// </param>
/// <param name="IsInactive">
/// Whether the user is deactivated or the position archived: the role assignment stays, and gives nothing to anyone meanwhile.
/// </param>
internal sealed record RoleAssignmentPrincipal(PrincipalType Type, Guid Id, string Name, string? Code, OrgUnitReference? Unit, bool IsInactive)
{
    /// <summary>A user of the tenant.</summary>
    public static RoleAssignmentPrincipal From(UserSummary user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(PrincipalType.User, user.Id.Value, user.DisplayName, Code: null, Unit: null, user.IsDeactivated);
    }

    /// <summary>A position of the tenant.</summary>
    public static RoleAssignmentPrincipal From(PositionSummary position)
    {
        ArgumentNullException.ThrowIfNull(position);
        return new(PrincipalType.Position, position.Id.Value, position.Title, position.Code, position.Unit, position.IsArchived);
    }

    /// <summary>What the domain and the audit facts name it by.</summary>
    public PrincipalReference ToReference() => new(Type, Id, Name, Code);
}

/// <summary>
/// The current names of role assignments' principals and units, from the Identity and Organization modules: one query per module and kind
/// for a whole page, rather than one per assignment.
/// </summary>
internal sealed class RoleAssignmentNames
{
    private readonly IReadOnlyDictionary<UserId, UserSummary> _users;
    private readonly IReadOnlyDictionary<PositionId, PositionSummary> _positions;
    private readonly IReadOnlyDictionary<OrgUnitId, OrgUnitSummary> _units;

    private RoleAssignmentNames(
        IReadOnlyDictionary<UserId, UserSummary> users,
        IReadOnlyDictionary<PositionId, PositionSummary> positions,
        IReadOnlyDictionary<OrgUnitId, OrgUnitSummary> units) =>
        (_users, _positions, _units) = (users, positions, units);

    /// <summary>Reads the names of <paramref name="assignments"/>' principals and units.</summary>
    public static async Task<RoleAssignmentNames> ReadAsync(
        IReadOnlyCollection<RoleAssignment> assignments, IIdentityQueries identity, IOrganizationQueries organization, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(organization);

        var users = await identity.FindUsersAsync(
            [.. assignments.Where(assignment => assignment.PrincipalType == PrincipalType.User).Select(assignment => UserId.From(assignment.PrincipalId))], ct);
        var positions = await organization.FindPositionsAsync(
            [.. assignments.Where(assignment => assignment.PrincipalType == PrincipalType.Position).Select(assignment => PositionId.From(assignment.PrincipalId))],
            ct);
        var units = await organization.FindUnitsAsync([.. assignments.Select(assignment => assignment.UnitId).OfType<OrgUnitId>()], ct);
        return new RoleAssignmentNames(users, positions, units);
    }

    /// <summary>
    /// The assignment's principal, as it is now. Users, positions and units are never deleted, so the names are there;
    /// the id stands in for one rather than keep the assignment from being read.
    /// </summary>
    public RoleAssignmentPrincipal Principal(RoleAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        var id = assignment.PrincipalId;
        return assignment.PrincipalType switch
        {
            PrincipalType.User when _users.GetValueOrDefault(UserId.From(id)) is { } user => RoleAssignmentPrincipal.From(user),
            PrincipalType.Position when _positions.GetValueOrDefault(PositionId.From(id)) is { } position => RoleAssignmentPrincipal.From(position),
            var type => new(type, id, id.ToString(), Code: null, Unit: null, IsInactive: false),
        };
    }

    /// <summary>The unit of a position among the assignments' principals, with its current code and name, or <see langword="null"/> when it isn't one.</summary>
    public OrgUnitReference? PositionUnit(PositionId position) => _positions.GetValueOrDefault(position)?.Unit;

    /// <summary>The assignment's unit, with its current code and name, or <see langword="null"/> at Tenant scope.</summary>
    public OrgUnitReference? Unit(RoleAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        return assignment.UnitId is not { } id ? null
            : _units.GetValueOrDefault(id) is { } unit ? new OrgUnitReference(id, unit.Code, unit.Name)
            : new OrgUnitReference(id, id.ToString(), id.ToString());
    }
}
