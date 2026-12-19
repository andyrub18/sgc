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

    /// <summary>
    /// The current tenant's default language, as a locale code of <c>Locales.Supported</c> (<c>fr</c>, <c>ht</c> or <c>en</c>): the language of a user
    /// who hasn't picked one, and of the texts SGC writes for the tenant, such as its default roles' names (Phase 1 task C3).
    /// </summary>
    /// <param name="ct">The request's or the message's cancellation token.</param>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    Task<string> GetDefaultLocaleAsync(CancellationToken ct);

    /// <summary>The current tenant's default language and the languages it enables, in one read (Phase 1 task D3: an invitee's language).</summary>
    /// <param name="ct">The request's or the message's cancellation token.</param>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    Task<TenantLocales> GetLocalesAsync(CancellationToken ct);
}
