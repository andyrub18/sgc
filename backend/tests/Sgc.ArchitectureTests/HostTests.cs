namespace Sgc.ArchitectureTests;

/// <summary>What the Host must do at startup.</summary>
public sealed class HostTests
{
    private const string UseErrorHandling = "Sgc.Shared.Infrastructure.Http.ErrorHandlingExtensions::UseErrorHandling";
    private const string UseTenantResolution = "Sgc.Shared.Infrastructure.Tenancy.TenancyRegistration::UseTenantResolution";
    private const string UseRouting = "Microsoft.AspNetCore.Builder.EndpointRoutingApplicationBuilderExtensions::UseRouting";
    private const string UseAuthentication = "Microsoft.AspNetCore.Builder.AuthAppBuilderExtensions::UseAuthentication";
    private const string UseAuthorization = "Microsoft.AspNetCore.Builder.AuthorizationAppBuilderExtensions::UseAuthorization";

    // Task H3: the Host refuses to start unless it connects as sgc_app (ADR-0005). AppRoleCheckTests tests the check itself.
    [Fact]
    public void TheHost_ChecksItsDatabaseRole()
    {
        Assert.Contains(
            MethodCalls.Of("Sgc.Host"),
            call => call.Member == "Sgc.Shared.Infrastructure.Persistence.AppRoleCheckRegistration::AddAppRoleCheck");
    }

    // Task C7: the Host's readiness (/health/ready) includes its database. DatabaseHealthCheckTests tests the check itself.
    [Fact]
    public void TheHost_ChecksItsDatabaseForReadiness()
    {
        Assert.Contains(
            MethodCalls.Of("Sgc.Host"),
            call => call.Member == "Sgc.Shared.Infrastructure.Persistence.DatabaseHealthCheckRegistration::AddDatabaseHealthCheck");
    }

    // Task E1 (ADR-0005): each request gets its tenant after the error handling, which comes first, and before authentication,
    // so that sign-in already knows the tenant. TenancyModuleTests and ServiceDefaultsTests test the middleware in a pipeline built like this one.
    [Fact]
    public void TheHost_ResolvesTheTenantOfEachRequest_AfterErrorHandling_BeforeAuthentication()
    {
        var calls = MethodCalls.Of("Sgc.Host").Select(call => call.Member).ToList();
        var errorHandling = calls.IndexOf(UseErrorHandling);
        var tenantResolution = calls.IndexOf(UseTenantResolution);

        Assert.InRange(errorHandling, 0, int.MaxValue);
        Assert.InRange(tenantResolution, errorHandling + 1, int.MaxValue);

        // The health endpoints short-circuit where routing runs: first in the pipeline without a UseRouting() call, or at that call.
        Assert.True(calls.IndexOf(UseRouting) < tenantResolution, "UseRouting(), if the Host calls it, comes before UseTenantResolution().");

        // Without an explicit call, WebApplication adds the authentication and authorization middleware first, ahead of tenant resolution.
        if (AnySgcAssemblyCalls("::AddAuthentication"))
        {
            Assert.True(calls.IndexOf(UseAuthentication) > tenantResolution, "The Host calls UseAuthentication() after UseTenantResolution().");
        }

        if (AnySgcAssemblyCalls("::AddAuthorization"))
        {
            Assert.True(calls.IndexOf(UseAuthorization) > tenantResolution, "The Host calls UseAuthorization() after UseTenantResolution().");
        }

        if (AnySgcAssemblyCalls("::AddAuthentication") && AnySgcAssemblyCalls("::AddAuthorization"))
        {
            Assert.True(calls.IndexOf(UseAuthentication) < calls.IndexOf(UseAuthorization), "The Host calls UseAuthentication() before UseAuthorization().");
        }
    }

    // Task C6: the Host serves the OpenAPI document, and its build writes it (Sgc.Host.csproj) right before the app would run,
    // so that no endpoint is mapped after the document is written.
    [Fact]
    public void TheHost_ServesTheApiDocument_AndWritesItAfterMappingEveryEndpoint()
    {
        var calls = MethodCalls.Of("Sgc.Host").Select(call => call.Member).ToList();
        var write = calls.IndexOf("Sgc.Shared.Infrastructure.Http.ApiExtensions::TryWriteApiDocumentAsync");
        var run = calls.IndexOf("Microsoft.AspNetCore.Builder.WebApplication::Run");

        Assert.Contains("Sgc.Shared.Infrastructure.Http.ApiExtensions::AddApi", calls);
        Assert.Contains("Sgc.Shared.Infrastructure.Http.ApiExtensions::MapApiDocumentation", calls);
        Assert.InRange(write, 0, int.MaxValue);
        Assert.InRange(run, write + 1, int.MaxValue);
        Assert.DoesNotContain(calls.GetRange(write + 1, run - write - 1), member => member.Contains("::Map", StringComparison.Ordinal));
    }

    // AddAuthentication, AddAuthenticationCore, AddAuthorization, AddAuthorizationCore, AddAuthorizationBuilder…, from any SGC assembly.
    private static bool AnySgcAssemblyCalls(string memberPrefix) =>
        SgcAssemblies.Paths
            .SelectMany(path => MethodCalls.Of(Path.GetFileNameWithoutExtension(path)))
            .Any(call => call.Member.StartsWith("Microsoft.", StringComparison.Ordinal) && call.Member.Contains(memberPrefix, StringComparison.Ordinal));
}
