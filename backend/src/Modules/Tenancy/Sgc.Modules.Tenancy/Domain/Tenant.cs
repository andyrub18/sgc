using System.Text.RegularExpressions;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Domain;

/// <summary>
/// A customer organization (docs/vision.md). On-premise installs have exactly one.
/// No tenant owns it: <c>tenancy.tenants</c> is a global table (ADR-0005).
/// </summary>
/// <remarks>
/// Its values come from code (the development seeder), or from requests that a validator has already checked (<c>PUT /api/v1/tenant/branding</c>),
/// so an invalid value is a bug and throws.
/// </remarks>
internal sealed partial class Tenant : AggregateRoot
{
    /// <summary>A slug is a DNS label: it becomes the subdomain in SaaS (<c>{slug}.{SaasDomain}</c>, ADR-0005).</summary>
    public const int SlugMaxLength = 63;

    public const int DisplayNameMinLength = 2;

    public const int DisplayNameMaxLength = 80;

    // For EF Core.
    private Tenant()
    {
    }

    public TenantId Id { get; private set; }

    /// <summary>The tenant's short name in URLs and settings (<c>Tenancy:DefaultTenantSlug</c>). It never changes.</summary>
    public string Slug { get; private set; } = null!;

    /// <summary>The organization's name, shown in the UI.</summary>
    public string DisplayName { get; private set; } = null!;

    /// <summary>The UI's accent color, lowercase <c>#rrggbb</c>, with readable white or near-black text on it (<see cref="AccentColorRule"/>).</summary>
    public string AccentColor { get; private set; } = null!;

    /// <summary>The language of a user who hasn't picked one. It is one of <see cref="EnabledLocales"/>.</summary>
    public string DefaultLocale { get; private set; } = null!;

    /// <summary>The languages users can pick, from <see cref="Locales.Supported"/>.</summary>
    public IReadOnlyList<string> EnabledLocales { get; private set; } = [];

    public TenantStatus Status { get; private set; }

    /// <summary>Creates an active tenant.</summary>
    /// <exception cref="ArgumentException">A value breaks one of the rules above.</exception>
    public static Tenant Create(string slug, string displayName, string accentColor, string defaultLocale, IReadOnlyCollection<string> enabledLocales)
    {
        ArgumentNullException.ThrowIfNull(slug);
        ArgumentNullException.ThrowIfNull(defaultLocale);
        ArgumentNullException.ThrowIfNull(enabledLocales);

        if (!SlugFormat().IsMatch(slug))
        {
            throw new ArgumentException(
                $"'{slug}' is not a valid slug: use 1 to {SlugMaxLength} lowercase letters, digits and hyphens, starting and ending with a letter or a digit.",
                nameof(slug));
        }

        if (enabledLocales.Count == 0
            || enabledLocales.Distinct(StringComparer.Ordinal).Count() != enabledLocales.Count
            || !enabledLocales.All(Locales.Supported.Contains))
        {
            throw new ArgumentException(
                $"The enabled locales must be distinct values among {string.Join(", ", Locales.Supported)}, at least one.", nameof(enabledLocales));
        }

        if (!enabledLocales.Contains(defaultLocale))
        {
            throw new ArgumentException($"The default locale '{defaultLocale}' must be one of the enabled locales.", nameof(defaultLocale));
        }

        return new Tenant
        {
            Id = TenantId.New(),
            Slug = slug,
            DisplayName = ValidDisplayName(displayName),
            AccentColor = ValidAccentColor(accentColor),
            DefaultLocale = defaultLocale,
            EnabledLocales = [.. enabledLocales],
            Status = TenantStatus.Active,
        };
    }

    /// <summary>
    /// Changes the name and the accent color that the UI shows, and raises <see cref="TenantBrandingChanged"/> with the branding before and after
    /// (ADR-0014). Values equal to the current ones, once trimmed and lowercased, change nothing and raise nothing.
    /// </summary>
    /// <param name="displayName">The new name.</param>
    /// <param name="accentColor">The new accent color.</param>
    /// <param name="changedBy">The user who changes it.</param>
    /// <param name="changedAt">When they change it.</param>
    /// <exception cref="ArgumentException">A value breaks one of the rules of <see cref="Create"/>.</exception>
    public void ChangeBranding(string displayName, string accentColor, UserId changedBy, DateTimeOffset changedAt)
    {
        var newDisplayName = ValidDisplayName(displayName);
        var newAccentColor = ValidAccentColor(accentColor);
        if (newDisplayName == DisplayName && newAccentColor == AccentColor)
        {
            return;
        }

        var before = new TenantBranding(DisplayName, AccentColor);
        DisplayName = newDisplayName;
        AccentColor = newAccentColor;
        Raise(new TenantBrandingChanged(Id, before, new TenantBranding(DisplayName, AccentColor), changedBy, changedAt));
    }

    /// <summary>
    /// Whether <paramref name="displayName"/> has a control character (Unicode category Cc: NUL, tab, line breaks, DEL and the C1 range).
    /// A name is one line of text in the UI, and Postgres can't store a NUL.
    /// </summary>
    public static bool HasControlCharacter(string displayName) => displayName.Any(char.IsControl);

    private static string ValidDisplayName(string displayName)
    {
        ArgumentNullException.ThrowIfNull(displayName);

        var trimmed = displayName.Trim();
        if (trimmed.Length is < DisplayNameMinLength or > DisplayNameMaxLength)
        {
            throw new ArgumentException(
                $"A display name has {DisplayNameMinLength} to {DisplayNameMaxLength} characters, not counting spaces around it.", nameof(displayName));
        }

        if (HasControlCharacter(trimmed))
        {
            throw new ArgumentException("A display name has no control character.", nameof(displayName));
        }

        return trimmed;
    }

    private static string ValidAccentColor(string accentColor)
    {
        ArgumentNullException.ThrowIfNull(accentColor);

        if (!AccentColorRule.IsWellFormed(accentColor))
        {
            throw new ArgumentException($"'{accentColor}' is not a color written #rrggbb.", nameof(accentColor));
        }

        if (!AccentColorRule.HasReadableText(accentColor))
        {
            throw new ArgumentException(
                $"Neither white nor near-black text on '{accentColor}' reaches a contrast of {AccentColorRule.MinimumContrast}:1.", nameof(accentColor));
        }

        return accentColor.ToLowerInvariant();
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex SlugFormat();
}
