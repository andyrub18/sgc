using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.Shared.Infrastructure.Validation;

/// <summary>Registers request validators and runs them before endpoint handlers.</summary>
public static class RequestValidationExtensions
{
    /// <summary>Registers every <see cref="IRequestValidator{TRequest}"/> class in <paramref name="assembly"/> as a singleton.</summary>
    public static IServiceCollection AddRequestValidators(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var type in assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }))
        {
            foreach (var contract in type.GetInterfaces().Where(IsRequestValidator))
            {
                services.TryAddEnumerable(ServiceDescriptor.Singleton(contract, type));
            }
        }

        return services;
    }

    /// <summary>
    /// Runs the registered validators of each endpoint argument before the handler, after checking that a JSON body has every required member.
    /// When a field is invalid or missing, the handler doesn't run and the response is a 400 problem with the <c>code</c>
    /// <see cref="ValidationCodes.Failed"/> and an <c>errors</c> member that maps each field to its code. Apply it to a module's route group.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A JSON body's required members are the properties whose constructor parameter has no default value, which the OpenAPI document lists
    /// as <c>required</c>. Each one the body leaves out gets <see cref="ValidationCodes.Required"/>, whatever the validators say: a nullable member
    /// sent as <c>null</c> is present, so <c>{}</c> never stands for an explicit <c>null</c>. Only the body's top-level members are checked.
    /// To read it a second time, the endpoint keeps the body in memory, up to <see cref="MaxBodyLength"/>: the server refuses a longer one (413).
    /// </para>
    /// <para>
    /// A null argument, such as an optional body that wasn't sent, isn't validated. A <c>Nullable&lt;T&gt;</c> argument is validated as a <c>T</c>.
    /// When an endpoint has several validated arguments, their fields share one <c>errors</c> map.
    /// </para>
    /// </remarks>
    public static TBuilder WithRequestValidation<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder
            .WithMetadata(RequestValidationMarker.Instance)
            .AddEndpointFilterFactory(RequestValidationFilter.Create);

        // A finally convention sees the request body that the endpoint's binding inferred, and the request delegate built with it.
        builder.Finally(RequestBody.Describe);
        return builder;
    }

    /// <summary>
    /// The longest JSON body, in bytes, of an endpoint whose body has a required member: it's kept in memory to be read twice, never on disk,
    /// since the image's file system is read-only. API bodies are form fields; a feature that needs more (a document's content) raises it.
    /// </summary>
    public const int MaxBodyLength = 1024 * 1024;

    /// <summary>
    /// The endpoints that have an argument with registered validators but no <see cref="WithRequestValidation{TBuilder}"/>,
    /// so that their validators never run. The Host's integration tests (I2) expect none.
    /// </summary>
    internal static IEnumerable<string> FindUnvalidatedEndpoints(IEnumerable<Endpoint> endpoints, IServiceProvider services) =>
        from endpoint in endpoints
        let handler = endpoint.Metadata.GetMetadata<MethodInfo>()
        where handler is not null && endpoint.Metadata.GetMetadata<RequestValidationMarker>() is null
        where handler.GetParameters().Any(parameter => RequestValidationFilter.Validators(services, parameter.ParameterType).Length > 0)
        select endpoint.DisplayName ?? handler.Name;

    /// <summary>
    /// The validated endpoints that can answer a <see cref="ValidationCodes.Failed"/> problem, because they have request validators
    /// or a JSON body with a required member, but don't declare it with <c>ProducesValidationProblem()</c>, so the document gives their 400
    /// no <c>errors</c>. The Host's build refuses them (<see cref="ApiExtensions.TryWriteApiDocumentAsync"/>).
    /// </summary>
    internal static IEnumerable<string> FindEndpointsWithoutValidationProblem(IEnumerable<Endpoint> endpoints, IServiceProvider services) =>
        from endpoint in endpoints
        let handler = endpoint.Metadata.GetMetadata<MethodInfo>()
        where handler is not null && endpoint.Metadata.GetMetadata<RequestValidationMarker>() is not null
        where endpoint.Metadata.GetMetadata<RequestBody>() is { RequiredMembers.Count: > 0 }
            || handler.GetParameters().Any(parameter => RequestValidationFilter.Validators(services, parameter.ParameterType).Length > 0)
        where !endpoint.Metadata.OfType<IProducesResponseTypeMetadata>()
            .Any(produces => produces.StatusCode == StatusCodes.Status400BadRequest && produces.Type == typeof(HttpValidationProblemDetails))
        select endpoint.DisplayName ?? handler.Name;

    private static bool IsRequestValidator(Type contract) =>
        contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IRequestValidator<>);

    private sealed class RequestValidationMarker
    {
        public static readonly RequestValidationMarker Instance = new();
    }

    /// <summary>
    /// An endpoint's JSON body, as endpoint metadata: the handler's argument that holds it, and the members it must have, by their JSON names.
    /// </summary>
    internal sealed record RequestBody(int ArgumentIndex, Type Type, IReadOnlyList<string> RequiredMembers, JsonSerializerOptions Options)
    {
        // Runs once per endpoint, when the app builds it. Binding keeps the body readable again only where a member is required.
        // A body it can't check fails the build, rather than going unchecked.
        public static void Describe(EndpointBuilder endpoint)
        {
            var handler = endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault();
            var accepts = endpoint.Metadata.OfType<IAcceptsMetadata>().LastOrDefault();
            if (handler is null || accepts?.RequestType is not { } requestType || endpoint.ApplicationServices is null
                || !accepts.ContentTypes.Any(contentType => contentType.Equals("application/json", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            var type = Nullable.GetUnderlyingType(requestType) ?? requestType;
            var index = Array.FindIndex(handler.GetParameters(), parameter => (Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType) == type);
            if (index < 0)
            {
                throw new InvalidOperationException(
                    $"{endpoint.DisplayName}: its JSON body, {type.Name}, isn't one of the handler's parameters, so its required members can't be checked. "
                    + "Take the body as a parameter of its own.");
            }

            var options = endpoint.ApplicationServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
            var info = options.GetTypeInfo(type);

            // C# required members are required too: binding refuses a body without one before this check runs, and the document lists them.
            string[] required = info.Kind == JsonTypeInfoKind.Object
                ? [.. info.Properties
                    .Where(property => property.IsRequired || property.AssociatedParameter is { HasDefaultValue: false, IsMemberInitializer: false })
                    .Select(property => property.Name)]
                : [];
            endpoint.Metadata.Add(new RequestBody(index, type, required, options));
            if (required.Length == 0)
            {
                return;
            }

            var next = endpoint.RequestDelegate
                ?? throw new InvalidOperationException($"{endpoint.DisplayName} has no request delegate to keep its body readable again.");
            endpoint.RequestDelegate = context =>
            {
                // In memory only (the threshold is the limit), so nothing goes to disk; a longer body is refused before it's read (413).
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size
                    && (size.MaxRequestBodySize is null || size.MaxRequestBodySize > MaxBodyLength))
                {
                    size.MaxRequestBodySize = MaxBodyLength;
                }

                context.Request.EnableBuffering(MaxBodyLength, MaxBodyLength);
                return next(context);
            };
        }

        /// <summary>
        /// The required members that the bound body left out, or <see langword="null"/> when its member names can't be read
        /// (binding skips an unknown member without decoding its name).
        /// </summary>
        public async ValueTask<IReadOnlyList<string>?> MissingMembersAsync(HttpRequest request)
        {
            if (!request.Body.CanSeek)
            {
                throw new InvalidOperationException($"The body of {request.Method} {request.Path} wasn't kept, so its members can't be checked.");
            }

            // Read as binding read it: in the request's charset, with the same options.
            request.Body.Position = 0;
            try
            {
                var body = await request.ReadFromJsonAsync<JsonElement>(Options, request.HttpContext.RequestAborted);
                if (body.ValueKind != JsonValueKind.Object)
                {
                    return [];
                }

                var present = body.EnumerateObject()
                    .Select(member => member.Name)
                    .ToHashSet(Options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                return [.. RequiredMembers.Where(member => !present.Contains(member))];
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    private static class RequestValidationFilter
    {
        private static readonly MethodInfo _validatorsOf =
            typeof(RequestValidationFilter).GetMethod(nameof(ValidatorsOf), BindingFlags.NonPublic | BindingFlags.Static)!;

        // Runs once per endpoint, when the app builds it, before the endpoint's metadata says what its body is (RequestBody.Describe):
        // so each request looks it up, and one with nothing to check goes straight on.
        public static EndpointFilterDelegate Create(EndpointFilterFactoryContext context, EndpointFilterDelegate next)
        {
            var validated = context.MethodInfo.GetParameters()
                .Select((parameter, index) => (Index: index, Validators: Validators(context.ApplicationServices, parameter.ParameterType)))
                .Where(argument => argument.Validators.Length > 0)
                .ToArray();

            return invocation =>
            {
                var body = invocation.HttpContext.GetEndpoint()?.Metadata.GetMetadata<RequestBody>();
                var checksBody = body is { RequiredMembers.Count: > 0 } && invocation.Arguments[body.ArgumentIndex] is not null;
                return validated.Length == 0 && !checksBody ? next(invocation) : ValidateAsync(invocation, checksBody ? body : null, validated, next);
            };
        }

        private static async ValueTask<object?> ValidateAsync(
            EndpointFilterInvocationContext invocation,
            RequestBody? body,
            (int Index, Action<object, ValidationErrors>[] Validators)[] validated,
            EndpointFilterDelegate next)
        {
            var errors = new ValidationErrors();
            if (body is not null)
            {
                // A body that bound but can't be read again gets binding's answer: 400, http.bad_request (UseErrorHandling).
                if (await body.MissingMembersAsync(invocation.HttpContext.Request) is not { } missing)
                {
                    return TypedResults.BadRequest();
                }

                foreach (var member in missing)
                {
                    errors.Add(member, ValidationCodes.Required);
                }
            }

            foreach (var (index, validators) in validated)
            {
                if (invocation.Arguments[index] is { } argument)
                {
                    foreach (var validate in validators)
                    {
                        validate(argument, errors);
                    }
                }
            }

            return errors.IsEmpty ? await next(invocation) : Problem(errors);
        }

        public static Action<object, ValidationErrors>[] Validators(IServiceProvider services, Type parameterType)
        {
            // A boxed Nullable<T> with a value is a boxed T, so T's validators apply as they are.
            var type = Nullable.GetUnderlyingType(parameterType) ?? parameterType;

            return type.IsByRef || type.IsPointer || type.IsByRefLike || type.ContainsGenericParameters
                ? []
                : (Action<object, ValidationErrors>[])_validatorsOf.MakeGenericMethod(type).Invoke(null, [services])!;
        }

        private static Action<object, ValidationErrors>[] ValidatorsOf<TRequest>(IServiceProvider services) =>
        [
            .. services.GetServices<IRequestValidator<TRequest>>()
                .Select(validator => (Action<object, ValidationErrors>)((request, errors) => validator.Validate((TRequest)request, errors))),
        ];

        private static ValidationProblem Problem(ValidationErrors errors) =>
            TypedResults.ValidationProblem(
                errors.Codes.ToDictionary(error => error.Key, error => new[] { error.Value }, StringComparer.Ordinal),
                detail: "One or more fields are invalid.",
                extensions: new Dictionary<string, object?> { [ErrorResponses.CodeMember] = ValidationCodes.Failed });
    }
}
