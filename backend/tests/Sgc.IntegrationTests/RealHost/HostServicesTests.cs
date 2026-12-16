using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sgc.IntegrationTests.Access;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// What the real Host sets up as it starts (task I2): Data Protection (C8, ADR-0020), the OpenAPI document it serves (C6),
/// whose required members the request validation enforces, and the permission catalog that its modules fill (Phase 1 task C1).
/// </summary>
public sealed class HostServicesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ADR-0020: every instance reads the same key ring from Postgres, under an application name that never changes, or each would refuse the others' cookies.
    [Fact]
    public async Task DataProtection_KeepsItsKeysInTheDatabase_UnderTheNameSgc()
    {
        await using var host = await HostFactory.StartAsync(roles);

        var keyManagement = host.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        Assert.IsType<EntityFrameworkCoreXmlRepository<IdentityDbContext>>(keyManagement.XmlRepository);
        Assert.Equal("sgc", host.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);

        // Starting loads the key ring, and creates its first key in the database, as sgc_app.
        Assert.Equal(
            1,
            Assert.Single(await PostgresFixture.QueryAsync(
                host.Database.Superuser, "SELECT count(*) FROM identity.data_protection_keys", reader => reader.GetInt64(0), Ct)));
    }

    // Phase 1 task C1: GET /api/v1/access/permissions lists the permissions of every module the Host runs, each with its reach.
    // Each module's own unit test writes out its names and reaches (OrganizationModuleTests, AccessModuleTests).
    [Fact]
    public async Task ThePermissionCatalog_ListsThePermissionsOfEveryModule()
    {
        await using var host = await HostFactory.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, ListPermissionsTests.Permissions, TestUser.Admin());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = ListPermissionsTests.PermissionFields(await ReadJsonAsync(response));
        Assert.Equal(ListPermissionsTests.Expected(host.Services.GetRequiredService<PermissionCatalog>()), items);
        Assert.Equal(["access", "audit", "identity", "organization", "tenancy"], items.Select(item => item.Module).Distinct());
    }

    // C6: the web client is generated from the document that the build writes, in Production (Sgc.Host.csproj). The Host must serve the same one
    // in Development, or the two would describe different APIs. The build rewrites the file first, so this can't tell whether it's committed:
    // the CI's drift job does (I5).
    [Fact]
    public async Task TheServedApiDocument_IsTheOneTheBuildWrites()
    {
        await using var host = await HostFactory.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, "/openapi/v1.json", user: null, csrf: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var served = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct));
        var written = JsonNode.Parse(await File.ReadAllTextAsync(WrittenDocumentPath(), Ct));
        Assert.True(
            JsonNode.DeepEquals(written, served),
            "The served /openapi/v1.json differs from backend/artifacts/openapi/v1.json, which the build writes: the document depends on the environment "
            + "or on what the Host maps outside --write-openapi-document. Map every endpoint and configure the document the same way in each.");
    }

    // The request validation refuses a JSON body that leaves out a required top-level member (WithRequestValidation): exactly the members the
    // document lists as required for it, so a client generated from the document meets no such rule that the document doesn't state, and the
    // document states none that the API ignores. Nested objects' members aren't checked (Phase 1 spec, Follow-ups).
    [Fact]
    public async Task EveryJsonBody_RequiresTheMembersThatTheServedDocumentListsAsRequired()
    {
        await using var host = await HostFactory.StartAsync(roles);
        using var response = await host.SendAsync(HttpMethod.Get, "/openapi/v1.json", user: null, csrf: false);
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;

        var bodies = (
            from endpoint in host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            let body = endpoint.Metadata.GetMetadata<RequestValidationExtensions.RequestBody>()
            where body is not null
            select (Endpoint: endpoint, Body: body)).ToList();

        // A group's MapPost("/") ends its pattern with a slash, which the document's paths don't have.
        static (string Method, string Route) OperationOf(RouteEndpoint endpoint) =>
            (Assert.Single(endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods).ToLowerInvariant(), "/" + endpoint.RoutePattern.RawText!.Trim('/'));

        // Every JSON body the document describes is one that the validation checks.
        var checkedOperations = bodies.Select(entry => OperationOf(entry.Endpoint)).ToHashSet();
        var jsonOperations =
            from path in document["paths"]!.AsObject()
            from operation in path.Value!.AsObject()
            where operation.Value?["requestBody"]?["content"]?["application/json"] is not null
            select (Method: operation.Key, Route: path.Key);
        Assert.All(jsonOperations, operation => Assert.Contains(operation, checkedOperations));

        Assert.NotEmpty(bodies);
        Assert.All(bodies, entry =>
        {
            var (method, route) = OperationOf(entry.Endpoint);
            var schema = document["paths"]![route]![method]!["requestBody"]!["content"]!["application/json"]!["schema"]!;
            if ((string?)schema["$ref"] is { } reference)
            {
                schema = document["components"]!["schemas"]![reference["#/components/schemas/".Length..]]!;
            }

            var listed = schema["required"]?.AsArray().Select(member => (string?)member).Order(StringComparer.Ordinal) ?? Enumerable.Empty<string?>();
            Assert.True(
                listed.SequenceEqual(entry.Body.RequiredMembers.Order(StringComparer.Ordinal)),
                $"{method.ToUpperInvariant()} {route} ({entry.Body.Type.Name}): the document requires [{string.Join(", ", listed)}], "
                + $"the validation [{string.Join(", ", entry.Body.RequiredMembers)}].");
        });
    }

    private static string WrittenDocumentPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            // The backend folder: the only one that holds Directory.Packages.props. The solution file is at the repository root (ADR-0029).
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
            {
                return Path.Combine(directory.FullName, "artifacts", "openapi", "v1.json");
            }
        }

        throw new InvalidOperationException($"Directory.Packages.props not found above {AppContext.BaseDirectory}.");
    }
}
