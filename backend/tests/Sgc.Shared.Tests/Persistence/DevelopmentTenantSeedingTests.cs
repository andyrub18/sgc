using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Persistence;

/// <summary>
/// The Host's seeders of the development tenant (Phase 1 task A2): when they run, in which tenant, and in which order.
/// <c>DevelopmentTenantSeedingTests</c> (Sgc.IntegrationTests) runs one in the real Host, on Postgres, with its audit fact.
/// </summary>
public sealed class DevelopmentTenantSeedingTests
{
    private const string DemoSlug = "demo";

    private static readonly TenantId _demoTenant = TenantId.New();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSeeders_RunInTheOrderOfTheirRegistration_EachInAScopeOfItsOwn_InsideTheDevelopmentTenant()
    {
        var log = new SeedLog();
        await using var app = await StartAsync(log, services => services
            .AddDevelopmentTenantSeeder<UsersSeeder>()
            .AddDevelopmentTenantSeeder<RolesSeeder>());

        Assert.Equal([nameof(UsersSeeder), nameof(RolesSeeder)], log.Runs.Select(run => run.Seeder));
        Assert.All(log.Runs, run => Assert.Equal(_demoTenant, run.TenantId));

        // So the second seeder gets neither the first one's change tracker nor anything else it left in its scope.
        Assert.NotSame(log.Runs[0].TenantContext, log.Runs[1].TenantContext);
    }

    [Fact]
    public async Task TheSeeders_RunWhileTheHostStarts_BeforeTheWebServerListens()
    {
        var log = new SeedLog();
        await using var app = await StartAsync(log, services => services.AddDevelopmentTenantSeeder<UsersSeeder>());

        var run = Assert.Single(log.Runs);
        Assert.False(run.HostStarted);
        Assert.False(run.WebServerListening); // so no request can come before the development data is there
        Assert.NotEmpty(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task OutsideDevelopment_NoSeederRuns(string environment)
    {
        var log = new SeedLog();
        await using var app = await StartAsync(log, services => services.AddDevelopmentTenantSeeder<UsersSeeder>(), environment);

        Assert.Empty(log.Runs);
    }

    [Fact]
    public async Task WithoutTheDevelopmentTenant_TheHostDoesntStart()
    {
        var log = new SeedLog();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => StartAsync(log, services => services.AddDevelopmentTenantSeeder<UsersSeeder>(), slug: "elsewhere"));

        Assert.Contains("'elsewhere'", failure.Message, StringComparison.Ordinal);
        Assert.Contains("migration service", failure.Message, StringComparison.Ordinal);
        Assert.Empty(log.Runs);
    }

    [Fact]
    public async Task WithoutTheSlugSetting_TheHostDoesntStart()
    {
        var log = new SeedLog();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => StartAsync(log, services => services.AddDevelopmentTenantSeeder<UsersSeeder>(), slug: null));

        Assert.Contains("Tenancy:DefaultTenantSlug", failure.Message, StringComparison.Ordinal);
        Assert.Empty(log.Runs);
    }

    [Fact]
    public async Task ASeederThatFails_StopsTheHost_AndTheNextOnesDontRun()
    {
        var log = new SeedLog();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(log, services => services
            .AddDevelopmentTenantSeeder<FailingSeeder>()
            .AddDevelopmentTenantSeeder<UsersSeeder>()));

        Assert.Equal(FailingSeeder.Failure, failure.Message);
        Assert.Empty(log.Runs);
    }

    [Fact]
    public void AddDevelopmentTenantSeeder_RegistersEachSeederOnce_AndOneHostedService()
    {
        var services = new ServiceCollection()
            .AddDevelopmentTenantSeeder<UsersSeeder>()
            .AddDevelopmentTenantSeeder<RolesSeeder>()
            .AddDevelopmentTenantSeeder<UsersSeeder>();

        Assert.Single(services, service => service.ServiceType == typeof(IHostedService) && service.ImplementationType == typeof(DevelopmentTenantSeeding));
        Assert.Equal(
            [typeof(DevelopmentTenantSeed<UsersSeeder>), typeof(DevelopmentTenantSeed<RolesSeeder>)],
            services.Where(service => service.ServiceType == typeof(IDevelopmentTenantSeed)).Select(service => service.ImplementationType));
    }

    // A Host with the shared infrastructure and a tenant directory that knows the demo tenant, on Kestrel, as the real Host serves.
    private static async Task<WebApplication> StartAsync(
        SeedLog log, Action<IServiceCollection> addSeeders, string environment = "Development", string? slug = DemoSlug)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection([new($"{TenancyOptions.SectionName}:{nameof(TenancyOptions.DefaultTenantSlug)}", slug)]);
        builder.Services
            .AddSharedInfrastructure()
            .AddSingleton(log)
            .AddScoped<ITenantDirectory, DemoTenantDirectory>()
            .AddOptions<TenancyOptions>()
            .Bind(builder.Configuration.GetSection(TenancyOptions.SectionName));
        addSeeders(builder.Services);

        var app = builder.Build();
        try
        {
            await app.StartAsync(Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private sealed class DemoTenantDirectory : ITenantDirectory
    {
        public ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct) => ValueTask.FromResult(slug == DemoSlug ? _demoTenant : (TenantId?)null);
    }

    private sealed record SeedRun(string Seeder, ITenantContext TenantContext, TenantId? TenantId, bool HostStarted, bool WebServerListening);

    private sealed class SeedLog
    {
        public List<SeedRun> Runs { get; } = [];

        public Task RecordAsync(string seeder, ITenantContext tenantContext, IHostApplicationLifetime lifetime, IServer server)
        {
            Runs.Add(new SeedRun(
                seeder,
                tenantContext,
                tenantContext.HasTenant ? tenantContext.TenantId : null,
                lifetime.ApplicationStarted.IsCancellationRequested,

                // The web server writes its addresses when it starts listening.
                server.Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Count > 0));
            return Task.CompletedTask;
        }
    }

    private sealed class UsersSeeder(SeedLog log, ITenantContext tenantContext, IHostApplicationLifetime lifetime, IServer server) : IDevelopmentTenantSeeder
    {
        public Task SeedAsync(CancellationToken ct) => log.RecordAsync(nameof(UsersSeeder), tenantContext, lifetime, server);
    }

    private sealed class RolesSeeder(SeedLog log, ITenantContext tenantContext, IHostApplicationLifetime lifetime, IServer server) : IDevelopmentTenantSeeder
    {
        public Task SeedAsync(CancellationToken ct) => log.RecordAsync(nameof(RolesSeeder), tenantContext, lifetime, server);
    }

    private sealed class FailingSeeder : IDevelopmentTenantSeeder
    {
        public const string Failure = "The seeder failed.";

        public Task SeedAsync(CancellationToken ct) => throw new InvalidOperationException(Failure);
    }
}
