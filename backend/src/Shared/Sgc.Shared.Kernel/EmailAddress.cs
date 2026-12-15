namespace Sgc.Shared.Kernel;

/// <summary>
/// The shape of an email address, which every module that takes one checks the same way: the people file of the org chart's import
/// (Phase 1 task B8), and the invitations (D3, D7), so that an address the import accepts is one an invitation accepts too.
/// </summary>
/// <remarks>
/// <para>
/// A shape, not proof that the address exists: the invitation's email proves that. Deliberately simple, rather than RFC 5322's grammar,
/// which accepts quoted spaces and comments that no mail system a tenant uses would deliver to.
/// </para>
/// <para>
/// Two addresses are the same whatever the case of their ASCII letters (<see cref="Fold"/>, <see cref="Comparer"/>), and their other characters
/// are compared as they are. A query does the same with <c>lower(email COLLATE "C")</c>, which lowers ASCII letters only: with the database's
/// own collation, <c>lower()</c> would follow the locale an installation chose, and an address would match in the database and not in .NET.
/// </para>
/// </remarks>
public static class EmailAddress
{
    /// <summary>The longest address SMTP allows (RFC 5321): 64 characters, <c>@</c>, then 255.</summary>
    public const int MaxLength = 320;

    private const int LocalPartMaxLength = 64;

    private const int DomainMaxLength = 255;

    /// <summary>Compares addresses as <see cref="Fold"/> does: whatever the case of their ASCII letters, and their other characters as they are.</summary>
    public static IEqualityComparer<string> Comparer { get; } = new FoldedComparer();

    /// <summary>
    /// The address with its ASCII letters in lowercase and its other characters as they are, as Postgres's <c>lower()</c> gives it
    /// under the <c>"C"</c> collation: the key two addresses that are the same share.
    /// </summary>
    /// <param name="value">The address, trimmed.</param>
    public static string Fold(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return string.Create(value.Length, value, static (folded, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                folded[i] = FoldLetter(source[i]);
            }
        });
    }

    /// <summary>
    /// Whether <paramref name="value"/>, as given, is one <c>@</c> between a local part of 1 to 64 characters and a domain of 1 to 255,
    /// made of two or more labels separated by dots, none of them empty, with no space or control character anywhere.
    /// </summary>
    /// <param name="value">The address. Trim it first: a space around it fails.</param>
    public static bool IsValid(string? value)
    {
        if (value is not { Length: > 0 and <= MaxLength } || value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            return false;
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at is < 1 or > LocalPartMaxLength || at != value.LastIndexOf('@'))
        {
            return false;
        }

        var domain = value[(at + 1)..];
        return domain.Length is > 0 and <= DomainMaxLength && domain.Contains('.', StringComparison.Ordinal) && !domain.Split('.').Any(label => label.Length == 0);
    }

    private static char FoldLetter(char character) => char.IsAsciiLetterUpper(character) ? (char)(character | 0x20) : character;

    private sealed class FoldedComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y)
        {
            if (x is null || y is null)
            {
                return x is null && y is null;
            }

            if (x.Length != y.Length)
            {
                return false;
            }

            for (var i = 0; i < x.Length; i++)
            {
                if (FoldLetter(x[i]) != FoldLetter(y[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(string obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            var hash = new HashCode();
            foreach (var character in obj)
            {
                hash.Add(FoldLetter(character));
            }

            return hash.ToHashCode();
        }
    }
}
