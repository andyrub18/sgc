using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Domain;

/// <summary>The Audit module's expected failures, with their stable codes.</summary>
internal static class AuditErrors
{
    /// <summary>
    /// An entry the request would return can't be read, which no entry the module appended does: it was changed behind the application's back.
    /// Verifying the chain (<c>GET /api/v1/audit/verify</c>) reports it as a broken link.
    /// </summary>
    public static readonly Error EntriesUnreadable =
        Error.Conflict("audit.entries.unreadable", "An entry of the audit log can't be read, so it was changed outside the application. Verify the chain.");
}
