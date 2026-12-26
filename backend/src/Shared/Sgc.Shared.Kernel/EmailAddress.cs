namespace Sgc.Shared.Kernel;

/// <summary>
/// The shape of an email address, which every module that takes one checks the same way: the people file of the org chart's import
/// (Phase 1 task B8), and the invitations (D3, D7), so that an address the import accepts is one an invitation accepts too.
/// </summary>
/// <remarks>
/// <para>
/// A shape, not proof that the address exists: the invitation's email proves that. It accepts no character or form that the identity
/// provider refuses in an invited user's address (Phase 1 task D7; owner's decision, 2026-12-26), so that a file's line gets its error in the dry run
/// rather than from the provider. One thing is left to the provider: an accented label whose <c>xn--</c> form is over 63 characters. <c>IdentityProviderAdminTests</c> checks it against Keycloak: run it when Keycloak's version changes.
/// </para>
/// <para>
/// Two addresses are the same whatever the case of their ASCII letters (<see cref="Fold"/>, <see cref="Comparer"/>), and their other characters
/// are compared as they are. A query does the same with <c>lower(email COLLATE "C")</c>, which lowers ASCII letters only: with the database's
/// own collation, <c>lower()</c> would follow the locale an installation chose, and an address would match in the database and not in .NET.
/// </para>
/// </remarks>
public static class EmailAddress
{
    /// <summary>The longest address: Keycloak keeps it as the account's username too, which has at most 255 characters.</summary>
    public const int MaxLength = 255;

    private const int LocalPartMaxLength = 64;

    private const int DomainLabelMaxLength = 63;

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
    /// Whether <paramref name="value"/>, as given, is one <c>@</c> between:
    /// <list type="bullet">
    /// <item>a local part of 1 to 64 characters: ASCII letters, digits, <c>!#$%&amp;'*+-/=?^_`{|}~</c>, and dots that neither start it, end it
    /// nor follow each other;</item>
    /// <item>a domain of two or more labels separated by dots, each of 1 to 63 letters, digits and hyphens, with no hyphen at either end.
    /// Its letters may be accented ones up to U+017F (<c>société.example</c>, <c>œuvre.example</c>). A domain with any other is written in its
    /// <c>xn--</c> form.</item>
    /// </list>
    /// At most <see cref="MaxLength"/> characters in all.
    /// </summary>
    /// <param name="value">The address. Trim it first: a space around it fails.</param>
    public static bool IsValid(string? value)
    {
        if (value is not { Length: > 0 and <= MaxLength })
        {
            return false;
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at is < 1 or > LocalPartMaxLength || at != value.LastIndexOf('@'))
        {
            return false;
        }

        var labels = value[(at + 1)..].Split('.');
        return value[..at].Split('.').All(atom => atom.Length > 0 && atom.All(IsLocalPartCharacter))
            && labels.Length > 1
            && labels.All(label => label.Length is > 0 and <= DomainLabelMaxLength && label.All(IsDomainCharacter) && label[0] != '-' && label[^1] != '-');
    }

    private static bool IsLocalPartCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-/=?^_`{|}~".Contains(character, StringComparison.Ordinal);

    // The accented letters are Latin-1's and Latin Extended-A's (U+00C0 to U+017F). İ is refused by Keycloak, which lowers it to an i and a combining dot.
    private static bool IsDomainCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character == '-' || (character is >= '\u00C0' and <= '\u017F' and not '\u0130' && char.IsLetter(character));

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
