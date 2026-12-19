using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Queries;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Tenancy's queries, which the Identity module's invitations ask (Phase 1 task D3), for a test that builds the Identity module alone, without the
/// Tenancy module the Host registers, and never invites anyone: every call fails the test.
/// </summary>
internal sealed class UnusedTenancyQueries : ITenancyQueries
{
    public Task<TenantBranding> GetBrandingAsync(CancellationToken ct) => throw new NotSupportedException("This test doesn't run the Tenancy module.");

    public Task<string> GetDefaultLocaleAsync(CancellationToken ct) => throw new NotSupportedException("This test doesn't run the Tenancy module.");

    public Task<TenantLocales> GetLocalesAsync(CancellationToken ct) => throw new NotSupportedException("This test doesn't run the Tenancy module.");
}
