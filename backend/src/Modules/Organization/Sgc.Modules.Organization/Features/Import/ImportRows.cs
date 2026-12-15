namespace Sgc.Modules.Organization.Features.Import;

/// <summary>The files of an import (task B7), as the report names them.</summary>
internal enum ImportFile
{
    Units,
    Positions,
}

/// <summary>The columns of the import's files, as their header lines name them (whatever the case) and as the report names them.</summary>
internal static class ImportColumns
{
    public const string Code = "code";

    public const string Name = "name";

    public const string Type = "type";

    public const string ParentCode = "parent_code";

    public const string Title = "title";

    public const string UnitCode = "unit_code";

    public const string ReportsToCode = "reports_to_code";

    public const string UnitHead = "unit_head";

    /// <summary>The units file's columns, in the order the report sorts a line's errors.</summary>
    public static readonly IReadOnlyList<string> Units = [Code, Name, Type, ParentCode];

    /// <summary>The positions file's columns, in the order the report sorts a line's errors.</summary>
    public static readonly IReadOnlyList<string> Positions = [Code, Title, UnitCode, ReportsToCode, UnitHead];
}

/// <summary>A row of the units file, its cells as read. The import trims them.</summary>
/// <param name="Line">The line the row starts on, counted from 1 with the header line.</param>
/// <param name="Code">The unit's code: an active unit's, whatever the case, to update it; any other to create one.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
/// <param name="ParentCode">Its parent's code, among the file's rows and the active units, or empty for a top-level unit.</param>
internal sealed record UnitRow(int Line, string Code, string Name, string Type, string ParentCode);

/// <summary>A row of the positions file, its cells as read. The import trims them.</summary>
/// <param name="Line">The line the row starts on, counted from 1 with the header line.</param>
/// <param name="Code">The position's code: an active position's, whatever the case, to update it; any other to create one.</param>
/// <param name="Title">Its title.</param>
/// <param name="UnitCode">Its unit's code, among the units file's rows and the active units.</param>
/// <param name="ReportsToCode">The code of the position it reports to, among the file's rows and the active positions, or empty for none.</param>
/// <param name="UnitHead">Whether it's its unit's head: <c>1</c>, <c>true</c>, <c>yes</c>, <c>oui</c>, <c>wi</c> or <c>x</c>; empty, <c>0</c>, <c>false</c>, <c>no</c> or <c>non</c>.</param>
internal sealed record PositionRow(int Line, string Code, string Title, string UnitCode, string ReportsToCode, string UnitHead);

/// <summary>An error of an import: in which file, on which line and in which column, with a stable code the web app has a message for.</summary>
/// <param name="File">The file.</param>
/// <param name="Line">The line, or <see langword="null"/> for an error of the whole file, such as one that isn't UTF-8.</param>
/// <param name="Column">The column, or <see langword="null"/> for an error of the whole line or file.</param>
/// <param name="Code">The code: <c>csv.*</c>, <c>validation.*</c> or <c>organization.import.*</c>.</param>
internal sealed record ImportError(ImportFile File, int? Line, string? Column, string Code);

/// <summary>What a file's rows do, or would do in a dry run. A row with an error counts in none of them.</summary>
/// <param name="Created">Rows whose code no active unit or position has.</param>
/// <param name="Updated">Rows that change their unit or position.</param>
/// <param name="Unchanged">Rows that change nothing.</param>
internal sealed record ImportCounts(int Created, int Updated, int Unchanged);
