using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Tests.Http;

namespace Sgc.Shared.Tests.Security;

/// <summary>Endpoint permissions (task D4, ADR-0007): <c>RequirePermission</c> as authorization metadata, and the 403 with its own code.</summary>
public sealed class PermissionAuthorizationTests
{
    private const string Manage = "test.gadgets.manage";

    private const string Read = "test.gadgets.read";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutASession_TheRequestGets401_AndTheHandlerNeverRuns()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        using var response = await api.Client.SendAsync(Request(HttpMethod.Get, "/gadgets/manage", permissions: null), Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status401Unauthorized);
        Assert.Equal("http.unauthorized", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task WithoutThePermission_TheRequestGets403WithItsOwnCode_AndTheHandlerNeverRuns()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        using var response = await api.Client.SendAsync(Request(HttpMethod.Get, "/gadgets/manage", permissions: [Read]), Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status403Forbidden);
        Assert.Equal("authorization.permission_missing", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task WithThePermission_TheHandlerRuns()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        using var response = await api.Client.SendAsync(Request(HttpMethod.Get, "/gadgets/manage", permissions: [Manage]), Ct);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal(1, handled);
    }

    [Fact]
    public async Task OnAGroup_EveryEndpointInItRequiresThePermission()
    {
        await using var api = await StartAsync();

        using var refused = await api.Client.SendAsync(Request(HttpMethod.Get, "/managed/one", permissions: [Read]), Ct);
        using var allowed = await api.Client.SendAsync(Request(HttpMethod.Get, "/managed/two", permissions: [Manage]), Ct);

        var problem = await TestApi.ReadProblemAsync(refused, StatusCodes.Status403Forbidden);
        Assert.Equal("authorization.permission_missing", problem.GetProperty("code").GetString());
        Assert.Equal(StatusCodes.Status200OK, (int)allowed.StatusCode);
    }

    [Fact]
    public async Task InAnApiGroup_AMissingPermission_ComesBeforeTheCsrfHeaderAndValidation()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        // No X-CSRF and an invalid body: the caller still learns only that the permission is missing (C4, C6).
        using var response = await api.Client.SendAsync(Request(HttpMethod.Post, "/api/v1/gadgets", permissions: [Read], csrf: false, body: new { name = "" }), Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status403Forbidden);
        Assert.Equal("authorization.permission_missing", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task InAnApiGroup_WithoutASession_TheRequestGets401_EvenWithoutTheCsrfHeader()
    {
        await using var api = await StartAsync();

        using var response = await api.Client.SendAsync(Request(HttpMethod.Post, "/api/v1/gadgets", permissions: null, csrf: false, body: new { name = "x" }), Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status401Unauthorized);
        Assert.Equal("http.unauthorized", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task InAnApiGroup_ThePermission_StillNeedsTheCsrfHeader_ThenAValidRequest()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        using var forged = await api.Client.SendAsync(Request(HttpMethod.Post, "/api/v1/gadgets", permissions: [Manage], csrf: false, body: new { name = "Acme" }), Ct);
        using var invalid = await api.Client.SendAsync(Request(HttpMethod.Post, "/api/v1/gadgets", permissions: [Manage], body: new { name = "" }), Ct);
        using var valid = await api.Client.SendAsync(Request(HttpMethod.Post, "/api/v1/gadgets", permissions: [Manage], body: new { name = "Acme" }), Ct);

        Assert.Equal("csrf.header_missing", (await TestApi.ReadProblemAsync(forged, StatusCodes.Status403Forbidden)).GetProperty("code").GetString());
        Assert.Equal(ValidationCodes.Failed, (await TestApi.ReadProblemAsync(invalid, StatusCodes.Status400BadRequest)).GetProperty("code").GetString());
        Assert.Equal(StatusCodes.Status204NoContent, (int)valid.StatusCode);
        Assert.Equal(1, handled);
    }

    [Fact]
    public async Task AnotherForbiddenRequest_KeepsTheFrameworksCode()
    {
        await using var api = await StartAsync();

        using var response = await api.Client.SendAsync(Request(HttpMethod.Get, "/other-policy", permissions: [Manage]), Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status403Forbidden);
        Assert.Equal("http.forbidden", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task TheResolver_GetsTheRequestsUserAndPermission_InTheRequestsScope()
    {
        await using var api = await StartAsync();

        using var first = await api.Client.SendAsync(Request(HttpMethod.Get, "/gadgets/manage", permissions: [Manage]), Ct);
        using var second = await api.Client.SendAsync(Request(HttpMethod.Get, "/gadgets/manage", permissions: [Read]), Ct);

        var calls = api.Services.GetRequiredService<ResolverCalls>().Calls;
        Assert.Equal([(Manage, Manage, true), (Read, Manage, false)], calls.Select(call => (call.UserPermissions, call.Permission, call.Granted)));
        Assert.NotEqual(calls[0].Resolver, calls[1].Resolver);
    }

    [Fact]
    public void AddPermissionAuthorization_RefusesASecondResolver()
    {
        var services = new ServiceCollection().AddSingleton<ResolverCalls>().AddPermissionAuthorization<RecordingResolver>();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddPermissionAuthorization<GrantingResolver>());
        Assert.Contains(nameof(RecordingResolver), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHandler_DecidesTheEndpointsCheck_ButNotAResourcesCheck()
    {
        var handler = new PermissionAuthorizationHandler(new GrantingResolver());
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "1")], "Test"));

        // ADR-0007: a handler's check on a resource (a document, in Phase 2) needs a scope-aware handler. Holding the permission somewhere isn't enough.
        foreach (var (resource, expected) in new (object?, bool)[] { (null, true), (new DefaultHttpContext(), true), (new object(), false) })
        {
            var context = new AuthorizationHandlerContext([new PermissionRequirement(Manage)], user, resource);
            await handler.HandleAsync(context);
            Assert.Equal(expected, context.HasSucceeded);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("tenancy")]
    [InlineData("Tenancy.branding.manage")]
    [InlineData("tenancy..manage")]
    [InlineData("tenancy.branding.")]
    [InlineData(".tenancy.branding")]
    [InlineData("tenancy.branding manage")]
    [InlineData("tenancy.1branding.manage")]
    public void RequirePermission_RefusesWhatIsntAPermission(string permission)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Conventions().RequirePermission(permission));
        Assert.Equal("permission", exception.ParamName);
    }

    [Theory]
    [InlineData("documents.publish")]
    [InlineData("tenancy.branding.manage")]
    [InlineData("workflows.definitions_v2.manage")]
    public void RequirePermission_PutsThePermissionInTheEndpointsAuthorizationPolicy(string permission)
    {
        var conventions = new Conventions().RequirePermission(permission);
        var endpoint = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse("/"), order: 0);
        conventions.Apply(endpoint);

        var policy = Assert.Single(endpoint.Metadata.OfType<AuthorizationPolicy>());
        Assert.Equal(permission, Assert.Single(policy.Requirements.OfType<PermissionRequirement>()).Permission);
        Assert.Single(policy.Requirements.OfType<DenyAnonymousAuthorizationRequirement>());
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string[]? permissions, bool csrf = true, object? body = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (permissions is not null)
        {
            request.Headers.Add(HeaderAuthentication.Header, string.Join(',', permissions));
        }

        if (csrf)
        {
            request.Headers.Add("X-CSRF", "1");
        }

        return request;
    }

    private static Task<TestApi> StartAsync(Action? onHandled = null) => TestApi.StartAsync(
        app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();

            app.MapGet("/gadgets/manage", () =>
            {
                onHandled?.Invoke();
                return "ok";
            }).RequirePermission(Manage);

            var managed = app.MapGroup("/managed").RequirePermission(Manage);
            managed.MapGet("/one", () => "one");
            managed.MapGet("/two", () => "two");

            app.MapApiGroup("gadgets").MapPost("/", (NewGadget gadget) =>
            {
                onHandled?.Invoke();
                return TypedResults.NoContent();
            }).RequirePermission(Manage);

            app.MapGet("/other-policy", () => "x").RequireAuthorization(policy => policy.RequireClaim("other"));
        },
        configureServices: services =>
        {
            services.AddApi().AddRequestValidators(typeof(PermissionAuthorizationTests).Assembly);
            services.AddAuthentication(HeaderAuthentication.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.SchemeName, configureOptions: null);
            services.AddSingleton<ResolverCalls>();
            services.AddPermissionAuthorization<RecordingResolver>();
        });

    internal sealed record NewGadget(string? Name);

    private sealed class Conventions : IEndpointConventionBuilder
    {
        private readonly List<Action<EndpointBuilder>> _conventions = [];

        public void Add(Action<EndpointBuilder> convention) => _conventions.Add(convention);

        public void Apply(EndpointBuilder endpoint) => _conventions.ForEach(convention => convention(endpoint));
    }

    internal sealed class NewGadgetValidator : IRequestValidator<NewGadget>
    {
        public void Validate(NewGadget request, ValidationErrors errors) => errors.Length(nameof(NewGadget.Name), request.Name, 1, 80);
    }

    /// <summary>Signs the request in when it has the header, with the permissions it lists as claims.</summary>
    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Header";

        public const string Header = "X-Test-Permissions";

        public const string PermissionClaim = "test:permission";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(Header, out var permissions))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = permissions.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(permission => new Claim(PermissionClaim, permission));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }

    private sealed class ResolverCalls
    {
        public List<(RecordingResolver Resolver, string UserPermissions, string Permission, bool Granted)> Calls { get; } = [];
    }

    private sealed class GrantingResolver : IPermissionResolver
    {
        public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => ValueTask.FromResult(true);

        public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct) => throw new NotSupportedException();
    }

    /// <summary>Grants the permissions the user's claims list, and records each call.</summary>
    private sealed class RecordingResolver(ResolverCalls calls) : IPermissionResolver
    {
        public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct)
        {
            var granted = user.HasClaim(HeaderAuthentication.PermissionClaim, permission);
            var userPermissions = string.Join(',', user.FindAll(HeaderAuthentication.PermissionClaim).Select(claim => claim.Value));
            lock (calls)
            {
                calls.Calls.Add((this, userPermissions, permission, granted));
            }

            return ValueTask.FromResult(granted);
        }

        public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct) => throw new NotSupportedException();
    }
}
