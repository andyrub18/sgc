namespace Sgc.Modules.Tenancy.Contracts;

/// <summary>A tenant's branding at one moment: what the UI shows. In <c>TenantBrandingChanged</c>, and from <see cref="Queries.ITenancyQueries"/>.</summary>
/// <param name="DisplayName">The organization's name.</param>
/// <param name="AccentColor">The UI's accent color, lowercase <c>#rrggbb</c>.</param>
public sealed record TenantBranding(string DisplayName, string AccentColor);
