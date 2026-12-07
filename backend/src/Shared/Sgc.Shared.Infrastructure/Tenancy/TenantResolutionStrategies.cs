using Microsoft.AspNetCore.Http;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>Finds the slug of the tenant a request is for.</summary>
public interface ITenantResolutionStrategy
{
    /// <summary>Returns the tenant slug, or <see langword="null"/> if the request names no tenant.</summary>
    string? ResolveSlug(HttpContext context);
}

/// <summary><see cref="TenancyMode.Single"/>: every request is for the tenant set in configuration.</summary>
internal sealed class SingleTenantStrategy(string slug) : ITenantResolutionStrategy
{
    public string? ResolveSlug(HttpContext context) => slug;
}

/// <summary>
/// <see cref="TenancyMode.Host"/>: the tenant is the subdomain, <c>{slug}.{saasDomain}</c>. Deeper subdomains name no tenant.
/// Verified custom domains come with SaaS (Phase 5).
/// </summary>
internal sealed class HostTenantStrategy(string saasDomain) : ITenantResolutionStrategy
{
    private readonly string _suffix = "." + saasDomain.Trim('.');

    public string? ResolveSlug(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var host = context.Request.Host.Host.TrimEnd('.');
        if (!host.EndsWith(_suffix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var label = host[..^_suffix.Length];
        return label.Length == 0 || label.Contains('.', StringComparison.Ordinal) ? null : label.ToLowerInvariant();
    }
}
