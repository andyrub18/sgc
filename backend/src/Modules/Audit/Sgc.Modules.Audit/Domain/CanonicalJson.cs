using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Sgc.Modules.Audit.Domain;

/// <summary>
/// Writes JSON in the canonical form of RFC 8785 (JSON Canonicalization Scheme), which the audit chain hashes (ADR-0014): the same values
/// always give the same bytes, whatever the order of their keys, their spacing, or how their strings and numbers were written.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>No whitespace. Object keys sorted by their UTF-16 code units, recursively; array order kept.</item>
/// <item>Strings: <c>"</c> and <c>\</c> escaped, U+0000 to U+001F as <c>\b \t \n \f \r</c> or lowercase <c>\u00hh</c>, every other character as it is.</item>
/// <item>Numbers: IEEE 754 doubles, written as JavaScript writes them (ECMA-262 Number::toString): <c>1e+21</c>, <c>0.000001</c>, <c>-0</c> as <c>0</c>.</item>
/// <item>Encoded in UTF-8, without a byte order mark.</item>
/// </list>
/// What RFC 8785 refuses is refused here too, with an <see cref="ArgumentException"/>: a duplicate key, a lone surrogate, NaN or an infinity.
/// Each would also hash differently once stored, since <c>jsonb</c> keeps the last of duplicate keys and refuses the rest.
/// This form is hashed for good: golden files (Sgc.Modules.Audit.Tests) keep it from changing.
/// </remarks>
internal sealed class CanonicalJson
{
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly StringBuilder _json = new();

    /// <summary>
    /// Whether <see cref="WriteValue"/> refuses a number that its canonical form would write as another decimal number, because a double doesn't keep
    /// all its digits or its range: <c>9007199254740993</c> or <c>0.1000000000000000055</c>, which RFC 8785 writes <c>9007199254740992</c> and <c>0.1</c>.
    /// The same number written otherwise is accepted (<c>1.0</c>, <c>1e2</c>).
    /// </summary>
    /// <remarks>
    /// RFC 8785 rounds such numbers, so its canonical form doesn't cover every digit of the text. The audit chain needs it to: <c>jsonb</c> stores
    /// the digits as written, and an edit of a digit that rounding drops would leave the hash unchanged.
    /// </remarks>
    public bool ExactNumbers { get; init; }

    /// <summary>The canonical form of the JSON text <paramref name="json"/>.</summary>
    /// <exception cref="ArgumentException">The text isn't JSON, or holds what RFC 8785 refuses.</exception>
    public static byte[] Canonicalize(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new ArgumentException("The text isn't JSON.", nameof(json), error);
        }

        using (document)
        {
            var writer = new CanonicalJson();
            writer.WriteValue(document.RootElement);
            return writer.ToUtf8();
        }
    }

    /// <summary>The number <paramref name="value"/> as RFC 8785 writes it.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is NaN or an infinity.</exception>
    public static string FormatNumber(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException("JSON has no NaN or infinity.", nameof(value));
        }

        if (value == 0)
        {
            return "0"; // -0 too
        }

        // .NET's round-trip format has the shortest digits that read back as the same double, as ECMA-262 requires: [-]d[.ddd][E±n].
        var roundTrip = value.ToString("R", CultureInfo.InvariantCulture);
        var negative = roundTrip[0] == '-';
        var mantissa = negative ? roundTrip[1..] : roundTrip;
        var exponent = 0;
        if (mantissa.IndexOf('E', StringComparison.Ordinal) is var e and >= 0)
        {
            exponent = int.Parse(mantissa[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mantissa = mantissa[..e];
        }

        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var integerDigits = point < 0 ? mantissa : mantissa[..point];
        var digits = point < 0 ? mantissa : integerDigits + mantissa[(point + 1)..];

        // ECMA-262's terms: the value is 0.<digits> × 10^n, with k digits and no leading or trailing zero.
        var n = integerDigits.Length + exponent;
        var leadingZeros = digits.Length - digits.TrimStart('0').Length;
        digits = digits.Trim('0');
        n -= leadingZeros;
        var k = digits.Length;

        var text = n switch
        {
            _ when k <= n && n <= 21 => digits + new string('0', n - k),
            > 0 and <= 21 => $"{digits[..n]}.{digits[n..]}",
            > -6 and <= 0 => $"0.{new string('0', -n)}{digits}",
            _ => $"{(k == 1 ? digits : $"{digits[0]}.{digits[1..]}")}e{(n - 1 < 0 ? '-' : '+')}{Math.Abs(n - 1).ToString(CultureInfo.InvariantCulture)}",
        };
        return negative ? "-" + text : text;
    }

    /// <summary>Writes <c>null</c>.</summary>
    public void WriteNull() => _json.Append("null");

    /// <summary>Writes <paramref name="value"/>, or <c>null</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> holds a lone surrogate.</exception>
    public void WriteString(string? value)
    {
        if (value is null)
        {
            WriteNull();
            return;
        }

        _json.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            switch (c)
            {
                case '"':
                    _json.Append("\\\"");
                    break;
                case '\\':
                    _json.Append("\\\\");
                    break;
                case '\b':
                    _json.Append("\\b");
                    break;
                case '\t':
                    _json.Append("\\t");
                    break;
                case '\n':
                    _json.Append("\\n");
                    break;
                case '\f':
                    _json.Append("\\f");
                    break;
                case '\r':
                    _json.Append("\\r");
                    break;
                case < ' ':
                    _json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                case var high when char.IsHighSurrogate(high) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]):
                    _json.Append(high).Append(value[++i]);
                    break;
                case var lone when char.IsSurrogate(lone):
                    throw new ArgumentException($"A string holds a lone surrogate at {i}, which RFC 8785 refuses.", nameof(value));
                default:
                    _json.Append(c);
                    break;
            }
        }

        _json.Append('"');
    }

    /// <summary>Writes <paramref name="value"/>, or <c>null</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is NaN or an infinity.</exception>
    public void WriteNumber(double? value)
    {
        if (value is { } number)
        {
            _json.Append(FormatNumber(number));
        }
        else
        {
            WriteNull();
        }
    }

    /// <summary>Writes an object whose members <paramref name="writeMembers"/> lists, in any order: they're written sorted by name.</summary>
    /// <exception cref="ArgumentException">Two members have the same name.</exception>
    public void WriteObject(IEnumerable<KeyValuePair<string, Action<CanonicalJson>>> writeMembers)
    {
        var members = writeMembers.ToList();
        members.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key)); // UTF-16 code units, as unsigned integers

        _json.Append('{');
        for (var i = 0; i < members.Count; i++)
        {
            if (i > 0)
            {
                if (string.Equals(members[i - 1].Key, members[i].Key, StringComparison.Ordinal))
                {
                    throw new ArgumentException($"An object has two members named \"{members[i].Key}\", which RFC 8785 refuses.", nameof(writeMembers));
                }

                _json.Append(',');
            }

            WriteString(members[i].Key);
            _json.Append(':');
            members[i].Value(this);
        }

        _json.Append('}');
    }

    /// <summary>Writes a parsed JSON value.</summary>
    /// <exception cref="ArgumentException">The value holds what RFC 8785 refuses.</exception>
    public void WriteValue(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(value.EnumerateObject().Select(member =>
                    KeyValuePair.Create<string, Action<CanonicalJson>>(Read(() => member.Name), writer => writer.WriteValue(member.Value))));
                break;
            case JsonValueKind.Array:
                _json.Append('[');
                var first = true;
                foreach (var item in value.EnumerateArray())
                {
                    if (!first)
                    {
                        _json.Append(',');
                    }

                    first = false;
                    WriteValue(item);
                }

                _json.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(Read(() => value.GetString()!));
                break;
            case JsonValueKind.Number:
                if (!value.TryGetDouble(out var number) || !double.IsFinite(number))
                {
                    throw new ArgumentException("A number is outside the range of a double.", nameof(value));
                }

                var canonical = FormatNumber(number);
                if (ExactNumbers && !SameDecimal(value.GetRawText(), canonical))
                {
                    throw new ArgumentException("A number has digits that a double doesn't keep.", nameof(value));
                }

                _json.Append(canonical);
                break;
            case JsonValueKind.True:
                _json.Append("true");
                break;
            case JsonValueKind.False:
                _json.Append("false");
                break;
            case JsonValueKind.Null:
                WriteNull();
                break;
            default:
                throw new ArgumentException($"A JSON value of kind {value.ValueKind} can't be written.", nameof(value));
        }
    }

    /// <summary>What has been written, in UTF-8.</summary>
    public byte[] ToUtf8() => _utf8.GetBytes(_json.ToString());

    // Whether two JSON numbers are the same decimal number, however they're written: 1.50, 1.5 and 15e-1 are.
    private static bool SameDecimal(string left, string right) =>
        AsDecimal(left) is { } l && AsDecimal(right) is { } r && l.Negative == r.Negative && l.Digits == r.Digits && l.Exponent == r.Exponent;

    // A JSON number (-?int(.frac)?([eE][+-]?exp)?) as ±digits × 10^exponent, with no leading or trailing zero in digits, and zero as ("", 0).
    // Null when the exponent is beyond a long, which no double needs.
    private static (bool Negative, string Digits, long Exponent)? AsDecimal(string number)
    {
        var negative = number.StartsWith('-');
        var unsigned = negative ? number[1..] : number;
        var e = unsigned.IndexOfAny(['e', 'E']);
        var exponent = 0L;
        if (e >= 0 && !long.TryParse(unsigned[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
        {
            return null;
        }

        var mantissa = e >= 0 ? unsigned[..e] : unsigned;
        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var digits = point < 0 ? mantissa : mantissa[..point] + mantissa[(point + 1)..];
        if (point >= 0)
        {
            exponent -= mantissa.Length - point - 1;
        }

        var significant = digits.TrimStart('0');
        var trimmed = significant.TrimEnd('0');
        return trimmed.Length == 0 ? (false, "", 0) : (negative, trimmed, exponent + (significant.Length - trimmed.Length));
    }

    // System.Text.Json refuses to read a string or a member name that holds an escaped lone surrogate.
    private static string Read(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException error)
        {
            throw new ArgumentException("A string holds a lone surrogate, which RFC 8785 refuses.", nameof(read), error);
        }
    }
}
