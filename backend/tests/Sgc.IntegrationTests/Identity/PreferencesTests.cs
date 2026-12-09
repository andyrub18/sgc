using System.Net;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// <c>PATCH /api/v1/me/preferences</c> (task D3): the signed-in user changes their own language, theme and product tour state.
/// Another tenant's session is in <see cref="UserSignInTests.ASessionOfAnotherTenant_FindsNoUserThere"/>.
/// </summary>
[Collection(WithKeycloak.Name)]
public sealed class PreferencesTests(RolesDatabase roles, KeycloakFixture keycloak)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Patch_ChangesTheSignedInUsersPreferences_AndKeepsThoseItLeavesOut()
    {
        await using var host = await StartHostAsync();
        using var reader = host.Browser();
        await SignInAsync(reader, "reader@demo.test");
        using var browser = host.Browser();
        await SignInAsync(browser, "author@demo.test");

        using (var changed = await PatchAsync(browser, new { locale = "ht", theme = "dark", tourCompleted = true }))
        {
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }

        Assert.Equal(("ht", "dark", true), await PreferencesAsync(browser));

        using (var themeOnly = await PatchAsync(browser, new { theme = "light" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, themeOnly.StatusCode);
        }

        Assert.Equal(("ht", "light", true), await PreferencesAsync(browser));

        // Only the session's user changed.
        Assert.Equal(((string?)null, (string?)null, false), await PreferencesAsync(reader));
    }

    [Fact]
    public async Task Patch_RefusesAnUnsupportedLocaleOrTheme_AndChangesNothing()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "author@demo.test");

        using var refused = await PatchAsync(browser, new { locale = "de", theme = "system", tourCompleted = true });

        var problem = await ReadProblemAsync(refused, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        Assert.Equal(
            [("locale", "identity.preferences.locale_not_supported"), ("theme", "identity.preferences.theme_not_supported")],
            problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order());
        Assert.Equal(((string?)null, (string?)null, false), await PreferencesAsync(browser));
    }

    [Fact]
    public async Task Patch_WithoutASession_Gets401()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();

        using var response = await PatchAsync(browser, new { theme = "dark" });

        Assert.Equal("http.unauthorized", (await ReadProblemAsync(response, 401)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Patch_WithoutTheCsrfHeader_Gets403_AndChangesNothing()
    {
        await using var host = await StartHostAsync();
        using var browser = host.Browser();
        await SignInAsync(browser, "author@demo.test");

        using var response = await browser.SendAsync(SpaRequest(browser, HttpMethod.Patch, "/api/v1/me/preferences", new { theme = "dark" }, csrf: false), Ct);

        Assert.Equal("csrf.header_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        Assert.Equal(((string?)null, (string?)null, false), await PreferencesAsync(browser));
    }

    private static Task<HttpResponseMessage> PatchAsync(TestBrowser browser, object body) =>
        browser.SendAsync(SpaRequest(browser, HttpMethod.Patch, "/api/v1/me/preferences", body), Ct);

    // As GET /bff/user returns them.
    private static async Task<(string? Locale, string? Theme, bool TourCompleted)> PreferencesAsync(TestBrowser browser)
    {
        using var response = await browser.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await ReadJsonAsync(response);
        return (user.GetProperty("locale").GetString(), user.GetProperty("theme").GetString(), user.GetProperty("tourCompleted").GetBoolean());
    }

    private Task<BffHost> StartHostAsync() => BffHost.StartAsync(roles, keycloak);
}
