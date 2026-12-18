using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>What the OpenAPI document says beyond what ASP.NET Core infers (C6), so that the generated web client gets the types right (ADR-0012).</summary>
internal static class ApiDocumentTransformers
{
    /// <summary>The security scheme that documents the <c>X-CSRF: 1</c> header of every <c>/api</c> operation, and of <c>POST /bff/logout</c>.</summary>
    public const string CsrfScheme = "csrf";

    public static void Configure(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo { Title = "SGC API", Version = ApiExtensions.DocumentName };

            // The SPA calls its own origin. Servers taken from a request would also make the served document differ from the one written at build time.
            document.Servers = [];

            // Tags come in the order endpoints were mapped, which differs between environments: sort them, so the document doesn't.
            if (document.Tags is { } tags)
            {
                document.Tags = new SortedSet<OpenApiTag>(tags, Comparer<OpenApiTag>.Create((left, right) => string.CompareOrdinal(left.Name, right.Name)));
            }

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[CsrfScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = CsrfHeaderFilter.HeaderName,
                Description = $"The operations that list this scheme need the header {CsrfHeaderFilter.HeaderName}: {CsrfHeaderFilter.HeaderValue}: every /api operation, and POST /bff/logout (ADR-0006).",
            };
            return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
            if (context.Description.ActionDescriptor.EndpointMetadata.OfType<CsrfHeaderFilter.Required>().Any())
            {
                operation.Security ??= [];
                operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(CsrfScheme, context.Document)] = [] });
            }

            // A route or query parameter of an id type is bound through IParsable, so it comes out as a plain string (or array), without the schema transformer.
            foreach (var parameter in operation.Parameters ?? [])
            {
                var type = context.Description.ParameterDescriptions.FirstOrDefault(description => description.Name == parameter.Name)?.Type;
                if (type is null || parameter.Schema is not OpenApiSchema schema)
                {
                    continue;
                }

                if (IsId(type))
                {
                    schema.Format = "uuid";
                }
                else if (ElementType(type) is { } element && IsId(element))
                {
                    schema.Items = IdSchema();
                }
            }

            return Task.CompletedTask;
        });

        options.AddSchemaTransformer((schema, context, _) =>
        {
            var type = context.JsonTypeInfo.Type;

            // Strongly-typed ids are UUID strings in JSON (StronglyTypedIdJsonConverter), alone or in a collection.
            // Their custom converter leaves ASP.NET Core without a shape for them, so collections of ids would get no item schema.
            // Every use of an id type shares one component, made at the first use met, so it is never nullable: a nullable use is a
            // oneOf of null and the component.
            if (IsId(type))
            {
                // A nullable member with a default value is the exception: ASP.NET Core describes it inline, with its own schema, so that one says null too.
                schema.Type = Nullable.GetUnderlyingType(type) is not null && context.JsonPropertyInfo?.AssociatedParameter is { HasDefaultValue: true }
                    ? JsonSchemaType.String | JsonSchemaType.Null
                    : JsonSchemaType.String;
                schema.Format = "uuid";
                schema.Properties?.Clear();
                schema.Required?.Clear();
            }
            else if (context.JsonTypeInfo.ElementType is { } element && IsId(element))
            {
                if (context.JsonTypeInfo.Kind == JsonTypeInfoKind.Dictionary)
                {
                    schema.AdditionalProperties = IdSchema();
                }
                else
                {
                    schema.Items = IdSchema();
                }
            }

            // An enum's uses share one component too, made at the first use met: when that use is nullable, ASP.NET Core lists null among the names,
            // and every use, nullable or not, would say null. Every nullable use is a oneOf of null and the component, one with a default value too
            // (unlike an id's), so the component lists no null.
            if (Nullable.GetUnderlyingType(type) is { IsEnum: true } && schema.Enum is { } names)
            {
                for (var i = names.Count - 1; i >= 0; i--)
                {
                    if (names[i] is null)
                    {
                        names.RemoveAt(i);
                    }
                }
            }

            // Instants are ISO 8601 strings with their offset (InstantJsonConverter). Its custom converter leaves ASP.NET Core with the format alone.
            if ((Nullable.GetUnderlyingType(type) ?? type) == typeof(DateTimeOffset))
            {
                schema.Type = type == typeof(DateTimeOffset) ? JsonSchemaType.String : JsonSchemaType.String | JsonSchemaType.Null;
                schema.Format = "date-time";
            }

            // A free-form JSON object, such as an audit entry's data (F4): any member, of any type. Without additionalProperties the document says
            // only "object", which the web client's generator reads as an object without members.
            if (type == typeof(JsonObject))
            {
                schema.AdditionalProperties = new OpenApiSchema();
            }

            // Every SGC problem carries its code (ErrorResponses.CodeMember), which the web app maps to a message in each language.
            if (type == typeof(ProblemDetails) || type == typeof(HttpValidationProblemDetails))
            {
                schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
                schema.Properties[ErrorResponses.CodeMember] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = "The stable error code, such as tenancy.tenant.not_found or validation.failed.",
                };
                schema.Required ??= new HashSet<string>();
                schema.Required.Add(ErrorResponses.CodeMember);
            }

            return Task.CompletedTask;
        });
    }

    private static bool IsId(Type type) => StronglyTypedIdJsonConverter.IsStronglyTypedId(Nullable.GetUnderlyingType(type) ?? type);

    private static OpenApiSchema IdSchema() => new() { Type = JsonSchemaType.String, Format = "uuid" };

    // The item type of an array or a collection parameter (TId[], List<TId>, IEnumerable<TId>…).
    private static Type? ElementType(Type type) =>
        type.IsArray
            ? type.GetElementType()
            : type.GetInterfaces().Append(type)
                .FirstOrDefault(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                ?.GenericTypeArguments[0];
}
