using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Shared.Tests.Security;

/// <summary>
/// The permission catalog (task D5, ADR-0007): each module registers its permissions with <c>AddPermissions</c>, and the Host's build refuses
/// an endpoint that requires one outside it (<c>ApiConventionsTests</c> runs the build's check).
/// </summary>
public sealed class PermissionCatalogTests
{
    [Fact]
    public void TheCatalog_HoldsEveryModulesPermissions_InOrdinalOrder()
    {
        // Two modules, in the order a Host registers them, and authorization between them.
        var services = new ServiceCollection()
            .AddPermissions("tenancy.branding.read", "tenancy.branding.manage")
            .AddPermissionAuthorization<GrantingResolver>()
            .AddPermissions("identity.me.manage", "audit.read", "documents.versions_v2.read", "documents.versions.read");

        var catalog = Catalog(services);

        Assert.Equal(
            ["audit.read", "documents.versions.read", "documents.versions_v2.read", "identity.me.manage", "tenancy.branding.manage", "tenancy.branding.read"],
            catalog.Names);
        Assert.Single(services, service => service.ServiceType == typeof(PermissionCatalog));
    }

    [Theory]
    [InlineData("tenancy.branding.read", true)]
    [InlineData("Tenancy.Branding.Read", false)]
    [InlineData("tenancy.branding", false)]
    [InlineData("tenancy.branding.read.all", false)]
    public void Contains_ComparesNamesExactly(string permission, bool expected)
    {
        var catalog = Catalog(new ServiceCollection().AddPermissions("tenancy.branding.read"));

        Assert.Equal(expected, catalog.Contains(permission));
    }

    [Fact]
    public void WithoutRegistrations_TheCatalogIsEmpty()
    {
        var catalog = Catalog(new ServiceCollection().AddPermissionAuthorization<GrantingResolver>());

        Assert.Empty(catalog.Names);
    }

    [Theory]
    [InlineData("")]
    [InlineData("tenancy")]
    [InlineData("Tenancy.branding.manage")]
    [InlineData("tenancy..manage")]
    [InlineData("tenancy.branding manage")]
    public void AddPermissions_RefusesWhatIsntAPermission(string permission)
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<ArgumentException>(() => services.AddPermissions("tenancy.branding.read", permission));
        Assert.Equal("permissions", exception.ParamName);
    }

    [Fact]
    public void AddPermissions_RefusesAPermissionAlreadyInTheCatalog()
    {
        // Each permission belongs to one module, which registers it once: a second module registering it is a mistake to see at startup.
        var services = new ServiceCollection().AddPermissions("tenancy.branding.read");

        var again = Assert.Throws<InvalidOperationException>(() => services.AddPermissions("identity.me.manage", "tenancy.branding.read"));
        Assert.Contains("tenancy.branding.read", again.Message, StringComparison.Ordinal);
        var twice = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddPermissions("audit.read", "audit.read"));
        Assert.Contains("audit.read", twice.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindUncataloguedPermissions_FindsTheEndpointsThatRequireAPermissionOutsideTheCatalog()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddPermissions("gadgets.things.read");
        await using var app = builder.Build();
        app.MapGet("/known", () => "in the catalog").RequirePermission("gadgets.things.read").WithDisplayName("Known");
        app.MapGet("/misspelled", () => "a typo").RequirePermission("gadgets.thing.read").WithDisplayName("Misspelled");
        var group = app.MapGroup("/unregistered").RequirePermission("widgets.things.manage");
        group.MapGet("/", () => "a module that forgot AddPermissions").WithDisplayName("Unregistered");
        app.MapGet("/signed-in", () => "no permission").RequireAuthorization().WithDisplayName("SignedIn");
        app.MapGet("/anonymous", () => "anyone").AllowAnonymous().WithDisplayName("Anonymous");

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints);

        Assert.Equal(
            ["Misspelled: gadgets.thing.read", "Unregistered: widgets.things.manage"],
            PermissionAuthorization.FindUncataloguedPermissions(endpoints, app.Services.GetRequiredService<PermissionCatalog>()));
    }

    private static PermissionCatalog Catalog(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<PermissionCatalog>();
    }

    private sealed class GrantingResolver : IPermissionResolver
    {
        public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => ValueTask.FromResult(true);
    }
}
