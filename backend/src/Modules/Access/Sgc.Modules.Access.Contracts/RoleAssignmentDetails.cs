using Sgc.Modules.Organization.Contracts;

namespace Sgc.Modules.Access.Contracts;

/// <summary>
/// What a role assignment gives, to whom, where and from when: the part of it that never changes, as its audit facts carry it, with names at the time.
/// Only its end changes (<c>RoleAssignmentChanged</c>, <c>RoleAssignmentRevoked</c>).
/// </summary>
/// <param name="Role">The role it gives.</param>
/// <param name="Principal">The user or the position it gives the role to.</param>
/// <param name="Unit">The org unit it gives the role on, or <see langword="null"/> at Tenant scope.</param>
/// <param name="IncludeSubUnits">Whether it gives the role on the unit's sub-units too. Always <see langword="false"/> at Tenant scope.</param>
/// <param name="ValidFrom">When it starts giving the role, in UTC.</param>
public sealed record RoleAssignmentDetails(
    RoleReference Role, PrincipalReference Principal, OrgUnitReference? Unit, bool IncludeSubUnits, DateTimeOffset ValidFrom);
