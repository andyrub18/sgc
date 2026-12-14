using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// The API's conventions (C6): <c>/api/v1/{resource}</c> groups that require <c>X-CSRF: 1</c> (ADR-0006) and validate requests,
/// strongly-typed ids written as UUID strings, and the OpenAPI document that the web client is generated from (ADR-0012).
/// </summary>
public static partial class ApiExtensions
{
    /// <summary>The OpenAPI document's name: it's served at <c>/openapi/v1.json</c>.</summary>
    public const string DocumentName = "v1";

    /// <summary>The argument that makes the Host write the OpenAPI document instead of starting (<see cref="TryWriteApiDocumentAsync"/>).</summary>
    public const string WriteDocumentArgument = "--write-openapi-document";

    /// <summary>
    /// Registers the JSON settings (strongly-typed ids as UUID strings, numbers only as JSON numbers, enums as their camelCase names,
    /// instants only with their offset) and the OpenAPI document with SGC's additions.
    /// </summary>
    public static IServiceCollection AddApi(this IServiceCollection services) =>
        services
            .ConfigureHttpJsonOptions(options =>
            {
                options.SerializerOptions.Converters.Add(new StronglyTypedIdJsonConverter());

                // The web default also reads numbers written as strings, so the document would type every integer as "integer or string".
                options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;

                // Enums are their camelCase names, as in the audit log's data (F2b): never numbers, which would change meaning
                // if the enum's members were reordered. The document lists the names (Phase 1 task B2, the first enum of the API).
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));

                // An instant needs its offset: by default, a date alone or a time without one is read in the server's time zone (Phase 1 task B4).
                options.SerializerOptions.Converters.Add(new InstantJsonConverter());

                // An audit entry's details may be 64 levels deep, the depth at which the audit log writes a fact's data (F2b),
                // and the list of entries wraps them in three more (F4). The default, 64, would fail such a response once it has begun.
                options.SerializerOptions.MaxDepth = 72;
            })
            .AddOpenApi(DocumentName, ApiDocumentTransformers.Configure);

    /// <summary>
    /// Maps a group at <c>/api/v1/{resource}</c>, such as <c>/api/v1/tenant</c>. Its endpoints refuse a request without <c>X-CSRF: 1</c>
    /// (403, <c>csrf.header_missing</c>), then run the request validators (<see cref="RequestValidationExtensions.WithRequestValidation"/>).
    /// Every <c>/api</c> endpoint goes in such a group.
    /// </summary>
    /// <param name="endpoints">The Host's endpoints, as a module's <c>Map&lt;Name&gt;Endpoints</c> receives them.</param>
    /// <param name="resource">The route segment: lowercase letters, digits and hyphens, such as <c>tenant</c> or <c>me</c>. It also tags the operations.</param>
    public static RouteGroupBuilder MapApiGroup(this IEndpointRouteBuilder endpoints, string resource)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        if (resource is null || !ResourceSegment().IsMatch(resource))
        {
            throw new ArgumentException($"'{resource}' is not a route segment: use lowercase letters, digits and hyphens, starting with a letter.", nameof(resource));
        }

        var group = endpoints.MapGroup($"/api/v1/{resource}").WithTags(resource);

        // The CSRF filter runs first, so that validation never reads a forged request.
        group.RequireCsrfHeader();
        group.WithRequestValidation();
        group.ProducesProblem(StatusCodes.Status403Forbidden);
        return group;
    }

    /// <summary>
    /// Refuses a request without <c>X-CSRF: 1</c> (403, <c>csrf.header_missing</c>; ADR-0006), as every <c>/api</c> group does,
    /// for an endpoint outside <c>/api</c> that changes state, such as <c>POST /bff/logout</c>. The OpenAPI document shows the header on it.
    /// </summary>
    public static TBuilder RequireCsrfHeader<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter(CsrfHeaderFilter.Instance).WithMetadata(CsrfHeaderFilter.Required.Instance);
    }

    /// <summary>
    /// Maps the OpenAPI document at <c>/openapi/v1.json</c> in every environment but Production, and in Development the Scalar API reference at <c>/scalar</c>.
    /// </summary>
    /// <remarks>
    /// Production never serves the document: it lays out the whole API (owner decision, C6). Integrations use a sandbox environment, and the web client
    /// is generated from the copy that the build writes (<see cref="TryWriteApiDocumentAsync"/>), which doesn't need these endpoints.
    /// </remarks>
    public static WebApplication MapApiDocumentation(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.Environment.IsProduction())
        {
            return app;
        }

        app.MapOpenApi();
        if (app.Environment.IsDevelopment())
        {
            // Scalar (MIT) serves its own assets. Its telemetry, its AI chat and its MCP integration reach Scalar's servers, so all three are off.
            // Its requests to /api carry X-CSRF: 1, filled in from the document's csrf security scheme.
            app.MapScalarApiReference(options => options
                .WithTitle("SGC API")
                .DisableTelemetry()
                .DisableAgent()
                .DisableMcp()
                .AddPreferredSecuritySchemes([ApiDocumentTransformers.CsrfScheme])
                .AddApiKeyAuthentication(ApiDocumentTransformers.CsrfScheme, scheme => scheme.Value = CsrfHeaderFilter.HeaderValue));
        }

        return app;
    }

    /// <summary>
    /// When <paramref name="args"/> is <c>--write-openapi-document &lt;path&gt;</c>, writes the OpenAPI document to that file and returns true,
    /// without starting the app: no hosted service runs, so nothing needs the database. Call it after mapping every endpoint, before <c>Run()</c>.
    /// The Host's build runs it (<c>Sgc.Host.csproj</c>) to write <c>backend/artifacts/openapi/v1.json</c>, which the web client is generated from.
    /// </summary>
    /// <remarks>
    /// First it checks the rules that only the mapped endpoints show, and throws without writing when one is broken, which fails the build:
    /// <list type="bullet">
    /// <item>every <c>/api</c> endpoint is in a <see cref="MapApiGroup"/> group, so it requires <c>X-CSRF</c>;</item>
    /// <item>every endpoint whose argument has request validators runs them;</item>
    /// <item>every endpoint that can answer a validation problem declares it, so the document gives its 400 the <c>errors</c> member;</item>
    /// <item>no endpoint reads a <see cref="TenantId"/> from the request: the tenant comes from <c>ITenantContext</c> (ADR-0005);</item>
    /// <item>every permission that an endpoint requires is in the <see cref="PermissionCatalog"/> (ADR-0007, D5).</item>
    /// </list>
    /// The file is replaced in one move, so a failed run never leaves half a document.
    /// </remarks>
    public static async Task<bool> TryWriteApiDocumentAsync(this WebApplication app, string[] args, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (args is not [WriteDocumentArgument, var path])
        {
            return false;
        }

        // The document lists the endpoints that routing knows, and the app sets routing up only when it starts.
        // This throwaway pipeline sets it up without starting anything.
        new ApplicationBuilder(app.Services).UseRouting().UseEndpoints(routes =>
        {
            foreach (var source in ((IEndpointRouteBuilder)app).DataSources)
            {
                routes.DataSources.Add(source);
            }
        });

        ThrowIfEndpointsBreakTheApiRules(app);

        var document = await app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>(DocumentName).GetOpenApiDocumentAsync(ct);
        var fullPath = Path.GetFullPath(path);
        var temporary = fullPath + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        try
        {
            await using (var file = new StreamWriter(temporary))
            {
                document.SerializeAsV31(new OpenApiJsonWriter(file));
                await file.WriteLineAsync();
            }

            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return true;
    }

    /// <summary>The <c>/api</c> endpoints mapped outside <see cref="MapApiGroup"/>, which accept requests without <c>X-CSRF</c>.</summary>
    internal static IEnumerable<string> FindApiEndpointsWithoutCsrf(IEnumerable<Endpoint> endpoints) =>
        from endpoint in endpoints.OfType<RouteEndpoint>()
        let route = endpoint.RoutePattern.RawText ?? ""
        where route.TrimStart('/').StartsWith("api/", StringComparison.OrdinalIgnoreCase) || route.Trim('/').Equals("api", StringComparison.OrdinalIgnoreCase)
        where endpoint.Metadata.GetMetadata<CsrfHeaderFilter.Required>() is null
        select endpoint.DisplayName ?? route;

    /// <summary>The operations that bind a <see cref="TenantId"/> from the request: a route, query or header value, or a body that holds one.</summary>
    internal static IEnumerable<string> FindOperationsReadingTheTenantId(IEnumerable<ApiDescription> operations) =>
        from operation in operations
        where operation.ParameterDescriptions.Any(parameter => parameter.Type is not null && HoldsTenantId(parameter.Type, []))
        select $"{operation.HttpMethod} /{operation.RelativePath?.TrimEnd('/')}";

    private static void ThrowIfEndpointsBreakTheApiRules(WebApplication app)
    {
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).ToList();
        var operations = app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items.SelectMany(group => group.Items);

        string[] problems =
        [
            .. FindApiEndpointsWithoutCsrf(endpoints).Select(endpoint => $"{endpoint} is an /api endpoint outside MapApiGroup, so it accepts requests without X-CSRF."),
            .. RequestValidationExtensions.FindUnvalidatedEndpoints(endpoints, app.Services)
                .Select(endpoint => $"{endpoint} has request validators that never run: map it in MapApiGroup, or add WithRequestValidation()."),
            .. RequestValidationExtensions.FindEndpointsWithoutValidationProblem(endpoints, app.Services)
                .Select(endpoint => $"{endpoint} can answer a validation problem but doesn't declare it: add ProducesValidationProblem()."),
            .. FindOperationsReadingTheTenantId(operations)
                .Select(operation => $"{operation} reads a tenant id from the request: the tenant comes from ITenantContext (ADR-0005)."),
            .. PermissionAuthorization.FindUncataloguedPermissions(endpoints, app.Services.GetService<PermissionCatalog>() ?? PermissionCatalog.Empty)
                .Select(permission => $"{permission} is not in the permission catalog: register it with AddPermissions in its module (ADR-0007)."),
        ];

        if (problems.Length > 0)
        {
            throw new InvalidOperationException($"The endpoints break the API rules (C6, D5):{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
        }
    }

    // TenantId itself, nullable, in an array or a generic type, or in a property of the application's own request types.
    private static bool HoldsTenantId(Type type, HashSet<Type> seen)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(TenantId))
        {
            return true;
        }

        if (!seen.Add(type))
        {
            return false;
        }

        return type.IsArray
            ? HoldsTenantId(type.GetElementType()!, seen)
            : type.GenericTypeArguments.Any(argument => HoldsTenantId(argument, seen))
                || (type.Namespace?.StartsWith("Sgc.", StringComparison.Ordinal) == true
                    && type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(property => HoldsTenantId(property.PropertyType, seen)));
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex ResourceSegment();
}
