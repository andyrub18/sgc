using System.Text.RegularExpressions;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Domain;

/// <summary>
/// A customer organization (docs/vision.md). On-premise installs have exactly one.
/// No tenant owns it: <c>tenancy.tenants</c> is a global table (ADR-0005).
/// </summary>
/// <remarks>
/// Its values come from code (the development seeder), or from requests that a validator has already checked (Phase 0 task E2),
/// so an invalid value is a bug and throws.
/// </remarks>
internal sealed partial class Tenant : AggregateRoot
{
    /// <summary>A slug is a DNS label: it becomes the subdomain in SaaS (<c>{slug}.{SaasDomain}</c>, ADR-0005).</summary>
    public const int SlugMaxLength = 63;

    public const int DisplayNameMinLength = 2;

    public const int DisplayNameMaxLength = 80;

    /// <summary>An accent color is written <c>#rrggbb</c>.</summary>
    public const int AccentColorLength = 7;

    /// <summary>The languages of the UI: French (the default), Haitian Creole and English (docs/vision.md).</summary>
    public static readonly IReadOnlyList<string> SupportedLocales = ["fr", "ht", "en"];

    // For EF Core.
    private Tenant()
    {
    }

    public TenantId Id { get; private set; }

    /// <summary>The tenant's short name in URLs and settings (<c>Tenancy:DefaultTenantSlug</c>). It never changes.</summary>
    public string Slug { get; private set; } = null!;

    /// <summary>The organization's name, shown in the UI.</summary>
    public string DisplayName { get; private set; } = null!;

    /// <summary>The UI's accent color, lowercase <c>#rrggbb</c>.</summary>
    public string AccentColor { get; private set; } = null!;

    /// <summary>The language of a user who hasn't picked one. It is one of <see cref="EnabledLocales"/>.</summary>
    public string DefaultLocale { get; private set; } = null!;

    /// <summary>The languages users can pick, from <see cref="SupportedLocales"/>.</summary>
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
            || !enabledLocales.All(SupportedLocales.Contains))
        {
            throw new ArgumentException(
                $"The enabled locales must be distinct values among {string.Join(", ", SupportedLocales)}, at least one.", nameof(enabledLocales));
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

    private static string ValidDisplayName(string displayName)
    {
        ArgumentNullException.ThrowIfNull(displayName);

        var trimmed = displayName.Trim();
        if (trimmed.Length is < DisplayNameMinLength or > DisplayNameMaxLength)
        {
            throw new ArgumentException(
                $"A display name has {DisplayNameMinLength} to {DisplayNameMaxLength} characters, not counting spaces around it.", nameof(displayName));
        }

        return trimmed;
    }

    private static string ValidAccentColor(string accentColor)
    {
        ArgumentNullException.ThrowIfNull(accentColor);

        if (!AccentColorFormat().IsMatch(accentColor))
        {
            throw new ArgumentException($"'{accentColor}' is not a color written #rrggbb.", nameof(accentColor));
        }

        return accentColor.ToLowerInvariant();
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex SlugFormat();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex AccentColorFormat();
}
