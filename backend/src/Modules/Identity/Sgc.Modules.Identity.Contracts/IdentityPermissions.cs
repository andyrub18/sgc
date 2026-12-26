namespace Sgc.Modules.Identity.Contracts;

/// <summary>The Identity module's permissions (ADR-0007).</summary>
public static class IdentityPermissions
{
    /// <summary>
    /// Read and change one's own account: <c>GET /bff/user</c> and <c>PATCH /api/v1/me/preferences</c>.
    /// Every signed-in user holds it, whatever their roles (project owner, 2026-12-08): the endpoints act only on the session's own user.
    /// </summary>
    public const string ManageOwnAccount = "identity.me.manage";

    /// <summary>
    /// Invite users, send an invitation again (Phase 1 task D3), and deactivate and reactivate them (D5). Users belong to no org unit,
    /// so only a role assignment at Tenant scope gives it (ADR-0028).
    /// </summary>
    public const string ManageUsers = "identity.users.manage";

    /// <summary>
    /// List the tenant's users with their status and their positions, and read one with their last sign-in (Phase 1 task D6). Tenant reach, as
    /// <see cref="ManageUsers"/>, which doesn't include it. The Auditor template has it.
    /// </summary>
    public const string ReadUsers = "identity.users.read";

    /// <summary>
    /// Find a user who isn't deactivated by a part of their name or address, for the pickers (Phase 1 task D6). Every signed-in user holds it,
    /// whatever their roles (project owner, 2026-12-12): it gives their name and address, and nothing else.
    /// </summary>
    public const string LookUpUsers = "identity.users.lookup";
}
