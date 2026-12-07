namespace Sgc.Modules.Tenancy.Domain;

/// <summary>Whether a tenant is served. Stored by name.</summary>
internal enum TenantStatus
{
    /// <summary>Requests resolve to it.</summary>
    Active,

    /// <summary>
    /// Kept, but not served: its requests get the same 404 as an unknown tenant.
    /// Nothing suspends a tenant yet. The transition comes with the use case that needs it, audited as a lifecycle action (ADR-0014).
    /// </summary>
    Suspended,
}
