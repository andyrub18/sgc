using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// ADR-0007 (tasks D2, D4, I2): every endpoint of the real Host requires a permission, except those on the allow-list below.
/// <c>AllowAnonymous()</c> counts as having none, whatever else the endpoint requires, so a new one needs its entry and its reason.
/// </summary>
/// <remarks>
/// Read in Development, where the Host maps the most endpoints: Production maps neither the OpenAPI document nor Scalar (C6).
/// And with an SPA in the web root, as in the image: a build with one lists its files, which the Host then serves (I6).
/// </remarks>
public sealed class EndpointAuthorizationTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    // The endpoints without a permission, by "METHODS /route", with the reason for each. Two answers without a permission come from middlewares
    // rather than endpoints, so they aren't listed: the OpenID Connect callbacks, which the authentication middleware answers (D2),
    // and the SPA's pages, which get its index.html alone (UseWebApp, I6).
    private static readonly Dictionary<string, string> _withoutPermission = new(StringComparer.Ordinal)
    {
        ["* /health/live"] = "liveness, for the orchestrator: the process alone, before tenant resolution (C7)",
        ["* /health/ready"] = "readiness, for the orchestrator: the database (C7)",
        ["GET /bff/login"] = "a navigation that starts sign-in, before any session (ADR-0007)",
        ["POST /bff/logout"] = "anonymous, so that a browser whose session already ended still gets /; it requires X-CSRF (D2)",
        ["GET /openapi/{documentName}.json"] = "the OpenAPI document, outside Production (C6)",
    };

    // Scalar's API reference and the assets it serves itself, in Development (C6). By prefix: a new version of Scalar may serve other files.
    private const string ScalarPrefix = "GET /scalar/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The SPA's files, one endpoint each, that MapStaticAssets maps from the list the publish writes (I6, ADR-0024): public, the same for everyone,
    // and loaded before signing in. Never under /api or /bff, which aren't the SPA's, nor under /_content, where MapStaticAssets serves
    // a package's own files: those need an entry of their own. A build without a web root lists none, so the Host that this test starts
    // has them only where someone built it with an SPA in its wwwroot.
    private static bool IsAFileOfTheSpa(HostEndpoint endpoint) =>
        endpoint.ServesABuiltFile && endpoint.Route.Split('/')[1].ToUpperInvariant() is not ("API" or "BFF" or "_CONTENT");

    [Fact]
    public async Task EveryEndpoint_RequiresAPermission_UnlessItIsAllowListed()
    {
        using var webRoot = new TestWebRoot();
        await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions { WebRoot = webRoot.Path });
        var endpoints = HostEndpoints.Of(host);
        Assert.Contains(endpoints, endpoint => endpoint.Key == "PUT /api/v1/tenant/branding" && endpoint.RequiresPermission);

        var withoutPermission = endpoints
            .Where(endpoint => (endpoint.AllowsAnonymous || !endpoint.RequiresPermission) && !IsAFileOfTheSpa(endpoint))
            .Select(endpoint => endpoint.Key)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains(withoutPermission, key => key.StartsWith(ScalarPrefix, StringComparison.Ordinal)); // the prefix is still needed
        withoutPermission.RemoveWhere(key => key.StartsWith(ScalarPrefix, StringComparison.Ordinal));

        Assert.True(
            withoutPermission.SetEquals(_withoutPermission.Keys),
            "Every endpoint requires a permission (RequirePermission, ADR-0007), and AllowAnonymous() needs an entry in this test's list, with its reason. "
            + "Without a permission:" + Environment.NewLine + string.Join(Environment.NewLine, withoutPermission.Except(_withoutPermission.Keys).Order())
            + Environment.NewLine + "Listed, but not found or now with a permission (remove it from the list):" + Environment.NewLine
            + string.Join(Environment.NewLine, _withoutPermission.Keys.Except(withoutPermission).Order()));
    }

    [Fact]
    public void AFileOfTheSpa_IsOneThatTheBuildListed_OutsideApiBffAndPackages()
    {
        var endpoints = HostEndpoints.From(
        [
            FileEndpoint("assets/index-0a1b2c3d.js", listedByTheBuild: true),
            FileEndpoint("theme-init.js", listedByTheBuild: true),
            FileEndpoint("api/v1/tenant.js", listedByTheBuild: true),
            FileEndpoint("BFF/user.js", listedByTheBuild: true),
            FileEndpoint("_content/Some.Package/reference.js", listedByTheBuild: true),
            FileEndpoint("assets/other-0a1b2c3d.js", listedByTheBuild: false),
        ]);

        Assert.Equal(["/assets/index-0a1b2c3d.js", "/theme-init.js"], endpoints.Where(IsAFileOfTheSpa).Select(endpoint => endpoint.Route));
    }

    // C4: an endpoint whose request has validators runs them. The Host's build checks it too (TryWriteApiDocumentAsync); here, on the running Host.
    [Fact]
    public async Task EveryEndpoint_RunsItsRequestValidators()
    {
        await using var host = await HostFactory.StartAsync(roles);
        var endpoints = host.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        Assert.NotEmpty(endpoints);
        Assert.Empty(RequestValidationExtensions.FindUnvalidatedEndpoints(endpoints, host.Services));

        // The check finds nothing to report where no validator is registered: a request the branding validator refuses shows that one is.
        using var response = await host.SendAsync(HttpMethod.Put, "/api/v1/tenant/branding", TestUser.Admin(), new { displayName = "", accentColor = "#f59e0b" });
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode} {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("validation.failed", problem.RootElement.GetProperty("code").GetString());
    }

    // An endpoint as MapStaticAssets maps one for a file the build listed: its descriptor is in the metadata.
    private static RouteEndpoint FileEndpoint(string route, bool listedByTheBuild)
    {
        List<object> metadata = [new HttpMethodMetadata(["GET", "HEAD"])];
        if (listedByTheBuild)
        {
            metadata.Add(new StaticAssetDescriptor { Route = route, AssetPath = route, Selectors = [], Properties = [], ResponseHeaders = [] });
        }

        return new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), order: 0, new EndpointMetadataCollection(metadata), route);
    }
}
