namespace Sgc.Shared.Infrastructure.Csv;

/// <summary>
/// The codes of what <see cref="CsvReader"/> refuses in a file (Phase 1 task B7). The web app has a message for each, in fr, ht and en,
/// which the import shows beside the file, the line and the column.
/// </summary>
public static class CsvErrors
{
    /// <summary>The file isn't UTF-8 text: its message says how to save it as "CSV UTF-8".</summary>
    public const string NotUtf8 = "csv.not_utf8";

    /// <summary>The file has no header line: it's empty, or holds blank lines only.</summary>
    public const string Empty = "csv.empty";

    /// <summary>A quoted field isn't closed before the end of the file. The line is where it opens.</summary>
    public const string UnterminatedQuote = "csv.unterminated_quote";

    /// <summary>A quote inside a field that doesn't start with one, or a character right after a field's closing quote.</summary>
    public const string MisplacedQuote = "csv.misplaced_quote";

    /// <summary>Two columns of the header have the same name, whatever the case. The column is the name.</summary>
    public const string DuplicateColumn = "csv.duplicate_column";

    /// <summary>The header lacks a column the file needs. The column is its name.</summary>
    public const string MissingColumn = "csv.missing_column";

    /// <summary>A line has more or fewer fields than the header.</summary>
    public const string FieldCount = "csv.field_count";

    /// <summary>The file has more lines than the reader takes, the header left out.</summary>
    public const string TooManyRows = "csv.too_many_rows";
}
