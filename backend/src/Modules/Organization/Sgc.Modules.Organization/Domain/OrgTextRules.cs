using System.Text.RegularExpressions;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// The rules that units' and positions' codes and one-line texts share (tasks B2, B3). The request validators check the same ones first,
/// so a value that breaks them here is a bug and throws.
/// </summary>
internal static partial class OrgTextRules
{
    /// <summary>A code's most characters.</summary>
    public const int CodeMaxLength = 32;

    /// <summary>Whether <paramref name="code"/> is 1 to 32 letters, digits, <c>-</c> or <c>_</c>. Letters are ASCII, so comparing codes without case is exact.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodeFormat().IsMatch(code);

    /// <summary>
    /// Whether <paramref name="text"/> has a control character (Unicode category Cc: NUL, tab, line breaks…).
    /// A name or a title is one line of text, and Postgres can't store a NUL.
    /// </summary>
    public static bool HasControlCharacter(string text) => text.Any(char.IsControl);

    /// <summary>Returns <paramref name="code"/>, kept as typed.</summary>
    /// <exception cref="ArgumentException">It isn't a code.</exception>
    public static string ValidCode(string code, string parameter) =>
        IsValidCode(code)
            ? code
            : throw new ArgumentException($"'{code}' isn't a code: use 1 to {CodeMaxLength} letters, digits, '-' or '_'.", parameter);

    /// <summary>Returns <paramref name="text"/> trimmed.</summary>
    /// <exception cref="ArgumentException">Once trimmed, it's empty, longer than <paramref name="maxLength"/>, or has a control character.</exception>
    public static string ValidLine(string text, int maxLength, string parameter)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);

        var trimmed = text.Trim();
        if (trimmed.Length is 0 || trimmed.Length > maxLength || HasControlCharacter(trimmed))
        {
            throw new ArgumentException($"A {parameter} has 1 to {maxLength} characters on one line, not counting spaces around it.", parameter);
        }

        return trimmed;
    }

    // \z, not $: $ also matches before a final line break, so "DG\n" would pass.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodeFormat();
}
