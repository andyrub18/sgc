using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// Reads a <see cref="DateTimeOffset"/> in JSON only as an ISO 8601 instant with its offset, <c>"2026-12-14T09:30:00-05:00"</c> or <c>"…Z"</c>,
/// and writes it as System.Text.Json does. Reading anything else fails as invalid JSON, which the API answers with a 400 problem.
/// </summary>
/// <remarks>
/// System.Text.Json reads a date alone, or a time without an offset, in the server's time zone: the same request would name another instant
/// on another server. The server has no time zone of its own (Phase 1 task B4): the browser turns a day the user chose into an instant.
/// </remarks>
internal sealed class InstantJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && HasOffset(reader.GetString()) && reader.TryGetDateTimeOffset(out var instant)
            ? instant
            : throw new JsonException("An instant is written in ISO 8601 with its offset, such as \"2026-12-14T09:30:00-05:00\".");

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteStringValue(value);

    // After the time, which follows the 'T': 'Z', or a sign that starts the offset. A date alone has no 'T'.
    private static bool HasOffset(string? text)
    {
        var time = text?.IndexOf('T', StringComparison.Ordinal) ?? -1;
        return time >= 0 && (text![^1] == 'Z' || text.AsSpan(time).IndexOfAny('+', '-') >= 0);
    }
}
