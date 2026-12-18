using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Shared.Tests.Security;

/// <summary>
/// The permission catalog (task D5, ADR-0007): each module registers its permissions with <c>AddPermissions</c>, each with its reach (Phase 1 A1, ADR-0028),
/// and the Host's build refuses an endpoint that requires one outside it (<c>ApiConventionsTests</c> runs the build's check).
/// </summary>
public sealed class PermissionCatalogTests
{
    [Fact]
    public void TheCatalog_HoldsEveryModulesPermissions_InOrdinalOrder()
    {
        // Modules in the order a Host registers them, and authorization between them.
        var services = new ServiceCollection()
            .AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read")
            .AddPermissions(PermissionReach.Tenant, "tenancy.branding.manage")
            .AddPermissionAuthorization<GrantingResolver>()
            .AddPermissions(PermissionReach.EveryUser, "identity.me.manage")
            .AddPermissions(PermissionReach.Tenant, "audit.read")
            .AddPermissions(PermissionReach.OrgUnit, "documents.versions_v2.read", "documents.versions.read");

        var catalog = Catalog(services);

        Assert.Equal(
            ["audit.read", "documents.versions.read", "documents.versions_v2.read", "identity.me.manage", "tenancy.branding.manage", "tenancy.branding.read"],
            catalog.Names);
        Assert.Equal(catalog.Names, catalog.Permissions.Select(permission => permission.Name));
        Assert.Single(services, service => service.ServiceType == typeof(PermissionCatalog));
    }

    [Fact]
    public void TheCatalog_ServesEachPermissionsModuleAndReach()
    {
        var catalog = Catalog(new ServiceCollection()
            .AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read")
            .AddPermissions(PermissionReach.Tenant, "tenancy.branding.manage", "audit.read")
            .AddPermissions(PermissionReach.OrgUnit, "organization.structure.manage"));

        Assert.Equal(
            [
                new PermissionDefinition("audit.read", "audit", PermissionReach.Tenant),
                new PermissionDefinition("organization.structure.manage", "organization", PermissionReach.OrgUnit),
                new PermissionDefinition("tenancy.branding.manage", "tenancy", PermissionReach.Tenant),
                new PermissionDefinition("tenancy.branding.read", "tenancy", PermissionReach.EveryUser),
            ],
            catalog.Permissions);
    }

    [Theory]
    [InlineData("tenancy.branding.read", PermissionReach.EveryUser)]
    [InlineData("tenancy.branding.manage", PermissionReach.Tenant)]
    [InlineData("organization.structure.manage", PermissionReach.OrgUnit)]
    public void Find_ReturnsThePermissionWithItsReach(string permission, PermissionReach reach)
    {
        var catalog = Catalog(new ServiceCollection()
            .AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read")
            .AddPermissions(PermissionReach.Tenant, "tenancy.branding.manage")
            .AddPermissions(PermissionReach.OrgUnit, "organization.structure.manage"));

        Assert.Equal(reach, catalog.Find(permission)?.Reach);
    }

    [Theory]
    [InlineData("Tenancy.Branding.Read")]
    [InlineData("tenancy.branding")]
    [InlineData("tenancy.branding.read.all")]
    public void Find_ComparesNamesExactly(string permission)
    {
        var catalog = Catalog(new ServiceCollection().AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read"));

        Assert.Null(catalog.Find(permission));
    }

    [Theory]
    [InlineData("tenancy.branding.read", true)]
    [InlineData("Tenancy.Branding.Read", false)]
    [InlineData("tenancy.branding", false)]
    [InlineData("tenancy.branding.read.all", false)]
    public void Contains_ComparesNamesExactly(string permission, bool expected)
    {
        var catalog = Catalog(new ServiceCollection().AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read"));

        Assert.Equal(expected, catalog.Contains(permission));
    }

    [Fact]
    public void WithoutRegistrations_TheCatalogIsEmpty()
    {
        var catalog = Catalog(new ServiceCollection().AddPermissionAuthorization<GrantingResolver>());

        Assert.Empty(catalog.Names);
        Assert.Empty(catalog.Permissions);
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

        var exception = Assert.Throws<ArgumentException>(() => services.AddPermissions(PermissionReach.Tenant, "tenancy.branding.read", permission));
        Assert.Equal("permissions", exception.ParamName);
    }

    [Fact]
    public void AddPermissions_RefusesAPermissionAlreadyInTheCatalog()
    {
        // Each permission belongs to one module, which registers it once: a second module registering it is a mistake to see at startup.
        var services = new ServiceCollection().AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read");

        var again = Assert.Throws<InvalidOperationException>(
            () => services.AddPermissions(PermissionReach.EveryUser, "identity.me.manage", "tenancy.branding.read"));
        Assert.Contains("tenancy.branding.read", again.Message, StringComparison.Ordinal);
        var twice = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddPermissions(PermissionReach.Tenant, "audit.read", "audit.read"));
        Assert.Contains("audit.read", twice.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddPermissions_RefusesAPermissionAlreadyInTheCatalog_WithAnotherReach()
    {
        // The first reach would win without a word, and the catalog would hold the name once with a reach that one of the two calls didn't give.
        var services = new ServiceCollection().AddPermissions(PermissionReach.Tenant, "audit.read");

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddPermissions(PermissionReach.OrgUnit, "audit.read"));
        Assert.Contains("audit.read", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    public void AddPermissions_RefusesAReachThatIsntOne(int reach)
    {
        // A literal 0 converts to any enum, so AddPermissions(0, …) compiles: the check is what keeps a registration from having no reach.
        var services = new ServiceCollection();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => services.AddPermissions((PermissionReach)reach, "audit.read"));
        Assert.Equal("reach", exception.ParamName);
        Assert.Empty(services);
    }

    [Fact]
    public void AddPermissions_HasNoOverloadWithoutAReach()
    {
        // ADR-0028: a registration without a reach doesn't compile. A test can't watch the compiler, so it pins the overloads instead.
        var overloads = typeof(PermissionAuthorization).GetMethods()
            .Where(method => method.Name == nameof(PermissionAuthorization.AddPermissions))
            .ToList();

        Assert.NotEmpty(overloads);
        Assert.All(overloads, overload => Assert.Contains(overload.GetParameters(), parameter => parameter.ParameterType == typeof(PermissionReach)));
    }

    [Fact]
    public async Task FindUncataloguedPermissions_FindsTheEndpointsThatRequireAPermissionOutsideTheCatalog()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddPermissions(PermissionReach.OrgUnit, "gadgets.things.read");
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

        public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct) => throw new NotSupportedException();

        public ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => throw new NotSupportedException();
    }
}
