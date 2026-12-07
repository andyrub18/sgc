using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>The tenant of the current request or message (ADR-0005). Never read a tenant id from request input.</summary>
public interface ITenantContext
{
    /// <summary>Whether a tenant has been set for this scope.</summary>
    bool HasTenant { get; }

    /// <summary>The current tenant.</summary>
    /// <exception cref="InvalidOperationException">No tenant is set: code that needs one fails instead of running unscoped.</exception>
    TenantId TenantId { get; }
}
