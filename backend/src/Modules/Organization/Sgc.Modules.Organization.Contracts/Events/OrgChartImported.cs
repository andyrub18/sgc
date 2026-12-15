using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// The org chart was imported from CSV files, and the import committed (Phase 1 tasks B7 and B8). A configuration change, which the audit log records
/// beside the facts of each change the import made, as the same changes made by hand raise them (Phase 1 §1): <c>organization.chart.imported</c>,
/// by <see cref="ImportedBy"/>, about the import, with each file's counts and SHA-256. An import that changed nothing records it too
/// (owner's decision, 2026-12-14): someone ran it.
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="Units">The units file, or <see langword="null"/> when the import had none.</param>
/// <param name="Positions">The positions file, or <see langword="null"/> when the import had none.</param>
/// <param name="People">
/// The people file, or <see langword="null"/> when the import had none: <see cref="ImportedFile.Created"/> counts its lines that started an assignment,
/// and <see cref="ImportedFile.Unchanged"/> those whose user already held the position. A line never updates an assignment. Added with task B8:
/// a fact of an earlier import has none.
/// </param>
/// <param name="ImportedBy">The user who imported the files.</param>
/// <param name="OccurredAt">When the import committed.</param>
public sealed record OrgChartImported(
    OrgChartImportId ImportId, ImportedFile? Units, ImportedFile? Positions, ImportedFile? People, UserId ImportedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.chart.imported";

    AuditSubject? IAuditFact.Subject => new("org_chart_import", ImportId.ToString());

    object? IAuditFact.Data => new { Units, Positions, People };

    UserId? IAuditFact.Actor => ImportedBy;
}
