using System.Text.Json;
using System.Text.Json.Serialization;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// Writes every <see cref="IStronglyTypedId{TSelf}"/> in JSON as its UUID string, <c>"0193a6e4-…"</c>, instead of <c>{ "value": "…" }</c> (C6),
/// also as a dictionary key. Reading anything but a non-empty UUID string fails as invalid JSON, which the API answers with a 400 problem.
/// </summary>
/// <remarks>
/// An id property that a body leaves out isn't read at all: it keeps the empty id. Request validators check it with
/// <c>errors.Required(field, id)</c>, which gives the field <c>validation.required</c>.
/// Public so that a module that writes JSON of its own writes ids the same way, as the audit log does with a fact's details (F2b).
/// </remarks>
public sealed class StronglyTypedIdJsonConverter : JsonConverterFactory
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) => IsStronglyTypedId(typeToConvert);

    /// <inheritdoc />
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(IdConverter<>).MakeGenericType(typeToConvert))!;

    /// <summary>Whether <paramref name="type"/> is an id type, such as <see cref="TenantId"/> (not a nullable one).</summary>
    internal static bool IsStronglyTypedId(Type type) =>
        type.IsValueType && type.GetInterfaces().Any(contract =>
            contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IStronglyTypedId<>) && contract.GenericTypeArguments[0] == type);

    private sealed class IdConverter<TId> : JsonConverter<TId>
        where TId : struct, IStronglyTypedId<TId>
    {
        public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && StronglyTypedId.TryParse<TId>(reader.GetString(), out var id)
                ? id
                : throw new JsonException($"A {typeof(TId).Name} is written as a non-empty UUID string.");

        public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);

        public override TId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            StronglyTypedId.TryParse<TId>(reader.GetString(), out var id)
                ? id
                : throw new JsonException($"A {typeof(TId).Name} key is written as a non-empty UUID.");

        public override void WriteAsPropertyName(Utf8JsonWriter writer, TId value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.Value.ToString());
    }
}
