using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.Modules.Audit.Features.AppendFact;

/// <summary>
/// Writes an audit fact's details (<c>IAuditFact.Data</c>) as the JSON object an entry stores and hashes (ADR-0022, ADR-0023):
/// <list type="bullet">
/// <item>camelCase names, ids as UUID strings, enums as their camelCase names, and <c>{}</c> for no details;</item>
/// <item><c>long</c>, <c>ulong</c>, <c>decimal</c>, <c>Int128</c>, <c>UInt128</c> and <c>BigInteger</c> values as strings, whatever their value,
/// since the canonical form refuses a number with more digits than a double keeps. Smaller integers, <c>double</c> and <c>float</c> stay numbers:
/// below 2^53, or written in their shortest round-trip text, they always pass;</item>
/// <item>no NUL character in a string or a name, which <c>jsonb</c> refuses.</item>
/// </list>
/// </summary>
internal static class AuditData
{
    private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
    {
        Converters =
        {
            new StronglyTypedIdJsonConverter(),
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
            new AsString<long>(value => value.ToString(CultureInfo.InvariantCulture)),
            new AsString<ulong>(value => value.ToString(CultureInfo.InvariantCulture)),
            new AsString<decimal>(value => value.ToString(CultureInfo.InvariantCulture)),
            new AsString<Int128>(value => value.ToString(CultureInfo.InvariantCulture)),
            new AsString<UInt128>(value => value.ToString(CultureInfo.InvariantCulture)),
            new AsString<BigInteger>(value => value.ToString(CultureInfo.InvariantCulture)),
        },
    };

    /// <summary>The details of a fact, as the JSON object an entry stores.</summary>
    /// <exception cref="ArgumentException">The details aren't an object, or hold a value JSON can't write (NaN, an infinity).</exception>
    /// <exception cref="JsonException">The details can't be written, such as an object that refers to itself.</exception>
    /// <exception cref="NotSupportedException">The details hold a type that System.Text.Json can't write.</exception>
    public static string Serialize(object? data)
    {
        if (data is null)
        {
            return "{}";
        }

        var written = JsonSerializer.SerializeToElement(data, data.GetType(), _options);
        if (written.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"A fact's details are an object, not a {written.ValueKind}.", nameof(data));
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteWithoutNul(written, writer);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteWithoutNul(JsonElement value, Utf8JsonWriter writer)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var member in value.EnumerateObject())
                {
                    writer.WritePropertyName(WithoutNul(member.Name));
                    WriteWithoutNul(member.Value, writer);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    WriteWithoutNul(item, writer);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(WithoutNul(value.GetString()!));
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    private static string WithoutNul(string text) => text.Replace("\0", "", StringComparison.Ordinal);

    // Details are written, never read back as objects: the entry stores them as JSON.
    private sealed class AsString<T>(Func<T, string> format) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException("An audit fact's details are only written.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(format(value));

        public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WritePropertyName(format(value));
    }
}
