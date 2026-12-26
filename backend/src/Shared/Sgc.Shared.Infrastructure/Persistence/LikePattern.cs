namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>
/// The patterns of a search on a part of a text, for <c>EF.Functions.ILike(EF.Functions.Unaccent(column), EF.Functions.Unaccent(pattern), LikePattern.Escape)</c>,
/// which ignores case and accents: "peti" finds "Pétion-Ville". What the user typed is literal: their own <c>%</c> and <c>_</c> aren't wildcards.
/// </summary>
/// <remarks>No B-tree serves such a search: Postgres reads the tenant's rows (Phase 1 spec, Follow-ups, on the size that needs a trigram index).</remarks>
public static class LikePattern
{
    /// <summary>The escape character of these patterns, the third argument of <c>ILike</c>.</summary>
    public const string Escape = "\\";

    /// <summary>Matches a text that holds <paramref name="text"/> anywhere.</summary>
    public static string Contains(string text) => $"%{Literal(text)}%";

    /// <summary>
    /// Matches a text that has a word starting with <paramref name="text"/>, when the query puts a space before the text and turns its hyphens into spaces:
    /// "pie" matches " Jean Pierre", for Jean-Pierre.
    /// </summary>
    public static string StartsAWord(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return $"% {Literal(text.Replace('-', ' '))}%";
    }

    // Postgres runs unaccent on the pattern once it's escaped, and unaccent turns these six characters (its unaccent.rules) into a wildcard or the escape
    // character: they take that form here first, so that they're escaped too.
    private static string Literal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text
            .Replace('\uFF05', '%').Replace('\uFE6A', '%') // full-width and small percent signs
            .Replace('\uFF3F', '_') // full-width low line
            .Replace('\uFF3C', '\\').Replace('\uFE68', '\\').Replace('\u2216', '\\') // full-width and small backslashes, and the set minus
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
    }
}
