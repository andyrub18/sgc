using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// Identifies an org unit (docs/vision.md): a company, division, department, branch or team in a tenant's tree.
/// Other modules name units by it: a role assignment's scope (Access), later a document's owner unit.
/// </summary>
public readonly record struct OrgUnitId(Guid Value) : IStronglyTypedId<OrgUnitId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "An org unit id can't be empty.") : Value;

    /// <inheritdoc />
    public static OrgUnitId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static OrgUnitId From(Guid value) => new(value);

    /// <inheritdoc />
    public static OrgUnitId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<OrgUnitId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out OrgUnitId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
