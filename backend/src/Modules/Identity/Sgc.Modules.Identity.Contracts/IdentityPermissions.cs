namespace Sgc.Modules.Identity.Contracts;

/// <summary>The Identity module's permissions (ADR-0007).</summary>
public static class IdentityPermissions
{
    /// <summary>
    /// Read and change one's own account: <c>GET /bff/user</c> and <c>PATCH /api/v1/me/preferences</c>.
    /// Every signed-in user holds it, whatever their roles (project owner, 2026-12-08): the endpoints act only on the session's own user.
    /// </summary>
    public const string ManageOwnAccount = "identity.me.manage";
}
