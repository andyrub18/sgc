using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.ImportTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The invitations (Phase 1 task D3, ADR-0027): <c>POST /api/v1/users/invitations</c> and <c>POST /api/v1/users/{id}/invitation/resend</c>,
/// with <c>identity.users.manage</c> (Tenant Admin's: <c>TestUser.Admin()</c>), in the request's tenant only. The identity provider is
/// <see cref="FakeIdentityProvider"/>; <see cref="InvitationFlowTests"/> runs an invitation through Keycloak. The email's handler is in
/// <see cref="InvitationEmailTests"/>.
/// </summary>
public sealed class InvitationsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Invitations = "/api/v1/users/invitations";

    private static readonly TimeSpan _sevenDays = TimeSpan.FromDays(7);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Inviting

    [Fact]
    public async Task Invite_Returns201_StoresTheUserInvited_WithTheProvidersNewAccount_AndTheProviderSendsTheEmail()
    {
        await using var host = await ApiHost.StartAsync(roles);
        HttpResponseMessage response = null!;

        await host.TrackAsync(async () => response = await host.SendAsync(
            HttpMethod.Post, Invitations, TestUser.Admin(), new { email = " Ada.Lovelace@Example.test ", firstName = " Ada ", lastName = "Lovelace\n" }));

        using (response)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var id = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
            Assert.Equal($"/api/v1/users/{id}", response.Headers.Location?.OriginalString);

            // The tenant's default language, which the user follows: no language of their own (owner's decision, 2026-12-19).
            Assert.Equal(new NewProviderUser("Ada.Lovelace@Example.test", "Ada", "Lovelace", "fr"), Assert.Single(host.IdentityProvider.CreateCalls));
            var user = Assert.Single(await InvitedAsync(host));
            Assert.Equal(
                new StoredUser(id, host.TenantId.Value, ApiHost.Issuer, user.Subject, "Ada.Lovelace@Example.test", "Ada Lovelace", "Invited", null, null),
                user);
            Assert.Equal((user.Subject, _sevenDays), Assert.Single(host.IdentityProvider.SendCalls));
        }
    }

    [Fact]
    public async Task Invite_InALanguage_KeepsItAsTheUsersOwn_AndTheProviderSpeaksIt()
    {
        await using var host = await ApiHost.StartAsync(roles);

        await InviteAsync(host, "ada@example.test", language: "en");

        Assert.Equal("en", Assert.Single(host.IdentityProvider.CreateCalls).Locale);
        Assert.Equal("en", Assert.Single(await InvitedAsync(host)).Locale);
    }

    [Fact]
    public async Task Invite_AppendsUserInvited_ByTheAdministrator_WithTheLanguage_ButNotTheAddress()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var before = (await host.AuditEntriesAsync()).Count;

        var id = await InviteAsync(host, "ada@example.test", "Ada", "Lovelace");

        var entry = Assert.Single((await host.AuditEntriesAsync()).Skip(before));
        Assert.Equal("identity.user.invited", entry.Action);
        Assert.Equal((UserId?)host.AdminId, entry.ActorUserId);
        Assert.Equal(("user", id.ToString(), "Ada Lovelace"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
        AssertData("""{"language":"fr","existingAccount":false}""", entry);
    }

    [Fact]
    public async Task Invite_OfAnAddressTheProviderHasAnAccountFor_TakesThatAccount_AndTheEntrySaysSo()
    {
        // ADR-0027: an earlier invitation that failed after the provider created the account, or an account of another tenant of the realm.
        await using var host = await ApiHost.StartAsync(roles);
        var subject = host.IdentityProvider.AddAccount("ada@example.test");

        await InviteAsync(host, "ADA@example.test", language: "ht");

        Assert.Equal(subject, Assert.Single(await InvitedAsync(host)).Subject);
        Assert.Equal((subject, _sevenDays), Assert.Single(host.IdentityProvider.SendCalls));
        AssertData("""{"language":"ht","existingAccount":true}""", (await host.AuditEntriesAsync()).Last());
    }

    [Fact]
    public async Task Invite_OfAnAddressAUserOfTheTenantHas_WhateverItsCase_Is409_AndTheProviderIsntAsked()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await InviteAsync(host, "ada@example.test");
        await UserAsync(host, "Jean Pierre", email: "jean@example.test");
        await UserAsync(host, "Rose Célestin", deactivated: true, email: "rose@example.test");

        foreach (var email in new[] { "ADA@EXAMPLE.TEST", " ada@example.test", "Jean@Example.Test", "rose@example.test" })
        {
            using var response = await host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { email, firstName = "Autre", lastName = "Personne" });
            Assert.Equal("identity.user.email_taken", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        }

        Assert.Single(host.IdentityProvider.CreateCalls);
        Assert.Single(await InvitedAsync(host));
    }

    [Fact]
    public async Task Invite_OfAnAccountThatIsAUserOfTheTenantUnderAnotherAddress_Is409()
    {
        // An operator changed the account's address at the provider: the provider finds the account by its new address, which SGC doesn't know yet.
        await using var host = await ApiHost.StartAsync(roles);
        await InviteAsync(host, "ada@example.test");
        host.IdentityProvider.ChangeAddress("ada@example.test", "ada.king@example.test");

        using var response = await host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada.king@example.test", firstName = "Ada", lastName = "King" });

        Assert.Equal("identity.user.email_taken", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        Assert.Equal("ada@example.test", Assert.Single(await InvitedAsync(host)).Email);
    }

    [Fact]
    public async Task Invite_OfTheSameAddressTwiceAtOnce_SavesOneUser_AndRefusesTheOther()
    {
        // Both requests pass the first check and get the same account, then wait for the tenant's lock: the second sees the first's user.
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.GatherCreateCalls(2);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 2).Select(_ => host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada@example.test", firstName = "Ada", lastName = "Lovelace" })));

        try
        {
            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(response => response.StatusCode).Order());
            Assert.Equal(2, host.IdentityProvider.CreateCalls.Count);
            Assert.Single(await InvitedAsync(host));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Invite_OfAnAddressAUserOfAnotherTenantHas_IsAccepted()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });

        var demos = await InviteAsync(demo, "ada@example.test");
        var acmes = await InviteAsync(acme, "ada@example.test");

        Assert.Equal(
            new[] { (demo.TenantId.Value, demos.Value), (acme.TenantId.Value, acmes.Value) }.Order(),
            (await InvitedAsync(demo)).Select(user => (user.TenantId, user.Id)).Order());
    }

    [Fact]
    public async Task Invite_InALanguageTheTenantDoesntEnable_Is400_AndTheProviderIsntAsked()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE tenancy.tenants SET enabled_locales = ARRAY['fr', 'ht'] WHERE id = '{host.TenantId}'", Ct);

        using var response = await host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada@example.test", firstName = "Ada", lastName = "Lovelace", language = "en" });

        Assert.Equal("identity.invitation.language_not_enabled", (await ReadProblemAsync(response, 400)).GetProperty("code").GetString());
        Assert.Empty(host.IdentityProvider.CreateCalls);
        Assert.Empty(await InvitedAsync(host));
    }

    [Theory]
    [InlineData("unavailable", 503, "identity.provider.unavailable")]
    [InlineData("refused", 409, "identity.provider.refused")]
    public async Task Invite_WhenTheProviderFails_AnswersItsError_AndSavesNothing(string failure, int status, string code)
    {
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.CreateError = _ => failure == "unavailable" ? IdentityErrors.IdentityProviderUnavailable : IdentityErrors.IdentityProviderRefused;
        var before = (await host.AuditEntriesAsync()).Count;
        HttpResponseMessage response = null!;

        await host.TrackAsync(async () => response = await host.SendAsync(
            HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada@example.test", firstName = "Ada", lastName = "Lovelace" }));

        using (response)
        {
            Assert.Equal(code, (await ReadProblemAsync(response, status)).GetProperty("code").GetString());
        }

        Assert.Empty(await InvitedAsync(host));
        Assert.Empty(host.IdentityProvider.SendCalls);
        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);

        // The administrator tries again once the provider is back.
        host.IdentityProvider.CreateError = _ => null;
        await InviteAsync(host, "ada@example.test");
        Assert.Single(await InvitedAsync(host));
    }

    [Fact]
    public async Task Invite_WhenTheSaveFailsAfterTheProviderCreatedTheAccount_SavesNothing_AndTheNextAttemptTakesThatAccount()
    {
        // A trigger refuses the user's row, after the provider created the account: the request fails, and the account stays at the provider.
        await using var host = await ApiHost.StartAsync(roles);
        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            """
            CREATE FUNCTION identity.test_refuse_user() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test'; END $$;
            CREATE TRIGGER test_refuse_user BEFORE INSERT ON identity.users FOR EACH ROW EXECUTE FUNCTION identity.test_refuse_user();
            """,
            Ct);
        var before = (await host.AuditEntriesAsync()).Count;
        HttpResponseMessage failed = null!;

        await host.TrackAsync(async () => failed = await host.SendAsync(
            HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada@example.test", firstName = "Ada", lastName = "Lovelace" }));

        using (failed)
        {
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }

        Assert.Empty(await InvitedAsync(host));
        Assert.Empty(host.IdentityProvider.SendCalls);
        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);

        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser, "DROP TRIGGER test_refuse_user ON identity.users; DROP FUNCTION identity.test_refuse_user();", Ct);
        await InviteAsync(host, "ada@example.test");

        var subject = host.IdentityProvider.AddAccount("ada@example.test"); // the account the first attempt created
        Assert.Equal(2, host.IdentityProvider.CreateCalls.Count);
        Assert.Equal(subject, Assert.Single(await InvitedAsync(host)).Subject);
        Assert.Equal((subject, _sevenDays), Assert.Single(host.IdentityProvider.SendCalls));
        AssertData("""{"language":"fr","existingAccount":true}""", (await host.AuditEntriesAsync()).Last());
    }

    [Fact]
    public async Task Invite_WithInvalidInput_Is400_WithEachFieldsCode_AndTheProviderIsntAsked()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var empty = await host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { });
        using var blank = await host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { email = " ", firstName = "", lastName = "\t", language = (string?)null });
        using var wrong = await host.SendAsync(
            HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada", firstName = "<Ada>", lastName = new string('L', 101), language = "de" });

        Assert.Equal(
            [("email", "validation.required"), ("firstName", "validation.required"), ("lastName", "validation.required")],
            FieldCodes(await ReadProblemAsync(empty, 400)));
        Assert.Equal(
            [("email", "validation.required"), ("firstName", "validation.required"), ("lastName", "validation.required")],
            FieldCodes(await ReadProblemAsync(blank, 400)));
        Assert.Equal(
            [("email", "validation.format"), ("firstName", "validation.format"), ("language", "identity.invitation.language_not_supported"), ("lastName", "validation.length")],
            FieldCodes(await ReadProblemAsync(wrong, 400)));
        Assert.Empty(host.IdentityProvider.CreateCalls);
    }

    // Sending again

    [Fact]
    public async Task Resend_OfAnInvitedUser_Returns202_TheProviderSendsANewEmail_AndTheLogRecordsIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test", "Ada", "Lovelace");
        var subject = Assert.Single(await InvitedAsync(host)).Subject;
        HttpResponseMessage response = null!;

        await host.TrackAsync(async () => response = await host.SendAsync(HttpMethod.Post, ResendPath(ada), TestUser.Admin()));

        using (response)
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        Assert.Equal([(subject, _sevenDays), (subject, _sevenDays)], host.IdentityProvider.SendCalls);
        var entry = (await host.AuditEntriesAsync()).Last();
        Assert.Equal("identity.user.invitation_resent", entry.Action);
        Assert.Equal((UserId?)host.AdminId, entry.ActorUserId);
        Assert.Equal(("user", ada.ToString(), "Ada Lovelace"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
        AssertData("{}", entry);
        Assert.Equal("Invited", Assert.Single(await InvitedAsync(host)).Status);
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Deactivated")]
    public async Task Resend_OfAUserWhoSignedIn_OrIsDeactivated_Is409_AndSendsNothing(string status)
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = '{status}' WHERE id = '{ada}'", Ct);
        var before = (await host.AuditEntriesAsync()).Count;

        using var response = await host.SendAsync(HttpMethod.Post, ResendPath(ada), TestUser.Admin());

        Assert.Equal("identity.invitation.not_pending", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        Assert.Single(host.IdentityProvider.SendCalls);
        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);
    }

    [Fact]
    public async Task Resend_OfAnUnknownUser_OrAnotherTenantsUser_Is404_AndOfAnIdThatIsntOne_400()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var ada = await InviteAsync(demo, "ada@example.test");

        using var unknown = await demo.SendAsync(HttpMethod.Post, ResendPath(UserId.New()), TestUser.Admin());
        using var demos = await acme.SendAsync(HttpMethod.Post, ResendPath(ada), TestUser.Admin());
        using var notAnId = await demo.SendAsync(HttpMethod.Post, "/api/v1/users/ada/invitation/resend", TestUser.Admin());

        Assert.Equal("identity.user.unknown", (await ReadProblemAsync(unknown, 404)).GetProperty("code").GetString());
        Assert.Equal("identity.user.unknown", (await ReadProblemAsync(demos, 404)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(notAnId, 400)).GetProperty("code").GetString());
        Assert.Single(demo.IdentityProvider.SendCalls);
        Assert.Empty(acme.IdentityProvider.SendCalls);
    }

    // Authorization

    [Fact]
    public async Task WithoutThePermission_EachEndpointGets403WithItsCode_AndChangesNothing()
    {
        // identity.users.manage has Tenant reach: a user without a role doesn't hold it.
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");

        foreach (var (path, body) in Endpoints(ada))
        {
            using var response = await host.SendAsync(HttpMethod.Post, path, TestUser.Reader(), body);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        Assert.Single(host.IdentityProvider.CreateCalls);
        Assert.Single(host.IdentityProvider.SendCalls);
        Assert.Single(await InvitedAsync(host));
    }

    [Fact]
    public async Task WithoutASession_EachEndpointGets401_AndWithoutTheCsrfHeader_403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");

        foreach (var (path, body) in Endpoints(ada))
        {
            using var anonymous = await host.SendAsync(HttpMethod.Post, path, user: null, body);
            using var withoutCsrf = await host.SendAsync(HttpMethod.Post, path, TestUser.Admin(), body, csrf: false);
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
            Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        }

        Assert.Single(host.IdentityProvider.CreateCalls);
    }

    private static IEnumerable<(string Path, object? Body)> Endpoints(UserId invited) =>
    [
        (Invitations, new { email = "jean@example.test", firstName = "Jean", lastName = "Pierre" }),
        (ResendPath(invited), null),
    ];

    internal static string ResendPath(UserId user) => $"/api/v1/users/{user}/invitation/resend";

    /// <summary>
    /// Invites a user as the tenant's administrator, and waits until the email's handler and the audit log have handled the invitation.
    /// A handler's failure fails the test, unless <paramref name="expectFailures"/>.
    /// </summary>
    internal static async Task<UserId> InviteAsync(
        ApiHost host, string email, string firstName = "Ada", string lastName = "Lovelace", string? language = null, bool expectFailures = false)
    {
        HttpResponseMessage response = null!;
        await host.TrackAsync(
            async () => response = await host.SendAsync(HttpMethod.Post, Invitations, TestUser.Admin(), new { email, firstName, lastName, language }), expectFailures);
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
            return UserId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
        }
    }

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    /// <summary>Every tenant's invited users, read past row-level security: the users whose issuer is the Host's identity provider.</summary>
    internal static async Task<List<StoredUser>> InvitedAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"""
             SELECT id, tenant_id, issuer, subject, email, display_name, status, locale, last_signed_in_at
             FROM identity.users WHERE issuer = '{ApiHost.Issuer}' ORDER BY tenant_id, id
             """,
            reader => new StoredUser(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8)),
            Ct);

    internal sealed record StoredUser(
        Guid Id, Guid TenantId, string Issuer, string Subject, string? Email, string DisplayName, string Status, string? Locale, DateTimeOffset? LastSignedInAt);
}
