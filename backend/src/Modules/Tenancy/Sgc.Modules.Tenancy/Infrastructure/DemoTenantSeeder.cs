using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Infrastructure;

/// <summary>
/// Adds the tenant that <c>Tenancy:DefaultTenantSlug</c> names to a development database, with demo branding (Phase 0 task E1).
/// The AppHost gives that setting, <c>demo</c>, to both the migration service and the Host, which resolves every request to that tenant.
/// </summary>
/// <remarks>A tenant that already has the slug is kept as it is, whatever its branding or status.</remarks>
internal sealed partial class DemoTenantSeeder(TenancyDbContext db, IConfiguration configuration, ILogger<DemoTenantSeeder> logger) : IDevelopmentSeeder
{
    internal const string SlugSetting = $"{TenancyOptions.SectionName}:{nameof(TenancyOptions.DefaultTenantSlug)}";

    internal const string DisplayName = "Organisation démo";

    // The prototype's accent color: 6.7:1 against white text (WCAG AA asks for 4.5:1).
    internal const string AccentColor = "#1d4ed8";

    public async Task SeedAsync(CancellationToken ct)
    {
        var slug = configuration[SlugSetting];
        if (string.IsNullOrWhiteSpace(slug))
        {
            throw new InvalidOperationException(
                $"{SlugSetting} is not configured, so there is no tenant to seed. The AppHost sets it for the migration service and the Host.");
        }

        if (await db.Tenants.AnyAsync(tenant => tenant.Slug == slug, ct))
        {
            return;
        }

        db.Tenants.Add(Tenant.Create(slug, DisplayName, AccentColor, defaultLocale: Locales.French, enabledLocales: Locales.Supported));
        await db.SaveChangesAsync(ct);
        LogSeeded(logger, slug);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Added the development tenant {Slug}")]
    private static partial void LogSeeded(ILogger logger, string slug);
}
