using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.DefaultRoles;
using Sgc.Modules.Identity.Contracts;
using static Sgc.IntegrationTests.Access.RolesTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// The step that gives a tenant its default roles (Phase 1 task C3): Tenant Admin and a copy of each template, named in the tenant's default language.
/// It can run again: it creates what a template never gave the tenant, adds to a copy only the permissions its template gained since, and recreates,
/// renames and removes nothing (project owner, 2026-12-15). A later release's templates are built here as the step's argument.
/// That the Host runs it for the development tenant when it starts is <c>DevelopmentTenantSeedingTests</c>'.
/// </summary>
public sealed class DefaultRolesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static readonly string[] _keys = ["tenant_admin", "quality_manager", "author", "approver", "reader", "auditor"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheFirstRun_GivesTenantAdminAndACopyOfEachTemplate_NamedInTheTenantsLanguage_WithTheirFacts()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await WithoutTenantAdminAsync(host);

        var result = await ApplyAsync(host);

        Assert.Equal(new DefaultRolesResult(_keys, [], []), result, ResultComparer.Instance);
        Assert.Equal(
            [
                ("tenant_admin", "Administrateur", ""), ("quality_manager", "Responsable qualité", ""), ("author", "Auteur", ""),
                ("approver", "Approbateur", ""), ("reader", "Lecteur", ""), ("auditor", "Auditeur", "access.roles.read audit.read audit.verify identity.users.read"),
            ],
            OrderByKey(await TemplatedAsync(host)).Select(role => (role.TemplateKey, role.Name, string.Join(' ', role.Permissions))));
        Assert.All(await StoredAsync(host), role => Assert.Equal(host.TenantId.Value, role.TenantId));

        // What each template gave the tenant; Tenant Admin has no grant, since it holds every permission.
        Assert.Equal(
            [("approver", ""), ("auditor", "access.roles.read audit.read audit.verify identity.users.read"), ("author", ""), ("quality_manager", ""), ("reader", "")],
            (await GrantsAsync(host)).Select(grant => (grant.TemplateKey, string.Join(' ', grant.Permissions))));

        // SGC created them: no actor.
        var entries = await host.AuditEntriesAsync();
        Assert.Equal(6, entries.Count(entry => entry.Action == "access.role.created"));
        Assert.All(entries, entry => Assert.Null(entry.ActorUserId));
        var auditor = Assert.Single(entries, entry => entry.SubjectDisplay == "Auditeur");
        AssertData(
            """{"name":"Auditeur","description":"Consulte le journal d'audit, les rôles et les utilisateurs, sans rien modifier.","permissions":["access.roles.read","audit.read","audit.verify","identity.users.read"],"templateKey":"auditor"}""",
            auditor.Data);
    }

    [Fact]
    public async Task ASecondRun_ChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var (rolesBefore, grantsBefore, entriesBefore) = (await StoredAsync(host), await GrantsAsync(host), (await host.AuditEntriesAsync()).Count);

        var result = await ApplyAsync(host);

        Assert.Equal(new DefaultRolesResult([], [], []), result, ResultComparer.Instance);
        Assert.Equal(rolesBefore, await StoredAsync(host));
        Assert.Equal(grantsBefore, await GrantsAsync(host));
        Assert.Equal(entriesBefore, (await host.AuditEntriesAsync()).Count);
    }

    [Fact]
    public async Task ARunAfterATemplateGainedAPermission_AddsItToTheEditedCopy_WithoutTouchingTheRest()
    {
        // Phase 1 spec, C3's Done when. The tenant renamed its Auditor, took audit.verify away and gave it organization.import; it renamed Reader too.
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var auditor = KeyedId(await StoredAsync(host), "auditor");
        var reader = KeyedId(await StoredAsync(host), "reader");
        await host.TrackAsync(async () =>
        {
            await SendOkAsync(host, HttpMethod.Put, $"{Roles}/{auditor}", new { name = "Contrôle interne", description = "", permissions = new List<string> { "access.roles.read", "audit.read", "organization.import" }, version = await RoleVersionAsync(host, auditor) });
            await SendOkAsync(host, HttpMethod.Put, $"{Roles}/{reader}", new { name = "Lecteurs", description = "Tous", permissions = new List<string>(), version = await RoleVersionAsync(host, reader) });
        });
        var before = await StoredAsync(host);
        var entriesBefore = (await host.AuditEntriesAsync()).Count;

        // A later release: Auditor gains access.assignments.manage, and still lists audit.verify.
        var later = Later(template => template.Key == "auditor" ? template with { Permissions = [.. template.Permissions, "access.assignments.manage"] } : template);
        var result = await ApplyAsync(host, later);

        Assert.Equal(new DefaultRolesResult([], ["auditor"], []), result, ResultComparer.Instance);
        var after = await StoredAsync(host);
        var changed = Assert.Single(after, role => role.Id == auditor);
        Assert.Equal(("Contrôle interne", "", "access.assignments.manage access.roles.read audit.read organization.import"), (changed.Name, changed.Description, string.Join(' ', changed.Permissions)));
        Assert.Equal(before.Where(role => role.Id != auditor), after.Where(role => role.Id != auditor));
        Assert.Contains("access.assignments.manage", Assert.Single(await GrantsAsync(host), grant => grant.TemplateKey == "auditor").Permissions);

        // Its fact: SGC changed it, with the permissions before and after.
        var entry = Assert.Single((await host.AuditEntriesAsync()).Skip(entriesBefore));
        Assert.Equal(("access.role.changed", (Guid?)null, "Contrôle interne"), (entry.Action, entry.ActorUserId?.Value, entry.SubjectDisplay));
        AssertData(
            """
            {"before":{"name":"Contrôle interne","description":"","permissions":["access.roles.read","audit.read","organization.import"]},
             "after":{"name":"Contrôle interne","description":"","permissions":["access.assignments.manage","access.roles.read","audit.read","organization.import"]}}
            """,
            entry.Data);

        // And once given, never again.
        Assert.Equal(new DefaultRolesResult([], [], []), await ApplyAsync(host, later), ResultComparer.Instance);
    }

    [Fact]
    public async Task ATenantSeededBeforeD6_GetsTheUsersReading_OnItsAuditor_AtTheNextRun()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host, Later(template => template with { Permissions = [.. template.Permissions.Except([IdentityPermissions.ReadUsers])] }));
        Assert.Equal(["access.roles.read", "audit.read", "audit.verify"], Assert.Single(await StoredAsync(host), role => role.TemplateKey == "auditor").Permissions);

        var result = await ApplyAsync(host);

        Assert.Equal(new DefaultRolesResult([], ["auditor"], []), result, ResultComparer.Instance);
        Assert.Contains(IdentityPermissions.ReadUsers, Assert.Single(await StoredAsync(host), role => role.TemplateKey == "auditor").Permissions);
    }

    [Fact]
    public async Task APermissionATemplateGains_ThatAnAdministratorAlreadyGaveTheCopy_ChangesNothingButTheGrant()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var auditor = KeyedId(await StoredAsync(host), "auditor");
        await host.TrackAsync(async () => await SendOkAsync(
            host, HttpMethod.Put, $"{Roles}/{auditor}",
            new { name = "Auditeur", description = "", permissions = new List<string> { "access.assignments.manage", "access.roles.read", "audit.read", "audit.verify" }, version = await RoleVersionAsync(host, auditor) }));
        var (before, entriesBefore) = (await StoredAsync(host), (await host.AuditEntriesAsync()).Count);

        var result = await ApplyAsync(
            host, Later(template => template.Key == "auditor" ? template with { Permissions = [.. template.Permissions, "access.assignments.manage"] } : template));

        Assert.Equal(new DefaultRolesResult([], [], []), result, ResultComparer.Instance);
        Assert.Equal(before, await StoredAsync(host));
        Assert.Equal(entriesBefore, (await host.AuditEntriesAsync()).Count);
        Assert.Contains("access.assignments.manage", Assert.Single(await GrantsAsync(host), grant => grant.TemplateKey == "auditor").Permissions);
    }

    [Fact]
    public async Task ACopyWithoutAGrant_KeepsWhatItHas_AndGetsAGrantOfItsTemplatesPermissions()
    {
        // Nothing creates one today: a database seeded before the grants existed would have them. The step takes the template's permissions
        // as given, and leaves the copy as it is, rather than create a second copy, which the roles' unique template key would refuse.
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var auditor = KeyedId(await StoredAsync(host), "auditor");
        await host.TrackAsync(async () => await SendOkAsync(
            host, HttpMethod.Put, $"{Roles}/{auditor}", new { name = "Auditeur", description = "", permissions = new List<string> { "audit.read" }, version = await RoleVersionAsync(host, auditor) }));
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, "DELETE FROM access.role_template_grants WHERE template_key = 'auditor'", Ct);
        var (before, entriesBefore) = (await StoredAsync(host), (await host.AuditEntriesAsync()).Count);

        var result = await ApplyAsync(host);

        Assert.Equal(new DefaultRolesResult([], [], []), result, ResultComparer.Instance);
        Assert.Equal(before, await StoredAsync(host));
        Assert.Equal(entriesBefore, (await host.AuditEntriesAsync()).Count);
        Assert.Equal(
            ["access.roles.read", "audit.read", "audit.verify", "identity.users.read"], Assert.Single(await GrantsAsync(host), grant => grant.TemplateKey == "auditor").Permissions);
    }

    [Fact]
    public async Task ACopyTheTenantDeleted_IsntCreatedAgain_EvenWhenItsTemplateGainsAPermission()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var reader = KeyedId(await StoredAsync(host), "reader");
        await host.TrackAsync(() => SendOkAsync(host, HttpMethod.Delete, $"{Roles}/{reader}", body: null));
        var before = await StoredAsync(host);

        var again = await ApplyAsync(host);
        var later = await ApplyAsync(host, Later(template => template.Key == "reader" ? template with { Permissions = ["audit.read"] } : template));

        Assert.Equal(new DefaultRolesResult([], [], []), again, ResultComparer.Instance);
        Assert.Equal(new DefaultRolesResult([], [], []), later, ResultComparer.Instance);
        Assert.Equal(before, await StoredAsync(host));
        Assert.Equal(["audit.read"], Assert.Single(await GrantsAsync(host), grant => grant.TemplateKey == "reader").Permissions);
    }

    [Fact]
    public async Task ARoleWhoseTemplateSgcNoLongerShips_IsLeftAlone()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var before = await StoredAsync(host);

        var result = await ApplyAsync(host, Later(template => template.Key == "approver" ? null : template));

        Assert.Equal(new DefaultRolesResult([], [], []), result, ResultComparer.Instance);
        Assert.Equal(before, await StoredAsync(host));
        Assert.Contains(await StoredAsync(host), role => role.TemplateKey == "approver");
    }

    [Fact]
    public async Task ATemplateALaterReleaseAdds_IsCreatedOnce_ForATenantThatHasTheOthers()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);
        var later = Later(template => template, Template("reviewer", "Relecteur", "audit.read"));

        var first = await ApplyAsync(host, later);
        var second = await ApplyAsync(host, later);

        Assert.Equal(new DefaultRolesResult(["reviewer"], [], []), first, ResultComparer.Instance);
        Assert.Equal(new DefaultRolesResult([], [], []), second, ResultComparer.Instance);
        var reviewer = Assert.Single(await StoredAsync(host), role => role.TemplateKey == "reviewer");
        Assert.Equal(("Relecteur", "audit.read"), (reviewer.Name, string.Join(' ', reviewer.Permissions)));
    }

    [Fact]
    public async Task TheNames_AreInTheTenantsDefaultLanguage_AndOnlyTheScopesTenantGetsThem()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await using var globex = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "globex" });
        await WithoutTenantAdminAsync(acme);
        await WithoutTenantAdminAsync(globex);
        await PostgresFixture.ExecuteAsync(demo.Database.Superuser, "UPDATE tenancy.tenants SET default_locale = 'ht' WHERE slug = 'acme'", Ct);
        await PostgresFixture.ExecuteAsync(demo.Database.Superuser, "UPDATE tenancy.tenants SET default_locale = 'en' WHERE slug = 'globex'", Ct);

        await ApplyAsync(acme);
        await ApplyAsync(globex);

        var stored = await TemplatedAsync(demo);
        Assert.Equal(["tenant_admin"], stored.Where(role => role.TenantId == demo.TenantId.Value).Select(role => role.TemplateKey)); // its test admin's (TestUser)
        Assert.Equal(
            ["Administratè", "Responsab kalite", "Otè", "Apwobatè", "Lektè", "Oditè"],
            OrderByKey(stored.Where(role => role.TenantId == acme.TenantId.Value)).Select(role => role.Name));
        Assert.Equal(
            ["Tenant Admin", "Quality Manager", "Author", "Approver", "Reader", "Auditor"],
            OrderByKey(stored.Where(role => role.TenantId == globex.TenantId.Value)).Select(role => role.Name));
    }

    [Fact]
    public async Task ATemplateWhoseNameAnotherRoleHas_IsSkipped_AndCreatedAtTheNextRun_OnceThatRoleIsRenamed()
    {
        // Tenant Admin too: the tenant has none until it renames its own role.
        await using var host = await ApiHost.StartAsync(roles);
        await WithoutTenantAdminAsync(host);
        var ownAuditor = await RoleAsync(host, "AUDITEUR", "audit.read");
        var ownAdmin = await RoleAsync(host, "administrateur");

        var first = await ApplyAsync(host);

        Assert.Equal(
            new DefaultRolesResult(_keys.Except(["tenant_admin", "auditor"]).ToList(), [], ["tenant_admin", "auditor"]), first, ResultComparer.Instance);
        Assert.DoesNotContain(await StoredAsync(host), role => role.TemplateKey is "auditor" or "tenant_admin");
        Assert.DoesNotContain(await GrantsAsync(host), grant => grant.TemplateKey == "auditor");

        await SendOkAsync(host, HttpMethod.Put, $"{Roles}/{ownAuditor}", new { name = "Audit externe", description = "", permissions = new List<string> { "audit.read" }, version = await RoleVersionAsync(host, ownAuditor) });
        await SendOkAsync(host, HttpMethod.Put, $"{Roles}/{ownAdmin}", new { name = "Direction", description = "", permissions = new List<string>(), version = await RoleVersionAsync(host, ownAdmin) });
        var second = await ApplyAsync(host);

        Assert.Equal(new DefaultRolesResult(["tenant_admin", "auditor"], [], []), second, ResultComparer.Instance);
        Assert.Equal("Auditeur", Assert.Single(await StoredAsync(host), role => role.TemplateKey == "auditor").Name);
        Assert.Equal("Administrateur", Assert.Single(await StoredAsync(host), role => role.TemplateKey == "tenant_admin").Name);
    }

    [Fact]
    public async Task AUserCreatingATemplatesNameWhileTheStepRuns_GetsA409_NotA500_AndOneRoleHasTheName()
    {
        // The roles lock serializes them: whichever comes second sees the first, and the step skips a name a user took.
        await using var host = await ApiHost.StartAsync(roles);
        await ApplyAsync(host);

        for (var round = 0; round < 5; round++)
        {
            var later = Later(template => template, Template($"extra_{round}", $"Extra {round}"));
            HttpStatusCode created = default;
            DefaultRolesResult result = null!;
            await host.TrackAsync(async () =>
            {
                var step = RunAsync(host, later);
                using var response = await host.SendAsync(
                    HttpMethod.Post, Roles, TestUser.Admin(), new { name = $"EXTRA {round}", description = "", permissions = new List<string>() });
                created = response.StatusCode;
                result = await step;
            });

            Assert.True(created is HttpStatusCode.Created or HttpStatusCode.Conflict, $"POST /roles: {(int)created}");
            string[] skipped = created == HttpStatusCode.Created ? [$"extra_{round}"] : [];
            Assert.Equal(skipped, result.Skipped);
            Assert.Single(await StoredAsync(host), role => Role.NameKey(role.Name) == $"extra {round}");
        }
    }

    /// <summary>Runs the step in the Host's tenant, with <paramref name="templates"/> or the shipped ones, and waits for its facts.</summary>
    internal static async Task<DefaultRolesResult> ApplyAsync(ApiHost host, RoleTemplates? templates = null)
    {
        DefaultRolesResult result = null!;
        await host.TrackAsync(async () => result = await RunAsync(host, templates));
        return result;
    }

    private static async Task<DefaultRolesResult> RunAsync(ApiHost host, RoleTemplates? templates)
    {
        await using var scope = host.CreateScope(host.TenantId);
        var step = templates is null
            ? scope.ServiceProvider.GetRequiredService<DefaultRoles>()
            : ActivatorUtilities.CreateInstance<DefaultRoles>(scope.ServiceProvider, templates);
        return await step.ApplyAsync(Ct);
    }

    // The shipped templates as a later release changes them: change returns a template's new form, or null to remove it.
    private static RoleTemplates Later(Func<RoleTemplate, RoleTemplate?> change, params RoleTemplate[] added) =>
        new(RoleTemplates.Default.TenantAdmin, [.. RoleTemplates.Default.Copies.Select(change).OfType<RoleTemplate>(), .. added]);

    private static RoleTemplate Template(string key, string name, params string[] permissions) =>
        new(key, permissions, new Dictionary<string, RoleText> { ["fr"] = new(name, ""), ["ht"] = new(name, ""), ["en"] = new(name, "") });

    private static async Task SendOkAsync(ApiHost host, HttpMethod method, string path, object? body)
    {
        using var response = await host.SendAsync(method, path, TestUser.Admin(), body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
    }

    private static RoleId KeyedId(IEnumerable<StoredRole> stored, string key) => Assert.Single(stored, role => role.TemplateKey == key).Id;

    private static IEnumerable<StoredRole> OrderByKey(IEnumerable<StoredRole> stored) =>
        stored.OrderBy(role => Array.IndexOf(_keys, role.TemplateKey));

    private static void AssertData(string expected, string stored)
    {
        using var storedJson = JsonDocument.Parse(stored);
        using var wanted = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted.RootElement, storedJson.RootElement), $"Expected {expected}, stored {stored}.");
    }

    // Every tenant's roles that a template gave, without those of WithoutTenantAdminAsync.
    private static async Task<List<StoredRole>> TemplatedAsync(ApiHost host) => [.. (await StoredAsync(host)).Where(role => role.TemplateKey is not null)];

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

    // Every tenant's grants, read past row-level security, by template key.
    private static async Task<List<StoredGrant>> GrantsAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT template_key, permissions, tenant_id FROM access.role_template_grants ORDER BY tenant_id, template_key",
            reader => new StoredGrant(reader.GetString(0), reader.GetFieldValue<string[]>(1), reader.GetGuid(2)),
            Ct);

    private sealed record StoredRole(RoleId Id, string Name, string Description, string[] Permissions, string? TemplateKey, Guid TenantId)
    {
        public bool Equals(StoredRole? other) =>
            other is not null && (Id, Name, Description, TemplateKey, TenantId) == (other.Id, other.Name, other.Description, other.TemplateKey, other.TenantId)
            && Permissions.SequenceEqual(other.Permissions, StringComparer.Ordinal);

        public override int GetHashCode() => HashCode.Combine(Id, Name, Description, TemplateKey, TenantId);
    }

    private sealed record StoredGrant(string TemplateKey, string[] Permissions, Guid TenantId)
    {
        public bool Equals(StoredGrant? other) =>
            other is not null && (TemplateKey, TenantId) == (other.TemplateKey, other.TenantId) && Permissions.SequenceEqual(other.Permissions, StringComparer.Ordinal);

        public override int GetHashCode() => HashCode.Combine(TemplateKey, TenantId);
    }

    // A result's lists compared by their items, in order.
    private sealed class ResultComparer : IEqualityComparer<DefaultRolesResult>
    {
        public static ResultComparer Instance { get; } = new();

        public bool Equals(DefaultRolesResult? x, DefaultRolesResult? y) =>
            x is not null && y is not null && x.Created.SequenceEqual(y.Created) && x.Changed.SequenceEqual(y.Changed) && x.Skipped.SequenceEqual(y.Skipped);

        public int GetHashCode(DefaultRolesResult obj) => obj.Created.Count;
    }
}
