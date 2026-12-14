using System.Text.Json;
using System.Text.RegularExpressions;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Validation;

/// <summary>
/// Collects a request's validation errors: at most one code per field, the first one found.
/// So <c>errors.Required(…).Length(…)</c> on the same field reports only the first rule that fails,
/// and a rule helper doesn't even check a field that already has an error.
/// </summary>
/// <remarks>
/// A field is named as in C#, usually with <c>nameof(request.DisplayName)</c>, or as a path (<c>Owner.Name</c>, <c>Items[0].Name</c>).
/// Each segment is camel-cased, so it matches the JSON property the client sent (<c>displayName</c>, <c>items[0].name</c>).
/// </remarks>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, string> _codes = new(StringComparer.Ordinal);

    /// <summary>Whether no field has an error.</summary>
    public bool IsEmpty => _codes.Count == 0;

    /// <summary>The code of each invalid field, keyed by its camel-cased path.</summary>
    public IReadOnlyDictionary<string, string> Codes => _codes;

    /// <summary>Whether <paramref name="field"/> already has an error.</summary>
    public bool Has(string field) => _codes.ContainsKey(ToJsonPath(field));

    /// <summary>Records <paramref name="code"/> for <paramref name="field"/>, unless the field already has an error.</summary>
    /// <param name="field">The field's C# name or path.</param>
    /// <param name="code">
    /// A <see cref="ValidationCodes"/> value, or a module's own code in the same format as an <see cref="Error"/> code
    /// (<c>tenancy.branding.accent_color_low_contrast</c>).
    /// </param>
    public ValidationErrors Add(string field, string code)
    {
        if (!Error.IsValidCode(code))
        {
            throw new ArgumentException($"Validation code '{code}' must be lowercase dot-separated segments, like an error code.", nameof(code));
        }

        _codes.TryAdd(ToJsonPath(field), code);
        return this;
    }

    /// <summary><see cref="ValidationCodes.Required"/> when <paramref name="value"/> is null, empty or whitespace.</summary>
    public ValidationErrors Required(string field, string? value) =>
        !Has(field) && string.IsNullOrWhiteSpace(value) ? Add(field, ValidationCodes.Required) : this;

    /// <summary>
    /// <see cref="ValidationCodes.Required"/> when <paramref name="value"/> is the empty id: what a request body gets for an id property
    /// it doesn't send in a nested object, or one with a default (a top-level one gets the code from <c>WithRequestValidation</c>).
    /// </summary>
    public ValidationErrors Required<TId>(string field, TId value)
        where TId : struct, IStronglyTypedId<TId> =>
        !Has(field) && value.Value == Guid.Empty ? Add(field, ValidationCodes.Required) : this;

    /// <summary><see cref="ValidationCodes.Required"/> when <paramref name="value"/> is null or the empty id.</summary>
    public ValidationErrors Required<TId>(string field, TId? value)
        where TId : struct, IStronglyTypedId<TId> =>
        !Has(field) && (value is null || value.Value.Value == Guid.Empty) ? Add(field, ValidationCodes.Required) : this;

    /// <summary>
    /// <see cref="ValidationCodes.Length"/> when <paramref name="value"/> has fewer than <paramref name="min"/> or more than <paramref name="max"/> characters.
    /// A null value passes: combine with <see cref="Required"/>.
    /// </summary>
    public ValidationErrors Length(string field, string? value, int min, int max)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(min);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, min);
        return !Has(field) && value is not null && (value.Length < min || value.Length > max) ? Add(field, ValidationCodes.Length) : this;
    }

    /// <summary>
    /// <see cref="ValidationCodes.Range"/> when <paramref name="value"/> is below <paramref name="min"/> or above <paramref name="max"/>.
    /// A null value passes: check it separately if it's required.
    /// </summary>
    public ValidationErrors Range<T>(string field, T? value, T min, T max)
        where T : IComparable<T> =>
        !Has(field) && value is not null && (value.CompareTo(min) < 0 || value.CompareTo(max) > 0) ? Add(field, ValidationCodes.Range) : this;

    /// <summary>
    /// <see cref="ValidationCodes.Format"/> when <paramref name="value"/> doesn't match <paramref name="pattern"/>.
    /// A null value passes: combine with <see cref="Required"/>.
    /// Call <see cref="Length"/> first: the first error wins, so text that is too long never reaches the pattern.
    /// </summary>
    public ValidationErrors Matches(string field, string? value, Regex pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return !Has(field) && value is not null && !pattern.IsMatch(value) ? Add(field, ValidationCodes.Format) : this;
    }

    private static string ToJsonPath(string field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        return string.Join('.', field.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
    }
}
