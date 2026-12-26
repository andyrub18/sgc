using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Identity.InvitationsTests;
using static Sgc.IntegrationTests.Identity.UsersTests;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// <c>GET /api/v1/users/lookup?q=</c> (Phase 1 task D6), which the pickers ask as the user types. Every signed-in user may
/// (<c>identity.users.lookup</c>), so these tests ask as a user with no role, whom <see cref="UsersTests"/> shows the users list refuses.
/// </summary>
public sealed class UsersLookupTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Lookup = "/api/v1/users/lookup";

    [Fact]
    public async Task Lookup_GivesAUserWithNoRole_TheIdNameAndAddress_AndNothingElse()
    {
        // The spec's Done when: the pickers work for a user who has no role.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph", email: "marie.joseph@example.test");
        var paul = await UserAsync(host, "Paul Joseph");

        var items = Items(await GetOkAsync(host, $"{Lookup}?q=joseph"));

        Assert.Equal(
            [(marie.Value, "Marie Joseph", "marie.joseph@example.test"), (paul.Value, "Paul Joseph", null)],
            items.Select(user => (user.GetProperty("id").GetGuid(), user.GetProperty("displayName").GetString(), user.GetProperty("email").GetString())));
        Assert.All(items, user => Assert.Equal(["id", "displayName", "email"], user.EnumerateObject().Select(property => property.Name)));
    }

    [Fact]
    public async Task Lookup_GivesInvitedUsers_ButNoDeactivatedOne_AndNothingOfAnotherTenant()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await UserAsync(demo, "Marie Joseph");
        await UserAsync(demo, "Marie Michel", deactivated: true);
        await InviteAsync(demo, "marie.denis@example.test", "Marie", "Denis");
        await UserAsync(acme, "Marie Louis");

        Assert.Equal(["Marie Denis", "Marie Joseph"], await NamesAsync(demo, "marie"));
    }

    [Fact]
    public async Task Lookup_FindsEachWordInTheNameOrTheAddress_InAnyOrder_WhateverTheCaseAndTheAccents()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await UserAsync(host, "Hélène Noël", email: "h.noel@bank.test");
        await UserAsync(host, "Marie Joseph", email: "marie.joseph@bank.test");

        Assert.Equal(["Hélène Noël"], await NamesAsync(host, "NOEL helene"));
        Assert.Equal(["Marie Joseph"], await NamesAsync(host, "joseph marie"));
        Assert.Equal(["Hélène Noël", "Marie Joseph"], await NamesAsync(host, "bank.test"));
        Assert.Empty(await NamesAsync(host, "%%"));
    }

    [Fact]
    public async Task Lookup_GivesAtMost20_TheNamesWithAWordThatStartsWithTheText_First()
    {
        // Owner's decision, 2026-12-26: by name alone, the 21 Adrianas would hide both Anas.
        await using var host = await ApiHost.StartAsync(roles);
        await AddUsersAsync(host, [.. Enumerable.Range(1, 21).Select(i => $"Adriana {i:00}"), "Marie-Ana Louis", "Paul Anacréon", "Ana Paul"]);

        var ana = await NamesAsync(host, "ána");
        var twoWords = await NamesAsync(host, "ana pau");

        Assert.Equal(20, ana.Count);
        Assert.Equal(["Ana Paul", "Marie-Ana Louis", "Paul Anacréon", "Adriana 01", "Adriana 02"], ana.Take(5));
        Assert.Equal(["Ana Paul", "Paul Anacréon"], twoWords);
    }

    [Fact]
    public async Task AnInvalidText_Is400_WithItsCode_AndWithoutASession_401()
    {
        await using var host = await ApiHost.StartAsync(roles);

        Assert.Equal([("q", "validation.required")], await FieldCodesAsync(host, Lookup));
        Assert.Equal([("q", "validation.required")], await FieldCodesAsync(host, $"{Lookup}?q=%20%20"));
        Assert.Equal([("q", "validation.length")], await FieldCodesAsync(host, $"{Lookup}?q=%20m%20"));
        Assert.Equal([("q", "validation.length")], await FieldCodesAsync(host, $"{Lookup}?q={new string('a', 101)}"));
        Assert.Equal([("q", "validation.length")], await FieldCodesAsync(host, $"{Lookup}?q=a%20b%20c%20d%20e%20f%20g%20h%20i%20j%20k"));
        Assert.Equal([("q", "validation.format")], await FieldCodesAsync(host, $"{Lookup}?q=ma%00rie"));

        using var anonymous = await host.SendAsync(HttpMethod.Get, $"{Lookup}?q=marie", user: null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    // As the tenant's reader, who has no role.
    private static async Task<List<string?>> NamesAsync(ApiHost host, string text) =>
        [.. Items(await GetOkAsync(host, $"{Lookup}?q={Uri.EscapeDataString(text)}")).Select((JsonElement user) => user.GetProperty("displayName").GetString())];

    // Active users of the Host's tenant, in one statement, beside the domain: no event.
    private static Task AddUsersAsync(ApiHost host, IReadOnlyList<string> names) =>
        PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            $"""
             INSERT INTO identity.users (id, tenant_id, issuer, subject, display_name, tour_completed, status)
             VALUES {string.Join(",\n       ", names.Select((name, i) =>
                 $"('{Guid.CreateVersion7()}', '{host.TenantId}', 'https://sgc.test/lookup', '{i}', '{name}', false, 'Active')"))}
             """,
            TestContext.Current.CancellationToken);
}
