using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Domain;

/// <summary>
/// A person with a login, in one tenant (docs/vision.md). Created at the first sign-in (ADR-0006, JIT provisioning), or before it for the
/// development accounts (Phase 1 task D1), and found again by the identity provider's (issuer, subject), never by email.
/// Identity stays in the provider: the email and the name are copied from it at each sign-in.
/// Everything business-related (preferences, status, and later positions and roles) lives here.
/// </summary>
/// <remarks>
/// Its values come from the identity provider's validated ID token, or from requests that a validator has already checked,
/// so an invalid issuer, subject or preference is a bug and throws.
/// </remarks>
internal sealed class User : AggregateRoot, ITenantOwned
{
    /// <summary>The issuer is the provider's URL, such as <c>https://id.example.org/realms/sgc</c>.</summary>
    public const int IssuerMaxLength = 512;

    /// <summary>OpenID Connect caps the subject at 255 characters.</summary>
    public const int SubjectMaxLength = 255;

    /// <summary>The longest address SMTP allows (RFC 5321): 64 characters, <c>@</c>, then 255.</summary>
    public const int EmailMaxLength = EmailAddress.MaxLength;

    public const int DisplayNameMaxLength = 200;

    public const string LightTheme = "light";

    public const string DarkTheme = "dark";

    /// <summary>The UI's themes (docs/UI.md).</summary>
    public static IReadOnlyList<string> SupportedThemes { get; } = [LightTheme, DarkTheme];

    // For EF Core.
    private User()
    {
    }

    public UserId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The identity provider that signs the user in (the ID token's <c>iss</c>). With <see cref="Subject"/>, it identifies the user.</summary>
    public string Issuer { get; private set; } = null!;

    /// <summary>The user's id at the provider (the ID token's <c>sub</c>), which never changes.</summary>
    public string Subject { get; private set; } = null!;

    /// <summary>The address the provider has for the user, if it sends one. Never an identifier: the provider may let the user change it.</summary>
    public string? Email { get; private set; }

    /// <summary>The name shown in the UI and in the audit log: the provider's <c>name</c>, else the email, else the subject.</summary>
    public string DisplayName { get; private set; } = null!;

    /// <summary>The language the user picked, one of <see cref="Locales.Supported"/>; <see langword="null"/> until they pick one.</summary>
    public string? Locale { get; private set; }

    /// <summary>The theme the user picked, one of <see cref="SupportedThemes"/>; <see langword="null"/> until they pick one.</summary>
    public string? Theme { get; private set; }

    /// <summary>Whether the user finished or dismissed the product tour (docs/vision.md).</summary>
    public bool TourCompleted { get; private set; }

    public UserStatus Status { get; private set; }

    /// <summary>When the user last signed in; <see langword="null"/> until their first sign-in.</summary>
    public DateTimeOffset? LastSignedInAt { get; private set; }

    /// <summary>The user's first sign-in in the tenant: creates them, active, and raises <see cref="UserSignedIn"/> as a first sign-in.</summary>
    /// <param name="issuer">The ID token's <c>iss</c>.</param>
    /// <param name="subject">The ID token's <c>sub</c>.</param>
    /// <param name="email">The ID token's <c>email</c>, if it has one.</param>
    /// <param name="name">The ID token's <c>name</c>, if it has one.</param>
    /// <param name="now">The time of the sign-in.</param>
    /// <exception cref="ArgumentException">The issuer or the subject is empty or too long.</exception>
    public static User SignInFirstTime(string issuer, string subject, string? email, string? name, DateTimeOffset now)
    {
        var user = new User
        {
            Id = UserId.New(),
            Issuer = Required(issuer, IssuerMaxLength, nameof(issuer)),
            Subject = Required(subject, SubjectMaxLength, nameof(subject)),
            Status = UserStatus.Active,
        };

        user.Record(email, name, now);
        return user;
    }

    /// <summary>
    /// A user who may sign in without an invitation, before they ever have: active, with the provider's email and name as they are known.
    /// Nobody acts, so nothing is raised: the user's first sign-in raises <see cref="UserSignedIn"/> as a first sign-in.
    /// The development accounts are created this way (Phase 1 task D1, ADR-0027).
    /// </summary>
    /// <param name="issuer">The provider that will sign the user in: its tokens' <c>iss</c>.</param>
    /// <param name="subject">The user's id at the provider: its tokens' <c>sub</c>.</param>
    /// <param name="email">The address the provider has for the user, if any.</param>
    /// <param name="name">The name the provider has for the user, if any.</param>
    /// <exception cref="ArgumentException">The issuer or the subject is empty or too long.</exception>
    public static User CreateActive(string issuer, string subject, string? email, string? name)
    {
        var user = new User
        {
            Id = UserId.New(),
            Issuer = Required(issuer, IssuerMaxLength, nameof(issuer)),
            Subject = Required(subject, SubjectMaxLength, nameof(subject)),
            Status = UserStatus.Active,
        };

        user.CopyProfile(email, name);
        return user;
    }

    /// <summary>
    /// A sign-in of a user SGC knows: copies the provider's email and name, and raises <see cref="UserSignedIn"/>, as a first sign-in when they
    /// never signed in before. A deactivated user is refused, and nothing changes.
    /// </summary>
    public Result SignIn(string? email, string? name, DateTimeOffset now)
    {
        if (Status != UserStatus.Active)
        {
            return IdentityErrors.UserDeactivated;
        }

        Record(email, name, now);
        return Result.Success();
    }

    /// <summary>The user signed out: raises <see cref="UserSignedOut"/>. The user's data doesn't change.</summary>
    public void SignOut(DateTimeOffset now) => Raise(new UserSignedOut(Id, now));

    /// <summary>Changes the preferences that have a value, and leaves the others as they are.</summary>
    /// <exception cref="ArgumentException">The locale or the theme isn't supported.</exception>
    public void ChangePreferences(string? locale, string? theme, bool? tourCompleted)
    {
        if (locale is not null && !Locales.Supported.Contains(locale))
        {
            throw new ArgumentException($"'{locale}' is not one of {string.Join(", ", Locales.Supported)}.", nameof(locale));
        }

        if (theme is not null && !SupportedThemes.Contains(theme))
        {
            throw new ArgumentException($"'{theme}' is not one of {string.Join(", ", SupportedThemes)}.", nameof(theme));
        }

        Locale = locale ?? Locale;
        Theme = theme ?? Theme;
        TourCompleted = tourCompleted ?? TourCompleted;
    }

    private void Record(string? email, string? name, DateTimeOffset now)
    {
        var firstSignIn = LastSignedInAt is null;
        CopyProfile(email, name);
        LastSignedInAt = now;
        Raise(new UserSignedIn(Id, now, firstSignIn));
    }

    private void CopyProfile(string? email, string? name)
    {
        // An address longer than SMTP allows can't receive mail: keep none rather than refuse the sign-in.
        Email = email?.Trim() is { Length: > 0 and <= EmailMaxLength } trimmed ? trimmed : null;
        DisplayName = Truncate(name?.Trim() is { Length: > 0 } trimmedName ? trimmedName : Email ?? Subject, DisplayNameMaxLength);
    }

    private static string Required(string value, int maxLength, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        return value.Length <= maxLength ? value : throw new ArgumentException($"The value has more than {maxLength} characters.", parameter);
    }

    // Doesn't cut a character in two: a lone half of a surrogate pair isn't valid text for Postgres.
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..(char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength)];
}
