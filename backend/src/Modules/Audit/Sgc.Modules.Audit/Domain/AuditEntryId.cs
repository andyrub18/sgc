using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Domain;

/// <summary>Identifies an entry of the audit log (ADR-0014).</summary>
internal readonly record struct AuditEntryId(Guid Value) : IStronglyTypedId<AuditEntryId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "An audit entry id can't be empty.") : Value;

    /// <inheritdoc />
    public static AuditEntryId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static AuditEntryId From(Guid value) => new(value);

    /// <inheritdoc />
    public static AuditEntryId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<AuditEntryId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out AuditEntryId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
