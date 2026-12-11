using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.Shared.Tests.Http;

// I6: the Host serves the SPA (WebAppExtensions). What it serves is tested on the real Host (Sgc.IntegrationTests, WebAppTests),
// whose build writes the list that MapStaticAssets reads; its parts are tested here.
public sealed class WebAppTests
{
    private const string ETag = "\"v1\"";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutAnIndexHtmlInTheWebRoot_NothingIsMapped()
    {
        await using var api = await TestApi.StartAsync(app => app.UseWebApp());

        Assert.Empty(api.Services.GetRequiredService<EndpointDataSource>().Endpoints);
        var problem = await TestApi.ReadProblemAsync(await api.Client.GetAsync("/fr/dashboard", Ct), StatusCodes.Status404NotFound);
        Assert.Equal("http.not_found", problem.GetProperty("code").GetString());
    }

    // The middleware's rule, alone: what the real Host's test can't tell apart, since the static files middleware also refuses
    // another method, or a request that an endpoint matched, and leaves the matched endpoint to run.
    [Theory]
    [InlineData("GET", "/", true)]
    [InlineData("GET", "/fr/dashboard", true)]
    [InlineData("HEAD", "/fr/dashboard", true)]
    [InlineData("GET", "/apiary", true)]
    [InlineData("GET", "/fr/api", true)]
    [InlineData("POST", "/fr/dashboard", false)]
    [InlineData("PUT", "/", false)]
    [InlineData("GET", "/api", false)]
    [InlineData("GET", "/api/v1/nowhere", false)]
    [InlineData("GET", "/API/v1/nowhere", false)]
    [InlineData("GET", "/bff/user", false)]
    [InlineData("GET", "/Bff", false)]
    [InlineData("GET", "/health/readyz", false)]
    [InlineData("GET", "/healthy", true)]
    [InlineData("GET", "/assets/missing-0a1b2c3d.js", false)]
    [InlineData("GET", "/fr/report.pdf", false)]
    public void APageRequest_IsAGetOrHeadOutsideApiBffAndHealth_ForAPathWithoutAnExtension(string method, string path, bool isAPage)
    {
        var context = new DefaultHttpContext { Request = { Method = method, Path = path } };

        Assert.Equal(isAPage, WebAppExtensions.IsAPageRequest(context));
    }

    [Fact]
    public void ARequestThatAnEndpointMatched_IsNeverAPage()
    {
        var context = new DefaultHttpContext { Request = { Method = "GET", Path = "/scalar/v1" } };
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "Scalar"));

        Assert.False(WebAppExtensions.IsAPageRequest(context));
    }

    // MapStaticAssets writes no-cache for a file under its own name before any convention runs, as these endpoints do.
    [Theory]
    [InlineData("assets/index-0a1b2c3d.js")]
    [InlineData("/assets/index-0a1b2c3d.css")]
    public async Task AFileUnderAssets_IsCachedForAYear_WhenServedOrNotModified(string route)
    {
        await using var api = await TestApi.StartAsync(app => MapFile(app, route));
        var path = "/" + route.TrimStart('/');

        using var served = await api.Client.GetAsync(path, Ct);
        using var revalidate = new HttpRequestMessage(HttpMethod.Get, path) { Headers = { { "If-None-Match", ETag } } };
        using var notModified = await api.Client.SendAsync(revalidate, Ct);

        Assert.Equal(StatusCodes.Status200OK, (int)served.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", served.Headers.CacheControl?.ToString());
        Assert.Equal(StatusCodes.Status304NotModified, (int)notModified.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", notModified.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("theme-init.js")] // named for good: a new build changes it in place
    [InlineData("index.html")]
    [InlineData("assets-0a1b2c3d.js")] // not in the folder
    [InlineData("fr/assets/index-0a1b2c3d.js")]
    public async Task AnyOtherFile_KeepsNoCache(string route)
    {
        await using var api = await TestApi.StartAsync(app => MapFile(app, route));

        using var response = await api.Client.GetAsync("/" + route, Ct);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task AMissingFileUnderAssets_KeepsNoCache()
    {
        await using var api = await TestApi.StartAsync(app => app
            .MapGet("assets/missing-0a1b2c3d.js", context =>
            {
                context.Response.Headers.CacheControl = "no-cache";
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            })
            .Add(WebAppExtensions.CacheContentNamedAssetsForAYear));

        using var response = await api.Client.GetAsync("/assets/missing-0a1b2c3d.js", Ct);

        Assert.Equal(StatusCodes.Status404NotFound, (int)response.StatusCode);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    // A file endpoint as MapStaticAssets maps one: its request delegate is set before the conventions run, and it answers a matching ETag with 304.
    private static void MapFile(WebApplication app, string route) => app
        .MapGet(route, async context =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.ETag = ETag;
            if (context.Request.Headers.IfNoneMatch == ETag)
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }

            await context.Response.WriteAsync("file", Ct);
        })
        .Add(WebAppExtensions.CacheContentNamedAssetsForAYear);
}
