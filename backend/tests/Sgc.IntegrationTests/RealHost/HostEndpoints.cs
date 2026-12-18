using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>An endpoint of the real Host, as its routing knows it.</summary>
/// <param name="Key">Its methods and route, such as <c>GET /bff/user</c>; <c>*</c> for an endpoint that takes any method.</param>
/// <param name="Method">A method it takes.</param>
/// <param name="Route">Its route pattern, from the root.</param>
/// <param name="AllowsAnonymous">Whether it has <c>AllowAnonymous()</c>, which lets anyone in whatever else it requires.</param>
/// <param name="Permissions">The permissions it requires with <c>RequirePermission(…)</c> (ADR-0007, D4): one, or none.</param>
/// <param name="ServesABuiltFile">Whether <c>MapStaticAssets</c> mapped it for a file that the build listed (I6).</param>
/// <param name="TakesAForm">Whether its body is a multipart form, such as the import's files (B7), rather than JSON.</param>
internal sealed partial record HostEndpoint(
    string Key, HttpMethod Method, string Route, bool AllowsAnonymous, IReadOnlyList<string> Permissions, bool ServesABuiltFile, bool TakesAForm)
{
    /// <summary>Whether it has <c>RequirePermission(…)</c> (ADR-0007, D4).</summary>
    public bool RequiresPermission => Permissions.Count != 0;

    /// <summary>The route with a UUID in each parameter, to send a request to it.</summary>
    public string SamplePath => RouteParameter().Replace(Route, "0193b9d4-7f3a-7c1e-9d2b-5a8e6f1c3b4a");

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();
}

/// <summary>The endpoints that the real Host maps (<c>Program.cs</c>), read from its routing.</summary>
internal static class HostEndpoints
{
    public static List<HostEndpoint> Of(HostFactory host) => From(host.Services.GetRequiredService<EndpointDataSource>().Endpoints);

    public static List<HostEndpoint> From(IEnumerable<Endpoint> endpoints) =>
    [
        .. from endpoint in endpoints.OfType<RouteEndpoint>()
           let methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []
           let route = "/" + (endpoint.RoutePattern.RawText ?? "").TrimStart('/')
           select new HostEndpoint(
               $"{(methods.Count == 0 ? "*" : string.Join(",", methods.Order(StringComparer.Ordinal)))} {route}",
               methods.Count == 0 ? HttpMethod.Get : new HttpMethod(methods[0]),
               route,
               endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null,
               [.. endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().SelectMany(policy => policy.Requirements.OfType<PermissionRequirement>()).Select(requirement => requirement.Permission)],
               endpoint.Metadata.GetMetadata<StaticAssetDescriptor>() is not null,
               endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data", StringComparer.OrdinalIgnoreCase) is true),
    ];
}
