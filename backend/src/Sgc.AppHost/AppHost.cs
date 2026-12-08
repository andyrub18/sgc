var builder = DistributedApplication.CreateBuilder(args);

// The local environment (Phase 0 task H1). Paths are relative to this project. The web app joins in task G1, once it builds as a Vite SPA.

// Generated on the first run and kept in this project's user secrets, so that they keep matching the roles stored in the data volume.
// The dashboard shows them under Parameters.
var migratorPassword = builder.AddParameter("sgc-migrator-password", GeneratedPassword(), secret: true, persist: true);
var appPassword = builder.AddParameter("sgc-app-password", GeneratedPassword(), secret: true, persist: true);
var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password", GeneratedPassword(), secret: true, persist: true);

// The secret of the confidential client sgc-web (task D1). The realm file names it as ${SGC_WEB_CLIENT_SECRET}, so it's never committed;
// Keycloak stores it on import, and the Host gets the same value for OpenID Connect (task D2).
var webClientSecret = builder.AddParameter("sgc-web-client-secret", GeneratedPassword(), secret: true, persist: true);

// ADR-0004: the image the integration tests use too (PostgresFixture). Postgres 18 keeps its data in /var/lib/postgresql.
// The init script creates sgc_migrator and sgc_app the first time the volume is empty.
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "0.8.7-pg18")
    .WithVolume("sgc-postgres-data", "/var/lib/postgresql")
    .WithEnvironment("POSTGRES_DB", "sgc")
    .WithEnvironment("SGC_MIGRATOR_PASSWORD", migratorPassword)
    .WithEnvironment("SGC_APP_PASSWORD", appPassword)
    .WithInitFiles("../../../deploy/postgres/init");

// Receives Keycloak's emails (password resets, verification). Other containers reach it at mailpit:1025.
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.34.1")
    .WithHttpEndpoint(targetPort: 8025, name: "http")
    .WithEndpoint(targetPort: 1025, name: "smtp")
    .WithHttpHealthCheck("/readyz", endpointName: "http");

// ADR-0006. Imports deploy/keycloak/*-realm.json (the sgc-dev realm, task D1) when the realm doesn't exist yet;
// to import a changed realm file, delete the sgc-keycloak-data volume. The realm sends its emails to Mailpit at mailpit:1025.
// The http port is fixed: Keycloak builds the token issuer from the URL it's called on, and the Identity module keys each user on (issuer, subject),
// so a port that changed on each run would make every user a new one.
var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.8.2")
    .WithArgs("start-dev", "--import-realm")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", keycloakAdminPassword)
    .WithEnvironment("SGC_WEB_CLIENT_SECRET", webClientSecret)
    .WithEnvironment("KC_HEALTH_ENABLED", "true")
    .WithHttpEndpoint(port: 8180, targetPort: 8080, name: "http")
    .WithHttpEndpoint(targetPort: 9000, name: "management")
    .WithHttpHealthCheck("/health/ready", endpointName: "management")
    .WithVolume("sgc-keycloak-data", "/opt/keycloak/data")
    .WithBindMount("../../../deploy/keycloak", "/opt/keycloak/data/import", isReadOnly: true)
    .WaitFor(mailpit);

// Phase 0 task E1: the tenant of the Single tenancy mode. The migration service seeds it, and the Host resolves every request to it.
// Both get it from here, so that the two can't drift apart.
const string defaultTenantSlug = "demo";

// ADR-0005: the migration service owns the schemas; the Host only reads and writes rows, under row-level security.
var migrations = builder.AddDotnetProject("migrations", "../Sgc.MigrationService/Sgc.MigrationService.csproj")
    .WithEnvironment("ConnectionStrings__sgc", ConnectionString("sgc_migrator", migratorPassword))
    .WithEnvironment("Tenancy__DefaultTenantSlug", defaultTenantSlug)
    .WaitFor(postgres);

builder.AddDotnetProject("host", "../Sgc.Host/Sgc.Host.csproj")
    .WithEnvironment("ConnectionStrings__sgc", ConnectionString("sgc_app", appPassword))
    .WithEnvironment("Tenancy__DefaultTenantSlug", defaultTenantSlug)
    // ADR-0006 (task D2): the Host signs users in with the realm's client sgc-web. It doesn't wait for Keycloak: it reads the provider's metadata
    // at the first sign-in. Bff__PublicOrigin stays unset until the web app joins (G9), so the redirect URIs use the Host's own origin.
    .WithEnvironment("IdentityProvider__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/sgc-dev"))
    .WithEnvironment("IdentityProvider__ClientId", "sgc-web")
    .WithEnvironment("IdentityProvider__ClientSecret", webClientSecret)
    .WithHttpHealthCheck("/health/ready")
    .WaitForCompletion(migrations);

builder.Build().Run();

// Letters and digits only, so that the value needs no quoting in a connection string.
static GenerateParameterDefault GeneratedPassword() => new() { MinLength = 24, Special = false };

ReferenceExpression ConnectionString(string role, IResourceBuilder<ParameterResource> password) =>
    ReferenceExpression.Create($"Host={postgres.Resource.Host};Port={postgres.Resource.Port};Database=sgc;Username={role};Password={password.Resource}");
