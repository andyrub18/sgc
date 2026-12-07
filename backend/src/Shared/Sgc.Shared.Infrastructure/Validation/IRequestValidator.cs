namespace Sgc.Shared.Infrastructure.Validation;

/// <summary>
/// Checks the shape of one request type before its handler runs: required fields, lengths, ranges, formats.
/// Register validators with <see cref="RequestValidationExtensions.AddRequestValidators"/>; the route group's
/// <see cref="RequestValidationExtensions.WithRequestValidation{TBuilder}"/> runs them.
/// </summary>
/// <remarks>
/// A validator is a stateless singleton and never queries the database. Business rules live in the domain and fail with a <c>Result</c>.
/// </remarks>
/// <typeparam name="TRequest">The request type, usually a record bound from the body.</typeparam>
public interface IRequestValidator<TRequest>
{
    /// <summary>Adds an error to <paramref name="errors"/> for each field of <paramref name="request"/> that is invalid.</summary>
    void Validate(TRequest request, ValidationErrors errors);
}
