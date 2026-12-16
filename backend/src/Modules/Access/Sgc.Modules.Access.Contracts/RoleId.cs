using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts;

/// <summary>Identifies a role (docs/vision.md): a named set of permissions that a tenant gives to users or positions, within a scope.</summary>
public readonly record struct RoleId(Guid Value) : IStronglyTypedId<RoleId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "A role id can't be empty.") : Value;

    /// <inheritdoc />
    public static RoleId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static RoleId From(Guid value) => new(value);

    /// <inheritdoc />
    public static RoleId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<RoleId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out RoleId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
