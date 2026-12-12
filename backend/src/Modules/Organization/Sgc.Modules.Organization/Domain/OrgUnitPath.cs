using Sgc.Modules.Organization.Contracts;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// Where an org unit sits in its tenant's tree: the ids of its ancestors and its own, from the top, as an <c>ltree</c> (ADR-0004).
/// Each label is a unit's id as 32 hex digits, so renaming a unit or changing its code never rewrites a path, and every label has the same length.
/// </summary>
/// <remarks>
/// Infrastructure stores it in an <c>ltree</c> column, where <c>path &lt;@ @ancestor</c> finds a subtree in one indexed query.
/// </remarks>
internal sealed record OrgUnitPath
{
    // A Guid in its "N" format: 32 lowercase hex digits, which ltree takes as a label.
    private const string LabelFormat = "N";

    private const int LabelLength = 32;

    private OrgUnitPath(string value) => Value = value;

    /// <summary>The labels separated by dots, as <c>ltree</c> writes them.</summary>
    public string Value { get; }

    /// <summary>How many units the path holds, the unit itself included: 1 for a top-level unit.</summary>
    public int Depth => (Value.Length + 1) / (LabelLength + 1);

    /// <summary>The path of a top-level unit.</summary>
    public static OrgUnitPath Root(OrgUnitId unit) => new(Label(unit));

    /// <summary>Reads a path that Infrastructure stored.</summary>
    /// <exception cref="ArgumentException">The text isn't a path of unit ids.</exception>
    public static OrgUnitPath FromStored(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var labels = value.Split('.');
        if (!labels.All(label => label.Length == LabelLength && label.All(char.IsAsciiHexDigitLower)))
        {
            throw new ArgumentException($"'{value}' isn't a path of org unit ids.", nameof(value));
        }

        return new OrgUnitPath(value);
    }

    /// <summary>The path of a unit directly under this one.</summary>
    public OrgUnitPath Child(OrgUnitId unit) => new($"{Value}.{Label(unit)}");

    /// <summary>
    /// Whether this path is <paramref name="ancestor"/> or lies under it, label by label: <c>ltree</c>'s <c>&lt;@</c>.
    /// </summary>
    public bool IsWithin(OrgUnitPath ancestor)
    {
        ArgumentNullException.ThrowIfNull(ancestor);

        // Every label has the same length, so a prefix that ends where a label ends is the ancestor's whole path.
        return Value == ancestor.Value || Value.StartsWith(ancestor.Value + ".", StringComparison.Ordinal);
    }

    public override string ToString() => Value;

    private static string Label(OrgUnitId unit) => unit.Value.ToString(LabelFormat);
}
