using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// A committed import of the org chart from CSV files (Phase 1 task B7): who imported which files, when, and what their rows did.
/// It's what raises <see cref="OrgChartImported"/>, the import's own fact, beside the facts of the changes it made: an integration event comes from an
/// aggregate that a save stores (ADR-0010). A dry run, and a commit refused for its errors, record nothing.
/// </summary>
internal sealed class OrgChartImport : AggregateRoot, ITenantOwned
{
    // For EF Core.
    private OrgChartImport()
    {
    }

    public OrgChartImportId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The user who imported the files.</summary>
    public UserId ImportedBy { get; private set; }

    /// <summary>When the import committed.</summary>
    public DateTimeOffset ImportedAt { get; private set; }

    /// <summary>The units file, or <see langword="null"/> when the import had none.</summary>
    public ImportedFile? Units { get; private set; }

    /// <summary>The positions file, or <see langword="null"/> when the import had none.</summary>
    public ImportedFile? Positions { get; private set; }

    /// <summary>Records an import that is committing, and raises <see cref="OrgChartImported"/>.</summary>
    /// <param name="units">The units file, or <see langword="null"/>.</param>
    /// <param name="positions">The positions file, or <see langword="null"/>.</param>
    /// <param name="importedBy">The user who imports the files.</param>
    /// <param name="importedAt">When.</param>
    /// <exception cref="ArgumentException">Neither file is given.</exception>
    public static OrgChartImport Record(ImportedFile? units, ImportedFile? positions, UserId importedBy, DateTimeOffset importedAt)
    {
        if (units is null && positions is null)
        {
            throw new ArgumentException("An import has a units file, a positions file or both.", nameof(units));
        }

        var import = new OrgChartImport
        {
            Id = OrgChartImportId.New(),
            ImportedBy = importedBy,
            ImportedAt = importedAt,
            Units = units,
            Positions = positions,
        };
        import.Raise(new OrgChartImported(import.Id, units, positions, importedBy, importedAt));
        return import;
    }
}
