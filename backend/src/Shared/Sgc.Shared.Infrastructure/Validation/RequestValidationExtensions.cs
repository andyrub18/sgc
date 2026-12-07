using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    /// Runs the registered validators of each endpoint argument before the handler. When a field is invalid, the handler doesn't run
    /// and the response is a 400 problem with the <c>code</c> <see cref="ValidationCodes.Failed"/> and an <c>errors</c> member
    /// that maps each field to its code. Apply it to a module's route group.
    /// </summary>
    /// <remarks>
    /// A null argument, such as an optional body that wasn't sent, isn't validated. A <c>Nullable&lt;T&gt;</c> argument is validated as a <c>T</c>.
    /// When an endpoint has several validated arguments, their fields share one <c>errors</c> map.
    /// </remarks>
    public static TBuilder WithRequestValidation<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder
            .WithMetadata(RequestValidationMarker.Instance)
            .AddEndpointFilterFactory(RequestValidationFilter.Create);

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

    private static bool IsRequestValidator(Type contract) =>
        contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IRequestValidator<>);

    private sealed class RequestValidationMarker
    {
        public static readonly RequestValidationMarker Instance = new();
    }

    private static class RequestValidationFilter
    {
        private static readonly MethodInfo _validatorsOf =
            typeof(RequestValidationFilter).GetMethod(nameof(ValidatorsOf), BindingFlags.NonPublic | BindingFlags.Static)!;

        // Runs once per endpoint, when the app builds it. An endpoint with nothing to validate keeps its delegate as it is.
        public static EndpointFilterDelegate Create(EndpointFilterFactoryContext context, EndpointFilterDelegate next)
        {
            var validated = context.MethodInfo.GetParameters()
                .Select((parameter, index) => (Index: index, Validators: Validators(context.ApplicationServices, parameter.ParameterType)))
                .Where(argument => argument.Validators.Length > 0)
                .ToArray();

            if (validated.Length == 0)
            {
                return next;
            }

            return invocation =>
            {
                var errors = new ValidationErrors();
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

                return errors.IsEmpty ? next(invocation) : ValueTask.FromResult<object?>(Problem(errors));
            };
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
