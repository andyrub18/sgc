using System.Diagnostics.CodeAnalysis;

namespace Sgc.Shared.Kernel;

/// <summary>Identifies a tenant, that is, a customer organization (ADR-0005).</summary>
public readonly record struct TenantId(Guid Value) : IStronglyTypedId<TenantId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    /// <remarks>An empty tenant id would match other tenant-less rows instead of failing closed (ADR-0005).</remarks>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "A tenant id can't be empty.") : Value;

    /// <inheritdoc />
    public static TenantId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static TenantId From(Guid value) => new(value);

    /// <inheritdoc />
    public static TenantId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<TenantId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out TenantId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
