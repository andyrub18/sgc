using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Infrastructure;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>What the real Host sets up as it starts (task I2): Data Protection (C8, ADR-0020) and the OpenAPI document it serves (C6).</summary>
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
