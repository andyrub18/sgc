using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Domain;

namespace Sgc.Modules.Organization.Features.Import;

/// <summary>The files of an import (tasks B7 and B8), as the report names them.</summary>
internal enum ImportFile
{
    Units,
    Positions,
    People,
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

    public const string Email = "email";

    public const string PositionCode = "position_code";

    public const string Kind = "kind";

    public const string StartDate = "start_date";

    /// <summary>The units file's columns, in the order the report sorts a line's errors.</summary>
    public static readonly IReadOnlyList<string> Units = [Code, Name, Type, ParentCode];

    /// <summary>The positions file's columns, in the order the report sorts a line's errors.</summary>
    public static readonly IReadOnlyList<string> Positions = [Code, Title, UnitCode, ReportsToCode, UnitHead];

    /// <summary>
    /// The people file's columns that Organization reads, in the order the report sorts a line's errors. The file has <c>first_name</c>,
    /// <c>last_name</c> and <c>language</c> too, which the Identity module reads to invite the people (task D7), and which the import ignores.
    /// </summary>
    public static readonly IReadOnlyList<string> People = [Email, PositionCode, Kind, StartDate];

    /// <summary>A file's columns, in the order the report sorts a line's errors.</summary>
    public static IReadOnlyList<string> Of(ImportFile file) => file switch
    {
        ImportFile.Units => Units,
        ImportFile.Positions => Positions,
        _ => People,
    };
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

/// <summary>A line of the people file, its cells as read. The import trims them.</summary>
/// <param name="Line">The line the row starts on, counted from 1 with the header line.</param>
/// <param name="Email">The person's address, whatever the case: a user of the tenant, or someone to invite.</param>
/// <param name="PositionCode">The code of the position the line gives them, among the positions file's rows and the active positions.</param>
/// <param name="Kind">
/// Primary or acting: <c>primary</c>, <c>principal</c>, <c>principale</c> or <c>prensipal</c>; <c>acting</c>, <c>intérim</c>, <c>interim</c>
/// or <c>enterim</c>, whatever the case. Empty for primary.
/// </param>
/// <param name="StartDate">The day they start holding it, as <c>YYYY-MM-DD</c>, in the browser's zone; empty for now.</param>
internal sealed record PersonRow(int Line, string Email, string PositionCode, string Kind, string StartDate);

/// <summary>The people file of an import (task B8), and what the plan checks its lines against.</summary>
/// <param name="Rows">The file's lines.</param>
/// <param name="Users">The tenant's users with each address of the file, whatever the case (<see cref="IIdentityQueries.FindUsersByEmailAsync"/>).</param>
/// <param name="Assignments">Every assignment of those users, read under the structure lock.</param>
/// <param name="TimeZone">The browser's zone, which turns each start date into an instant.</param>
/// <param name="Now">When the import runs: the start of a line without a date, and the instant "already holds" is decided at.</param>
/// <param name="DryRun">
/// Whether it's a dry run, where an address no user has counts as someone to invite. In a commit, it's an error: the import wizard invites the people first.
/// </param>
internal sealed record PeopleImport(
    IReadOnlyList<PersonRow> Rows,
    IReadOnlyDictionary<string, IReadOnlyList<UserSummary>> Users,
    IReadOnlyCollection<Assignment> Assignments,
    TimeZoneInfo TimeZone,
    DateTimeOffset Now,
    bool DryRun);

/// <summary>An error of an import: in which file, on which line and in which column, with a stable code the web app has a message for.</summary>
/// <param name="File">The file.</param>
/// <param name="Line">The line, or <see langword="null"/> for an error of the whole file, such as one that isn't UTF-8.</param>
/// <param name="Column">The column, or <see langword="null"/> for an error of the whole line or file.</param>
/// <param name="Code">
/// The code: <c>csv.*</c>, <c>validation.*</c>, <c>organization.import.*</c>, or for a person's line the code of the same refusal by hand
/// (<c>organization.assignment.*</c>).
/// </param>
internal sealed record ImportError(ImportFile File, int? Line, string? Column, string Code);

/// <summary>What a file's rows do, or would do in a dry run. A row with an error counts in none of them.</summary>
/// <param name="Created">Rows whose code no active unit or position has.</param>
/// <param name="Updated">Rows that change their unit or position.</param>
/// <param name="Unchanged">Rows that change nothing.</param>
internal sealed record ImportCounts(int Created, int Updated, int Unchanged);

/// <summary>What the people file's lines do, or would do in a dry run. A line with an error counts in neither of the first two.</summary>
/// <param name="Created">Lines that start an assignment.</param>
/// <param name="Unchanged">Lines whose user already holds the position: they change nothing.</param>
/// <param name="ToInvite">
/// In a dry run, the addresses that no user has, each once: the people the import wizard will invite first (task D7). Always 0 in a commit.
/// </param>
internal sealed record PeopleCounts(int Created, int Unchanged, int ToInvite);
