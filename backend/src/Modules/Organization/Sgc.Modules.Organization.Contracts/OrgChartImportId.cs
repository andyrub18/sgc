using System.Diagnostics.CodeAnalysis;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// Identifies a committed import of the org chart from CSV files (Phase 1 task B7): <c>organization.chart.imported</c> names it as its subject.
/// </summary>
public readonly record struct OrgChartImportId(Guid Value) : IStronglyTypedId<OrgChartImportId>
{
    /// <summary>The wrapped value, never <see cref="Guid.Empty"/>.</summary>
    public Guid Value { get; } = Value == Guid.Empty ? throw new ArgumentOutOfRangeException(nameof(Value), "An org chart import id can't be empty.") : Value;

    /// <inheritdoc />
    public static OrgChartImportId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public static OrgChartImportId From(Guid value) => new(value);

    /// <inheritdoc />
    public static OrgChartImportId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<OrgChartImportId>(s);

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out OrgChartImportId result) =>
        StronglyTypedId.TryParse(s, out result);

    /// <inheritdoc />
    public override string ToString() => Value.ToString();
}
