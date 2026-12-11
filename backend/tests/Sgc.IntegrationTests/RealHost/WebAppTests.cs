using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// The real Host serves the SPA when its web root holds one (ADR-0012, task I6): <c>index.html</c> for every page, revalidated on each load,
/// and still a 404 problem for an unknown API route or a missing file. Without one, as in development, it maps nothing (<see cref="HostPipelineTests"/>).
/// </summary>
public sealed class WebAppTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APage_GetsIndexHtml_RevalidatedOnEachLoad_ButAnUnknownApiRouteOrFile_StaysA404Problem()
    {
        using var webRoot = new TestWebRoot();
        await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions { WebRoot = webRoot.Path });

        // The SPA's router handles these, and shows its own page for one it doesn't know. A path only starting like /api or /bff is a page too.
        foreach (var path in (string[])["/", "/fr/dashboard", "/en/settings/branding", "/fr/api", "/apiary", "/bff-guide"])
        {
            using var response = await host.SendAsync(HttpMethod.Get, path, user: null, csrf: false);
            var body = await response.Content.ReadAsStringAsync(Ct);

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {body}");
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains(TestWebRoot.Marker, body, StringComparison.Ordinal);
            Assert.True(response.Headers.CacheControl is { NoCache: true }, $"{path}: Cache-Control {response.Headers.CacheControl}");
            Assert.NotNull(response.Headers.ETag); // so revalidating costs a 304
        }

        // A path that an endpoint matches is never a page: Scalar's API reference, in Development (C6).
        using (var scalar = await host.SendAsync(HttpMethod.Get, "/scalar/v1", user: null, csrf: false))
        {
            Assert.Equal(HttpStatusCode.OK, scalar.StatusCode);
            Assert.DoesNotContain(TestWebRoot.Marker, await scalar.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // Routes match without regard to case, and so does the exclusion of /api and /bff. A path with a file extension is a file, never a page.
        // Only GET and HEAD get a page, and another method on an unknown path is still a 404, not a 405.
        (HttpMethod Method, string Path)[] notFound =
        [
            .. ((string[])["/api", "/api/", "/api/v1/nowhere", "/API/v1/nowhere", "/bff", "/bff/nowhere", "/health/readyz", "/assets/missing-0a1b2c3d.js", "/fr/report.pdf"])
                .Select(path => (HttpMethod.Get, path)),
            .. ((string[])["/api/v1/nowhere", "/bff/nowhere", "/fr/dashboard", "/", "/nowhere.txt"])
                .SelectMany(path => new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete }.Select(method => (method, path))),
        ];
        foreach (var (method, path) in notFound)
        {
            using var response = await host.SendAsync(method, path, user: null, body: method == HttpMethod.Delete ? null : new { }, csrf: false);
            var body = await response.Content.ReadAsStringAsync(Ct);

            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {path}: {(int)response.StatusCode} {body}");
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal("http.not_found", problem.RootElement.GetProperty("code").GetString());
        }

        // And a method that a known route doesn't take is still a 405.
        foreach (var (method, path) in ((HttpMethod, string)[])[(HttpMethod.Delete, "/api/v1/tenant/branding"), (HttpMethod.Post, "/bff/user")])
        {
            using var response = await host.SendAsync(method, path, TestUser.Admin(), body: method == HttpMethod.Delete ? null : new { });
            var body = await response.Content.ReadAsStringAsync(Ct);

            Assert.True(response.StatusCode == HttpStatusCode.MethodNotAllowed, $"{method} {path}: {(int)response.StatusCode} {body}");
            using var problem = JsonDocument.Parse(body);
            Assert.Equal("http.method_not_allowed", problem.RootElement.GetProperty("code").GetString());
        }
    }
}
