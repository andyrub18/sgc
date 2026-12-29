using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Features.Roles;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// What the audit log records of the roles' writes (task C2, ADR-0014, ADR-0022): one entry per write that changes something, by the administrator,
/// with the role's permissions, and before and after a change; nothing for a write that changes nothing or is refused.
/// The entries are real, so a shape the log refuses shows up here (ADR-0023).
/// </summary>
public sealed class RoleFactsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Read = "access.roles.read";

    private const string Manage = "access.roles.manage";

    [Fact]
    public async Task EachRoleWrite_AppendsItsEntry_WithThePermissionsBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        var before = (await host.AuditEntriesAsync()).Count;
        RoleId auditor = default;

        await host.TrackAsync(async () =>
        {
            auditor = RoleId.From(await SendAsync(host, admin, HttpMethod.Post, Roles, new { name = "Auditeur", description = "Lit", permissions = new[] { Read } }));
            await SendAsync(host, admin, HttpMethod.Put, $"{Roles}/{auditor}", new { name = "Gestionnaire", description = "Gère", permissions = new[] { Read, Manage }, version = await RoleVersionAsync(host, auditor) });
            await SendAsync(host, admin, HttpMethod.Delete, $"{Roles}/{auditor}", body: null);
        });

        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).Skip(before).ToList();
        Assert.Equal(["access.role.created", "access.role.changed", "access.role.deleted"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        Assert.Equal(
            [("role", auditor.ToString(), "Auditeur"), ("role", auditor.ToString(), "Gestionnaire"), ("role", auditor.ToString(), "Gestionnaire")],
            entries.Select(entry => (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay)));
        AssertData("""{"name":"Auditeur","description":"Lit","permissions":["access.roles.read"],"templateKey":null}""", entries[0]);
        AssertData(
            """
            {"before":{"name":"Auditeur","description":"Lit","permissions":["access.roles.read"]},
             "after":{"name":"Gestionnaire","description":"Gère","permissions":["access.roles.manage","access.roles.read"]}}
            """,
            entries[1]);
        AssertData("""{"name":"Gestionnaire","description":"Gère","permissions":["access.roles.manage","access.roles.read"],"templateKey":null}""", entries[2]);
    }

    [Fact]
    public async Task TenantAdminsCreation_BySgc_HasNoActor_AndListsTheCatalog_AndItsRename_ListsItBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await WithoutTenantAdminAsync(host);
        var before = (await host.AuditEntriesAsync()).Count;
        var tenantAdmin = await CreateTenantAdminAsync(host);
        await using var scope = host.CreateScope(tenantId: null);
        var held = scope.ServiceProvider.GetRequiredService<PermissionCatalog>().ForRoles();
        var catalog = JsonSerializer.Serialize(held);

        await host.TrackAsync(async () => await SendAsync(
            host, TestUser.Admin(), HttpMethod.Put, $"{Roles}/{tenantAdmin}",
            new { name = "Direction", description = "Toute l'organisation", permissions = held, version = await RoleVersionAsync(host, tenantAdmin) }));

        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).Skip(before).ToList();
        Assert.Equal(["access.role.created", "access.role.changed"], entries.Select(entry => entry.Action));
        Assert.Null(entries[0].ActorUserId);
        Assert.Equal(("role", tenantAdmin.ToString(), "Administrateur"), (entries[0].SubjectType, entries[0].SubjectId, entries[0].SubjectDisplay));
        AssertData($$"""{"name":"Administrateur","description":"Toute l'organisation","permissions":{{catalog}},"templateKey":"tenant_admin"}""", entries[0]);
        AssertData(
            $$$"""
            {"before":{"name":"Administrateur","description":"Toute l'organisation","permissions":{{{catalog}}}},
             "after":{"name":"Direction","description":"Toute l'organisation","permissions":{{{catalog}}}}}
            """,
            entries[1]);
    }

    [Fact]
    public async Task AWriteThatChangesNothing_OrIsRefused_AppendsNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        RoleId auditor = default;
        await host.TrackAsync(async () =>
        {
            auditor = await RoleAsync(host, "Auditeur", Read, Manage);
            await RoleAsync(host, "Gestionnaire");
        });
        var tenantAdmin = await TenantAdminAsync(host);
        var before = await host.AuditEntriesAsync();

        await host.TrackAsync(async () =>
        {
            using var stale = await host.SendAsync(
                HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = "Contrôle interne", description = "", permissions = new[] { Read }, version = "0" });
            // The same values, once trimmed and sorted.
            using var same = await host.SendAsync(
                HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = " Auditeur", description = "Rôle Auditeur ", permissions = new[] { Read, Manage, Read }, version = await RoleVersionAsync(host, auditor) });
            using var taken = await host.SendAsync(
                HttpMethod.Put, $"{Roles}/{auditor}", TestUser.Admin(), new { name = "GESTIONNAIRE", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(host, auditor) });
            using var fixedPermissions = await host.SendAsync(
                HttpMethod.Put, $"{Roles}/{tenantAdmin}", TestUser.Admin(), new { name = "Direction", description = "", permissions = Array.Empty<string>(), version = await RoleVersionAsync(host, tenantAdmin) });
            using var builtIn = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{tenantAdmin}", TestUser.Admin());
            Assert.Equal(
                [HttpStatusCode.Conflict, HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict],
                new[] { stale, same, taken, fixedPermissions, builtIn }.Select(response => response.StatusCode));
        });

        Assert.Equal(before.Select(entry => entry.Id), (await host.AuditEntriesAsync()).Select(entry => entry.Id));
    }

    private static async Task<Guid> SendAsync(ApiHost host, TestUser user, HttpMethod method, string path, object? body)
    {
        using var response = await host.SendAsync(method, path, user, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
        return response.StatusCode == HttpStatusCode.NoContent ? Guid.Empty : (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static void AssertData(string expected, AuditEntry entry)
    {
        using var stored = JsonDocument.Parse(entry.Data);
        using var wanted = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted.RootElement, stored.RootElement), $"{entry.Action}: expected {expected}, stored {entry.Data}.");
    }
}
