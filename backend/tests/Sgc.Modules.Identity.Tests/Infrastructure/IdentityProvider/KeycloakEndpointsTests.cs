using Sgc.Modules.Identity.Infrastructure.IdentityProvider;

namespace Sgc.Modules.Identity.Tests.Infrastructure.IdentityProvider;

public sealed class KeycloakEndpointsTests
{
    [Theory]
    [InlineData("https://id.example.test/realms/sgc", "https://id.example.test/realms/sgc/protocol/openid-connect/token", "https://id.example.test/admin/realms/sgc/")]
    [InlineData("https://id.example.test/realms/sgc/", "https://id.example.test/realms/sgc/protocol/openid-connect/token", "https://id.example.test/admin/realms/sgc/")]
    [InlineData("http://localhost:8180/realms/sgc-dev", "http://localhost:8180/realms/sgc-dev/protocol/openid-connect/token", "http://localhost:8180/admin/realms/sgc-dev/")]
    [InlineData("https://example.test/auth/realms/sgc", "https://example.test/auth/realms/sgc/protocol/openid-connect/token", "https://example.test/auth/admin/realms/sgc/")]
    [InlineData("https://example.test/realms/x/realms/sgc", "https://example.test/realms/x/realms/sgc/protocol/openid-connect/token", "https://example.test/realms/x/admin/realms/sgc/")]
    public void TryCreate_DerivesTheTokenEndpointAndTheAdminApi_FromTheSameBaseUrl(string authority, string tokenEndpoint, string adminApi)
    {
        Assert.True(KeycloakEndpoints.TryCreate(authority, out var endpoints));
        Assert.Equal(new Uri(tokenEndpoint), endpoints.TokenEndpoint);
        Assert.Equal(new Uri(adminApi), endpoints.AdminApi);
    }

    [Fact]
    public void TheAdminApi_EndsWithASlash_SoThatARelativePathGoesBelowIt()
    {
        Assert.True(KeycloakEndpoints.TryCreate("https://id.example.test/realms/sgc", out var endpoints));

        Assert.Equal(new Uri("https://id.example.test/admin/realms/sgc/users/42/logout"), new Uri(endpoints.AdminApi, "users/42/logout"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/realms/sgc")]
    [InlineData("ftp://id.example.test/realms/sgc")]
    [InlineData("https://id.example.test/sgc")]
    [InlineData("https://id.example.test/realms/")]
    [InlineData("https://id.example.test/realms/sgc/other")]
    [InlineData("https://id.example.test/realms/sgc?tenant=1")]
    [InlineData("https://id.example.test/realms/sgc#top")]
    [InlineData("https://user:secret@id.example.test/realms/sgc")]
    public void TryCreate_RefusesAnAuthorityThatIsntARealmsUrl(string? authority)
    {
        Assert.False(KeycloakEndpoints.TryCreate(authority, out var endpoints));
        Assert.Null(endpoints);
    }
}
