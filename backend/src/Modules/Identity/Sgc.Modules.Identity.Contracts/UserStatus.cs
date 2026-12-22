namespace Sgc.Modules.Identity.Contracts;

/// <summary>Where a user stands in their tenant (ADR-0027). Stored by name.</summary>
public enum UserStatus
{
    /// <summary>
    /// Invited (Phase 1 task D3): their account at the identity provider waits for them to choose a password, and they haven't signed in yet.
    /// Their first sign-in makes them <see cref="Active"/> (D4).
    /// They may be given positions and roles, but don't count for last-admin protection (owner's decision, 2026-12-16).
    /// </summary>
    Invited,

    /// <summary>Signs in.</summary>
    Active,

    /// <summary>
    /// Kept, with their history, but refused at sign-in (ADR-0006). Nothing deactivates a user yet: the transition comes with the use case
    /// that needs it (Phase 1 task D5), audited as a security action (ADR-0014).
    /// </summary>
    Deactivated,
}
