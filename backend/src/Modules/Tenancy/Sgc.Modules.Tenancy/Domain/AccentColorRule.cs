using System.Globalization;
using System.Text.RegularExpressions;

namespace Sgc.Modules.Tenancy.Domain;

/// <summary>
/// The rules of a tenant's accent color: written <c>#rrggbb</c>, and readable with white or near-black text on it
/// (WCAG 2.2 contrast of at least 4.5:1, the AA level for normal text; Phase 0 task E2).
/// </summary>
/// <remarks>
/// Either text color may be the readable one, so the web app writes on the accent in whichever of the two contrasts more (task G7).
/// </remarks>
internal static partial class AccentColorRule
{
    /// <summary>An accent color is written <c>#rrggbb</c>.</summary>
    public const int Length = 7;

    /// <summary>The contrast that text on the accent needs: WCAG 2.2 AA for normal text (success criterion 1.4.3).</summary>
    public const double MinimumContrast = 4.5;

    /// <summary>White text.</summary>
    public const string White = "#ffffff";

    /// <summary>Near-black text: the web app's text color in the light theme (<c>--text</c> in <c>web/src/styles.css</c>). Keep the two equal.</summary>
    public const string NearBlack = "#0f172a";

    /// <summary>Whether <paramref name="color"/> is written <c>#rrggbb</c>, in either case.</summary>
    public static bool IsWellFormed(string? color) => color is { Length: Length } && Format().IsMatch(color);

    /// <summary>Whether white or near-black text on <paramref name="color"/> reaches <see cref="MinimumContrast"/>.</summary>
    /// <param name="color">A well-formed color (<see cref="IsWellFormed"/>).</param>
    public static bool HasReadableText(string color) =>
        Math.Max(ContrastRatio(color, White), ContrastRatio(color, NearBlack)) >= MinimumContrast;

    /// <summary>The WCAG contrast ratio of two colors, from 1 (the same luminance) to 21 (black and white).</summary>
    /// <param name="first">A well-formed color.</param>
    /// <param name="second">Another well-formed color.</param>
    public static double ContrastRatio(string first, string second)
    {
        var a = RelativeLuminance(first);
        var b = RelativeLuminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    // WCAG 2.2's relative luminance of an sRGB color (the definition under success criterion 1.4.3).
    private static double RelativeLuminance(string color)
    {
        if (!IsWellFormed(color))
        {
            throw new ArgumentException($"'{color}' is not a color written #rrggbb.", nameof(color));
        }

        return (0.2126 * Channel(color, 1)) + (0.7152 * Channel(color, 3)) + (0.0722 * Channel(color, 5));
    }

    private static double Channel(string color, int start)
    {
        var value = int.Parse(color.AsSpan(start, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Format();
}
