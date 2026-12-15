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
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Features.Import;

/// <summary>
/// <c>POST /api/v1/organization/import</c>: imports the org chart's units and positions from CSV files (Phase 1 task B7), and reports
/// what each file's rows do, or would do, and each error with its file, line and column.
/// </summary>
/// <remarks>
/// <para>
/// A dry run, the default, saves nothing. A commit saves every row or, with one error, nothing; in one transaction, under the structure lock.
/// It raises the same facts as the same changes made by hand, and <c>OrgChartImported</c> with each file's hash and counts, which the audit log records.
/// Importing the same files again changes nothing, and still records that import.
/// </para>
/// <para>
/// SGC's first upload (<c>.claude/rules/backend.md</c>, Endpoints): a multipart form, without antiforgery tokens since the API group requires
/// <c>X-CSRF: 1</c> (ADR-0006). The form is read in memory, never on disk. A request over 5 MiB gets 413 from the server;
/// a file over 2 MiB gets <c>organization.import.file_too_large</c> on its field, so the form can say which file.
/// </para>
/// </remarks>
internal static class ImportOrgChart
{
    /// <summary>A file's most bytes (the Phase 1 spec's 2 MB).</summary>
    public const int MaxFileLength = 2 * 1024 * 1024;

    /// <summary>A request's most bytes: both files, and the form's other parts.</summary>
    public const int MaxRequestLength = 5 * 1024 * 1024;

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

        // A file that doesn't read as CSV, or lacks a column, leaves its rows unknown, and the other file's references to them: nothing is planned.
        List<ImportError> readErrors = [.. units?.Errors ?? [], .. positions?.Errors ?? []];
        if (readErrors.Count > 0)
        {
            return TypedResults.Ok(new ImportReport(Saved: false, units?.Report(null), positions?.Report(null), readErrors));
        }

        // The structure lock even for a dry run: the units and the positions are read together, as one state.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(tenantContext.TenantId, ct);

        var tenantUnits = await db.OrgUnits.ToListAsync(ct);
        var tenantPositions = await db.Positions.ToListAsync(ct);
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
            tenantPositions);

        var unitsReport = units?.Report(plan.Units);
        var positionsReport = positions?.Report(plan.Positions);
        if (dryRun || plan.Errors.Count > 0)
        {
            return TypedResults.Ok(new ImportReport(Saved: false, unitsReport, positionsReport, plan.Errors));
        }

        var now = clock.GetUtcNow();
        var (newUnits, newPositions) = plan.ApplyStructure(userId, now);
        db.OrgUnits.AddRange(newUnits);
        db.Positions.AddRange(newPositions);
        await db.SaveChangesAsync(ct);

        // Heads once the units and positions they name are stored (OrgChartImportPlan), then the import's own record and fact.
        plan.ApplyHeads(userId, now);
        db.ChartImports.Add(OrgChartImport.Record(unitsReport?.ToImportedFile(), positionsReport?.ToImportedFile(), userId, now));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return TypedResults.Ok(new ImportReport(Saved: true, unitsReport, positionsReport, []));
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
    }
}

/// <summary>The files to import, and whether to save them.</summary>
/// <param name="Units">
/// The units file: CSV, UTF-8, with the columns <c>code</c>, <c>name</c>, <c>type</c> and <c>parent_code</c>. At most 2 MiB and 5,000 rows.
/// </param>
/// <param name="Positions">
/// The positions file: CSV, UTF-8, with the columns <c>code</c>, <c>title</c>, <c>unit_code</c>, <c>reports_to_code</c> and <c>unit_head</c>.
/// At most 2 MiB and 5,000 rows. At least one of the two files is given.
/// </param>
/// <param name="DryRun">Whether to report only, without saving: <see langword="true"/> unless the form says <c>false</c>.</param>
internal sealed record ImportOrgChartRequest(
    [FromForm(Name = "units")] IFormFile? Units,
    [FromForm(Name = "positions")] IFormFile? Positions,
    [FromForm(Name = "dryRun")] bool? DryRun);

internal sealed class ImportOrgChartRequestValidator : IRequestValidator<ImportOrgChartRequest>
{
    public void Validate(ImportOrgChartRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        if (request is { Units: null, Positions: null })
        {
            errors.Add(nameof(request.Units), OrganizationErrors.ImportFileRequired);
            errors.Add(nameof(request.Positions), OrganizationErrors.ImportFileRequired);
        }

        if (request.Units is { Length: > ImportOrgChart.MaxFileLength })
        {
            errors.Add(nameof(request.Units), OrganizationErrors.ImportFileTooLarge);
        }

        if (request.Positions is { Length: > ImportOrgChart.MaxFileLength })
        {
            errors.Add(nameof(request.Positions), OrganizationErrors.ImportFileTooLarge);
        }
    }
}

/// <summary>What the import did, or would do in a dry run, and why it saved nothing when it has errors.</summary>
/// <param name="Saved">Whether it saved the rows: a commit without errors.</param>
/// <param name="Units">The units file's hash and counts, or <see langword="null"/> without a units file.</param>
/// <param name="Positions">The positions file's hash and counts, or <see langword="null"/> without a positions file.</param>
/// <param name="Errors">
/// The errors, by file, line and column. A file that doesn't read as CSV, or lacks a column, gets only those errors, and neither file's rows
/// are checked further: its counts are then 0.
/// </param>
internal sealed record ImportReport(bool Saved, ImportFileReport? Units, ImportFileReport? Positions, IReadOnlyList<ImportError> Errors);

/// <summary>A file of the import: its hash, and what its rows do. A row with an error counts in none of them.</summary>
/// <param name="Sha256">The file's SHA-256, in lowercase hexadecimal, as the audit log records it.</param>
/// <param name="Created">Rows whose code no active unit or position has: they create one.</param>
/// <param name="Updated">Rows that change their unit or position.</param>
/// <param name="Unchanged">Rows that change nothing.</param>
internal sealed record ImportFileReport(string Sha256, int Created, int Updated, int Unchanged)
{
    public ImportedFile ToImportedFile() => new(Sha256, Created, Updated, Unchanged);
}
