using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Unicode;

namespace Sgc.Modules.Organization.Features;

/// <summary>
/// The text of a list's cursor (<c>.claude/rules/backend.md</c>, Lists): the previous page's last sort key, which each list writes as text,
/// in base64url, so that it travels in a query string as it is. Clients treat it as opaque.
/// </summary>
internal static class PageCursor
{
    /// <summary>Longer than any key a list writes, base64url included: a position's id and title take at most 648 characters.</summary>
    public const int MaxLength = 1024;

    public static string Encode(string key) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(key));

    /// <summary>Reads the key back: <see langword="false"/> for text that isn't base64url of UTF-8, or longer than <see cref="MaxLength"/>.</summary>
    public static bool TryDecode(string? cursor, [NotNullWhen(true)] out string? key)
    {
        key = null;
        if (cursor is not { Length: > 0 and <= MaxLength })
        {
            return false;
        }

        var bytes = new byte[Base64Url.GetMaxDecodedLength(cursor.Length)];
        if (Base64Url.DecodeFromChars(cursor, bytes, out _, out var written) != OperationStatus.Done || !Utf8.IsValid(bytes.AsSpan(0, written)))
        {
            return false;
        }

        key = Encoding.UTF8.GetString(bytes, 0, written);
        return true;
    }
}
