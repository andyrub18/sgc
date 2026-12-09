using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Just enough of a browser to sign in through the backend-for-frontend: one cookie jar for every site, as a browser has for <c>localhost</c>
/// whatever the port, and no automatic redirects, so each test follows them and checks them.
/// The Host is reached through its public origin (<c>Bff:PublicOrigin</c>), which this browser maps to the test Host's real address,
/// as Vite's proxy does in development. Like a browser, it sends a <c>User-Agent</c> with each request.
/// </summary>
internal sealed partial class TestBrowser(Uri publicOrigin, Uri hostAddress) : IDisposable
{
    /// <summary>The user agent this browser sends, which the Host records as the request's origin (ADR-0022).</summary>
    public const string UserAgent = "Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0";

    private readonly HttpClient _client = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        DefaultRequestHeaders = { { "User-Agent", UserAgent } },
    };

    // Name to value. Paths are ignored, except that a __Host- cookie follows the browser's rules (Store).
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public Uri PublicOrigin { get; } = publicOrigin;

    /// <summary>The address the public origin maps to. A test changes it to send the same browser, cookies and all, to another Host.</summary>
    public Uri HostAddress { get; set; } = hostAddress;

    /// <summary>The <c>Cookie</c> header this browser sends.</summary>
    public string CookieHeader => string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}"));

    public string? Cookie(string name) => _cookies.GetValueOrDefault(name);

    /// <summary>Puts a cookie in the jar, as if a site had set it.</summary>
    public void SetCookie(string name, string value) => _cookies[name] = value;

    /// <summary>A URL as the browser reads it: a relative one is on the public origin.</summary>
    public Uri Resolve(string url) => new(PublicOrigin, url);

    public Task<HttpResponseMessage> GetAsync(string url, CancellationToken ct) => GetAsync(Resolve(url), ct);

    public Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken ct) => SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct);

    public Task<HttpResponseMessage> PostFormAsync(Uri url, IEnumerable<KeyValuePair<string, string>> fields, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) }, ct);

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var url = request.RequestUri!.IsAbsoluteUri ? request.RequestUri : Resolve(request.RequestUri.OriginalString);
        if (url.GetLeftPart(UriPartial.Authority) == PublicOrigin.GetLeftPart(UriPartial.Authority))
        {
            url = new Uri(HostAddress, url.PathAndQuery);
        }

        request.RequestUri = url;
        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", CookieHeader);
        }

        var response = await _client.SendAsync(request, ct);
        foreach (var header in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        {
            Store(header);
        }

        request.Dispose();
        return response;
    }

    /// <summary>The first form of an HTML page: its action, resolved against the page's URL, and its hidden fields.</summary>
    public static async Task<(Uri Action, List<KeyValuePair<string, string>> Fields)> ReadFormAsync(HttpResponseMessage page, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(ct);
        var action = FormAction().Match(html);
        Assert.True(action.Success, "The page has no form.");

        var fields = HiddenInput().Matches(html)
            .Select(input => KeyValuePair.Create(WebUtility.HtmlDecode(input.Groups["name"].Value), WebUtility.HtmlDecode(input.Groups["value"].Value)))
            .ToList();
        return (new Uri(page.RequestMessage!.RequestUri!, WebUtility.HtmlDecode(action.Groups["action"].Value)), fields);
    }

    public void Dispose() => _client.Dispose();

    private void Store(string setCookie)
    {
        var parts = setCookie.Split(';', StringSplitOptions.TrimEntries);
        var separator = parts[0].IndexOf('=', StringComparison.Ordinal);
        var (name, value) = (parts[0][..separator], parts[0][(separator + 1)..]);
        var attributes = parts.Skip(1).Select(attribute => attribute.ToLowerInvariant()).ToList();

        // A browser ignores a __Host- cookie, its renewal and its deletion included, unless it's Secure, with Path=/ and no Domain.
        if (name.StartsWith("__Host-", StringComparison.OrdinalIgnoreCase)
            && !(attributes.Contains("secure") && attributes.Contains("path=/") && !attributes.Any(attribute => attribute.StartsWith("domain=", StringComparison.Ordinal))))
        {
            return;
        }

        // Deleting a cookie sends an expiry in 1970 (ASP.NET Core and Keycloak both do), so any date before 2000 means deleted.
        var expired = value.Length == 0 || parts.Skip(1).Any(attribute =>
            attribute.Equals("max-age=0", StringComparison.OrdinalIgnoreCase)
            || (attribute.StartsWith("expires=", StringComparison.OrdinalIgnoreCase)
                && DateTimeOffset.TryParse(attribute["expires=".Length..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expires)
                && expires < DateTimeOffset.UnixEpoch.AddYears(30)));
        if (expired)
        {
            _cookies.Remove(name);
        }
        else
        {
            _cookies[name] = value;
        }
    }

    [GeneratedRegex("""<form[^>]*\saction="(?<action>[^"]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex FormAction();

    [GeneratedRegex("""<input[^>]*type="hidden"[^>]*name="(?<name>[^"]*)"[^>]*value="(?<value>[^"]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenInput();
}
