using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Domain;

/// <summary>The Tenancy module's expected failures and validation codes. The web app has an FR/HT/EN message for each code.</summary>
/// <remarks>
/// <c>tenancy.tenant.not_found</c>, the answer to a request without an active tenant, belongs to the tenant resolution middleware (Shared.Infrastructure).
/// </remarks>
internal static class TenancyErrors
{
    /// <summary>
    /// Another save changed the branding between the moment this one read it and the moment it wrote it. Nothing was saved:
    /// the user loads the branding again and decides.
    /// </summary>
    public static readonly Error BrandingChangedConcurrently =
        Error.Conflict("tenancy.branding.concurrent_change", "The branding changed while this change was being saved. Nothing was saved.");

    /// <summary>Neither white nor near-black text on the accent color reaches a contrast of 4.5:1 (<see cref="AccentColorRule"/>).</summary>
    public const string AccentColorLowContrast = "tenancy.branding.accent_color_low_contrast";
}
