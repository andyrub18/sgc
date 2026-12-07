using System.Diagnostics.CodeAnalysis;

namespace Sgc.Shared.Infrastructure.Tenancy;

/// <summary>How requests are mapped to tenants: the <c>Tenancy</c> configuration section (ADR-0005).</summary>
public sealed class TenancyOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Tenancy";

    /// <summary>How the tenant is found. On-premise is <see cref="TenancyMode.Single"/>.</summary>
    public TenancyMode Mode { get; set; } = TenancyMode.Single;

    /// <summary>The slug of the only tenant, in <see cref="TenancyMode.Single"/> mode (<c>demo</c> in development).</summary>
    public string? DefaultTenantSlug { get; set; }

    /// <summary>The SaaS domain under which each tenant has a subdomain, in <see cref="TenancyMode.Host"/> mode.</summary>
    public string? SaasDomain { get; set; }
}

/// <summary>How requests are mapped to tenants.</summary>
public enum TenancyMode
{
    /// <summary>One tenant, set in configuration (on-premise).</summary>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "The configuration value is Tenancy:Mode=Single (Phase 0 spec, E1).")]
    Single,

    /// <summary>The tenant is the subdomain: <c>{slug}.{SaasDomain}</c> (SaaS). Refused at startup until Phase 5 adds the membership check.</summary>
    Host,
}
