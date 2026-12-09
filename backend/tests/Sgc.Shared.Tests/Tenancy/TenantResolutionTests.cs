using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Tenancy;

public sealed class TenantResolutionTests
{
    private static readonly TenantId _demo = TenantId.New();

    [Fact]
    public void SingleMode_ResolvesTheConfiguredSlug_ForAnyHost()
    {
        var strategy = Strategy(new() { ["Tenancy:Mode"] = "Single", ["Tenancy:DefaultTenantSlug"] = "demo" });

        Assert.Equal("demo", strategy.ResolveSlug(Request("anything.example")));
    }

    [Fact]
    public void Mode_DefaultsToSingle()
    {
        var strategy = Strategy(new() { ["Tenancy:DefaultTenantSlug"] = "demo" });

        Assert.Equal("demo", strategy.ResolveSlug(Request("localhost")));
    }

    [Theory]
    [InlineData("acme.sgc.example", "acme")]
    [InlineData("ACME.Sgc.Example", "acme")]
    [InlineData("acme.sgc.example.", "acme")]
    [InlineData("sgc.example", null)]
    [InlineData("a.b.sgc.example", null)]
    [InlineData("acmesgc.example", null)]
    [InlineData("acme.sgc.example.evil.test", null)]
    [InlineData("localhost", null)]
    public void HostStrategy_ResolvesTheSubdomainOfTheSaasDomain(string host, string? slug)
    {
        var strategy = new HostTenantStrategy("sgc.example");

        Assert.Equal(slug, strategy.ResolveSlug(Request(host)));
    }

    [Fact]
    public void Options_RequireTheTenantSlug_InSingleMode()
    {
        using var provider = Services(new() { ["Tenancy:Mode"] = "Single" });

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<TenancyOptions>>().Value);
        Assert.Contains("Tenancy:DefaultTenantSlug", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_RefuseHostMode_UntilPhase5()
    {
        using var provider = Services(new() { ["Tenancy:Mode"] = "Host", ["Tenancy:SaasDomain"] = "sgc.example" });

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<TenancyOptions>>().Value);
        Assert.Contains("Phase 5", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Middleware_SetsTheTenant_AndContinues()
    {
        var request = await SendAsync(new() { ["Tenancy:DefaultTenantSlug"] = "demo" }, "localhost");

        Assert.True(request.ReachedNext);
        Assert.Equal(_demo, request.Tenant.TenantId);
    }

    [Fact]
    public async Task Middleware_AnswersNotFound_ForAnUnknownTenant()
    {
        var request = await SendAsync(new() { ["Tenancy:DefaultTenantSlug"] = "closed" }, "localhost");

        Assert.False(request.ReachedNext);
        Assert.False(request.Tenant.HasTenant);
        AssertTenantNotFoundProblem(request);
    }

    [Fact]
    public async Task Middleware_AnswersNotFound_WhenTheRequestNamesNoTenant()
    {
        var request = await SendAsync(new() { ["Tenancy:DefaultTenantSlug"] = "demo" }, "sgc.example", new HostTenantStrategy("sgc.example"));

        Assert.False(request.ReachedNext);
        AssertTenantNotFoundProblem(request);
    }

    [Theory]
    [InlineData("demo", true)]
    [InlineData("closed", false)]
    public async Task Middleware_RecordsTheRequestsOrigin_EvenForARequestItRefuses(string slug, bool reachesNext)
    {
        var request = await SendAsync(new() { ["Tenancy:DefaultTenantSlug"] = slug }, "localhost");

        Assert.Equal(reachesNext, request.ReachedNext);
        Assert.Equal((IPAddress.Loopback, "curl/8.11.1"), (request.Origin.IpAddress, request.Origin.UserAgent));
    }

    private static void AssertTenantNotFoundProblem(Outcome request)
    {
        Assert.Equal(StatusCodes.Status404NotFound, request.StatusCode);
        Assert.Equal("application/problem+json", request.ContentType);
        using var problem = JsonDocument.Parse(request.Body);
        Assert.Equal("tenancy.tenant.not_found", problem.RootElement.GetProperty("code").GetString());
    }

    // Runs one request from 127.0.0.1 with curl's user agent through UseTenantResolution, with a directory that knows only the "demo" tenant.
    private static async Task<Outcome> SendAsync(
        Dictionary<string, string?> settings,
        string host,
        ITenantResolutionStrategy? strategy = null)
    {
        var services = new ServiceCollection();
        if (strategy is not null)
        {
            services.AddSingleton(strategy); // registered first, so AddTenantResolution keeps it
        }

        await using var provider = services
            .AddTenantResolution(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton<ITenantDirectory>(new Directory(("demo", _demo)))
            .AddErrorHandling() // as in the Host, so the problem goes through the problem details service
            .AddLogging()
            .BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var reachedNext = false;
        var app = new ApplicationBuilder(provider);
        app.UseTenantResolution();
        app.Run(_ =>
        {
            reachedNext = true;
            return Task.CompletedTask;
        });

        var context = Request(host);
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers.UserAgent = "curl/8.11.1";
        context.RequestServices = scope.ServiceProvider;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        await app.Build()(context);

        return new(
            reachedNext,
            scope.ServiceProvider.GetRequiredService<ITenantContext>(),
            scope.ServiceProvider.GetRequiredService<IRequestOrigin>(),
            context.Response.StatusCode,
            context.Response.ContentType,
            Encoding.UTF8.GetString(body.ToArray()));
    }

    private static ITenantResolutionStrategy Strategy(Dictionary<string, string?> settings)
    {
        using var provider = Services(settings);
        return provider.GetRequiredService<ITenantResolutionStrategy>();
    }

    private static ServiceProvider Services(Dictionary<string, string?> settings) =>
        new ServiceCollection()
            .AddTenantResolution(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();

    private static DefaultHttpContext Request(string host) => new() { Request = { Host = new HostString(host) } };

    private sealed record Outcome(bool ReachedNext, ITenantContext Tenant, IRequestOrigin Origin, int StatusCode, string? ContentType, string Body);

    private sealed class Directory(params (string Slug, TenantId Id)[] tenants) : ITenantDirectory
    {
        public ValueTask<TenantId?> FindBySlugAsync(string slug, CancellationToken ct) =>
            ValueTask.FromResult<TenantId?>(tenants.Where(tenant => tenant.Slug == slug).Select(tenant => tenant.Id).Cast<TenantId?>().FirstOrDefault());
    }
}
