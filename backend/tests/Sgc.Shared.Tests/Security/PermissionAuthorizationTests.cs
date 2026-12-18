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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;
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
    public async Task AddPermissionAuthorization_RegistersTheResolverOncePerRequest_WithTheInterfaceForwardedToIt()
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<ResolverCalls>()
            .AddPermissionAuthorization<RecordingResolver>()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var request = provider.CreateAsyncScope();
        await using var another = provider.CreateAsyncScope();

        // What the endpoint's check read, the handler's own check on a resource reads again from the same instance (C5, C6).
        var resolver = request.ServiceProvider.GetRequiredService<RecordingResolver>();
        await request.ServiceProvider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(SignedIn(), resource: null, new PermissionRequirement(Manage));

        Assert.Same(resolver, request.ServiceProvider.GetRequiredService<IPermissionResolver>());
        Assert.Same(resolver, Assert.Single(provider.GetRequiredService<ResolverCalls>().Calls).Resolver);
        Assert.NotSame(resolver, another.ServiceProvider.GetRequiredService<IPermissionResolver>());
    }

    [Fact]
    public void AddPermissionAuthorization_RefusesASecondResolver()
    {
        var services = new ServiceCollection().AddSingleton<ResolverCalls>().AddPermissionAuthorization<RecordingResolver>();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddPermissionAuthorization<GrantingResolver>());
        Assert.Contains(nameof(RecordingResolver), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHandler_DecidesTheEndpointsCheck_ButNotAnotherResourcesCheck()
    {
        var handler = new PermissionAuthorizationHandler(new GrantingResolver(), NullLogger<PermissionAuthorizationHandler>.Instance);

        // ADR-0007: a handler's check on a resource (a document, in Phase 2) needs a scope-aware handler. Holding the permission somewhere isn't enough.
        foreach (var (resource, expected) in new (object?, bool)[] { (null, true), (new DefaultHttpContext(), true), (new object(), false) })
        {
            var context = new AuthorizationHandlerContext([new PermissionRequirement(Manage)], SignedIn(), resource);
            await handler.HandleAsync(context);
            Assert.Equal(expected, context.HasSucceeded);
        }
    }

    [Theory]
    [InlineData("a.b", true)]
    [InlineData("a.b.d", true)]
    [InlineData("a.b.d.e", true)]
    [InlineData("a.c", true)]
    [InlineData("a.c.e", false)]
    [InlineData("a", false)]
    [InlineData("a.bd", false)]
    [InlineData("f", false)]
    [InlineData(null, false)]
    public async Task OnAnOrgUnit_TheHandlerGrants_WhereTheUsersScopeCoversIt(string? path, bool expected)
    {
        // Phase 1 task C6: a unit with its sub-units, and a unit alone. Only the whole tenant covers the top level (null).
        var handler = new PermissionAuthorizationHandler(new ScopedResolver(PermissionScope.OnUnits(["a.b"], ["a.c"])), NullLogger<PermissionAuthorizationHandler>.Instance);
        var context = new AuthorizationHandlerContext([new PermissionRequirement(Manage)], SignedIn(), Unit(path));

        await handler.HandleAsync(context);

        Assert.Equal(expected, context.HasSucceeded);
    }

    [Fact]
    public async Task OnAnOrgUnit_TheHandlerGrantsNothing_ToAUserWhoIsntSignedIn()
    {
        var handler = new PermissionAuthorizationHandler(new ScopedResolver(PermissionScope.Tenant), NullLogger<PermissionAuthorizationHandler>.Instance);
        var context = new AuthorizationHandlerContext([new PermissionRequirement(Manage)], new ClaimsPrincipal(new ClaimsIdentity()), OrgUnitResource.At("a"));

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Theory]
    [InlineData("none", "a.b", "NotHeld")]
    [InlineData("branch", null, "TenantScopeRequired")]
    [InlineData("branch", "a.c", "OutsideScope")]
    public async Task ARefusalOnAnOrgUnit_IsLogged_WithItsReason(string scope, string? path, string reason)
    {
        // ADR-0007: a denial on a resource is logged for support, and not audited. Ids only: the path is the units' ids.
        var logger = new RecordingLogger();
        var handler = new PermissionAuthorizationHandler(
            new ScopedResolver(scope == "none" ? PermissionScope.None : PermissionScope.OnUnits(["a.b"], [])), logger);

        await handler.HandleAsync(new AuthorizationHandlerContext([new PermissionRequirement(Manage)], SignedIn(), Unit(path)));

        var (level, message) = Assert.Single(logger.Records);
        Assert.Equal(LogLevel.Information, level);
        Assert.Equal($"Request refused: the user lacks the permission {Manage} on the org unit {path ?? "(top level)"} ({reason})", message);
    }

    [Fact]
    public async Task AGrantOnAnOrgUnit_IsntLogged()
    {
        var logger = new RecordingLogger();
        var handler = new PermissionAuthorizationHandler(new ScopedResolver(PermissionScope.Tenant), logger);

        await handler.HandleAsync(new AuthorizationHandlerContext([new PermissionRequirement(Manage)], SignedIn(), OrgUnitResource.TopLevel));

        Assert.Empty(logger.Records);
    }

    [Fact]
    public async Task AuthorizeOnUnit_AsksTheRegisteredResolversScope_AndRefusesWithTheEndpointChecksCode()
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton(PermissionScope.OnUnits(["a.b"], []))
            .AddPermissionAuthorization<ScopedResolver>()
            .BuildServiceProvider();
        await using var request = provider.CreateAsyncScope();
        var authorization = request.ServiceProvider.GetRequiredService<IAuthorizationService>();

        var allowed = await authorization.AuthorizeOnUnitAsync(SignedIn(), Manage, OrgUnitResource.At("a.b.c"));
        var refused = await authorization.AuthorizeOnUnitAsync(SignedIn(), Manage, OrgUnitResource.At("a.c"));
        var anonymous = await authorization.AuthorizeOnUnitAsync(new ClaimsPrincipal(), Manage, OrgUnitResource.At("a.b"));

        Assert.True(allowed.IsSuccess);
        Assert.Equal("authorization.permission_missing", refused.Error?.Code);
        Assert.Equal(ErrorKind.Forbidden, refused.Error?.Kind);
        Assert.Equal("authorization.permission_missing", anonymous.Error?.Code);
        await Assert.ThrowsAsync<ArgumentException>(() => authorization.AuthorizeOnUnitAsync(SignedIn(), "Not a permission", OrgUnitResource.At("a")));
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

    private static ClaimsPrincipal SignedIn() => new(new ClaimsIdentity([new Claim("sub", "1")], "Test"));

    private static OrgUnitResource Unit(string? path) => path is null ? OrgUnitResource.TopLevel : OrgUnitResource.At(path);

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

    /// <summary>Holds every permission in one scope, as the registered resolver would say it.</summary>
    private sealed class ScopedResolver(PermissionScope scope) : IPermissionResolver
    {
        public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => ValueTask.FromResult(!scope.IsNone);

        public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct) => throw new NotSupportedException();

        public ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => ValueTask.FromResult(scope);
    }

    private sealed class RecordingLogger : ILogger<PermissionAuthorizationHandler>
    {
        public List<(LogLevel Level, string Message)> Records { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Records.Add((logLevel, formatter(state, exception)));
    }

    private sealed class ResolverCalls
    {
        public List<(RecordingResolver Resolver, string UserPermissions, string Permission, bool Granted)> Calls { get; } = [];
    }

    private sealed class GrantingResolver : IPermissionResolver
    {
        public ValueTask<bool> HasPermissionAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => ValueTask.FromResult(true);

        public ValueTask<IReadOnlyList<string>> ListPermissionsAsync(ClaimsPrincipal user, CancellationToken ct) => throw new NotSupportedException();

        public ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => throw new NotSupportedException();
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

        public ValueTask<PermissionScope> FindScopeAsync(ClaimsPrincipal user, string permission, CancellationToken ct) => throw new NotSupportedException();
    }
}
