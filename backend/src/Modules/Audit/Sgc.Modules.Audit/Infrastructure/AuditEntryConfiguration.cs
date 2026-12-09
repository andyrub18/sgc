using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sgc.Modules.Audit.Domain;

namespace Sgc.Modules.Audit.Infrastructure;

/// <summary>
/// <c>audit.entries</c>, tenant-owned: the query filter and row-level security keep each tenant's log to itself (ADR-0005).
/// What makes it append-only (the application role's rights and a trigger) is in the migration, not in the model.
/// </summary>
internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("entries", table =>
        {
            // The appender (F2) numbers a tenant's entries from 1, the details are a JSON object, and both hashes are SHA-256:
            // a row that breaks one of these rules isn't an entry.
            table.HasCheckConstraint("ck_entries_seq", "seq > 0");
            table.HasCheckConstraint("ck_entries_data", "jsonb_typeof(data) = 'object'");
            table.HasCheckConstraint("ck_entries_prev_hash", $"octet_length(prev_hash) = {AuditEntry.HashLength}");
            table.HasCheckConstraint("ck_entries_hash", $"octet_length(hash) = {AuditEntry.HashLength}");
        });

        builder.HasKey(entry => entry.Id);

        // ADR-0014: one chain per tenant, in which each position is taken once. It also serves the log's keyset pagination (F4).
        builder.HasIndex(entry => new { entry.TenantId, entry.Seq }).IsUnique();

        builder.Property(entry => entry.Action).HasMaxLength(AuditEntry.ActionMaxLength);
        builder.Property(entry => entry.ActorDisplay).HasMaxLength(AuditEntry.ActorDisplayMaxLength);
        builder.Property(entry => entry.SubjectType).HasMaxLength(AuditEntry.SubjectTypeMaxLength);
        builder.Property(entry => entry.SubjectId).HasMaxLength(AuditEntry.SubjectIdMaxLength);
        builder.Property(entry => entry.SubjectDisplay).HasMaxLength(AuditEntry.SubjectDisplayMaxLength);
        builder.Property(entry => entry.Data).HasColumnType("jsonb");
        builder.Property(entry => entry.Ip).HasColumnType("inet");
        builder.Property(entry => entry.UserAgent).HasMaxLength(AuditEntry.UserAgentMaxLength);
        builder.Property(entry => entry.CorrelationId).HasMaxLength(AuditEntry.CorrelationIdMaxLength);
    }
}
