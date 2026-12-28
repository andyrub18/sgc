using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Users;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Identity.InvitationsTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The administration's reads of users (Phase 1 task D6): <c>GET /api/v1/users</c>, a page at a time, filtered in SQL, and <c>GET /users/{id}</c>,
/// with <c>identity.users.read</c>, in the request's tenant only. <see cref="UsersLookupTests"/> has the pickers' lookup.
/// </summary>
/// <remarks>A Host's tenant has two users from the start, "Admin Test" and "Lecteur Test" (<see cref="TestUser"/>).</remarks>
public sealed class UsersTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Users = "/api/v1/users";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The list

    [Fact]
    public async Task ListUsers_IsByName_EveryStatusIncluded_EachWithTheirAddressAndTheirCurrentPositions_ThePrimaryOneFirst()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var cashier = await TitledPositionAsync(host, branch, "CAI-PV", "Caissier");
        var director = await TitledPositionAsync(host, branch, "DIR-PV", "Directeur d'agence");
        var marie = await UserAsync(host, "Marie Joseph", email: "marie.joseph@example.test");
        var paul = await UserAsync(host, "Paul Denis");
        var rose = await UserAsync(host, "Rose Michel", email: "rose@example.test");
        var ada = await InviteAsync(host, "ada@example.test");
        var acting = await AssignAsync(host, director, marie, kind: "acting", startsAt: Past);
        var primary = await AssignAsync(host, cashier, marie);
        await AssignAsync(host, director, paul, startsAt: Future);
        var roses = await AssignAsync(host, director, rose);
        await DeactivationTests.SendOkAsync(host, DeactivationTests.DeactivatePath(rose));

        var page = await GetOkAsAdminAsync(host, Users);

        var items = Items(page);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
        Assert.Equal(
            [
                (ada.Value, "Ada Lovelace", "ada@example.test", "invited"),
                (host.AdminId.Value, "Admin Test", null, "active"),
                (host.ReaderId.Value, "Lecteur Test", null, "active"),
                (marie.Value, "Marie Joseph", "marie.joseph@example.test", "active"),
                (paul.Value, "Paul Denis", null, "active"),
                (rose.Value, "Rose Michel", "rose@example.test", "deactivated"),
            ],
            items.Select(UserFields));
        Assert.Equal(
            [
                (primary.Value, cashier.Value, "CAI-PV", "Caissier", branch.Value, "Agence de Pétion-Ville", "primary"),
                (acting.Value, director.Value, "DIR-PV", "Directeur d'agence", branch.Value, "Agence de Pétion-Ville", "acting"),
            ],
            items[3].GetProperty("positions").EnumerateArray().Select(PositionFields));
        Assert.Empty(items[4].GetProperty("positions").EnumerateArray()); // Paul's starts later.
        Assert.Equal([roses.Value], items[5].GetProperty("positions").EnumerateArray().Select(position => position.GetProperty("assignmentId").GetGuid()));
    }

    [Fact]
    public async Task ListUsers_FiltersByStatus_OneOrSeveral()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await UserAsync(host, "Marie Joseph");
        await UserAsync(host, "Rose Michel", deactivated: true);
        await InviteAsync(host, "ada@example.test");

        Assert.Equal(["Ada Lovelace"], await NamesAsync(host, "status=invited"));
        Assert.Equal(["Admin Test", "Lecteur Test", "Marie Joseph"], await NamesAsync(host, "status=active"));
        Assert.Equal(["Rose Michel"], await NamesAsync(host, "status=deactivated"));
        Assert.Equal(["Ada Lovelace", "Rose Michel"], await NamesAsync(host, "status=deactivated&status=invited&status=invited"));
        Assert.Equal(["Rose Michel"], await NamesAsync(host, "status=deactivated&search=michel"));
        Assert.Empty(await NamesAsync(host, "status=active&search=michel"));
    }

    // The invitations whose email never left (task D9)

    [Fact]
    public async Task AnInvitedUser_HasTheirInvitation_WithTheEmailsDateOnceItLeft_AndNobodyElseHasOne()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        var rose = await InviteAsync(host, "rose@example.test", "Rose", "Michel");
        await DeactivationTests.SendOkAsync(host, DeactivationTests.DeactivatePath(rose));
        var jean = await InviteUnsentAsync(host, "jean@example.test", "Jean", "Pierre");

        var users = Items(await GetOkAsAdminAsync(host, Users)).ToDictionary(user => user.GetProperty("id").GetGuid(), user => user.GetProperty("invitation"));

        Assert.Equal([ada.Value, jean.Value], users.Where(user => user.Value.ValueKind != JsonValueKind.Null).Select(user => user.Key).Order());
        Assert.InRange(users[ada.Value].GetProperty("emailSentAt").GetDateTimeOffset(), users[ada.Value].GetProperty("requestedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(JsonValueKind.Null, users[jean.Value].GetProperty("emailSentAt").ValueKind);
        Assert.InRange(users[jean.Value].GetProperty("requestedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));

        // Rose's email left before she was deactivated: her invitation is withdrawn, so she isn't among those whose email left.
        Assert.Equal(["Ada Lovelace"], await NamesAsync(host, "invitationSent=true"));

        // Each one's own page says the same.
        foreach (var (id, invitation) in users)
        {
            Assert.Equal(invitation.GetRawText(), (await GetOkAsAdminAsync(host, $"{Users}/{id}")).GetProperty("invitation").GetRawText());
        }

        // The administrator sends Jean's again, and the email leaves.
        await DeactivationTests.SendOkAsync(host, ResendPath(jean));
        Assert.Equal(JsonValueKind.String, (await GetOkAsAdminAsync(host, $"{Users}/{jean}")).GetProperty("invitation").GetProperty("emailSentAt").ValueKind);
    }

    [Fact]
    public async Task AnInvitation_SaysWhereItsEmailStands_ByTheServersClock()
    {
        // Task E8: a browser's clock may be wrong, so the page doesn't compare the dates itself.
        var clock = new TestClock();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        await InviteAsync(host, "ada@example.test");
        var jean = await InviteUnsentAsync(host, "jean@example.test", "Jean", "Pierre");
        var rose = await InviteUnsentAsync(host, "rose@example.test", "Rose", "Michel");
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET invitation_requested_at = NULL WHERE id = '{rose}'", Ct);
        Assert.Equal(["Ada Lovelace: sent", "Jean Pierre: sending", "Rose Michel: unknown"], await StatesAsync(host));

        clock.Advance(PendingInvitation.SendingTime);
        Assert.Equal(["Ada Lovelace: sent", "Jean Pierre: notSent", "Rose Michel: unknown"], await StatesAsync(host));
        Assert.Equal("notSent", (await GetOkAsAdminAsync(host, $"{Users}/{jean}")).GetProperty("invitation").GetProperty("state").GetString());

        static async Task<List<string>> StatesAsync(ApiHost host) =>
            [.. Items(await GetOkAsAdminAsync(host, $"{Users}?status=invited"))
                .Select(user => $"{user.GetProperty("displayName").GetString()}: {user.GetProperty("invitation").GetProperty("state").GetString()}")];
    }

    [Fact]
    public async Task AUserDeactivatedBeforeTheirEmailLeft_ThenReactivated_ShowsThatItNeverDid()
    {
        // D5: the handler skips a deactivated user, and a reactivation sends nothing by itself.
        await using var host = await ApiHost.StartAsync(roles);
        var jean = await InviteUnsentAsync(host, "jean@example.test", "Jean", "Pierre");
        await DeactivationTests.SendOkAsync(host, DeactivationTests.DeactivatePath(jean));
        Assert.Empty(await NamesAsync(host, "invitationSent=false"));

        await DeactivationTests.SendOkAsync(host, DeactivationTests.ReactivatePath(jean));

        Assert.Equal(["Jean Pierre"], await NamesAsync(host, "invitationSent=false"));
    }

    [Fact]
    public async Task ListUsers_FiltersTheInvitedUsers_ByWhetherTheirEmailLeft()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await UserAsync(host, "Marie Joseph");
        await UserAsync(host, "Paul Denis", deactivated: true);
        await InviteAsync(host, "ada@example.test");
        await InviteUnsentAsync(host, "jean@example.test", "Jean", "Pierre");
        await InviteUnsentAsync(host, "rose@example.test", "Rose", "Michel");

        Assert.Equal(["Jean Pierre", "Rose Michel"], await NamesAsync(host, "invitationSent=false"));
        Assert.Equal(["Ada Lovelace"], await NamesAsync(host, "invitationSent=true"));
        Assert.Equal(["Jean Pierre", "Rose Michel"], await NamesAsync(host, "invitationSent=false&status=invited"));
        Assert.Empty(await NamesAsync(host, "invitationSent=false&status=active&status=deactivated"));
        Assert.Equal(["Rose Michel"], await NamesAsync(host, "invitationSent=false&search=michel"));

        var first = await GetOkAsAdminAsync(host, $"{Users}?invitationSent=false&pageSize=1");
        var second = await GetOkAsAdminAsync(host, $"{Users}?invitationSent=false&pageSize=1&cursor={Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!)}");
        Assert.Equal(["Jean Pierre", "Rose Michel"], Items(first).Concat(Items(second)).Select(user => user.GetProperty("displayName").GetString()));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task ListUsers_Search_FindsEachWordInTheNameOrTheAddress_InAnyOrder_WhateverTheCaseAndTheAccents_AndTakesWildcardsLiterally()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await UserAsync(host, "Hélène Noël", email: "h.noel@bank.test");
        await UserAsync(host, "Jean-Pierre Louis", email: "jplouis@bank.test");
        await UserAsync(host, "Marie Joseph", email: "marie_j@bank.test");
        await UserAsync(host, "Marie Claire", email: "mariexj@office.test");
        await UserAsync(host, "Prime 100%");

        Assert.Equal(["Hélène Noël"], await NamesAsync(host, "search=helene"));
        Assert.Equal(["Hélène Noël"], await NamesAsync(host, $"search={Uri.EscapeDataString(" NOËL  Hélène ")}"));
        Assert.Equal(["Marie Joseph"], await NamesAsync(host, "search=joseph%20marie"));
        Assert.Equal(["Marie Joseph"], await NamesAsync(host, "search=marie%20BANK"));
        Assert.Equal(["Jean-Pierre Louis"], await NamesAsync(host, "search=pierre%20jean"));
        Assert.Equal(["Jean-Pierre Louis"], await NamesAsync(host, "search=jean-p"));
        Assert.Equal(["Marie Claire", "Marie Joseph"], await NamesAsync(host, "search=arie"));
        Assert.Equal(["Marie Joseph"], await NamesAsync(host, "search=e_j"));
        Assert.Equal(["Prime 100%"], await NamesAsync(host, $"search={Uri.EscapeDataString("%")}"));
        Assert.Equal(["Prime 100%"], await NamesAsync(host, $"search={Uri.EscapeDataString("\uFF05")}")); // the full-width one, which unaccent makes a %
        Assert.Empty(await NamesAsync(host, "search=marie%20louis"));
        Assert.Empty(await NamesAsync(host, $"search={Uri.EscapeDataString("\\")}"));
    }

    [Fact]
    public async Task ListUsers_PagesByNameThenId_ThroughUsersOfOneName_AndACursorStaysRight_WhenUsersAreAddedBetweenTwoPages()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var maries = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            maries.Add((await UserAsync(host, "Marie Joseph")).Value);
        }

        // A name the provider sent with a tab, and a letter outside the BMP: the cursor after it reads too.
        var tabbed = await UserAsync(host, "Marie\tJoseph 𝒜", deactivated: true);

        var first = await GetOkAsAdminAsync(host, $"{Users}?search=marie&pageSize=2");

        // One before the cursor, which the next pages never show, and one after them all, which they do.
        await UserAsync(host, "Anne-Marie Louis");
        var zoe = await UserAsync(host, "Zoé Marie");

        var pages = new List<JsonElement> { first };
        while (pages[^1].GetProperty("nextCursor").GetString() is { } cursor)
        {
            pages.Add(await GetOkAsAdminAsync(host, $"{Users}?search=marie&pageSize=2&cursor={Uri.EscapeDataString(cursor)}"));
        }

        var listed = pages.SelectMany(Items).Select(user => user.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([2, 2, 2, 1], pages.Select(page => Items(page).Count));
        Assert.Equal([.. maries, tabbed.Value, zoe.Value], listed.ToHashSet());
        Assert.Equal(maries.Order(), listed.Where(maries.Contains));
        Assert.Equal(zoe.Value, listed[^1]);
    }

    [Fact]
    public async Task ListUsers_RunsAsManyStatements_ForManyUsersAsForFew()
    {
        // The spec: Organization is asked for the positions once per page.
        using var statements = new SqlStatements();
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, cashier, marie);
        string[] reads = [Users, $"{Users}?status=active&search=e", $"{Users}/{marie}"];

        // Once first, so that what a Host does once isn't counted.
        await statements.CountAsync(host, TestUser.Admin(), reads);
        var few = await statements.CountAsync(host, TestUser.Admin(), reads);

        for (var i = 0; i < 6; i++)
        {
            await AssignAsync(host, cashier, await UserAsync(host, $"Titulaire {i}"));
        }

        // Once first again: the writes changed Organization's authz version, so the resolver reads the user's assignments once more (C5).
        await statements.CountAsync(host, TestUser.Admin(), reads);
        var many = await statements.CountAsync(host, TestUser.Admin(), reads);

        // The tenant's resolution, the resolver's three, the users and their positions.
        Assert.Equal(few, many);
        Assert.All(few, read => Assert.Equal(6, read.Value));
    }

    // A user

    [Fact]
    public async Task GetUser_IsTheUser_WithTheirLastSignIn_AndTheirCurrentPositions()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var cashier = await TitledPositionAsync(host, branch, "CAI-PV", "Caissier");
        var marie = await UserAsync(host, "Marie Joseph", email: "marie.joseph@example.test");
        var assignment = await AssignAsync(host, cashier, marie);
        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser, $"UPDATE identity.users SET last_signed_in_at = '2026-12-01T08:30:00Z' WHERE id = '{marie}'", Ct);

        var user = await GetOkAsAdminAsync(host, $"{Users}/{marie}");

        Assert.Equal((marie.Value, "Marie Joseph", "marie.joseph@example.test", "active"), UserFields(user));
        Assert.Equal("2026-12-01T08:30:00+00:00", user.GetProperty("lastSignedInAt").GetString());
        Assert.Equal(
            [(assignment.Value, cashier.Value, "CAI-PV", "Caissier", branch.Value, "Agence de Pétion-Ville", "primary")],
            user.GetProperty("positions").EnumerateArray().Select(PositionFields));
    }

    [Fact]
    public async Task GetUser_WhoNeverSignedIn_AndHoldsNothing_HasNoLastSignIn_AndNoPosition()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");

        var user = await GetOkAsAdminAsync(host, $"{Users}/{ada}");

        Assert.Equal((ada.Value, "Ada Lovelace", "ada@example.test", "invited"), UserFields(user));
        Assert.Equal(JsonValueKind.Null, user.GetProperty("lastSignedInAt").ValueKind);
        Assert.Empty(user.GetProperty("positions").EnumerateArray());
    }

    // Both

    [Fact]
    public async Task AnotherTenantsUsers_NeverAppear_AndOneOfThem_OrAnUnknownOne_IsNotFound()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await UserAsync(demo, "Marie Joseph");
        var acmes = await UserAsync(acme, "Marie Louis");

        await InviteUnsentAsync(acme, "jean@example.test", "Jean", "Pierre");

        Assert.Equal(["Admin Test", "Lecteur Test", "Marie Joseph"], await NamesAsync(demo, string.Empty));
        Assert.Empty(await NamesAsync(demo, "invitationSent=false"));
        Assert.Equal(["Marie Joseph"], await NamesAsync(demo, "search=marie"));
        foreach (var user in new[] { acmes, UserId.New() })
        {
            using var response = await demo.SendAsync(HttpMethod.Get, $"{Users}/{user}", TestUser.Admin());
            Assert.Equal("identity.user.unknown", (await ReadProblemAsync(response, 404)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task WithoutThePermission_Is403_ManagingUsersIncluded_AndWithoutASession_401()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var manager = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await RoleAsync(host, "Gestion des utilisateurs", IdentityPermissions.ManageUsers), "user", manager.Value, validFrom: Past);
        var auditor = await UserAsync(host, "Paul Denis");
        await GrantAsync(host, await RoleAsync(host, "Audit", IdentityPermissions.ReadUsers), "user", auditor.Value, validFrom: Past);

        foreach (var path in new[] { Users, $"{Users}/{manager}" })
        {
            foreach (var user in new[] { TestUser.Reader(), new TestUser(manager) })
            {
                using var refused = await host.SendAsync(HttpMethod.Get, path, user);
                Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(refused, 403)).GetProperty("code").GetString());
            }

            using var anonymous = await host.SendAsync(HttpMethod.Get, path, user: null);
            using var allowed = await host.SendAsync(HttpMethod.Get, path, new TestUser(auditor));
            Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.OK), (anonymous.StatusCode, allowed.StatusCode));
        }
    }

    [Fact]
    public async Task AnInvalidRequest_Is400_WithEachFieldsCode()
    {
        await using var host = await ApiHost.StartAsync(roles);

        Assert.Equal([("pageSize", "validation.range")], await FieldCodesAsync(host, $"{Users}?pageSize=0"));
        Assert.Equal([("pageSize", "validation.range")], await FieldCodesAsync(host, $"{Users}?pageSize=101"));
        Assert.Equal([("cursor", "validation.format")], await FieldCodesAsync(host, $"{Users}?cursor=not-a-cursor"));
        Assert.Equal([("status[1]", "validation.format")], await FieldCodesAsync(host, $"{Users}?status=active&status=Invited"));
        Assert.Equal([("status[0]", "validation.format")], await FieldCodesAsync(host, $"{Users}?status=1"));
        Assert.Equal([("status", "validation.range")], await FieldCodesAsync(host, $"{Users}?status=active&status=active&status=active&status=active"));
        Assert.Equal([("search", "validation.length")], await FieldCodesAsync(host, $"{Users}?search=%20%20"));
        Assert.Equal([("search", "validation.format")], await FieldCodesAsync(host, $"{Users}?search=a%00b"));

        foreach (var path in new[] { $"{Users}/not-an-id", $"{Users}?invitationSent=never" })
        {
            using var unread = await host.SendAsync(HttpMethod.Get, path, TestUser.Admin());
            Assert.Equal("http.bad_request", (await ReadProblemAsync(unread, 400)).GetProperty("code").GetString());
        }
    }

    internal static async Task<JsonElement> GetOkAsAdminAsync(ApiHost host, string path)
    {
        using var response = await host.SendAsync(HttpMethod.Get, path, TestUser.Admin());
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await ReadJsonAsync(response);
    }

    internal static async Task<List<(string Field, string? Code)>> FieldCodesAsync(ApiHost host, string path)
    {
        using var response = await host.SendAsync(HttpMethod.Get, path, TestUser.Admin());
        var problem = await ReadProblemAsync(response, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString()))];
    }

    // Invites a user whose email never leaves: the provider has lost the account by then, so the message goes to the dead letters at once.
    private static async Task<UserId> InviteUnsentAsync(ApiHost host, string email, string firstName, string lastName)
    {
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUserNotFound;
        try
        {
            return await InviteAsync(host, email, firstName, lastName, expectFailures: true);
        }
        finally
        {
            host.IdentityProvider.SendError = _ => null;
        }
    }

    // The names of the first page, which holds every user of these tests.
    private static async Task<List<string?>> NamesAsync(ApiHost host, string query) =>
        [.. Items(await GetOkAsAdminAsync(host, $"{Users}?{query}")).Select(user => user.GetProperty("displayName").GetString())];

    private static (Guid Id, string? Name, string? Email, string? Status) UserFields(JsonElement user) =>
    (
        user.GetProperty("id").GetGuid(),
        user.GetProperty("displayName").GetString(),
        user.GetProperty("email").GetString(),
        user.GetProperty("status").GetString()
    );

    private static (Guid Assignment, Guid Position, string? Code, string? Title, Guid UnitId, string? Unit, string? Kind) PositionFields(JsonElement position) =>
    (
        position.GetProperty("assignmentId").GetGuid(),
        position.GetProperty("position").GetProperty("id").GetGuid(),
        position.GetProperty("position").GetProperty("code").GetString(),
        position.GetProperty("position").GetProperty("title").GetString(),
        position.GetProperty("unit").GetProperty("id").GetGuid(),
        position.GetProperty("unit").GetProperty("name").GetString(),
        position.GetProperty("kind").GetString()
    );
}
