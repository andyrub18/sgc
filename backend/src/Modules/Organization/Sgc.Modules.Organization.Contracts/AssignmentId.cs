using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// Identifies an assignment (docs/vision.md): a user holding a position, primary or acting, from a start to an optional end.
/// Events name assignments by it, and <c>POST /api/v1/organization/assignments/{id}/end</c> ends one (Phase 1 task B4).
/// </summary>
public readonly record struct AssignmentId(Guid Value) : IStronglyTypedId<AssignmentId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "An assignment id can't be empty.") : Value;

    /// <inheritdoc />
    public static AssignmentId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static AssignmentId From(Guid value) => new(value);

    /// <inheritdoc />
    public static AssignmentId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<AssignmentId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out AssignmentId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
