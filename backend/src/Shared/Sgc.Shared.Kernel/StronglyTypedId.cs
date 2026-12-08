using System.Diagnostics.CodeAnalysis;

namespace Sgc.Shared.Kernel;

/// <summary>Parsing for every <see cref="IStronglyTypedId{TSelf}"/>: the text is a UUID with hyphens, which <see cref="Guid.ToString()"/> writes in lowercase.</summary>
public static class StronglyTypedId
{
    /// <summary>Reads an id written as a UUID such as <c>0193a6e4-7c1d-7f00-8000-000000000001</c>. An empty UUID is no id.</summary>
    /// <exception cref="FormatException"><paramref name="text"/> isn't a non-empty UUID in that format.</exception>
    public static TSelf Parse<TSelf>(string text)
        where TSelf : struct, IStronglyTypedId<TSelf> =>
        TryParse<TSelf>(text, out var id)
            ? id
            : throw new FormatException($"'{text}' is not a {typeof(TSelf).Name}: write a non-empty UUID such as 0193a6e4-7c1d-7f00-8000-000000000001.");

    /// <summary>
    /// Reads an id written as a UUID with hyphens, without braces or spaces. Its hexadecimal digits may be in either case, as RFC 9562 allows;
    /// ids are always written in lowercase.
    /// </summary>
    public static bool TryParse<TSelf>([NotNullWhen(true)] string? text, out TSelf id)
        where TSelf : struct, IStronglyTypedId<TSelf>
    {
        // The "D" format alone would still accept spaces around the UUID; with them, it's longer than 36 characters.
        if (text is { Length: 36 } && Guid.TryParseExact(text, "D", out var value) && value != Guid.Empty)
        {
            id = TSelf.From(value);
            return true;
        }

        id = default;
        return false;
    }
}
