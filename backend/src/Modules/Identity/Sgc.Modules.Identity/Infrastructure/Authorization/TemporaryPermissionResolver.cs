using System.Security.Claims;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Identity.Infrastructure.Authorization;

// PHASE-1: replace with Access module
/// <summary>
/// The Phase 0 permission resolver (task D4), until the Access module resolves roles and their scopes (ADR-0007):
/// <list type="bullet">
/// <item>a user with the Keycloak realm role <c>sgc-admin</c> holds every permission;</item>
/// <item>every signed-in user holds the read permissions (<c>….read</c>), except the audit module's, and <see cref="IdentityPermissions.ManageOwnAccount"/>.</item>
/// </list>
/// </summary>
/// <remarks>
/// The role comes from the ID token's <c>roles</c> claim, kept in the session, so a change in Keycloak counts from the next sign-in.
/// The realm's other roles (<c>default-roles-sgc-dev</c>, <c>offline_access</c>, <c>uma_authorization</c>) grant nothing.
/// </remarks>
internal sealed class TemporaryPermissionResolver : IPermissionResolver
{
    /// <summary>The Keycloak realm role that holds every permission in Phase 0 (task D1 gives it to <c>admin@demo.test</c>).</summary>
    internal const string AdminRole = "sgc-admin";

    private const string ReadAction = ".read";

    // ADR-0007: reading the audit log (audit.read) is the Auditor's own permission, beyond a read-only role, so every signed-in user doesn't get it.
    private const string AuditModule = "audit.";

    public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(permission);

        var granted = user.Identity?.IsAuthenticated == true
            && (user.IsInRole(AdminRole)
                || (permission.EndsWith(ReadAction, StringComparison.Ordinal) && !permission.StartsWith(AuditModule, StringComparison.Ordinal))
                || permission == IdentityPermissions.ManageOwnAccount);

        return ValueTask.FromResult(granted);
    }
}
