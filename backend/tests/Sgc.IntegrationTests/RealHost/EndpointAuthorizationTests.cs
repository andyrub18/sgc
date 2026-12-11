using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// ADR-0007 (tasks D2, D4, I2): every endpoint of the real Host requires a permission, except those on the allow-list below.
/// <c>AllowAnonymous()</c> counts as having none, whatever else the endpoint requires, so a new one needs its entry and its reason.
/// </summary>
/// <remarks>Read in Development, where the Host maps the most endpoints: Production maps neither the OpenAPI document nor Scalar (C6).</remarks>
public sealed class EndpointAuthorizationTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    // The endpoints without a permission, by "METHODS /route", with the reason for each.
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

    [Fact]
    public async Task EveryEndpoint_RequiresAPermission_UnlessItIsAllowListed()
    {
        await using var host = await HostFactory.StartAsync(roles);
        var endpoints = HostEndpoints.Of(host);
        Assert.Contains(endpoints, endpoint => endpoint.Key == "PUT /api/v1/tenant/branding" && endpoint.RequiresPermission);

        var withoutPermission = endpoints
            .Where(endpoint => endpoint.AllowsAnonymous || !endpoint.RequiresPermission)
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
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode} {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("validation.failed", problem.RootElement.GetProperty("code").GetString());
    }
}
