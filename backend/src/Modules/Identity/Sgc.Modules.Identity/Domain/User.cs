using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Domain;

/// <summary>
/// A person with a login, in one tenant (docs/vision.md). Created by an invitation (Phase 1 task D3, ADR-0027), or active from the start for the
/// development accounts (D1), and never at a sign-in, which finds them by the identity provider's (issuer, subject), never by email (D4).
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

    /// <summary>
    /// The longest address SMTP allows (RFC 5321): 64 characters, <c>@</c>, then 255. An identity provider may send one longer than
    /// an invitation takes (<see cref="EmailAddress.MaxLength"/>).
    /// </summary>
    public const int EmailMaxLength = 320;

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

    /// <summary>
    /// When an administrator last asked for the user's invitation (Phase 1 task D9): when they invited them, or sent the invitation again.
    /// <see langword="null"/> for a user nobody invited, such as a development account, or invited before SGC kept the date.
    /// </summary>
    public DateTimeOffset? InvitationRequestedAt { get; private set; }

    /// <summary>
    /// When the identity provider took the email of the invitation last asked for (Phase 1 task D9): the provider's mail server accepted it,
    /// which doesn't say that it arrived. <see langword="null"/> while that email hasn't left, whatever the reason; and, without
    /// <see cref="InvitationRequestedAt"/>, when SGC didn't keep the date yet. The email's handler writes it (<c>UserWrites.RecordInvitationEmailAsync</c>).
    /// </summary>
    public DateTimeOffset? InvitationEmailSentAt { get; private set; }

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
    /// An administrator invites a user (Phase 1 task D3, ADR-0027): invited, keyed by the account the identity provider created for the address
    /// or already had, with the address and the names the administrator gave. Raises <see cref="UserInvited"/>, whose handler asks the provider
    /// to send the set-up email.
    /// </summary>
    /// <param name="issuer">The provider that will sign the user in: its tokens' <c>iss</c>.</param>
    /// <param name="subject">The account's id at the provider: its tokens' <c>sub</c>.</param>
    /// <param name="email">The address, valid and at most <see cref="EmailMaxLength"/> characters (the request's validator checked it).</param>
    /// <param name="firstName">The first name. With the last name, it makes the display name, as the provider's <c>name</c> claim will.</param>
    /// <param name="lastName">The last name.</param>
    /// <param name="language">
    /// The invitation's language, one of <see cref="Locales.Supported"/>: the one the administrator picked, or the tenant's default.
    /// The provider writes a new account's email and pages in it; an account it had already keeps its own language.
    /// </param>
    /// <param name="languagePicked">
    /// Whether the administrator picked the language, which then becomes the user's own in SGC.
    /// Otherwise the user has none, and follows the tenant's default (owner's decision, 2026-12-19).
    /// </param>
    /// <param name="existingAccount">Whether the provider already had the account, which the invitation took as it was.</param>
    /// <param name="emailTaken">
    /// Whether a user of the tenant has the address, whatever the case of its ASCII letters, or has the account under another address.
    /// The caller reads it under the tenant's users lock (<c>LockUsersAsync</c>), which serializes invitations (owner's decision, 2026-12-19).
    /// </param>
    /// <param name="invitedBy">The administrator.</param>
    /// <param name="now">The time of the invitation.</param>
    /// <returns>The user; or <c>identity.user.email_taken</c>.</returns>
    /// <exception cref="ArgumentException">A value is empty or too long, or the language isn't supported.</exception>
    public static Result<User> Invite(
        string issuer,
        string subject,
        string email,
        string firstName,
        string lastName,
        string language,
        bool languagePicked,
        bool existingAccount,
        bool emailTaken,
        UserId invitedBy,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(firstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(lastName);
        if (!Locales.Supported.Contains(language))
        {
            throw new ArgumentException($"'{language}' is not one of {string.Join(", ", Locales.Supported)}.", nameof(language));
        }

        if (emailTaken)
        {
            return IdentityErrors.UserEmailTaken;
        }

        var user = new User
        {
            Id = UserId.New(),
            Issuer = Required(issuer, IssuerMaxLength, nameof(issuer)),
            Subject = Required(subject, SubjectMaxLength, nameof(subject)),
            Status = UserStatus.Invited,
            Locale = languagePicked ? language : null,
            InvitationRequestedAt = now,
        };

        user.CopyProfile(Required(email.Trim(), EmailMaxLength, nameof(email)), $"{firstName.Trim()} {lastName.Trim()}");
        user.Raise(new UserInvited(user.Id, user.DisplayName, invitedBy, language, existingAccount, now));
        return user;
    }

    /// <summary>
    /// An administrator sends the invitation again: raises <see cref="UserInvitationResent"/>, whose handler asks the provider for a new link.
    /// The date the last email left is cleared, until the new one leaves (Phase 1 task D9).
    /// Refused for a user who isn't invited any more: they signed in, or they're deactivated, which withdraws the invitation (ADR-0027).
    /// </summary>
    public Result ResendInvitation(UserId resentBy, DateTimeOffset now)
    {
        if (Status != UserStatus.Invited)
        {
            return IdentityErrors.InvitationNotPending;
        }

        InvitationRequestedAt = now;
        InvitationEmailSentAt = null;
        Raise(new UserInvitationResent(Id, DisplayName, resentBy, now));
        return Result.Success();
    }

    /// <summary>
    /// A sign-in of a user SGC knows: copies the provider's email and name, and raises <see cref="UserSignedIn"/>, as a first sign-in when they
    /// never signed in before. An invited user becomes active (Phase 1 task D4, ADR-0027): no other event, since the audit log records a first
    /// sign-in as <c>identity.user.signed_in</c> with <c>firstSignIn</c>. A deactivated user is refused, and nothing changes.
    /// </summary>
    /// <returns>Success; or <c>identity.user.deactivated</c>.</returns>
    public Result SignIn(string? email, string? name, DateTimeOffset now)
    {
        if (Status == UserStatus.Deactivated)
        {
            return IdentityErrors.UserDeactivated;
        }

        if (Status == UserStatus.Invited)
        {
            Status = UserStatus.Active;
        }

        Record(email, name, now);
        return Result.Success();
    }

    /// <summary>
    /// An administrator deactivates the user (Phase 1 task D5): they can't sign in, and an invitation is withdrawn (ADR-0027).
    /// Raises <see cref="UserDeactivated"/>, whose handler disables their account at the identity provider.
    /// </summary>
    /// <param name="isLastTenantAdmin">
    /// Whether the user holds the tenant's last Tenant Admin assignment that counts (ADR-0028). The caller asks the Access module under
    /// its roles lock, which serializes this with a revoke.
    /// </param>
    /// <param name="deactivatedBy">The administrator.</param>
    /// <param name="now">The time of the deactivation.</param>
    /// <returns>
    /// Success; or <c>identity.user.self_deactivation</c>, <c>identity.user.already_deactivated</c> or <c>identity.user.last_tenant_admin</c>.
    /// </returns>
    public Result Deactivate(bool isLastTenantAdmin, UserId deactivatedBy, DateTimeOffset now)
    {
        if (deactivatedBy == Id)
        {
            return IdentityErrors.UserSelfDeactivation;
        }

        if (Status == UserStatus.Deactivated)
        {
            return IdentityErrors.UserAlreadyDeactivated;
        }

        if (isLastTenantAdmin)
        {
            return IdentityErrors.UserLastTenantAdmin;
        }

        var previous = Status;
        Status = UserStatus.Deactivated;
        Raise(new UserDeactivated(Id, DisplayName, previous, deactivatedBy, now));
        return Result.Success();
    }

    /// <summary>
    /// An administrator reactivates the user (Phase 1 task D5): active, or invited if they never signed in, so that their first sign-in
    /// activates them. Raises <see cref="UserReactivated"/>, whose handler enables their account at the identity provider.
    /// </summary>
    /// <returns>Success; or <c>identity.user.not_deactivated</c>.</returns>
    public Result Reactivate(UserId reactivatedBy, DateTimeOffset now)
    {
        if (Status != UserStatus.Deactivated)
        {
            return IdentityErrors.UserNotDeactivated;
        }

        Status = LastSignedInAt is null ? UserStatus.Invited : UserStatus.Active;
        Raise(new UserReactivated(Id, DisplayName, Status, reactivatedBy, now));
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
