using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// Identifies a position (docs/vision.md): a seat in an org unit, which several users may hold at once.
/// Other modules name positions by it: a role assignment's principal (Access), later a document's owner position.
/// </summary>
public readonly record struct PositionId(Guid Value) : IStronglyTypedId<PositionId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "A position id can't be empty.") : Value;

    /// <inheritdoc />
    public static PositionId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static PositionId From(Guid value) => new(value);

    /// <inheritdoc />
    public static PositionId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<PositionId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out PositionId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
