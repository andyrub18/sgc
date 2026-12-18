using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests;

/// <summary>
/// A signed-in user of a test Host (<see cref="ApiHost"/>, <c>HostFactory</c>), by the id that sign-in puts in the session (D3).
/// <see cref="TestAuthentication"/> signs the request in as that user, and the Access module's resolver decides what they hold, from their role assignments (C7).
/// </summary>
/// <remarks>
/// A user belongs to one tenant, and a test sends the same <see cref="Admin"/> to each tenant's Host: so <see cref="Admin"/> and <see cref="Reader"/>
/// stand for the request's tenant's own administrator and reader, whom <see cref="AddToTenantAsync"/> adds to each tenant a Host serves.
/// </remarks>
internal sealed class TestUser
{
    private const string AdminKey = "admin";
    private const string ReaderKey = "reader";

    private readonly UserId? _id;
    private readonly string? _standsFor;

    /// <summary>A user of the request's tenant, such as one a test added itself.</summary>
    public TestUser(UserId id) => _id = id;

    private TestUser(string standsFor) => _standsFor = standsFor;

    /// <summary>The id of a user that a test added itself. <see cref="Admin"/> and <see cref="Reader"/> have one per tenant: <see cref="AdminIn"/>, <see cref="ReaderIn"/>.</summary>
    public UserId Id => _id ?? throw new InvalidOperationException(
        $"TestUser.{(_standsFor == AdminKey ? nameof(Admin) : nameof(Reader))}() stands for each tenant's own user: read the Host's {(_standsFor == AdminKey ? "AdminId" : "ReaderId")}.");

    /// <summary>The header value that <see cref="TestAuthentication"/> reads.</summary>
    internal string Header => _standsFor ?? _id!.Value.ToString();

    /// <summary>The request's tenant's administrator (<see cref="AdminIn"/>), who holds Tenant Admin at Tenant scope through a role assignment, so every permission.</summary>
    public static TestUser Admin() => new(AdminKey);

    /// <summary>A user of the request's tenant with no role (<see cref="ReaderIn"/>), who holds the EveryUser permissions (ADR-0028), such as <c>organization.read</c>.</summary>
    public static TestUser Reader() => new(ReaderKey);

    /// <summary>The id of <paramref name="tenant"/>'s administrator, the user that <see cref="Admin"/> signs in as there.</summary>
    public static UserId AdminIn(TenantId tenant) => Derived(AdminKey, tenant);

    /// <summary>The id of <paramref name="tenant"/>'s reader, the user that <see cref="Reader"/> signs in as there.</summary>
    public static UserId ReaderIn(TenantId tenant) => Derived(ReaderKey, tenant);

    /// <summary>The user a request of <paramref name="tenant"/> that carries <paramref name="header"/> is signed in as.</summary>
    internal static UserId SignedInAs(string header, TenantId tenant) => header switch
    {
        AdminKey => AdminIn(tenant),
        ReaderKey => ReaderIn(tenant),
        _ => UserId.Parse(header, CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Adds <paramref name="tenant"/>'s administrator and reader as users of the tenant, then gives the administrator Tenant Admin (<see cref="GiveTenantAdminAsync"/>).
    /// It writes as the database's superuser, beside the Host: no domain rules, no event and no audit entry, so a test's own facts are the log's only ones.
    /// Running it again adds nothing.
    /// </summary>
    public static async Task AddToTenantAsync(string superuser, TenantId tenant, CancellationToken ct)
    {
        await PostgresFixture.ExecuteAsync(
            superuser,
            $"""
             INSERT INTO identity.users (id, tenant_id, issuer, subject, email, display_name, tour_completed, status)
             VALUES ('{AdminIn(tenant)}', '{tenant}', 'https://sgc.test/test-users', '{AdminKey}', NULL, 'Admin Test', false, 'Active'),
                    ('{ReaderIn(tenant)}', '{tenant}', 'https://sgc.test/test-users', '{ReaderKey}', NULL, 'Lecteur Test', false, 'Active')
             ON CONFLICT (id) DO NOTHING
             """,
            ct);
        await GiveTenantAdminAsync(superuser, tenant, AdminIn(tenant), ct);
    }

    /// <summary>
    /// Gives <paramref name="user"/>, a user of <paramref name="tenant"/>, Tenant Admin at Tenant scope since 2000, unless they have an assignment of it already,
    /// after it adds the tenant's Tenant Admin role if it has none, named as the Access module names it in French (C3).
    /// It writes as the database's superuser, beside the Host: no domain rules, no event and no audit entry. It then bumps Access's authz version,
    /// as a change to assignments does, so no Host reads a user's assignments from before it.
    /// </summary>
    public static Task GiveTenantAdminAsync(string superuser, TenantId tenant, UserId user, CancellationToken ct)
    {
        var tenantAdmin = RoleTemplates.Default.TenantAdmin.TextIn(Locales.French);
        return PostgresFixture.ExecuteAsync(
            superuser,
            $"""
             INSERT INTO access.roles (id, tenant_id, name, description, permissions, template_key)
             SELECT '{Guid.CreateVersion7()}', '{tenant}', {Literal(tenantAdmin.Name)}, {Literal(tenantAdmin.Description)}, ARRAY[]::text[], '{Role.TenantAdminKey}'
             WHERE NOT EXISTS (SELECT 1 FROM access.roles WHERE tenant_id = '{tenant}' AND template_key = '{Role.TenantAdminKey}');

             INSERT INTO access.role_assignments (id, tenant_id, role_id, principal_type, principal_id, unit_id, include_sub_units, valid_from, valid_to)
             SELECT '{Guid.CreateVersion7()}', tenant_id, id, 'User', '{user}', NULL, false, '2000-01-01T00:00:00Z', NULL
             FROM access.roles
             WHERE tenant_id = '{tenant}' AND template_key = '{Role.TenantAdminKey}'
               AND NOT EXISTS (SELECT 1 FROM access.role_assignments WHERE role_id = roles.id AND principal_id = '{user}');

             INSERT INTO access.authz_versions (tenant_id, version) VALUES ('{tenant}', nextval('access.authz_version_seq'))
             ON CONFLICT (tenant_id) DO UPDATE SET version = excluded.version;
             """,
            ct);
    }

    public override string ToString() => Header;

    // A user id of its own in each tenant: users' ids are unique across tenants.
    private static UserId Derived(string who, TenantId tenant) =>
        UserId.From(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{who}:{tenant}")).AsSpan(0, 16)));

    private static string Literal(string text) => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";
}
