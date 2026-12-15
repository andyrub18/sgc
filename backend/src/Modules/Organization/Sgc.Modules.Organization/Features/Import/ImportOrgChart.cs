using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Infrastructure.Csv;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Time;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features.Import;

/// <summary>
/// <c>POST /api/v1/organization/import</c>: imports the org chart's units and positions (Phase 1 task B7), and its people's assignments (B8),
/// from CSV files, and reports what each file's rows do, or would do, and each error with its file, line and column.
/// </summary>
/// <remarks>
/// <para>
/// A dry run, the default, saves nothing. A commit saves every row or, with one error, nothing; in one transaction, under the structure lock.
/// It raises the same facts as the same changes made by hand, and <c>OrgChartImported</c> with each file's hash and counts, which the audit log records.
/// Importing the same files again changes nothing, and still records that import.
/// </para>
/// <para>
/// The people file names users by address. Identity finds them before the structure lock, which its users don't need, as giving a position by hand does.
/// In a dry run, an address that no user has counts as someone to invite; the import wizard invites them first (D7), then commits.
/// </para>
/// <para>
/// SGC's first upload (<c>.claude/rules/backend.md</c>, Endpoints): a multipart form, without antiforgery tokens since the API group requires
/// <c>X-CSRF: 1</c> (ADR-0006). The form is read in memory, never on disk. A request over 7 MiB gets 413 from the server;
/// a file over 2 MiB gets <c>organization.import.file_too_large</c> on its field, so the form can say which file.
/// </para>
/// </remarks>
internal static class ImportOrgChart
{
    /// <summary>A file's most bytes (the Phase 1 spec's 2 MB).</summary>
    public const int MaxFileLength = 2 * 1024 * 1024;

    /// <summary>A request's most bytes: the three files at their largest, and the form's other parts.</summary>
    public const int MaxRequestLength = 7 * 1024 * 1024;

    /// <summary>A file's most rows, its header line aside.</summary>
    public const int MaxRows = 5_000;

    public static RouteGroupBuilder MapImportOrgChart(this RouteGroupBuilder organization)
    {
        organization.MapPost("/import", HandleAsync)
            .RequirePermission(OrganizationPermissions.Import)
            .WithName("ImportOrgChart")
            // The API group's X-CSRF filter is the CSRF defense of every endpoint in it (ADR-0006); a form needs no antiforgery token on top.
            .DisableAntiforgery()
            // The server refuses a longer request (413), so every section of the form stays in memory: nothing is ever buffered to disk,
            // and the image's file system is read-only. A section over the form's limit would get a bare 400, so the validator checks each file.
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestLength))
            .WithFormOptions(multipartBodyLengthLimit: MaxRequestLength, memoryBufferThreshold: MaxRequestLength)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        return organization;
    }

    private static async Task<Ok<ImportReport>> HandleAsync(
        [AsParameters] ImportOrgChartRequest request,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        OrganizationDbContext db,
        CancellationToken ct)
    {
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");
        var dryRun = request.DryRun ?? true;

        var units = request.Units is { } unitsForm ? await ReadAsync(unitsForm, ImportFile.Units, ImportColumns.Units, ct) : null;
        var positions = request.Positions is { } positionsForm ? await ReadAsync(positionsForm, ImportFile.Positions, ImportColumns.Positions, ct) : null;
        var people = request.People is { } peopleForm ? await ReadAsync(peopleForm, ImportFile.People, ImportColumns.People, ct) : null;

        // A file that doesn't read as CSV, or lacks a column, leaves its rows unknown, and the other files' references to them: nothing is planned.
        List<ImportError> readErrors = [.. units?.Errors ?? [], .. positions?.Errors ?? [], .. people?.Errors ?? []];
        if (readErrors.Count > 0)
        {
            return TypedResults.Ok(new ImportReport(Saved: false, units?.Report(null), positions?.Report(null), people?.PeopleReport(null), readErrors));
        }

        var personRows = people?.Rows.Select(row => new PersonRow(
            row.Line, row[ImportColumns.Email], row[ImportColumns.PositionCode], row[ImportColumns.Kind], row[ImportColumns.StartDate])).ToList();

        // The Identity module's query filter reads the request's tenant only, so another tenant's user is as unknown as one who never existed.
        var users = personRows is null
            ? new Dictionary<string, IReadOnlyList<UserSummary>>()
            : await identity.FindUsersByEmailAsync([.. personRows.Select(row => row.Email.Trim()).Where(EmailAddress.IsValid)], ct);

        // The structure lock even for a dry run: the units and the positions are read together, as one state.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(tenantContext.TenantId, ct);

        var tenantUnits = await db.OrgUnits.ToListAsync(ct);
        var tenantPositions = await db.Positions.ToListAsync(ct);
        var now = clock.GetUtcNow();
        PeopleImport? peopleImport = null;
        if (personRows is not null)
        {
            // The validator requires a known zone with a people file.
            var zone = TimeZones.TryFind(request.TimeZone, out var found) ? found : throw new InvalidOperationException("A people file comes with a known time zone.");

            // Every assignment of the file's users: a user has few, and the plan keeps those that matter.
            UserId[] userIds = [.. users.Values.SelectMany(found => found).Select(user => user.Id).Distinct()];
            var assignments = userIds.Length == 0 ? [] : await db.Assignments.Where(assignment => userIds.Contains(assignment.UserId)).ToListAsync(ct);
            peopleImport = new PeopleImport(personRows, users, assignments, zone, now, dryRun);
        }

        var plan = OrgChartImportPlan.Create(
            units?.Rows.Select(row => new UnitRow(
                row.Line, row[ImportColumns.Code], row[ImportColumns.Name], row[ImportColumns.Type], row[ImportColumns.ParentCode])).ToList(),
            positions?.Rows.Select(row => new PositionRow(
                row.Line,
                row[ImportColumns.Code],
                row[ImportColumns.Title],
                row[ImportColumns.UnitCode],
                row[ImportColumns.ReportsToCode],
                row[ImportColumns.UnitHead])).ToList(),
            tenantUnits,
            tenantPositions,
            peopleImport);

        var unitsReport = units?.Report(plan.Units);
        var positionsReport = positions?.Report(plan.Positions);
        var peopleReport = people?.PeopleReport(plan.People);
        if (dryRun || plan.Errors.Count > 0)
        {
            return TypedResults.Ok(new ImportReport(Saved: false, unitsReport, positionsReport, peopleReport, plan.Errors));
        }

        var (newUnits, newPositions) = plan.ApplyStructure(userId, now);
        db.OrgUnits.AddRange(newUnits);
        db.Positions.AddRange(newPositions);
        await db.SaveChangesAsync(ct);

        // Heads and assignments once the units and positions they name are stored (OrgChartImportPlan), then the import's own record and fact.
        plan.ApplyHeads(userId, now);
        db.Assignments.AddRange(plan.ApplyAssignments(userId, now));
        db.ChartImports.Add(OrgChartImport.Record(
            unitsReport?.ToImportedFile(), positionsReport?.ToImportedFile(), peopleReport?.ToImportedFile(), userId, now));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(new ImportReport(Saved: true, unitsReport, positionsReport, peopleReport, []));
    }

    private static async Task<ReadFile> ReadAsync(IFormFile form, ImportFile file, IReadOnlyList<string> columns, CancellationToken ct)
    {
        // The validator keeps a file under MaxFileLength, so it fits an array.
        using var buffer = new MemoryStream((int)form.Length);
        await form.CopyToAsync(buffer, ct);
        var content = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        var read = CsvReader.Read(content, columns.ToArray(), MaxRows);
        return new ReadFile(sha256, read.Rows, [.. read.Errors.Select(error => new ImportError(file, error.Line, error.Column, error.Code))]);
    }

    private sealed record ReadFile(string Sha256, IReadOnlyList<CsvRow> Rows, IReadOnlyList<ImportError> Errors)
    {
        public ImportFileReport Report(ImportCounts? counts) =>
            new(Sha256, counts?.Created ?? 0, counts?.Updated ?? 0, counts?.Unchanged ?? 0);

        public ImportPeopleReport PeopleReport(PeopleCounts? counts) =>
            new(Sha256, counts?.Created ?? 0, counts?.Unchanged ?? 0, counts?.ToInvite ?? 0);
    }
}

/// <summary>The files to import, and whether to save them. At least one file is given.</summary>
/// <param name="Units">
/// The units file: CSV, UTF-8, with the columns <c>code</c>, <c>name</c>, <c>type</c> and <c>parent_code</c>. At most 2 MiB and 5,000 rows.
/// </param>
/// <param name="Positions">
/// The positions file: CSV, UTF-8, with the columns <c>code</c>, <c>title</c>, <c>unit_code</c>, <c>reports_to_code</c> and <c>unit_head</c>.
/// At most 2 MiB and 5,000 rows.
/// </param>
/// <param name="People">
/// The people file: CSV, UTF-8, with the columns <c>email</c>, <c>position_code</c>, <c>kind</c> and <c>start_date</c>. Its other columns,
/// <c>first_name</c>, <c>last_name</c> and <c>language</c>, are for the invitations (task D7), and ignored here. At most 2 MiB and 5,000 rows.
/// </param>
/// <param name="TimeZone">
/// With a people file, the browser's time zone, by its IANA name (<c>America/Port-au-Prince</c>): each <c>start_date</c> starts at midnight there.
/// Ignored without a people file.
/// </param>
/// <param name="DryRun">Whether to report only, without saving: <see langword="true"/> unless the form says <c>false</c>.</param>
internal sealed record ImportOrgChartRequest(
    [FromForm(Name = "units")] IFormFile? Units,
    [FromForm(Name = "positions")] IFormFile? Positions,
    [FromForm(Name = "people")] IFormFile? People,
    [FromForm(Name = "timeZone")] string? TimeZone,
    [FromForm(Name = "dryRun")] bool? DryRun);

internal sealed class ImportOrgChartRequestValidator : IRequestValidator<ImportOrgChartRequest>
{
    public void Validate(ImportOrgChartRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        if (request is { Units: null, Positions: null, People: null })
        {
            errors.Add(nameof(request.Units), OrganizationErrors.ImportFileRequired);
            errors.Add(nameof(request.Positions), OrganizationErrors.ImportFileRequired);
            errors.Add(nameof(request.People), OrganizationErrors.ImportFileRequired);
        }

        if (request.Units is { Length: > ImportOrgChart.MaxFileLength })
        {
            errors.Add(nameof(request.Units), OrganizationErrors.ImportFileTooLarge);
        }

        if (request.Positions is { Length: > ImportOrgChart.MaxFileLength })
        {
            errors.Add(nameof(request.Positions), OrganizationErrors.ImportFileTooLarge);
        }

        if (request.People is null)
        {
            return;
        }

        if (request.People.Length > ImportOrgChart.MaxFileLength)
        {
            errors.Add(nameof(request.People), OrganizationErrors.ImportFileTooLarge);
        }

        errors.Required(nameof(request.TimeZone), request.TimeZone).Length(nameof(request.TimeZone), request.TimeZone, 1, TimeZones.NameMaxLength);
        if (!errors.Has(nameof(request.TimeZone)) && !TimeZones.TryFind(request.TimeZone, out _))
        {
            errors.Add(nameof(request.TimeZone), ValidationCodes.Format);
        }
    }
}

/// <summary>What the import did, or would do in a dry run, and why it saved nothing when it has errors.</summary>
/// <param name="Saved">Whether it saved the rows: a commit without errors.</param>
/// <param name="Units">The units file's hash and counts, or <see langword="null"/> without a units file.</param>
/// <param name="Positions">The positions file's hash and counts, or <see langword="null"/> without a positions file.</param>
/// <param name="People">The people file's hash and counts, or <see langword="null"/> without a people file.</param>
/// <param name="Errors">
/// The errors, by file, line and column. A file that doesn't read as CSV, or lacks a column, gets only those errors, and no file's rows
/// are checked further: the counts are then 0.
/// </param>
internal sealed record ImportReport(
    bool Saved, ImportFileReport? Units, ImportFileReport? Positions, ImportPeopleReport? People, IReadOnlyList<ImportError> Errors);

/// <summary>A file of the import: its hash, and what its rows do. A row with an error counts in none of them.</summary>
/// <param name="Sha256">The file's SHA-256, in lowercase hexadecimal, as the audit log records it.</param>
/// <param name="Created">Rows whose code no active unit or position has: they create one.</param>
/// <param name="Updated">Rows that change their unit or position.</param>
/// <param name="Unchanged">Rows that change nothing.</param>
internal sealed record ImportFileReport(string Sha256, int Created, int Updated, int Unchanged)
{
    public ImportedFile ToImportedFile() => new(Sha256, Created, Updated, Unchanged);
}

/// <summary>The people file of the import: its hash, and what its lines do. A line with an error counts in neither <see cref="Created"/> nor <see cref="Unchanged"/>.</summary>
/// <param name="Sha256">The file's SHA-256, in lowercase hexadecimal, as the audit log records it.</param>
/// <param name="Created">Lines that start an assignment: in a dry run, those of people to invite too.</param>
/// <param name="Unchanged">Lines whose user already holds the position: they change nothing.</param>
/// <param name="ToInvite">
/// In a dry run, the addresses that no user of the tenant has, each counted once, whatever the case: the invitations the import wizard sends first.
/// Always 0 in a commit, where such an address is an error.
/// </param>
internal sealed record ImportPeopleReport(string Sha256, int Created, int Unchanged, int ToInvite)
{
    public ImportedFile ToImportedFile() => new(Sha256, Created, Updated: 0, Unchanged);
}
