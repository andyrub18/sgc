using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sgc.IntegrationTests.Persistence;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// The real Host's pipeline (<c>Program.cs</c>, task I2): each request gets its tenant first (E1), a request without a session gets 401 rather than
/// a redirect to sign-in (ADR-0006), every <c>/api</c> endpoint and every other that changes state requires <c>X-CSRF</c>,
/// and in Production errors keep the server's details (C4).
/// The copies of the pipeline (<c>ApiHost</c>, <c>BffHost</c>) test each endpoint; these tests check the Host's own wiring.
/// </summary>
public sealed class HostPipelineTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARequest_IsForTheConfiguredTenant()
    {
        await using var host = await HostFactory.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/tenant/branding", TestUser.Reader());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var branding = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Organisation démo", branding.RootElement.GetProperty("displayName").GetString());
    }

    // E1, D2: the health endpoints don't need the tenant directory, and the OpenID Connect callback already has the tenant,
    // since tenant resolution comes first. So does the SPA (I6), which shows the tenant's branding.
    [Fact]
    public async Task WithoutItsTenant_TheHostIsAlive_AndAnswersEveryOtherRequest_WithTenantNotFound()
    {
        using var webRoot = new TestWebRoot();

        // In Development, the Host first adds the development tenant's data (Phase 1, A2 and D1), and stops when that tenant is missing:
        // without its seeders, it shows what any environment does without its tenant.
        await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions
        {
            TenantSlug = "missing",
            WebRoot = webRoot.Path,
            ConfigureServices = services => services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(DevelopmentTenantSeeding))),
        });

        foreach (var path in (string[])["/health/live", "/health/ready"])
        {
            using var health = await host.SendAsync(HttpMethod.Get, path, user: null, csrf: false);
            Assert.True(health.StatusCode == HttpStatusCode.OK, $"{path}: {(int)health.StatusCode}");
        }

        var endpoints = HostEndpoints.Of(host).Where(endpoint => !endpoint.Route.StartsWith("/health/", StringComparison.Ordinal)).ToList();
        Assert.Contains(endpoints, endpoint => endpoint.Key == "GET /bff/login");
        (HttpMethod Method, string Path)[] requests =
        [
            .. endpoints.Select(endpoint => (endpoint.Method, endpoint.SamplePath)),
            (HttpMethod.Post, "/signin-oidc"), // answered by the authentication middleware, not an endpoint
            (HttpMethod.Get, "/fr/dashboard"),
            (HttpMethod.Get, "/nowhere.txt"),
        ];
        foreach (var (method, path) in requests)
        {
            using var response = await host.SendAsync(method, path, TestUser.Admin(), Body(method));
            await AssertProblemAsync(response, HttpStatusCode.NotFound, "tenancy.tenant.not_found", $"{method} {path}");
        }
    }

    // ADR-0006: the session cookie is the challenge scheme, so the SPA gets a 401 and signs in again; OpenID Connect challenges only at GET /bff/login.
    [Fact]
    public async Task WithoutASession_EveryEndpointThatRequiresAPermission_Answers401_NeverARedirect()
    {
        await using var host = await HostFactory.StartAsync(roles);
        var endpoints = HostEndpoints.Of(host).Where(endpoint => endpoint.RequiresPermission).ToList();
        Assert.Contains(endpoints, endpoint => endpoint.Key == "GET /bff/user");

        foreach (var endpoint in endpoints)
        {
            using var response = await host.SendAsync(endpoint.Method, endpoint.SamplePath, user: null);
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "http.unauthorized", endpoint.Key);
            Assert.Null(response.Headers.Location);
        }
    }

    // ADR-0028 (Phase 1 task C7): a user of the tenant with no role holds the EveryUser permissions and nothing else, so every other endpoint
    // refuses them, at its permission check, before the CSRF and validation filters; an EveryUser one never does.
    [Fact]
    public async Task AUserWithNoRole_Gets403_OnEveryEndpointWhosePermissionIsntEveryUsers()
    {
        await using var host = await HostFactory.StartAsync(roles);
        var catalog = host.Services.GetRequiredService<PermissionCatalog>();
        var endpoints = HostEndpoints.Of(host).Where(endpoint => endpoint.RequiresPermission).ToList();
        var refused = endpoints
            .Where(endpoint => endpoint.Permissions.Any(permission => catalog.Find(permission)?.Reach != PermissionReach.EveryUser))
            .ToList();
        Assert.Contains(refused, endpoint => endpoint.Key == "PUT /api/v1/tenant/branding"); // Tenant
        Assert.Contains(refused, endpoint => endpoint.Key == "POST /api/v1/organization/units/"); // OrgUnit
        Assert.Contains(endpoints.Except(refused), endpoint => endpoint.Key == "GET /api/v1/organization/units/"); // EveryUser

        foreach (var endpoint in refused)
        {
            using var response = await host.SendAsync(endpoint.Method, endpoint.SamplePath, TestUser.Reader(), Body(endpoint.Method, endpoint.TakesAForm));
            await AssertProblemAsync(response, HttpStatusCode.Forbidden, "authorization.permission_missing", endpoint.Key);
        }

        foreach (var endpoint in endpoints.Except(refused))
        {
            using var response = await host.SendAsync(endpoint.Method, endpoint.SamplePath, TestUser.Reader(), Body(endpoint.Method, endpoint.TakesAForm));
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.False(
                response.StatusCode == HttpStatusCode.Forbidden && body.Contains("authorization.permission_missing", StringComparison.Ordinal),
                $"{endpoint.Key}: {body}");
        }
    }

    // ADR-0006: an /api group refuses a request without X-CSRF: 1, and so does every other endpoint that changes state (RequireCsrfHeader),
    // such as POST /bff/logout. The check comes after authorization (D4), so the user holds every permission.
    [Fact]
    public async Task EveryApiEndpoint_AndEveryOtherThatChangesState_RefusesARequestWithoutTheCsrfHeader()
    {
        await using var host = await HostFactory.StartAsync(roles);
        var endpoints = HostEndpoints.Of(host)
            .Where(endpoint => endpoint.Route.StartsWith("/api/", StringComparison.Ordinal)
                               || (endpoint.Method != HttpMethod.Get && !endpoint.Key.StartsWith('*')))
            .ToList();
        Assert.Contains(endpoints, endpoint => endpoint.Key == "PUT /api/v1/tenant/branding");
        Assert.Contains(endpoints, endpoint => endpoint.Key == "POST /bff/logout");

        foreach (var endpoint in endpoints)
        {
            using var response = await host.SendAsync(endpoint.Method, endpoint.SamplePath, TestUser.Admin(), Body(endpoint.Method, endpoint.TakesAForm), csrf: false);
            await AssertProblemAsync(response, HttpStatusCode.Forbidden, "csrf.header_missing", endpoint.Key);
        }
    }

    // C4, C6: in Production an unknown route and an exception are problems with a code, the exception's message stays on the server,
    // and neither the OpenAPI document nor the API reference is served.
    [Fact]
    public async Task InProduction_ErrorsAreProblemsWithoutTheServersDetails_AndTheApiIsntDocumented()
    {
        await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions
        {
            Environment = Environments.Production,
            ConfigureServices = services => services.AddSingleton<IStartupFilter, ThrowingRoute>(),
        });

        foreach (var path in (string[])["/nowhere", "/openapi/v1.json", "/scalar/v1"])
        {
            using var response = await host.SendAsync(HttpMethod.Get, path, user: null, csrf: false);
            await AssertProblemAsync(response, HttpStatusCode.NotFound, "http.not_found", path);
        }

        using var failed = await host.SendAsync(HttpMethod.Get, ThrowingRoute.Path, user: null, csrf: false);
        var body = await AssertProblemAsync(failed, HttpStatusCode.InternalServerError, "http.internal_server_error", ThrowingRoute.Path);
        Assert.DoesNotContain(ThrowingRoute.Detail, body, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(InvalidOperationException), body, StringComparison.Ordinal);
    }

    // The filters run after binding: an empty object binds every JSON body the API has so far, and a form with a field every form (the import, B7).
    // A JSON body sent to a form endpoint would get 415 before the CSRF filter runs, and a form without any part doesn't parse (400).
    private static HttpContent? Body(HttpMethod method, bool form = false) =>
        method == HttpMethod.Get || method == HttpMethod.Delete ? null
        : form ? new MultipartFormDataContent { { new StringContent("true"), "dryRun" } }
        : new StringContent("{}", Encoding.UTF8, "application/json");

    private static async Task<string> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code, string request)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{request}: {(int)response.StatusCode} {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(body);
        Assert.True(code == problem.RootElement.GetProperty("code").GetString(), $"{request}: {body}");
        return body;
    }

    /// <summary>
    /// A request to <see cref="Path"/> throws, in a middleware after the Host's pipeline, which no endpoint matches:
    /// the exception goes back through the Host's error handling.
    /// </summary>
    private sealed class ThrowingRoute : IStartupFilter
    {
        public const string Path = "/test/throw";

        public const string Detail = "A detail that only the server may see.";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use((context, nextMiddleware) => context.Request.Path == Path ? throw new InvalidOperationException(Detail) : nextMiddleware(context));
        };
    }
}
