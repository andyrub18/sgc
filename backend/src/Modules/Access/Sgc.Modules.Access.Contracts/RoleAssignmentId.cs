using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts;

/// <summary>Identifies a role assignment (docs/vision.md): a role given to a user or a position, within a scope, from a start to an optional end.</summary>
public readonly record struct RoleAssignmentId(Guid Value) : IStronglyTypedId<RoleAssignmentId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "A role assignment id can't be empty.") : Value;

    /// <inheritdoc />
    public static RoleAssignmentId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static RoleAssignmentId From(Guid value) => new(value);

    /// <inheritdoc />
    public static RoleAssignmentId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<RoleAssignmentId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out RoleAssignmentId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
