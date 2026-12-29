using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Features.Roles;

/// <summary>A role, as the API returns it.</summary>
/// <param name="Id">The role.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description, which may be empty.</param>
/// <param name="Permissions">
/// The permissions it gives, in the ordinal order of their names. Tenant Admin's are every permission of the catalog but those every user holds,
/// as the catalog is now: none is stored for it (ADR-0028).
/// </param>
/// <param name="TemplateKey">The key of the template it came from, such as <c>tenant_admin</c>, or <see langword="null"/> for a role the tenant created.</param>
/// <param name="IsBuiltIn">Whether it's Tenant Admin: it can be renamed, but not deleted, and its permissions can't be changed.</param>
/// <param name="Version">Another one after each change. A change of the role gives it back (<c>PUT</c>). Opaque to clients.</param>
internal sealed record RoleResponse(
    RoleId Id, string Name, string Description, IReadOnlyList<string> Permissions, string? TemplateKey, bool IsBuiltIn, string Version)
{
    public static RoleResponse From(Role role, string version, IReadOnlyCollection<string> catalog) =>
        new(role.Id, role.Name, role.Description, role.HeldPermissions(catalog), role.TemplateKey, role.IsBuiltIn, version);
}

/// <summary>The permissions a role can hold.</summary>
internal static class RoleCatalog
{
    /// <summary>
    /// The catalog's permissions that a role can hold, in the ordinal order of their names: all but those every user holds (<c>EveryUser</c>),
    /// which no role holds (ADR-0028).
    /// </summary>
    public static IReadOnlyList<string> ForRoles(this PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return [.. catalog.Permissions.Where(permission => permission.Reach != PermissionReach.EveryUser).Select(permission => permission.Name)];
    }
}
