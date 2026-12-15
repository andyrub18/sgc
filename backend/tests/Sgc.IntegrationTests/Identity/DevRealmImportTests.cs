using System.Text.Json;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The development realm as Keycloak imports it at startup, as the AppHost's Keycloak does (Phase 1 task D1, ADR-0027).
/// <see cref="DevRealmTests"/> reads the file; these read what Keycloak made of it.
/// </summary>
[Collection(WithKeycloak.Name)]
public sealed class DevRealmImportTests(KeycloakFixture keycloak)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Identity's seeder keys the development users on these ids before they sign in: an import that gave its own ids would leave them
    // unknown at their first sign-in. ADR-0027 left this untested.
    [Fact]
    public async Task AnImportedRealm_KeepsTheUsersIdsOfTheFile()
    {
        using var realm = JsonDocument.Parse(await File.ReadAllTextAsync(DevRealmTests.RealmFilePath(), Ct));
        var inFile = realm.RootElement.GetProperty("users").EnumerateArray()
            .ToDictionary(user => user.GetProperty("username").GetString()!, user => user.GetProperty("id").GetString()!);

        var inKeycloak = await keycloak.UserIdsByUsernameAsync(Ct);

        // The file's users only: tests that share this Keycloak may add users of their own to the realm.
        Assert.All(inFile, user => Assert.Equal(user.Value, inKeycloak.GetValueOrDefault(user.Key)));
    }
}
