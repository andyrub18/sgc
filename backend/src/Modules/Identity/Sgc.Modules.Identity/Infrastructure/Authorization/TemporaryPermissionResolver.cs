using System.Security.Claims;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Identity.Infrastructure.Authorization;

// PHASE-1: replace with Access module
/// <summary>
/// The Phase 0 permission resolver (task D4), until the Access module resolves roles and their scopes (ADR-0007):
/// <list type="bullet">
/// <item>a user with the Keycloak realm role <c>sgc-admin</c> holds every permission;</item>
/// <item>every signed-in user holds the catalog's EveryUser permissions (ADR-0028), as Access's resolver will (C5), and no other.</item>
/// </list>
/// What a user holds, they hold at Tenant scope: everywhere, every org unit and the top level (C6).
/// </summary>
/// <remarks>
/// <para>The role comes from the ID token's <c>roles</c> claim, kept in the session, so a change in Keycloak counts from the next sign-in.
/// The realm's other roles (<c>default-roles-sgc-dev</c>, <c>offline_access</c>, <c>uma_authorization</c>) grant nothing.</para>
/// <para>Until task C1, every signed-in user held the read permissions (<c>….read</c>) except the audit module's, and <c>identity.me.manage</c>:
/// for the permissions registered then, that was the same set. The reach also leaves out Phase 1's Tenant reads, such as <c>access.roles.read</c>,
/// which only a role gives (project owner, 2026-12-15). A name outside the catalog is no user's but <c>sgc-admin</c>'s.</para>
/// </remarks>
internal sealed class TemporaryPermissionResolver(PermissionCatalog catalog) : IPermissionResolver
{
    /// <summary>The Keycloak realm role that holds every permission in Phase 0 (task D1 gives it to <c>admin@demo.test</c>).</summary>
    internal const string AdminRole = "sgc-admin";

    public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(permission);

        return ValueTask.FromResult(Holds(user, permission));
    }

    /// <inheritdoc />
    /// <remarks><c>sgc-admin</c>'s "every permission" is the whole catalog.</remarks>
    public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        IReadOnlyList<string> held = user.Identity?.IsAuthenticated != true ? []
            : user.IsInRole(AdminRole) ? catalog.Names
            : [.. catalog.Permissions.Where(permission => permission.Reach == PermissionReach.EveryUser).Select(permission => permission.Name)];

        return ValueTask.FromResult(held);
    }

    /// <inheritdoc />
    /// <remarks>No role has a scope in Phase 0: a permission is held at Tenant scope, or not at all.</remarks>
    public ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(permission);

        return ValueTask.FromResult(Holds(user, permission) ? PermissionScope.Tenant : PermissionScope.None);
    }

    private bool Holds(ClaimsPrincipal user, string permission) =>
        user.Identity?.IsAuthenticated == true && (user.IsInRole(AdminRole) || catalog.Find(permission)?.Reach == PermissionReach.EveryUser);
}
