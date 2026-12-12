namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// What a permission's resources belong to, and so how a user holds it (ADR-0028). A module names it when it registers the permission
/// with <see cref="PermissionAuthorization.AddPermissions"/>: there's no default.
/// </summary>
/// <remarks>
/// It's distinct from a role assignment's scope (the tenant, or an org unit): the reach is fixed in code, the scope is chosen by the tenant.
/// The values start at 1, so that <c>default</c> is no reach.
/// </remarks>
public enum PermissionReach
{
    /// <summary>
    /// Its resources carry an org-unit path. A role assignment gives it in any scope, and the handler then checks the resource against the scope (ADR-0007),
    /// such as <c>organization.structure.manage</c>.
    /// </summary>
    OrgUnit = 1,

    /// <summary>
    /// Its resources belong to no org unit. Only a role assignment at Tenant scope gives it, such as <c>tenancy.branding.manage</c> and <c>audit.read</c>.
    /// </summary>
    Tenant = 2,

    /// <summary>
    /// Its resources are the caller's own, or what every user of the tenant sees. Every signed-in, active user holds it, and no role does,
    /// such as <c>identity.me.manage</c> and <c>tenancy.branding.read</c>.
    /// </summary>
    EveryUser = 3,
}
