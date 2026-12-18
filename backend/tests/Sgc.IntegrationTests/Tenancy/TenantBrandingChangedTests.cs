using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Identity;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Modules.Tenancy.Infrastructure;

namespace Sgc.IntegrationTests.Tenancy;

/// <summary>
/// <c>TenantBrandingChanged</c> (task E3): a change of the branding publishes it through the outbox, with the change, in the tenant it concerns,
/// for the audit log (ADR-0010, ADR-0014). A recording handler runs beside the audit module's, whose entries <c>AuditFactTests</c> checks (F2b).
/// </summary>
public sealed class TenantBrandingChangedTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Path = "/api/v1/tenant/branding";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Put_PublishesTheChange_WithWhoWhenAndTheBrandingBeforeAndAfter_InTheRequestsTenant()
    {
        // The Host's clock runs three days ahead, so a time read from the system clock instead of TimeProvider would show.
        var clock = new TestClock();
        clock.Advance(TimeSpan.FromDays(3));
        await using var host = await ApiHost.StartAsync(
            roles, new ApiHostOptions { RecordEvents = true, ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        var admin = TestUser.Admin();
        var before = clock.GetUtcNow();

        await host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(HttpMethod.Put, Path, admin, new { displayName = "  Banque Acme ", accentColor = "#F59E0B" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });

        var (handled, tenant, _) = Assert.Single(host.Events.Handled);
        var changed = Assert.IsType<TenantBrandingChanged>(handled);
        Assert.Equal(host.TenantId, tenant);
        Assert.Equal(host.TenantId, changed.TenantId);
        Assert.Equal(new TenantBranding("Organisation démo", "#1d4ed8"), changed.Before);
        Assert.Equal(new TenantBranding("Banque Acme", "#f59e0b"), changed.After);
        Assert.Equal(host.AdminId, changed.ChangedBy);
        Assert.InRange(changed.OccurredAt, before, clock.GetUtcNow());
    }

    // ADR-0022: the handler sees where the request came from, which the audit log records (F2b).
    [Fact]
    public async Task Put_PublishesTheChange_WithTheRequestsOrigin()
    {
        // The Host's spans are recorded, as OpenTelemetry records them (C7), so the request's span continues the trace the client sent.
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { RecordEvents = true });
        const string trace = "4bf92f3577b34da6a3ce929d0e0e4736";
        const string userAgent = "Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0";

        await host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(
                HttpMethod.Put,
                Path,
                TestUser.Admin(),
                new { displayName = "Banque Acme", accentColor = "#f59e0b" },
                headers: headers =>
                {
                    headers.UserAgent.ParseAdd(userAgent);
                    headers.Add("traceparent", $"00-{trace}-00f067aa0ba902b7-01");
                });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });

        var (_, _, origin) = Assert.Single(host.Events.Handled);
        Assert.Equal(new HandledOrigin("127.0.0.1", userAgent, trace), origin);
    }

    [Fact]
    public async Task Put_OnAnotherTenantsHost_PublishesInThatTenant()
    {
        // Two Hosts on one database, each resolving every request to its own tenant: the event goes out in the tenant it's about.
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme", RecordEvents = true });
        Assert.NotEqual(demo.TenantId, acme.TenantId);

        await acme.TrackAsync(async () =>
        {
            using var response = await acme.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });

        var (handled, tenant, _) = Assert.Single(acme.Events.Handled);
        Assert.Equal(acme.TenantId, tenant);
        Assert.Equal(acme.TenantId, Assert.IsType<TenantBrandingChanged>(handled).TenantId);
    }

    [Fact]
    public async Task Put_WithTheCurrentValues_PublishesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { RecordEvents = true });

        await host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = " Organisation démo ", accentColor = "#1D4ED8" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });

        Assert.Empty(host.Events.Handled);
    }

    [Fact]
    public async Task Put_ThatIsRefused_PublishesNothing()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions
        {
            Database = database,
            RecordEvents = true,
            ConfigureServices = services => services.ConfigureDbContext<TenancyDbContext>(
                options => options.AddInterceptors(new ConcurrentBrandingChange(database.Superuser))),
        });

        await host.TrackAsync(async () =>
        {
            // Overtaken by another save: 409, and the event goes nowhere, since the change it describes wasn't saved.
            using var conflict = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

            // Without the permission, and invalid: refused before the domain.
            using var forbidden = await host.SendAsync(HttpMethod.Put, Path, TestUser.Reader(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            using var invalid = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#777777" });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        });

        Assert.Empty(host.Events.Handled);
    }

    /// <summary>Changes the branding on another connection just before the request's own save writes it.</summary>
    private sealed class ConcurrentBrandingChange(string connectionString) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await PostgresFixture.ExecuteAsync(connectionString, "UPDATE tenancy.tenants SET display_name = 'Changé entre-temps'", cancellationToken);
            return result;
        }
    }
}
