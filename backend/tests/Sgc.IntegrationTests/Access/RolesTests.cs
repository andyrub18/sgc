using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.Roles;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// The roles (Phase 1 task C2): <c>GET /api/v1/access/roles</c>, a page at a time, <c>GET /{id}</c>, <c>POST</c>, <c>PUT /{id}</c> and <c>DELETE /{id}</c>,
/// with <c>access.roles.read</c> and <c>access.roles.manage</c> (Tenant Admin's: <c>TestUser.Admin()</c>), in the request's tenant only.
/// Tenant Admin (ADR-0028) holds the catalog as it is, can be renamed, but not deleted or given other permissions.
/// The audit entries are in <see cref="RoleFactsTests"/>.
/// </summary>
public sealed class RolesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Roles = "/api/v1/access/roles";

    private const string Read = "access.roles.read";

    private const string Manage = "access.roles.manage";

    private const string Assign = "access.assignments.manage";

    private const string TenantAdminDescription = "Détient toutes les permissions, y compris celles des versions à venir. Ne peut pas être supprimé.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Create, read, change, delete

    [Fact]
    public async Task Create_Returns201WithTheRole_StoredTrimmed_WithItsPermissionsSortedOnce()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(
            HttpMethod.Post, Roles, TestUser.Admin(), new { name = " Auditeur ", description = " Lit les rôles\n", permissions = new[] { Read, Manage, Read } });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadJsonAsync(response);
        var id = IdOf(created);
        Assert.Equal($"{Roles}/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(("Auditeur", "Lit les rôles", $"{Manage} {Read}", null, false), Fields(created));
        Assert.Equal(new StoredRole(id, "Auditeur", "Lit les rôles", [Manage, Read], null, host.TenantId.Value), Assert.Single(await CreatedAsync(host)));
    }

    [Fact]
    public async Task Get_Returns200WithTheRole()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);

        var role = await GetOkAsync(host, $"{Roles}/{auditor}");

        Assert.Equal(auditor, IdOf(role));
        Assert.Equal(("Auditeur", "Rôle Auditeur", Read, null, false), Fields(role));
    }

    [Fact]
    public async Task List_IsByName_ThenId_APageAtATime_UntilTheLastPageHasNoCursor()
    {
        await using var host = await ApiHost.StartAsync(roles);
        foreach (var name in new[] { "Gestionnaire", "Agent", "Directeur", "Auditeur", "Caissier" })
        {
            await RoleAsync(host, name);
        }

        var all = await GetOkAsync(host, Roles);
        var first = await GetOkAsync(host, $"{Roles}?pageSize=2");
        var second = await GetOkAsync(host, $"{Roles}?pageSize=2&cursor={Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!)}");
        var third = await GetOkAsync(host, $"{Roles}?pageSize=2&cursor={Uri.EscapeDataString(second.GetProperty("nextCursor").GetString()!)}");

        // Tenant Admin, "Administrateur", is the tenant's from the start.
        Assert.Equal(["Administrateur", "Agent", "Auditeur", "Caissier", "Directeur", "Gestionnaire"], Names(all));
        Assert.Equal(JsonValueKind.Null, all.GetProperty("nextCursor").ValueKind);
        Assert.Equal(["Administrateur", "Agent"], Names(first));
        Assert.Equal(["Auditeur", "Caissier"], Names(second));
        Assert.Equal(["Directeur", "Gestionnaire"], Names(third));
        Assert.Equal(JsonValueKind.Null, third.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Change_Returns200WithTheNewDetails_AndStoresThem()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);

        using var response = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = "Gestionnaire ", description = "", permissions = new[] { Manage, Read }, version = await RoleVersionAsync(host, auditor) });
        using var none = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = "Gestionnaire", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(host, auditor) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Gestionnaire", "", $"{Manage} {Read}", null, false), Fields(await ReadJsonAsync(response)));
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        Assert.Equal(new StoredRole(auditor, "Gestionnaire", "", [], null, host.TenantId.Value), Assert.Single(await CreatedAsync(host)));
    }

    [Fact]
    public async Task Delete_Returns204_AndTheRoleIsGone()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);
        var manager = await RoleAsync(host, "Gestionnaire", Manage);

        using var response = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{auditor}", TestUser.Admin());
        using var again = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{auditor}", TestUser.Admin());
        using var get = await host.SendAsync(HttpMethod.Get, $"{Roles}/{auditor}", TestUser.Admin());

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("access.role.not_found", (await ReadProblemAsync(again, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role.not_found", (await ReadProblemAsync(get, 404)).GetProperty("code").GetString());
        Assert.Equal([manager], (await CreatedAsync(host)).Select(role => role.Id));
    }

    [Fact]
    public async Task AnUnknownRole_IsNotFound_ForEachEndpoint()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var unknown = RoleId.New();

        using var get = await host.SendAsync(HttpMethod.Get, $"{Roles}/{unknown}", TestUser.Admin());
        using var change = await host.SendAsync(HttpMethod.Put, $"{Roles}/{unknown}", TestUser.Admin(), new { name = "X", description = "", permissions = Array.Empty<string>(), version = "0" });
        using var delete = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{unknown}", TestUser.Admin());

        Assert.Equal("access.role.not_found", (await ReadProblemAsync(get, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role.not_found", (await ReadProblemAsync(change, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role.not_found", (await ReadProblemAsync(delete, 404)).GetProperty("code").GetString());
    }

    // Versions

    [Fact]
    public async Task ARolesVersion_IsTheSameInEveryAnswer_AndChangesWithTheRole()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var create = await host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), NewRole("Auditeur", Read));
        var created = await ReadJsonAsync(create);
        var path = $"{Roles}/{IdOf(created)}";
        using var change = await host.SendAsync(HttpMethod.Put, path, TestUser.Admin(), Changed("Gestionnaire", VersionOf(created), Read));
        var changed = await ReadJsonAsync(change);
        using var same = await host.SendAsync(HttpMethod.Put, path, TestUser.Admin(), Changed("Gestionnaire", VersionOf(changed), Read));

        Assert.NotEqual(VersionOf(created), VersionOf(changed));
        // Nothing changed, so the version didn't either: whoever read the role meanwhile can still change it.
        Assert.Equal(VersionOf(changed), VersionOf(await ReadJsonAsync(same)));
        Assert.Equal(VersionOf(changed), VersionOf(await GetOkAsync(host, path)));
        Assert.Equal(VersionOf(changed), VersionOf(Items(await GetOkAsync(host, Roles)).Single(role => IdOf(role) == IdOf(created))));
    }

    [Fact]
    public async Task AChangeFromAnOldVersion_Gets409_AndSavesNothing_UntilTheRoleIsReadAgain()
    {
        // Two administrators open the same role. The first one's save would be lost under the second's (owner's decision, 2026-12-28).
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);
        var path = $"{Roles}/{auditor}";
        var opened = VersionOf(await GetOkAsync(host, path));

        using var first = await host.SendAsync(HttpMethod.Put, path, TestUser.Admin(), Changed("Auditeur", opened, Read, Manage));
        var before = await StoredAsync(host);
        using var second = await host.SendAsync(HttpMethod.Put, path, TestUser.Admin(), Changed("Contrôle interne", opened, Read));
        // A name that's taken doesn't matter yet: the role has to be read again first.
        using var taken = await host.SendAsync(HttpMethod.Put, path, TestUser.Admin(), Changed("Administrateur", opened, Read));
        using var forged = await host.SendAsync(HttpMethod.Put, path, TestUser.Admin(), Changed("Contrôle interne", "not a version", Read));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("access.role.concurrent_change", (await ReadProblemAsync(second, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role.concurrent_change", (await ReadProblemAsync(taken, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role.concurrent_change", (await ReadProblemAsync(forged, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));

        using var again = await host.SendAsync(
            HttpMethod.Put, path, TestUser.Admin(), Changed("Contrôle interne", VersionOf(await GetOkAsync(host, path)), Read, Manage));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task AChangeSentAgain_WhoseAnswerWasLost_Gets200()
    {
        // The role already is what the request asks for, so there's nothing of anyone's to lose.
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);
        var body = Changed("Contrôle interne", await RoleVersionAsync(host, auditor), Read, Manage);

        using var saved = await host.SendAsync(HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), body);
        using var again = await host.SendAsync(HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), body);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(VersionOf(await ReadJsonAsync(saved)), VersionOf(await ReadJsonAsync(again)));
    }

    [Fact]
    public async Task AChangeWithoutAVersion_Gets400()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);

        using var response = await host.SendAsync(HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), NewRole("Gestionnaire", Read));

        Assert.Equal([("version", "validation.required")], FieldCodes(await ReadProblemAsync(response, 400)));
    }

    [Fact]
    public async Task TwoChangesAtOnce_FromTheSameVersion_OneIsSaved_AndTheOtherGets409()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);

        for (var round = 0; round < 5; round++)
        {
            var version = await RoleVersionAsync(host, auditor);
            var changes = await Task.WhenAll(
                host.SendAsync(HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), Changed($"Auditeur A{round}", version, Read)),
                host.SendAsync(HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), Changed($"Auditeur B{round}", version, Read)));

            try
            {
                Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], changes.Select(change => change.StatusCode).Order());
            }
            finally
            {
                foreach (var change in changes)
                {
                    change.Dispose();
                }
            }
        }
    }

    // Names

    [Fact]
    public async Task ANameAnotherRoleHas_WhateverTheCaseOfItsAsciiLetters_Gets409_OnCreateAndOnChange()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await RoleAsync(host, "Auditeur");
        var manager = await RoleAsync(host, "Gestionnaire");
        var before = await StoredAsync(host);

        using var create = await host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), new { name = "AUDITEUR", description = "", permissions = Array.Empty<string>() });
        using var change = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{manager}", TestUser.Admin(), new { name = " auditeur ", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(host, manager) });

        Assert.Equal("access.role.name_taken", (await ReadProblemAsync(create, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role.name_taken", (await ReadProblemAsync(change, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task ARole_CanChangeTheCaseOfItsOwnName_AndNamesDifferingInTheCaseOfOtherLetters_AreDifferent()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var team = await RoleAsync(host, "Équipe qualité");

        using var otherCase = await host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), new { name = "équipe qualité", description = "", permissions = Array.Empty<string>() });
        using var ownCase = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{team}", TestUser.Admin(), new { name = "Équipe QUALITÉ", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(host, team) });

        // Only ASCII letters fold (owner's decision, 2026-12-15): É and é are different letters.
        Assert.Equal(HttpStatusCode.Created, otherCase.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownCase.StatusCode);
        Assert.Equal(["Équipe QUALITÉ", "équipe qualité"], (await CreatedAsync(host)).Select(role => role.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TwoCreatesOfTheSameNameAtOnce_OneGets409_AndOneRoleIsStored()
    {
        // The roles lock serializes them, so the second sees the first.
        await using var host = await ApiHost.StartAsync(roles);

        for (var round = 0; round < 5; round++)
        {
            var creates = await Task.WhenAll(
                host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), new { name = $"Caissier {round}", description = "", permissions = Array.Empty<string>() }),
                host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), new { name = $"CAISSIER {round}", description = "", permissions = Array.Empty<string>() }));

            try
            {
                Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], creates.Select(create => create.StatusCode).Order());
            }
            finally
            {
                foreach (var create in creates)
                {
                    create.Dispose();
                }
            }
        }

        Assert.Equal(5, (await CreatedAsync(host)).Count);
    }

    [Fact]
    public async Task TheUniqueIndexes_RefuseADuplicateName_AndASecondTenantAdmin_PastTheHandlersChecks()
    {
        // The tenant has its Tenant Admin from the start.
        await using var host = await ApiHost.StartAsync(roles);
        await using var scope = host.CreateScope(host.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<AccessDbContext>();
        string[] catalog = [Read];
        db.Roles.Add(Role.Create("Auditeur", "", [], catalog, nameTaken: false, UserId.New(), DateTimeOffset.UnixEpoch).Value);
        await db.SaveChangesAsync(Ct);

        db.Roles.Add(Role.Create("AUDITEUR", "", [], catalog, nameTaken: false, UserId.New(), DateTimeOffset.UnixEpoch).Value);
        var duplicateName = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();
        db.Roles.Add(Role.CreateTenantAdmin("Direction", "", catalog, nameTaken: false, null, DateTimeOffset.UnixEpoch).Value);
        var secondAdmin = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));

        Assert.Contains("ix_roles_tenant_id_lower_name", duplicateName.InnerException?.Message, StringComparison.Ordinal);
        Assert.Contains("ix_roles_tenant_id_template_key", secondAdmin.InnerException?.Message, StringComparison.Ordinal);
    }

    // Tenant Admin

    [Fact]
    public async Task TenantAdmin_IsReadWithEveryPermissionOfTheCatalog_ButThoseEveryUserHolds_AndStoresNone()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = await TenantAdminAsync(host);

        var role = await GetOkAsync(host, $"{Roles}/{admin}");

        await using var scope = host.CreateScope(tenantId: null);
        var catalog = scope.ServiceProvider.GetRequiredService<PermissionCatalog>();
        var expected = catalog.Permissions.Where(permission => permission.Reach != PermissionReach.EveryUser).Select(permission => permission.Name).ToArray();
        Assert.Equal(("Administrateur", TenantAdminDescription, string.Join(' ', expected), "tenant_admin", true), Fields(role));
        Assert.Contains(Assign, expected);
        Assert.DoesNotContain("organization.read", expected); // EveryUser
        Assert.Equal(Fields(role), Fields(Assert.Single(Items(await GetOkAsync(host, Roles)))));
        Assert.Equal(new StoredRole(admin, "Administrateur", TenantAdminDescription, [], "tenant_admin", host.TenantId.Value), Assert.Single(await StoredAsync(host)));
    }

    [Fact]
    public async Task APermissionRegisteredAfterTenantAdminWasCreated_IsHeldByIt_WithNoMigration()
    {
        // Phase 1 spec, C2's Done when: a later phase registers a permission, and the Host starts again on the same database.
        await using var before = await ApiHost.StartAsync(roles);
        var admin = await TenantAdminAsync(before);
        var auditor = await RoleAsync(before, "Auditeur", Read);
        var heldBefore = PermissionsOf(await GetOkAsync(before, $"{Roles}/{admin}"));

        await using var after = await ApiHost.StartAsync(
            roles,
            new ApiHostOptions { Database = before.Database, ConfigureServices = services => services.AddPermissions(PermissionReach.OrgUnit, "documents.read") });

        var heldAfter = PermissionsOf(await GetOkAsync(after, $"{Roles}/{admin}"));
        Assert.DoesNotContain("documents.read", heldBefore);
        Assert.Equal(heldBefore.Append("documents.read").Order(StringComparer.Ordinal), heldAfter);
        Assert.Equal([Read], PermissionsOf(await GetOkAsync(after, $"{Roles}/{auditor}")));
        Assert.Empty(Assert.Single(await StoredAsync(after), role => role.Id == admin).Permissions);
    }

    [Fact]
    public async Task TenantAdmin_CanBeRenamed_WhenTheRequestGivesThePermissionsItHolds()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = await TenantAdminAsync(host);
        var held = PermissionsOf(await GetOkAsync(host, $"{Roles}/{admin}"));

        // In any order: it's the set that counts.
        using var response = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{admin}", TestUser.Admin(), new { name = "Direction générale", description = "", permissions = Enumerable.Reverse(held), version = await RoleVersionAsync(host, admin) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Direction générale", "", string.Join(' ', held), "tenant_admin", true), Fields(await ReadJsonAsync(response)));
        Assert.Equal(new StoredRole(admin, "Direction générale", "", [], "tenant_admin", host.TenantId.Value), Assert.Single(await StoredAsync(host)));
    }

    [Fact]
    public async Task TenantAdmin_RefusesOtherPermissions_AndDeletion_With409_AndStaysAsItWas()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = await TenantAdminAsync(host);
        var held = PermissionsOf(await GetOkAsync(host, $"{Roles}/{admin}"));
        var before = await StoredAsync(host);

        using var fewer = await host.SendAsync(HttpMethod.Put, $"{Roles}/{admin}", TestUser.Admin(), new { name = "Direction", description = "", permissions = held.Skip(1), version = await RoleVersionAsync(host, admin) });
        using var none = await host.SendAsync(HttpMethod.Put, $"{Roles}/{admin}", TestUser.Admin(), new { name = "Direction", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(host, admin) });
        using var delete = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{admin}", TestUser.Admin());

        Assert.Equal("access.role.permissions_fixed", (await ReadProblemAsync(fewer, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role.permissions_fixed", (await ReadProblemAsync(none, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role.not_deletable", (await ReadProblemAsync(delete, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
    }

    // Refusals

    [Fact]
    public async Task APermissionOutsideTheCatalog_OrThatEveryUserHolds_Gets400_OnItsIndex()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);
        var before = await StoredAsync(host);

        using var create = await host.SendAsync(
            HttpMethod.Post, Roles, TestUser.Admin(), new { name = "Lecteur", description = "", permissions = new[] { Read, "documents.read", "organization.read" } });
        using var change = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = "Auditeur", description = "", permissions = new List<string> { "organization.read" }, version = await RoleVersionAsync(host, auditor) });

        Assert.Equal(
            [("permissions[1]", "access.role.permission_unknown"), ("permissions[2]", "access.role.permission_every_user")],
            FieldCodes(await ReadProblemAsync(create, 400)));
        Assert.Equal([("permissions[0]", "access.role.permission_every_user")], FieldCodes(await ReadProblemAsync(change, 400)));
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task AnInvalidRequest_Gets400_WithAFieldCodeEach_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);
        var before = await StoredAsync(host);

        using var missing = await host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), new { });
        using var invalid = await host.SendAsync(
            HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = "Audit\neur", description = new string('d', 501), permissions = (string[]?)null, version = await RoleVersionAsync(host, auditor) });
        using var nulls = await host.SendAsync(
            HttpMethod.Post, Roles, TestUser.Admin(), new { name = (string?)null, description = (string?)null, permissions = (string[]?)null });
        using var badId = await host.SendAsync(HttpMethod.Get, $"{Roles}/not-an-id", TestUser.Admin());
        using var badDeleteId = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{Guid.NewGuid():N}", TestUser.Admin());
        using var badPage = await host.SendAsync(HttpMethod.Get, $"{Roles}?pageSize=101&cursor=nope", TestUser.Admin());

        Assert.Equal(
            [("description", "validation.required"), ("name", "validation.required"), ("permissions", "validation.required")],
            FieldCodes(await ReadProblemAsync(missing, 400)));
        Assert.Equal(
            [("description", "validation.length"), ("name", "validation.format"), ("permissions", "validation.required")],
            FieldCodes(await ReadProblemAsync(invalid, 400)));
        Assert.Equal(
            [("description", "validation.required"), ("name", "validation.required"), ("permissions", "validation.required")],
            FieldCodes(await ReadProblemAsync(nulls, 400)));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badDeleteId, 400)).GetProperty("code").GetString());
        Assert.Equal([("cursor", "validation.format"), ("pageSize", "validation.range")], FieldCodes(await ReadProblemAsync(badPage, 400)));
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task WithoutThePermission_EachEndpointGets403WithItsCode_AndChangesNothing()
    {
        // Both permissions have Tenant reach: a user without a role holds neither.
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);
        var before = await StoredAsync(host);

        foreach (var (method, path, body) in Endpoints(auditor))
        {
            using var response = await host.SendAsync(method, path, TestUser.Reader(), body);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task WithoutASession_EachEndpointGets401_AndEachWriteWithoutTheCsrfHeader_403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", Read);

        foreach (var (method, path, body) in Endpoints(auditor))
        {
            using var anonymous = await host.SendAsync(method, path, user: null, body);
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
            if (method != HttpMethod.Get)
            {
                using var withoutCsrf = await host.SendAsync(method, path, TestUser.Admin(), body, csrf: false);
                Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
            }
        }
    }

    [Fact]
    public async Task AnotherTenantsRole_IsNotFound_AndStaysAsItWas_AndNamesAreUniquePerTenant()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var demoAuditor = await RoleAsync(demo, "Auditeur", Read);
        var demoAdmin = await TenantAdminAsync(demo);
        var acmeAuditor = await RoleAsync(acme, "Auditeur", Manage);
        var acmeAdmin = await TenantAdminAsync(acme);
        var before = await StoredAsync(demo);

        foreach (var role in new[] { demoAuditor, demoAdmin })
        {
            using var get = await acme.SendAsync(HttpMethod.Get, $"{Roles}/{role}", TestUser.Admin());
            using var change = await acme.SendAsync(HttpMethod.Put, $"{Roles}/{role}", TestUser.Admin(), new { name = "X", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(acme, role) });
            using var delete = await acme.SendAsync(HttpMethod.Delete, $"{Roles}/{role}", TestUser.Admin());
            Assert.Equal("access.role.not_found", (await ReadProblemAsync(get, 404)).GetProperty("code").GetString());
            Assert.Equal("access.role.not_found", (await ReadProblemAsync(change, 404)).GetProperty("code").GetString());
            Assert.Equal("access.role.not_found", (await ReadProblemAsync(delete, 404)).GetProperty("code").GetString());
        }

        Assert.Equal([acmeAdmin, acmeAuditor], Items(await GetOkAsync(acme, Roles)).Select(IdOf));
        Assert.Equal(before, await StoredAsync(demo));
        Assert.Equal(2, before.Count(role => role.Name == "Auditeur"));
    }

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Endpoints(RoleId role) =>
    [
        (HttpMethod.Get, Roles, null),
        (HttpMethod.Get, $"{Roles}/{role}", null),
        (HttpMethod.Post, Roles, new { name = "Nouveau", description = "", permissions = Array.Empty<string>() }),
        (HttpMethod.Put, $"{Roles}/{role}", new { name = "Autre", description = "", permissions = Array.Empty<string>(), version = "0" }),
        (HttpMethod.Delete, $"{Roles}/{role}", null),
    ];

    internal static async Task<RoleId> RoleAsync(ApiHost host, string name, params string[] permissions)
    {
        using var response = await host.SendAsync(HttpMethod.Post, Roles, TestUser.Admin(), new { name, description = $"Rôle {name}", permissions });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return IdOf(await ReadJsonAsync(response));
    }

    /// <summary>The role's version, as the API gives it, or an empty one for a role that doesn't exist: a change of the role gives it back (E9).</summary>
    internal static async Task<string> RoleVersionAsync(ApiHost host, RoleId role) =>
        (await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT xmin::text FROM access.roles WHERE id = '{role}'", reader => reader.GetString(0), Ct)).SingleOrDefault() ?? "";

    /// <summary>The tenant's Tenant Admin, which <see cref="TestUser.AddToTenantAsync"/> gives every tenant a host serves, with no audit entry.</summary>
    internal static async Task<RoleId> TenantAdminAsync(ApiHost host) =>
        RoleId.From(Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT id FROM access.roles WHERE tenant_id = '{host.TenantId}' AND template_key = '{Role.TenantAdminKey}'",
            reader => reader.GetGuid(0),
            Ct)));

    /// <summary>
    /// Removes the tenant's roles and role assignments, Tenant Admin's included, and gives its administrator a role of the test's own with
    /// <c>access.roles.read</c> and <c>access.roles.manage</c>: a tenant as it was before SGC gave it its default roles (C3), whose administrator
    /// can still read and change them. The database's superuser does it: no event and no audit entry.
    /// </summary>
    internal static async Task WithoutTenantAdminAsync(ApiHost host)
    {
        var tenant = host.TenantId.Value;
        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            $$"""
            DELETE FROM access.role_assignments WHERE tenant_id = '{{tenant}}';
            DELETE FROM access.roles WHERE tenant_id = '{{tenant}}';
            INSERT INTO access.roles (id, tenant_id, name, description, permissions, template_key)
            VALUES ('{{Guid.CreateVersion7()}}', '{{tenant}}', 'Rôles (test)', '', ARRAY['{{Manage}}', '{{Read}}'], NULL);
            INSERT INTO access.role_assignments (id, tenant_id, role_id, principal_type, principal_id, unit_id, include_sub_units, valid_from, valid_to)
            SELECT '{{Guid.CreateVersion7()}}', '{{tenant}}', id, 'User', '{{host.AdminId}}', NULL, false, '2000-01-01T00:00:00Z', NULL
            FROM access.roles WHERE tenant_id = '{{tenant}}';
            INSERT INTO access.authz_versions (tenant_id, version) VALUES ('{{tenant}}', nextval('access.authz_version_seq'))
            ON CONFLICT (tenant_id) DO UPDATE SET version = excluded.version;
            """,
            Ct);
    }

    /// <summary>
    /// Creates the tenant's Tenant Admin as SGC does when it gives a tenant its default roles (C3), and waits for its audit entry:
    /// no endpoint creates one. The tenant has none: see <see cref="WithoutTenantAdminAsync"/>.
    /// </summary>
    internal static async Task<RoleId> CreateTenantAdminAsync(ApiHost host)
    {
        RoleId id = default;
        await host.TrackAsync(async () =>
        {
            await using var scope = host.CreateScope(host.TenantId);
            var services = scope.ServiceProvider;
            var admin = Role.CreateTenantAdmin(
                    "Administrateur",
                    "Toute l'organisation",
                    services.GetRequiredService<PermissionCatalog>().ForRoles(),
                    nameTaken: false,
                    createdBy: null,
                    services.GetRequiredService<TimeProvider>().GetUtcNow())
                .Value;
            var db = services.GetRequiredService<AccessDbContext>();
            db.Roles.Add(admin);
            await db.SaveChangesAsync(Ct);
            id = admin.Id;
        });
        return id;
    }

    internal static async Task<JsonElement> GetOkAsync(ApiHost host, string path)
    {
        using var response = await host.SendAsync(HttpMethod.Get, path, TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static RoleId IdOf(JsonElement role) => RoleId.From(role.GetProperty("id").GetGuid());

    private static string VersionOf(JsonElement role) => role.GetProperty("version").GetString()!;

    private static object NewRole(string name, params string[] permissions) => new { name, description = "", permissions };

    private static object Changed(string name, string version, params string[] permissions) => new { name, description = "", permissions, version };

    private static List<JsonElement> Items(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    private static List<string?> Names(JsonElement page) => [.. Items(page).Select(role => role.GetProperty("name").GetString())];

    // The permissions as one string, in the order of the list, since a tuple compares an array by reference.
    private static (string? Name, string? Description, string Permissions, string? TemplateKey, bool IsBuiltIn) Fields(JsonElement role) =>
    (
        role.GetProperty("name").GetString(),
        role.GetProperty("description").GetString(),
        string.Join(' ', PermissionsOf(role)),
        role.GetProperty("templateKey").GetString(),
        role.GetProperty("isBuiltIn").GetBoolean()
    );

    private static string[] PermissionsOf(JsonElement role) => [.. role.GetProperty("permissions").EnumerateArray().Select(permission => permission.GetString()!)];

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    // The roles a test created: every tenant's but the Tenant Admin each starts with (TestUser.AddToTenantAsync).
    private static async Task<List<StoredRole>> CreatedAsync(ApiHost host) => [.. (await StoredAsync(host)).Where(role => role.TemplateKey != Role.TenantAdminKey)];

    // Every tenant's roles, read past row-level security, in a stable order.
    private static async Task<List<StoredRole>> StoredAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT id, name, description, permissions, template_key, tenant_id FROM access.roles ORDER BY id",
            reader => new StoredRole(
                RoleId.From(reader.GetGuid(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<string[]>(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetGuid(5)),
            Ct);

    // Tenant Admin is the role whose template key is tenant_admin: no column says it apart.
    private sealed record StoredRole(RoleId Id, string Name, string Description, string[] Permissions, string? TemplateKey, Guid TenantId)
    {
        public bool Equals(StoredRole? other) =>
            other is not null && (Id, Name, Description, TemplateKey, TenantId) == (other.Id, other.Name, other.Description, other.TemplateKey, other.TenantId)
            && Permissions.SequenceEqual(other.Permissions, StringComparer.Ordinal);

        public override int GetHashCode() => HashCode.Combine(Id, Name, Description, TemplateKey, TenantId);
    }
}
