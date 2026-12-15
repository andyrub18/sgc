using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;

namespace Sgc.Modules.Organization.Infrastructure;

/// <summary>
/// <c>organization.chart_imports</c>, tenant-owned: the query filter and row-level security keep each tenant's imports to itself (ADR-0005).
/// One row per committed import (tasks B7 and B8), with each file's hash and counts in its own columns, <c>units_*</c>, <c>positions_*</c>
/// and <c>people_*</c>, all <see langword="null"/> for a file the import didn't have.
/// </summary>
internal sealed class OrgChartImportConfiguration : IEntityTypeConfiguration<OrgChartImport>
{
    /// <summary>A SHA-256 as lowercase hexadecimal.</summary>
    private const int Sha256Length = 64;

    public void Configure(EntityTypeBuilder<OrgChartImport> builder)
    {
        builder.ToTable("chart_imports");

        builder.HasKey(import => import.Id);

        builder.OwnsOne(import => import.Units, file => ConfigureFile(file, "units"));
        builder.OwnsOne(import => import.Positions, file => ConfigureFile(file, "positions"));
        builder.OwnsOne(import => import.People, file => ConfigureFile(file, "people"));
    }

    private static void ConfigureFile(OwnedNavigationBuilder<OrgChartImport, ImportedFile> file, string prefix)
    {
        file.Property(f => f.Sha256).HasColumnName($"{prefix}_sha256").HasMaxLength(Sha256Length).IsFixedLength();
        file.Property(f => f.Created).HasColumnName($"{prefix}_created");
        file.Property(f => f.Updated).HasColumnName($"{prefix}_updated");
        file.Property(f => f.Unchanged).HasColumnName($"{prefix}_unchanged");
    }
}
