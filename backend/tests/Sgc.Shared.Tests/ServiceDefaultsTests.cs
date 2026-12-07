using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests;

public sealed class ServiceDefaultsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Task E1: Development validates the services anyway. Production must too, or the scoped tenant leaks across requests.
    [Fact]
    public void AddServiceDefaults_RefusesASingletonThatCapturesTheScopedTenant_InProduction()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.AddServiceDefaults();
        builder.Services.AddTenantContext().AddSingleton<TenantCache>();

        var error = Assert.Throws<AggregateException>(() => builder.Build());

        Assert.Contains(
            error.InnerExceptions,
            inner => inner.Message.Contains($"Cannot consume scoped service '{typeof(TenantContext).FullName}'", StringComparison.Ordinal));
    }

    // Task E1: liveness doesn't depend on the tenant directory (its database), even though the Host resolves the tenant of every other request.
    [Fact]
    public async Task HealthLive_AnswersBeforeTenantResolution()
    {
        var directory = new CountingDirectory();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection([new("Tenancy:DefaultTenantSlug", "demo")]);
        builder.AddServiceDefaults();
        builder.Services.AddErrorHandling().AddTenantResolution(builder.Configuration).AddSingleton<ITenantDirectory>(directory);

        // The Host's pipeline (Program.cs).
        await using var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.MapDefaultEndpoints();
        app.MapGet("/api/v1/anything", () => "reached");
        await app.StartAsync(Ct);
        using var client = new HttpClient
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single()),
        };

        Assert.Equal("Healthy", await client.GetStringAsync(new Uri("/health/live", UriKind.Relative), Ct));
        Assert.Equal(0, directory.Lookups);

        using var response = await client.GetAsync(new Uri("/api/v1/anything", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("tenancy.tenant.not_found", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(1, directory.Lookups);

        await app.StopAsync(Ct);
    }

    private sealed class TenantCache(TenantContext tenant)
    {
        public TenantContext Tenant { get; } = tenant;
    }

    // Knows no tenant, and counts the lookups.
    private sealed class CountingDirectory : ITenantDirectory
    {
        private int _lookups;

        public int Lookups => _lookups;

        public ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct)
        {
            Interlocked.Increment(ref _lookups);
            return ValueTask.FromResult<TenantId?>(null);
        }
    }
}
