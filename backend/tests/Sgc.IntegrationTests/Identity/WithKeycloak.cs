using Sgc.IntegrationTests.Persistence;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The tests that sign in through Keycloak share one Keycloak, which takes several seconds to start, and one Postgres with SGC's roles.
/// xUnit runs their classes one after the other. Each test still gets a database of its own.
/// </summary>
[CollectionDefinition(Name)]
public sealed class WithKeycloak : ICollectionFixture<KeycloakFixture>, ICollectionFixture<RolesDatabase>
{
    public const string Name = "Keycloak";
}
