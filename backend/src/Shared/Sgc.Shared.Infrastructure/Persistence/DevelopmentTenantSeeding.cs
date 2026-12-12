using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Telemetry;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// Runs every <see cref="IDevelopmentTenantSeeder"/> while the Host starts, in the Development environment only (Phase 1 task A2):
/// in the order of their registration, each in a scope of its own whose tenant is the development tenant.
/// </summary>
/// <remarks>
/// <para>
/// The tenant is the active one that <c>Tenancy:DefaultTenantSlug</c> names, found as the tenant resolution middleware finds a request's
/// (<see cref="ITenantDirectory"/>), and set through <see cref="TenantContext.Set"/>, as the message middleware sets a message's.
/// The migration service's <see cref="IDevelopmentSeeder"/>s add it, and the Host starts after them.
/// </para>
/// <para>A seeder that fails stops the Host: development data that's half there would show up later, as a stranger failure.</para>
/// </remarks>
internal sealed partial class DevelopmentTenantSeeding(
    IServiceProvider services,
    IEnumerable<IDevelopmentTenantSeed> seeds,
    IHostEnvironment environment,
    IOptions<TenancyOptions> tenancy,
    ILogger<DevelopmentTenantSeeding> logger)
    : IHostedService
{
    private const string SlugSetting = $"{TenancyOptions.SectionName}:{nameof(TenancyOptions.DefaultTenantSlug)}";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var toRun = seeds.ToList();
        if (!environment.IsDevelopment() || toRun.Count == 0)
        {
            return;
        }

        var slug = tenancy.Value.DefaultTenantSlug;
        if (string.IsNullOrWhiteSpace(slug))
        {
            throw new InvalidOperationException($"{SlugSetting} is not configured, so there is no development tenant to seed.");
        }

        var tenantId = await FindTenantAsync(slug, cancellationToken)
            ?? throw new InvalidOperationException(
                $"The development tenant '{slug}' doesn't exist, or isn't active. The migration service's seeders add it: run the migration service in Development first.");

        foreach (var seed in toRun)
        {
            // Outside a request or a message: a span of its own, so that the seeder's queries are recorded and its logs carry the tenant (C7).
            using var span = SgcTelemetry.Source.StartActivity($"Seed {seed.Name}");
            span?.SetTag(TelemetryAttributes.TenantId, tenantId.ToString());

            // A scope per seeder: seeders share no change tracker. The tenant is set before the seeder is built, as for a request.
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
            await seed.SeedAsync(scope.ServiceProvider, cancellationToken);
            LogSeeded(logger, seed.Name, slug);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task<TenantId?> FindTenantAsync(string slug, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().FindBySlugAsync(slug, ct);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development data added by {Seeder} in the tenant {Slug}")]
    private static partial void LogSeeded(ILogger logger, string seeder, string slug);
}
