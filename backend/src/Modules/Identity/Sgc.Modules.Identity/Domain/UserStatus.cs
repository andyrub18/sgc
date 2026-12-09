namespace Sgc.Modules.Identity.Domain;

/// <summary>Whether a user may sign in to their tenant. Stored by name.</summary>
internal enum UserStatus
{
    /// <summary>Signs in.</summary>
    Active,

    /// <summary>
    /// Kept, with their history, but refused at sign-in (ADR-0006). Nothing deactivates a user yet: the transition comes with the use case
    /// that needs it (Phase 1, users and invitations), audited as a security action (ADR-0014).
    /// </summary>
    Deactivated,
}
