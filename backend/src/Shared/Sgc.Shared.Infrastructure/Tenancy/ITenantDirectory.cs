using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>Finds tenants by slug for the resolution middleware. The Tenancy module implements it (Phase 0 task E1).</summary>
public interface ITenantDirectory
{
    /// <summary>Returns the id of the active tenant with this slug, or <see langword="null"/> if there is none.</summary>
    ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct);
}
