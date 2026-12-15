using System.Text;

namespace Sgc.Shared.Infrastructure.Csv;

/// <summary>
/// Reads a CSV file into its rows, as Excel and LibreOffice save one, our own code rather than a package (<c>CLAUDE.md</c> rule 7; Phase 1 task B7).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>UTF-8, with or without a byte order mark. Anything else is refused (<see cref="CsvErrors.NotUtf8"/>), a NUL character included,
/// which a UTF-16 file without a mark would bring.</item>
/// <item>The separator is <c>,</c> or <c>;</c>, whichever the header line has more of outside quotes: Excel in French saves with <c>;</c>.</item>
/// <item>RFC 4180 fields: a field that starts with <c>"</c> is quoted, and may hold the separator, line breaks and <c>""</c> for a quote.
/// A quote elsewhere is refused (<see cref="CsvErrors.MisplacedQuote"/>).</item>
/// <item>Lines end with CRLF, LF or CR. A blank line is skipped. A line break inside quotes becomes <c>\n</c>.</item>
/// <item>The header is the first line that isn't blank. Its names are matched without case or surrounding spaces. Every required column must be
/// there, no name twice; other columns are kept, and the caller ignores them.</item>
/// </list>
/// A line is counted as the file counts it, the header being line 1 when the file starts with it: a row that spans lines is at the line it starts on.
/// Values are returned as they are, spaces included.
/// </remarks>
public static class CsvReader
{
    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads <paramref name="content"/>.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="requiredColumns">The columns the header must have.</param>
    /// <param name="maxRows">How many rows the file may have, the header left out.</param>
    /// <returns>
    /// The rows that read well, and the errors. An error about the whole file (its encoding, its header, a quote never closed, too many rows)
    /// comes alone, with no rows. A line with the wrong number of fields is left out of the rows, with its error.
    /// </returns>
    public static CsvReadResult Read(ReadOnlySpan<byte> content, IReadOnlyCollection<string> requiredColumns, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(requiredColumns);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRows);

        string text;
        try
        {
            text = _strictUtf8.GetString(content.StartsWith("\uFEFF"u8) ? content[3..] : content);
        }
        catch (DecoderFallbackException)
        {
            return CsvReadResult.Refused(new CsvError(CsvErrors.NotUtf8, null, null));
        }

        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return CsvReadResult.Refused(new CsvError(CsvErrors.NotUtf8, null, null));
        }

        // The header and the rows, at most maxRows of them: one more means too many.
        var parsed = new CsvParser(text, DetectSeparator(text)).Parse(maxRecords: maxRows + 2);
        if (parsed.Error is { } parseError)
        {
            return CsvReadResult.Refused(parseError);
        }

        if (parsed.Records.Count == 0)
        {
            return CsvReadResult.Refused(new CsvError(CsvErrors.Empty, null, null));
        }

        if (parsed.Records.Count > maxRows + 1)
        {
            return CsvReadResult.Refused(new CsvError(CsvErrors.TooManyRows, null, null));
        }

        var header = parsed.Records[0];
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < header.Fields.Count; index++)
        {
            var name = header.Fields[index].Trim();
            if (name.Length > 0 && !columns.TryAdd(name, index))
            {
                return CsvReadResult.Refused(new CsvError(CsvErrors.DuplicateColumn, header.Line, name));
            }
        }

        if (requiredColumns.FirstOrDefault(column => !columns.ContainsKey(column)) is { } missing)
        {
            return CsvReadResult.Refused(new CsvError(CsvErrors.MissingColumn, header.Line, missing));
        }

        var rows = new List<CsvRow>();
        var errors = new List<CsvError>();
        foreach (var record in parsed.Records.Skip(1))
        {
            if (record.Fields.Count == header.Fields.Count)
            {
                rows.Add(new CsvRow(record.Line, record.Fields, columns));
            }
            else
            {
                errors.Add(new CsvError(CsvErrors.FieldCount, record.Line, null));
            }
        }

        return new CsvReadResult(rows, errors);
    }

    // Counted on the first line that isn't blank, outside quotes. A file without either is read with ",": a single column.
    private static char DetectSeparator(string text)
    {
        var (commas, semicolons, quoted, started) = (0, 0, false, false);
        foreach (var character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && character is '\r' or '\n')
            {
                if (started)
                {
                    break;
                }
            }
            else if (!quoted && character == ',')
            {
                commas++;
            }
            else if (!quoted && character == ';')
            {
                semicolons++;
            }

            started |= character is not ('\r' or '\n');
        }

        return semicolons > commas ? ';' : ',';
    }

    private sealed record CsvRecord(int Line, List<string> Fields);

    private sealed record ParseResult(List<CsvRecord> Records, CsvError? Error);

    // RFC 4180, one character at a time. Stops at the first error, or once it has maxRecords records that aren't blank.
    private sealed class CsvParser(string text, char separator)
    {
        private readonly List<CsvRecord> _records = [];
        private readonly StringBuilder _field = new();
        private List<string> _fields = [];
        private int _position;
        private int _line = 1;
        private int _recordLine = 1;
        private bool _fieldQuoted;

        public ParseResult Parse(int maxRecords)
        {
            while (_position < text.Length && _records.Count < maxRecords)
            {
                var character = text[_position];
                if (character == separator)
                {
                    EndField();
                    _position++;
                }
                else if (character is '\r' or '\n')
                {
                    EndRecord();
                    SkipLineBreak();
                    _recordLine = _line;
                }
                else if (_fieldQuoted)
                {
                    // After a closing quote, only a separator or the end of the line may come.
                    return Failed(CsvErrors.MisplacedQuote, _line);
                }
                else if (character == '"')
                {
                    if (_field.Length > 0)
                    {
                        return Failed(CsvErrors.MisplacedQuote, _line);
                    }

                    if (ReadQuoted() is { } error)
                    {
                        return new ParseResult(_records, error);
                    }
                }
                else
                {
                    _field.Append(character);
                    _position++;
                }
            }

            if (_position >= text.Length && (_field.Length > 0 || _fields.Count > 0 || _fieldQuoted))
            {
                EndRecord();
            }

            return new ParseResult(_records, null);
        }

        // From the opening quote to the closing one, which it leaves behind it.
        private CsvError? ReadQuoted()
        {
            var openedAt = _line;
            _position++;
            while (_position < text.Length)
            {
                var character = text[_position];
                if (character == '"')
                {
                    if (_position + 1 < text.Length && text[_position + 1] == '"')
                    {
                        _field.Append('"');
                        _position += 2;
                        continue;
                    }

                    _position++;
                    _fieldQuoted = true;
                    return null;
                }

                if (character is '\r' or '\n')
                {
                    _field.Append('\n');
                    SkipLineBreak();
                    continue;
                }

                _field.Append(character);
                _position++;
            }

            return new CsvError(CsvErrors.UnterminatedQuote, openedAt, null);
        }

        // CRLF is one line break; CR or LF alone is one too.
        private void SkipLineBreak()
        {
            if (text[_position] == '\r' && _position + 1 < text.Length && text[_position + 1] == '\n')
            {
                _position++;
            }

            _position++;
            _line++;
        }

        private void EndField()
        {
            _fields.Add(_field.ToString());
            _field.Clear();
            _fieldQuoted = false;
        }

        // A blank line, one empty field that wasn't quoted, isn't a record.
        private void EndRecord()
        {
            var blank = _fields.Count == 0 && _field.Length == 0 && !_fieldQuoted;
            EndField();
            if (!blank)
            {
                _records.Add(new CsvRecord(_recordLine, _fields));
            }

            _fields = [];
        }

        private ParseResult Failed(string code, int line) => new(_records, new CsvError(code, line, null));
    }
}

/// <summary>What <see cref="CsvReader.Read"/> found.</summary>
/// <param name="Rows">The rows that read well, in the file's order.</param>
/// <param name="Errors">What it refused, by line.</param>
public sealed record CsvReadResult(IReadOnlyList<CsvRow> Rows, IReadOnlyList<CsvError> Errors)
{
    internal static CsvReadResult Refused(CsvError error) => new([], [error]);
}

/// <summary>Something <see cref="CsvReader"/> refuses: a <see cref="CsvErrors"/> code, at a line and a column when it has them.</summary>
/// <param name="Code">The code.</param>
/// <param name="Line">The line, the header being line 1, or <see langword="null"/> for the whole file.</param>
/// <param name="Column">The column's name, or <see langword="null"/> for a whole line or file.</param>
public sealed record CsvError(string Code, int? Line, string? Column);

/// <summary>A row of a CSV file, its fields read by the header's names.</summary>
public sealed class CsvRow
{
    private readonly IReadOnlyList<string> _fields;
    private readonly IReadOnlyDictionary<string, int> _columns;

    internal CsvRow(int line, IReadOnlyList<string> fields, IReadOnlyDictionary<string, int> columns) =>
        (Line, _fields, _columns) = (line, fields, columns);

    /// <summary>The line the row starts on.</summary>
    public int Line { get; }

    /// <summary>The field of <paramref name="column"/>, as the file has it.</summary>
    /// <param name="column">A column of the header, matched without case.</param>
    /// <exception cref="KeyNotFoundException">The header has no such column: only the required ones are sure to be there.</exception>
    public string this[string column] => _fields[_columns[column]];
}
