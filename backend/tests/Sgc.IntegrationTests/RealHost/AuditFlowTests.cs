using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// ADR-0014 on the real Host (task I2): a branding change goes from the request, through the outbox and the audit module's handler, into the
/// tenant's chain, which then verifies; and a row changed behind the application's back breaks it there.
/// <c>AuditFactTests</c> and <c>VerifyAuditChainTests</c> test each step in detail.
/// </summary>
public sealed class AuditFlowTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ABrandingChange_IsAudited_AndTheChainVerifies_UntilARowIsChangedBehindTheApplicationsBack()
    {
        // The development tenant's seeders would append their own facts while the Host starts, such as the default roles' (C3):
        // without them, the chain holds this test's two entries.
        await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions
        {
            ConfigureServices = services => services.Remove(services.Single(descriptor => descriptor.ImplementationType == typeof(DevelopmentTenantSeeding))),
        });
        var userId = await host.SignInFirstTimeAsync("Marie-Ange Pierre-Louis");
        await TestUser.GiveTenantAdminAsync(host.Database.Superuser, host.DemoTenantId, userId, Ct);
        var admin = new TestUser(userId);

        await host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(
                HttpMethod.Put, "/api/v1/tenant/branding", admin, new { displayName = "Banque Acme", accentColor = "#f59e0b" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });

        using (var page = await GetAsync(host, "/api/v1/audit/entries", admin))
        {
            // The newest first: the change, then the user's first sign-in.
            var entries = page.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(
                ["tenancy.branding.changed", "identity.user.signed_in"],
                entries.Select(entry => entry.GetProperty("action").GetString()));
            var changed = entries[0];
            Assert.Equal(userId.ToString(), changed.GetProperty("actorUserId").GetString());
            Assert.Equal("Marie-Ange Pierre-Louis", changed.GetProperty("actorDisplay").GetString());
            Assert.Equal("Banque Acme", changed.GetProperty("data").GetProperty("after").GetProperty("displayName").GetString());
        }

        using (var verified = await GetAsync(host, "/api/v1/audit/verify", admin))
        {
            Assert.True(verified.RootElement.GetProperty("intact").GetBoolean());
            Assert.Equal(2, verified.RootElement.GetProperty("verifiedEntries").GetInt64());
        }

        // As someone with the database's superuser rights could: past the append-only trigger, which refuses even them.
        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            """
            ALTER TABLE audit.entries DISABLE TRIGGER entries_append_only;
            UPDATE audit.entries SET data = jsonb_set(data, '{after,displayName}', '"Banque Fraude"') WHERE seq = 2;
            ALTER TABLE audit.entries ENABLE TRIGGER entries_append_only;
            """,
            Ct);

        using var broken = await GetAsync(host, "/api/v1/audit/verify", admin);
        Assert.False(broken.RootElement.GetProperty("intact").GetBoolean());
        var link = broken.RootElement.GetProperty("brokenLink");
        Assert.Equal((2L, "hash_mismatch"), (link.GetProperty("seq").GetInt64(), link.GetProperty("problem").GetString()));
    }

    private static async Task<JsonDocument> GetAsync(HostFactory host, string path, TestUser user)
    {
        using var response = await host.SendAsync(HttpMethod.Get, path, user);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path}: {(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body);
    }
}
