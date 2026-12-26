using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Invitations;
using Sgc.Shared.Infrastructure.Csv;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.InvitationsTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.ImportTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// <c>POST /api/v1/users/invitations/import</c> (Phase 1 task D7): the people of a file are invited as by hand, with <c>identity.users.manage</c>,
/// in the request's tenant only. The identity provider is <see cref="FakeIdentityProvider"/>. What each line's cells may hold is in
/// <c>PeopleFileTests</c> (Sgc.Modules.Identity.Tests).
/// </summary>
public sealed class InvitationImportTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Import = "/api/v1/users/invitations/import";

    // The org chart import's columns too, which the invitations ignore. Ada has two positions, so two lines.
    private const string People =
        """
        email,first_name,last_name,language,position_code,kind,start_date
        ada@example.test,Ada,Lovelace,en,DIR,primary,2021-03-01
        jean@example.test,Jean,Pierre,,CAI,,
        ada@example.test,,,,CHF,acting,
        rose@example.test,Rose,Célestin,ht,AUD,primary,
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ADryRun_TheDefault_CountsThePeopleToInvite_AndInvitesNobody()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await UserAsync(host, "Rose Célestin", email: "Rose@example.test");

        foreach (var dryRun in new bool?[] { null, true })
        {
            AssertJson("""{"toInvite":2,"alreadyUsers":1,"invited":0,"errors":[]}""", await ImportAsync(host, People, dryRun));
        }

        Assert.Empty(host.IdentityProvider.CreateCalls);
        Assert.Empty(await InvitedAsync(host));
    }

    [Fact]
    public async Task ACommit_InvitesEachPersonOnce_AsByHand_AndASecondOneInvitesNobody()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var before = (await host.AuditEntriesAsync()).Count;

        AssertJson("""{"toInvite":0,"alreadyUsers":0,"invited":3,"errors":[]}""", await ImportAsync(host, People, dryRun: false));

        // As an invitation by hand: the language of the file is the user's own, and the tenant's default leaves them none.
        var users = await InvitedAsync(host);
        Assert.Equal(
            [("ada@example.test", "Ada Lovelace", "Invited", "en"), ("jean@example.test", "Jean Pierre", "Invited", null), ("rose@example.test", "Rose Célestin", "Invited", "ht")],
            users.OrderBy(user => user.Email).Select(user => (user.Email, user.DisplayName, user.Status, user.Locale)));
        Assert.All(users, user => Assert.Equal(host.TenantId.Value, user.TenantId));
        Assert.Equal(["en", "fr", "ht"], host.IdentityProvider.CreateCalls.Select(call => call.Locale));
        Assert.Equal(users.Select(user => user.Subject).Order(), host.IdentityProvider.SendCalls.Select(call => call.Subject).Order());
        var entries = (await host.AuditEntriesAsync()).Skip(before).ToList();
        Assert.Equal(3, entries.Count);
        Assert.All(entries, entry => Assert.Equal(("identity.user.invited", (UserId?)host.AdminId), (entry.Action, entry.ActorUserId)));

        AssertJson("""{"toInvite":0,"alreadyUsers":3,"invited":0,"errors":[]}""", await ImportAsync(host, People, dryRun: false));

        Assert.Equal(3, host.IdentityProvider.CreateCalls.Count);
        Assert.Equal(3, host.IdentityProvider.SendCalls.Count);
    }

    [Fact]
    public async Task AUser_WhateverTheirStatus_IsntInvitedAgain_ButAnotherTenantsUserIs()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await InviteAsync(demo, "ada@example.test");
        await UserAsync(demo, "Jean Pierre", email: "jean@example.test");
        await UserAsync(demo, "Rose Célestin", deactivated: true, email: "rose@example.test");

        AssertJson("""{"toInvite":0,"alreadyUsers":3,"invited":0,"errors":[]}""", await ImportAsync(demo, People, dryRun: false));
        AssertJson("""{"toInvite":0,"alreadyUsers":0,"invited":3,"errors":[]}""", await ImportAsync(acme, People, dryRun: false));

        Assert.Single(demo.IdentityProvider.SendCalls);
        Assert.Equal(3, (await InvitedAsync(demo)).Count(user => user.TenantId == acme.TenantId.Value));
        Assert.Equal(1, (await InvitedAsync(demo)).Count(user => user.TenantId == demo.TenantId.Value));
    }

    [Fact]
    public async Task AFileWithAnError_InvitesNobody_AndTheReportSaysWhere()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE tenancy.tenants SET enabled_locales = ARRAY['fr', 'ht'] WHERE id = '{host.TenantId}'", Ct);
        var people = People + "\nmarie,Marie,Joseph,fr,DIR,,\nada@example.test,Adèle,,,DIR,,";

        foreach (var dryRun in new[] { true, false })
        {
            AssertJson(
                """
                {
                  "toInvite": 2, "alreadyUsers": 0, "invited": 0,
                  "errors": [
                    {"line":2,"column":"language","code":"identity.invitation.language_not_enabled"},
                    {"line":6,"column":"email","code":"validation.format"},
                    {"line":7,"column":"first_name","code":"identity.invitation.conflicting_line"}
                  ]
                }
                """,
                await ImportAsync(host, people, dryRun));
        }

        Assert.Empty(host.IdentityProvider.CreateCalls);
        Assert.Empty(await InvitedAsync(host));
    }

    [Fact]
    public async Task ACommit_ThatTheProvidersOutageStops_KeepsThoseInvited_AndTheNextOneInvitesTheOthers_WithoutASecondEmail()
    {
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.CreateError = user => user.Email == "jean@example.test" ? IdentityErrors.IdentityProviderUnavailable : null;

        AssertJson(
            """{"toInvite":2,"alreadyUsers":0,"invited":1,"errors":[{"line":null,"column":null,"code":"identity.provider.unavailable"}]}""",
            await ImportAsync(host, People, dryRun: false));

        // It stopped at Jean: Rose wasn't tried.
        Assert.Equal(["ada@example.test", "jean@example.test"], host.IdentityProvider.CreateCalls.Select(call => call.Email));
        Assert.Equal("ada@example.test", Assert.Single(await InvitedAsync(host)).Email);

        host.IdentityProvider.CreateError = _ => null;
        AssertJson("""{"toInvite":0,"alreadyUsers":1,"invited":2,"errors":[]}""", await ImportAsync(host, People, dryRun: false));

        var users = await InvitedAsync(host);
        Assert.Equal(3, users.Count);
        Assert.Equal(users.Select(user => user.Subject).Order(), host.IdentityProvider.SendCalls.Select(call => call.Subject).Order());
    }

    [Fact]
    public async Task ACommit_WhosePersonTheProviderRefuses_ReportsTheirLine_AndInvitesTheOthers()
    {
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.CreateError = user => user.Email == "jean@example.test" ? IdentityErrors.IdentityProviderRefused : null;

        AssertJson(
            """{"toInvite":1,"alreadyUsers":0,"invited":2,"errors":[{"line":3,"column":null,"code":"identity.provider.refused"}]}""",
            await ImportAsync(host, People, dryRun: false));

        // Sent again, it invites nobody: the client stops.
        AssertJson(
            """{"toInvite":1,"alreadyUsers":2,"invited":0,"errors":[{"line":3,"column":null,"code":"identity.provider.refused"}]}""",
            await ImportAsync(host, People, dryRun: false));
        Assert.Equal(["ada@example.test", "rose@example.test"], (await InvitedAsync(host)).Select(user => user.Email).Order());
    }

    [Fact]
    public async Task ACommit_OfAnAccountThatIsAUserUnderAnotherAddress_ReportsTheLine()
    {
        // An operator changed the account's address at the provider, which SGC doesn't know yet: no user has the file's address.
        await using var host = await ApiHost.StartAsync(roles);
        await InviteAsync(host, "ada.king@example.test");
        host.IdentityProvider.ChangeAddress("ada.king@example.test", "ada@example.test");

        AssertJson(
            """{"toInvite":1,"alreadyUsers":0,"invited":2,"errors":[{"line":2,"column":null,"code":"identity.user.email_taken"}]}""",
            await ImportAsync(host, People, dryRun: false));
    }

    [Fact]
    public async Task ACommit_InvitesAtMost100People_AndSaysHowManyAreLeft()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var people = new StringBuilder("email,first_name,last_name,language\n");
        for (var i = 0; i < 130; i++)
        {
            people.Append(System.Globalization.CultureInfo.InvariantCulture, $"user{i:000}@example.test,Ada,Lovelace,\n");
        }

        AssertJson("""{"toInvite":30,"alreadyUsers":0,"invited":100,"errors":[]}""", await ImportAsync(host, people.ToString(), dryRun: false));
        Assert.Equal(Enumerable.Range(0, 100).Select(i => $"user{i:000}@example.test"), (await InvitedAsync(host)).Select(user => user.Email).Order());

        AssertJson("""{"toInvite":0,"alreadyUsers":100,"invited":30,"errors":[]}""", await ImportAsync(host, people.ToString(), dryRun: false));
        Assert.Equal(130, (await InvitedAsync(host)).Count);
        Assert.Equal(130, host.IdentityProvider.SendCalls.Select(call => call.Subject).Distinct().Count());
        Assert.Equal(130, host.IdentityProvider.SendCalls.Count);
    }

    [Fact]
    public async Task ACommit_CountsOnlyThoseItInvites_SoThatPeopleTheProviderRefusesNeverBlockTheOthers()
    {
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.CreateError = user => user.Email.StartsWith("refused", StringComparison.Ordinal) ? IdentityErrors.IdentityProviderRefused : null;
        var people = new StringBuilder("email,first_name,last_name,language\n");
        for (var i = 0; i < ImportInvitations.MaxPeople; i++)
        {
            people.Append(System.Globalization.CultureInfo.InvariantCulture, $"refused{i}@example.test,Ada,Lovelace,\n");
        }

        people.Append("ada@example.test,Ada,Lovelace,\n");

        var report = await ImportAsync(host, people.ToString(), dryRun: false);

        Assert.Equal((100, 1, 100), (report.GetProperty("toInvite").GetInt32(), report.GetProperty("invited").GetInt32(), report.GetProperty("errors").GetArrayLength()));
        Assert.Equal("ada@example.test", Assert.Single(await InvitedAsync(host)).Email);
    }

    [Fact]
    public async Task ACommit_StopsInvitingAfter30Seconds_ForASlowProvider_AndSaysHowManyAreLeft()
    {
        var clock = new TestClock();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        host.IdentityProvider.CreateError = _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(15));
            return null;
        };

        AssertJson("""{"toInvite":1,"alreadyUsers":0,"invited":2,"errors":[]}""", await ImportAsync(host, People, dryRun: false));
        AssertJson("""{"toInvite":0,"alreadyUsers":2,"invited":1,"errors":[]}""", await ImportAsync(host, People, dryRun: false));
    }

    [Fact]
    public async Task TwoCommitsAtOnce_InviteThePersonOnce_AndNeitherReportsAnError()
    {
        // Both read the tenant's users before either saves: the second to save finds the first's user.
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.GatherCreateCalls(2);
        var people = "email,first_name,last_name,language\nada@example.test,Ada,Lovelace,";
        JsonElement[] reports = [];

        await host.TrackAsync(async () => reports = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => PostAsync(host, people, dryRun: false))));

        Assert.All(reports, report => Assert.Equal((0, 0), (report.GetProperty("toInvite").GetInt32(), report.GetProperty("errors").GetArrayLength())));
        Assert.Equal([(0, 1), (1, 0)], reports.Select(report => (report.GetProperty("invited").GetInt32(), report.GetProperty("alreadyUsers").GetInt32())).Order());
        Assert.Single(await InvitedAsync(host));
        Assert.Single(host.IdentityProvider.SendCalls);
    }

    [Theory]
    [InlineData("email,first_name,last_name\nada@example.test,Ada,Lovelace", 1, "language", "csv.missing_column")]
    [InlineData("email,first_name,last_name,language\nada@example.test,Ada", 2, null, "csv.field_count")]
    [InlineData("", null, null, "csv.empty")]
    public async Task AFileThatDoesntReadAsCsv_OrLacksAColumn_GetsThatErrorAlone(string people, int? line, string? column, string code)
    {
        await using var host = await ApiHost.StartAsync(roles);

        AssertJson(
            JsonSerializer.Serialize(new { toInvite = 0, alreadyUsers = 0, invited = 0, errors = new[] { new { line, column, code } } }),
            await ImportAsync(host, people, dryRun: false));
    }

    [Fact]
    public async Task AFormWithoutAFile_OrWithOneOverTheLimit_Is400_AndARequestOverTheLimit_413()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var missing = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun: false));
        using var tooLarge = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, people: new string('a', CsvUpload.MaxFileLength + 1)));
        using var request = await host.SendAsync(
            HttpMethod.Post,
            Import,
            TestUser.Admin(),
            Form(null, null, people: new string('a', ImportInvitations.MaxRequestLength + 1)),
            headers: headers => headers.ExpectContinue = true);

        AssertJson("""{"people":["validation.required"]}""", (await ReadProblemAsync(missing, 400)).GetProperty("errors"));
        AssertJson("""{"people":["identity.invitation.file_too_large"]}""", (await ReadProblemAsync(tooLarge, 400)).GetProperty("errors"));
        Assert.Equal("http.payload_too_large", (await ReadProblemAsync(request, 413)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task WithoutThePermission_Is403_WithoutASession_401_AndWithoutTheCsrfHeader_403()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var reader = await host.SendAsync(HttpMethod.Post, Import, TestUser.Reader(), Form(null, null, dryRun: false, people: People));
        using var anonymous = await host.SendAsync(HttpMethod.Post, Import, user: null, Form(null, null, dryRun: false, people: People));
        using var withoutCsrf = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun: false, people: People), csrf: false);

        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(reader, 403)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
        Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        Assert.Empty(host.IdentityProvider.CreateCalls);
        Assert.Equal(HttpStatusCode.OK, (await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, people: People))).StatusCode);
    }

    /// <summary>Sends the people file as the tenant's administrator, and waits until the emails' handler and the audit log have handled the invitations.</summary>
    internal static async Task<JsonElement> ImportAsync(ApiHost host, string people, bool? dryRun)
    {
        JsonElement report = default;
        await host.TrackAsync(async () => report = await PostAsync(host, people, dryRun));
        return report;
    }

    private static async Task<JsonElement> PostAsync(ApiHost host, string people, bool? dryRun)
    {
        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun, people: people));
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await ReadJsonAsync(response);
    }
}
