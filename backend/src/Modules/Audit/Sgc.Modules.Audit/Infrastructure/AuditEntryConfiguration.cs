using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;
using Sgc.Modules.Audit.Domain;

namespace Sgc.Modules.Audit.Infrastructure;

/// <summary>
/// <c>audit.entries</c>, tenant-owned: the query filter and row-level security keep each tenant's log to itself (ADR-0005).
/// What makes it append-only (the application role's rights and a trigger) is in the migration, not in the model.
/// </summary>
internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    // Npgsql reads an inet with a netmask (203.0.113.7/8) as its address alone, so a netmask added behind the application's back wouldn't change
    // the hash. Read as an NpgsqlInet, such an address can't be read, which breaks the chain (AuditChain.VerifyAsync). Written, an address
    // has the full netmask, as Npgsql writes an IPAddress.
    private static readonly ValueConverter _hostAddress = new ValueConverter<IPAddress, NpgsqlInet>(address => new NpgsqlInet(address), inet => HostAddress(inet));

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
        builder.Property(entry => entry.Ip).HasColumnType("inet").HasConversion(_hostAddress);
        builder.Property(entry => entry.UserAgent).HasMaxLength(AuditEntry.UserAgentMaxLength);
        builder.Property(entry => entry.CorrelationId).HasMaxLength(AuditEntry.CorrelationIdMaxLength);
    }

    private static IPAddress HostAddress(NpgsqlInet inet) =>
        inet.Netmask == (inet.Address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128)
            ? inet.Address
            : throw new InvalidCastException("An audit entry's address has a netmask, which no entry holds.");
}
