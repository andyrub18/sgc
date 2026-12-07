using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>
/// The scoped <see cref="ITenantContext"/>, its only implementation (an architecture test checks it). Only this assembly
/// sets the tenant, once per scope: the resolution middleware for a request, later the messaging pipeline for a message
/// and a tenant scope for background jobs. A design-time DbContext factory passes a new instance, which has no tenant.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    private TenantId? _tenantId;

    /// <inheritdoc />
    public bool HasTenant => _tenantId.HasValue;

    /// <inheritdoc />
    public TenantId TenantId => _tenantId ?? throw new InvalidOperationException("No tenant is set for this scope.");

    /// <summary>Sets the tenant of this scope.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tenantId"/> is empty (<c>default</c>).</exception>
    /// <exception cref="InvalidOperationException">Another tenant is already set: a scope never changes tenant.</exception>
    internal void Set(TenantId tenantId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId.Value, Guid.Empty, nameof(tenantId));
        if (_tenantId is { } current && current != tenantId)
        {
            throw new InvalidOperationException("This scope already belongs to another tenant.");
        }

        _tenantId = tenantId;
    }
}
