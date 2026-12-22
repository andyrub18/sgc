using System.Net;
using System.Text;
using System.Text.Json;

namespace Sgc.IntegrationTests.Identity;

/// <summary>The steps a browser takes to sign in through Keycloak's pages, and the requests the SPA sends to the backend-for-frontend.</summary>
internal static class KeycloakSignIn
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Signs <paramref name="username"/> in from <c>GET /bff/login</c>, with their development password unless <paramref name="password"/> is given,
    /// and checks that the browser got the session cookie.
    /// </summary>
    public static async Task SignInAsync(TestBrowser browser, string username, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(browser);
        using var login = await browser.GetAsync("/bff/login?returnUrl=/dashboard", Ct);
        using var signedIn = await CompleteSignInAsync(browser, login.Headers.Location!, username, password);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("/dashboard", signedIn.Headers.Location!.OriginalString);
        Assert.NotNull(browser.Cookie("__Host-sgc"));
    }

    /// <summary>
    /// Keycloak's sign-in form, with the development password unless <paramref name="password"/> is given, then the page that posts the code back
    /// to <c>/signin-oidc</c> on the public origin: the Host's answer.
    /// </summary>
    public static async Task<HttpResponseMessage> CompleteSignInAsync(TestBrowser browser, Uri authorize, string username, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(browser);
        using var page = await FollowWithinKeycloakAsync(browser, authorize);
        var (signInAction, _) = await TestBrowser.ReadFormAsync(page, Ct);
        using var formPost = await browser.PostFormAsync(
            signInAction, [KeyValuePair.Create("username", username), KeyValuePair.Create("password", password ?? DevRealmTests.Password(username))], Ct);

        var (callback, fields) = await TestBrowser.ReadFormAsync(formPost, Ct);
        Assert.Equal("http://localhost:3000/signin-oidc", callback.AbsoluteUri);
        return await browser.PostFormAsync(callback, fields, Ct);
    }

    /// <summary>Keycloak redirects within itself (to its sign-in page, after a pushed authorization request) before it answers.</summary>
    public static async Task<HttpResponseMessage> FollowWithinKeycloakAsync(TestBrowser browser, Uri url)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(url);
        var response = await browser.GetAsync(url, Ct);
        for (var hops = 0; response.StatusCode == HttpStatusCode.Found && hops < 5; hops++)
        {
            var next = new Uri(url, response.Headers.Location!);
            if (next.GetLeftPart(UriPartial.Authority) != url.GetLeftPart(UriPartial.Authority))
            {
                break;
            }

            response.Dispose();
            response = await browser.GetAsync(next, Ct);
        }

        return response;
    }

    /// <summary>A request as the SPA sends it: JSON, and <c>X-CSRF: 1</c> unless <paramref name="csrf"/> is false.</summary>
    public static HttpRequestMessage SpaRequest(TestBrowser browser, HttpMethod method, string path, object? body = null, bool csrf = true)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var request = new HttpRequestMessage(method, browser.Resolve(path));
        request.Headers.Accept.ParseAdd("application/json");
        if (csrf)
        {
            request.Headers.Add("X-CSRF", "1");
        }

        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json");
        }

        return request;
    }

    /// <summary>The problem document of an error response, after checking its status and its media type.</summary>
    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, int expectedStatus)
    {
        ArgumentNullException.ThrowIfNull(response);
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await ReadJsonAsync(response);
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.Clone();
    }

    public static Dictionary<string, string> QueryOf(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.Query.TrimStart('?').Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));
    }

    public static JsonElement JwtPayload(string jwt)
    {
        ArgumentNullException.ThrowIfNull(jwt);
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=')));
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
