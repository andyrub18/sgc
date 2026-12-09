namespace Sgc.Modules.Tenancy.Contracts.Queries;

/// <summary>What other modules ask the Tenancy module, in process (ADR-0002). <c>AddTenancyModule</c> registers it, scoped.</summary>
public interface ITenancyQueries
{
    /// <summary>
    /// The current tenant's branding: the request's or the message's tenant (<c>ITenantContext</c>, ADR-0005), never one the caller names.
    /// <c>tenancy.tenants</c> is global, without row-level security, so a query by id could read any tenant's.
    /// </summary>
    /// <param name="ct">The request's or the message's cancellation token.</param>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    Task<TenantBranding> GetBrandingAsync(CancellationToken ct);
}
