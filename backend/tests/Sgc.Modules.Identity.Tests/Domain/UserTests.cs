using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Tests.Domain;

public sealed class UserTests
{
    private const string Issuer = "https://id.example.test/realms/sgc";
    private const string Subject = "5b1e7a52-6f0c-4d1e-9a51-0c3f6a7d2b10";

    private static readonly DateTimeOffset _now = new(2026, 12, 8, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void SignIn_CopiesTheProvidersEmailAndName_AndRaisesUserSignedIn()
    {
        var user = SignedIn();
        var later = _now.AddDays(1);

        var result = user.SignIn("ada.king@example.test", "Ada King", later);

        Assert.True(result.IsSuccess);
        Assert.Equal("ada.king@example.test", user.Email);
        Assert.Equal("Ada King", user.DisplayName);
        Assert.Equal(later, user.LastSignedInAt);
        var events = Events(user).Cast<UserSignedIn>().ToList();
        Assert.Equal(
            [new UserSignedIn(user.Id, _now, FirstSignIn: true) { FactId = events[0].FactId }, new UserSignedIn(user.Id, later, FirstSignIn: false) { FactId = events[1].FactId }],
            events);
    }

    // Phase 1 task D1: the development accounts exist before they sign in.
    [Fact]
    public void CreateActive_IsAnActiveUser_WithTheProvidersValues_WhoNeverSignedIn_AndRaisesNothing()
    {
        var user = User.CreateActive(Issuer, Subject, " ada@example.test ", "Ada Lovelace");

        Assert.Equal(
            (Issuer, Subject, (string?)"ada@example.test", "Ada Lovelace", UserStatus.Active, (DateTimeOffset?)null),
            (user.Issuer, user.Subject, user.Email, user.DisplayName, user.Status, user.LastSignedInAt));
        Assert.Equal(((string?)null, (string?)null, false), (user.Locale, user.Theme, user.TourCompleted));
        Assert.Empty(Events(user));
        Assert.NotEqual(user.Id, User.CreateActive(Issuer, Subject, null, null).Id);
    }

    [Fact]
    public void CreateActive_WithoutAName_IsShownByItsEmail_ElseItsSubject()
    {
        Assert.Equal("ada@example.test", User.CreateActive(Issuer, Subject, "ada@example.test", " ").DisplayName);
        Assert.Equal(Subject, User.CreateActive(Issuer, Subject, null, null).DisplayName);
    }

    [Theory]
    [InlineData("", Subject)]
    [InlineData(Issuer, " ")]
    public void CreateActive_RefusesAnEmptyIssuerOrSubject(string issuer, string subject)
    {
        Assert.ThrowsAny<ArgumentException>(() => User.CreateActive(issuer, subject, null, "Ada"));
        Assert.Throws<ArgumentException>(() => User.CreateActive(Issuer, new string('a', User.SubjectMaxLength + 1), null, "Ada"));
    }

    // A first sign-in is one by a user who never signed in before, created active before it (D1) or invited (D3, D4).
    [Fact]
    public void TheFirstSignIn_OfAUserCreatedActive_IsAFirstSignIn_AndTheNextIsnt()
    {
        var user = User.CreateActive(Issuer, Subject, "ada@example.test", "Ada");
        var later = _now.AddDays(1);

        Assert.True(user.SignIn("ada@example.test", "Ada Lovelace", _now).IsSuccess);
        Assert.True(user.SignIn("ada@example.test", "Ada Lovelace", later).IsSuccess);

        Assert.Equal((later, "Ada Lovelace"), (user.LastSignedInAt, user.DisplayName));
        var events = Events(user).Cast<UserSignedIn>().ToList();
        Assert.Equal(
            [new UserSignedIn(user.Id, _now, FirstSignIn: true) { FactId = events[0].FactId }, new UserSignedIn(user.Id, later, FirstSignIn: false) { FactId = events[1].FactId }],
            events);
    }

    [Fact]
    public void SignIn_KeepsThePreferences()
    {
        var user = SignedIn();
        user.ChangePreferences("ht", "dark", tourCompleted: true);

        user.SignIn("ada@example.test", "Ada Lovelace", _now.AddDays(1));

        Assert.Equal(("ht", "dark", true), (user.Locale, user.Theme, user.TourCompleted));
    }

    [Theory]
    [InlineData("  Ada Lovelace  ", "ada@example.test", "Ada Lovelace")]
    [InlineData(null, "ada@example.test", "ada@example.test")]
    [InlineData("   ", "ada@example.test", "ada@example.test")]
    [InlineData(null, null, Subject)]
    [InlineData("", "", Subject)]
    public void TheDisplayName_IsTheName_ElseTheEmail_ElseTheSubject(string? name, string? email, string expected)
    {
        var user = SignedIn(email, name);

        Assert.Equal(expected, user.DisplayName);
    }

    [Fact]
    public void ALongName_IsCut_WithoutSplittingACharacter()
    {
        var name = new string('a', User.DisplayNameMaxLength - 1) + "😀"; // the emoji is two UTF-16 units, the second one past the limit

        var user = SignedIn(email: null, name + "tail");

        Assert.Equal(new string('a', User.DisplayNameMaxLength - 1), user.DisplayName);
    }

    [Fact]
    public void AnEmailLongerThanSmtpAllows_IsNotKept()
    {
        var email = new string('a', User.EmailMaxLength - "@example.test".Length + 1) + "@example.test";

        var user = SignedIn(email, "Ada");

        Assert.Null(user.Email);
    }

    [Fact]
    public void AnEmail_IsTrimmed_AndAnEmptyOneIsNotKept()
    {
        Assert.Equal("ada@example.test", SignedIn(" ada@example.test ", "Ada").Email);
        Assert.Null(SignedIn("  ", "Ada").Email);
    }

    [Fact]
    public void CreateActive_RefusesAnIssuerOrSubjectLongerThanTheColumn()
    {
        Assert.Throws<ArgumentException>(() => User.CreateActive(new string('a', User.IssuerMaxLength + 1), Subject, null, "Ada"));
        Assert.Throws<ArgumentException>(() => User.CreateActive(Issuer, new string('a', User.SubjectMaxLength + 1), null, "Ada"));
    }

    [Fact]
    public void SignOut_RaisesUserSignedOut_AndChangesNothingElse()
    {
        var user = SignedIn();
        var later = _now.AddHours(3);

        user.SignOut(later);

        var signedOut = Assert.IsType<UserSignedOut>(Events(user)[^1]);
        Assert.Equal(new UserSignedOut(user.Id, later) { FactId = signedOut.FactId }, signedOut);
        Assert.Equal(_now, user.LastSignedInAt);
    }

    [Fact]
    public void ChangePreferences_ChangesOnlyThoseWithAValue()
    {
        var user = User.CreateActive(Issuer, Subject, "ada@example.test", "Ada Lovelace");

        user.ChangePreferences("ht", null, null);
        Assert.Equal(("ht", (string?)null, false), (user.Locale, user.Theme, user.TourCompleted));

        user.ChangePreferences(null, "dark", true);
        Assert.Equal(("ht", (string?)"dark", true), (user.Locale, user.Theme, user.TourCompleted));

        user.ChangePreferences("en", "light", false);
        Assert.Equal(("en", (string?)"light", false), (user.Locale, user.Theme, user.TourCompleted));
    }

    [Fact]
    public void ChangePreferences_AcceptsEverySupportedLocaleAndTheme()
    {
        var user = User.CreateActive(Issuer, Subject, "ada@example.test", "Ada Lovelace");

        foreach (var locale in Locales.Supported)
        {
            user.ChangePreferences(locale, null, null);
            Assert.Equal(locale, user.Locale);
        }

        foreach (var theme in User.SupportedThemes)
        {
            user.ChangePreferences(null, theme, null);
            Assert.Equal(theme, user.Theme);
        }
    }

    [Theory]
    [InlineData("de", null)]
    [InlineData("FR", null)]
    [InlineData("", null)]
    [InlineData(null, "Dark")]
    [InlineData(null, "system")]
    public void ChangePreferences_RefusesAnUnsupportedLocaleOrTheme_AndChangesNothing(string? locale, string? theme)
    {
        var user = User.CreateActive(Issuer, Subject, "ada@example.test", "Ada Lovelace");

        Assert.Throws<ArgumentException>(() => user.ChangePreferences(locale, theme, true));

        Assert.Equal(((string?)null, (string?)null, false), (user.Locale, user.Theme, user.TourCompleted));
    }

    // Each event has its own FactId (ADR-0022), which UserEventsTests checks: the assertions above compare the rest.
    // Phase 1 task D3: an administrator invites a user, who is invited until their first sign-in (D4).

    [Fact]
    public void Invite_CreatesAnInvitedUser_NamedByTheInvitation_WhoNeverSignedIn()
    {
        var admin = UserId.New();

        var user = User.Invite(Issuer, Subject, " ada@example.test ", " Ada ", " Lovelace ", "fr", languagePicked: false, existingAccount: false, emailTaken: false, admin, _now).Value;
        var other = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "fr", languagePicked: false, existingAccount: false, emailTaken: false, admin, _now).Value;

        Assert.NotEqual(other.Id, user.Id);
        Assert.Equal((Issuer, Subject), (user.Issuer, user.Subject));
        Assert.Equal("ada@example.test", user.Email);
        Assert.Equal("Ada Lovelace", user.DisplayName);
        Assert.Equal(UserStatus.Invited, user.Status);
        Assert.Null(user.LastSignedInAt);
        Assert.Null(user.Theme);
        Assert.False(user.TourCompleted);
        Assert.Equal((_now, null), (user.InvitationRequestedAt, user.InvitationEmailSentAt));
    }

    [Fact]
    public void Invite_KeepsAPickedLanguage_AsTheUsersOwn_AndTheTenantsDefault_AsNone()
    {
        // Owner's decision, 2026-12-19: the user follows the tenant's default until someone picks a language for them.
        var picked = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "ht", languagePicked: true, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;
        var defaulted = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "fr", languagePicked: false, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;

        Assert.Equal("ht", picked.Locale);
        Assert.Null(defaulted.Locale);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invite_RaisesUserInvited_ByTheAdministrator_WithTheLanguage_AndWhetherTheAccountExisted(bool existingAccount)
    {
        var admin = UserId.New();

        var user = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "en", languagePicked: false, existingAccount, emailTaken: false, admin, _now).Value;

        var invited = Assert.IsType<UserInvited>(Assert.Single(Events(user)));
        Assert.Equal(new UserInvited(user.Id, "Ada Lovelace", admin, "en", existingAccount, _now) { FactId = invited.FactId }, invited);
    }

    [Fact]
    public void Invite_OfAnAddressTheTenantHas_IsEmailTaken()
    {
        var result = User.Invite(
            Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "fr", languagePicked: false, existingAccount: false, emailTaken: true, UserId.New(), _now);

        Assert.Equal(IdentityErrors.UserEmailTaken, result.Error);
    }

    [Fact]
    public void Invite_WithTheLongestNames_CutsTheDisplayNameToItsLength()
    {
        // Two names of 100 characters, the endpoint's limit, and a space make 201: one more than the display name keeps.
        var user = User.Invite(
            Issuer, Subject, "ada@example.test", new string('a', 100), new string('b', 100), "fr", languagePicked: false, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;

        Assert.Equal($"{new string('a', 100)} {new string('b', 99)}", user.DisplayName);
    }

    [Theory]
    [InlineData("", "Ada", "Lovelace", "fr")]
    [InlineData("ada@example.test", " ", "Lovelace", "fr")]
    [InlineData("ada@example.test", "Ada", "", "fr")]
    [InlineData("ada@example.test", "Ada", "Lovelace", "de")]
    [InlineData("ada@example.test", "Ada", "Lovelace", "FR")]
    public void Invite_RefusesAnEmptyValue_OrALanguageSgcDoesntHave(string email, string firstName, string lastName, string language)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            User.Invite(Issuer, Subject, email, firstName, lastName, language, languagePicked: true, existingAccount: false, emailTaken: false, UserId.New(), _now));
    }

    // Phase 1 task D4, ADR-0027: an invited user becomes active at their first sign-in, which the audit log records as a first sign-in.
    [Fact]
    public void SignIn_OfAnInvitedUser_ActivatesThem_AsAFirstSignIn_WithTheProvidersValues()
    {
        var user = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "ht", languagePicked: true, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;
        var signedInAt = _now.AddHours(1);
        var later = _now.AddDays(1);

        Assert.True(user.SignIn("ada@example.test", "Ada King", signedInAt).IsSuccess);
        Assert.Equal((UserStatus.Active, "Ada King", (DateTimeOffset?)signedInAt), (user.Status, user.DisplayName, user.LastSignedInAt));
        Assert.Equal("ht", user.Locale);

        Assert.True(user.SignIn("ada@example.test", "Ada King", later).IsSuccess);
        Assert.Equal((UserStatus.Active, (DateTimeOffset?)later), (user.Status, user.LastSignedInAt));
        var events = Events(user);
        Assert.IsType<UserInvited>(events[0]);
        Assert.Equal(
            [new UserSignedIn(user.Id, signedInAt, FirstSignIn: true) { FactId = ((UserSignedIn)events[1]).FactId }, new UserSignedIn(user.Id, later, FirstSignIn: false) { FactId = ((UserSignedIn)events[2]).FactId }],
            events.Skip(1).Cast<UserSignedIn>());
    }

    [Fact]
    public void ResendInvitation_OfAUserWhoSignedIn_IsNotPending()
    {
        var user = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "fr", languagePicked: false, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;
        user.SignIn("ada@example.test", "Ada Lovelace", _now.AddHours(1));

        Assert.Equal(IdentityErrors.InvitationNotPending, user.ResendInvitation(UserId.New(), _now.AddDays(1)).Error);
        Assert.DoesNotContain(Events(user), raised => raised is UserInvitationResent);
    }

    [Fact]
    public void ResendInvitation_OfAnInvitedUser_RaisesUserInvitationResent_ByTheAdministrator()
    {
        var user = User.Invite(Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "fr", languagePicked: false, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;
        var admin = UserId.New();
        var later = _now.AddDays(3);

        var result = user.ResendInvitation(admin, later);

        Assert.True(result.IsSuccess);
        Assert.Equal(UserStatus.Invited, user.Status);
        Assert.Equal((later, null), (user.InvitationRequestedAt, user.InvitationEmailSentAt)); // task D9
        var resent = Assert.IsType<UserInvitationResent>(Events(user)[1]);
        Assert.Equal(new UserInvitationResent(user.Id, "Ada Lovelace", admin, later) { FactId = resent.FactId }, resent);
    }

    [Fact]
    public void ResendInvitation_OfAnActiveUser_IsNotPending_AndRaisesNothing()
    {
        var user = User.CreateActive(Issuer, Subject, "ada@example.test", "Ada Lovelace");

        var result = user.ResendInvitation(UserId.New(), _now);

        Assert.Equal(IdentityErrors.InvitationNotPending, result.Error);
        Assert.Empty(Events(user));
        Assert.Null(user.InvitationRequestedAt);
    }

    // Phase 1 task D5: an administrator deactivates and reactivates a user.

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Deactivate_ThenReactivate_GivesBackActive_OrInvitedToAUserWhoNeverSignedIn(bool signedIn)
    {
        var user = signedIn ? SignedIn() : Invited();
        var before = user.Status;
        var admin = UserId.New();
        var raised = Events(user).Count;

        Assert.True(user.Deactivate(isLastTenantAdmin: false, admin, _now.AddDays(1)).IsSuccess);

        Assert.Equal(UserStatus.Deactivated, user.Status);
        Assert.Equal(IdentityErrors.UserDeactivated, user.SignIn("ada@example.test", "Ada Lovelace", _now.AddDays(1)).Error);
        Assert.Equal(IdentityErrors.InvitationNotPending, user.ResendInvitation(admin, _now.AddDays(1)).Error);

        Assert.True(user.Reactivate(admin, _now.AddDays(2)).IsSuccess);

        Assert.Equal(signedIn ? UserStatus.Active : UserStatus.Invited, user.Status);
        var deactivated = Assert.IsType<UserDeactivated>(Events(user)[raised]);
        var reactivated = Assert.IsType<UserReactivated>(Events(user)[raised + 1]);
        Assert.Equal(new UserDeactivated(user.Id, "Ada Lovelace", before, admin, _now.AddDays(1)) { FactId = deactivated.FactId }, deactivated);
        Assert.Equal(new UserReactivated(user.Id, "Ada Lovelace", before, admin, _now.AddDays(2)) { FactId = reactivated.FactId }, reactivated);
    }

    [Fact]
    public void Deactivate_IsRefused_ForOneself_TheLastTenantAdmin_AndADeactivatedUser_AndRaisesNothing()
    {
        var user = SignedIn();
        var raised = Events(user).Count;

        Assert.Equal(IdentityErrors.UserSelfDeactivation, user.Deactivate(isLastTenantAdmin: true, user.Id, _now).Error);
        Assert.Equal(IdentityErrors.UserLastTenantAdmin, user.Deactivate(isLastTenantAdmin: true, UserId.New(), _now).Error);
        Assert.Equal((UserStatus.Active, raised), (user.Status, Events(user).Count));

        Assert.True(user.Deactivate(isLastTenantAdmin: false, UserId.New(), _now).IsSuccess);
        Assert.Equal(IdentityErrors.UserAlreadyDeactivated, user.Deactivate(isLastTenantAdmin: false, UserId.New(), _now).Error);
        Assert.Equal(raised + 1, Events(user).Count);
    }

    [Fact]
    public void Reactivate_OfAUserWhoIsntDeactivated_IsRefused_AndRaisesNothing()
    {
        var active = SignedIn();
        var invited = Invited();
        var raised = (Events(active).Count, Events(invited).Count);

        Assert.Equal(IdentityErrors.UserNotDeactivated, active.Reactivate(UserId.New(), _now).Error);
        Assert.Equal(IdentityErrors.UserNotDeactivated, invited.Reactivate(UserId.New(), _now).Error);
        Assert.Equal((UserStatus.Active, UserStatus.Invited), (active.Status, invited.Status));
        Assert.Equal(raised, (Events(active).Count, Events(invited).Count));
    }

    private static User Invited() =>
        User.Invite(
            Issuer, Subject, "ada@example.test", "Ada", "Lovelace", "fr", languagePicked: false, existingAccount: false, emailTaken: false, UserId.New(), _now).Value;

    // A user the provider signed in once, at _now: created active, as the development accounts are (D1), since a sign-in never creates one (D4).
    private static User SignedIn(string? email = "ada@example.test", string? name = "Ada Lovelace")
    {
        var user = User.CreateActive(Issuer, Subject, null, null);
        Assert.True(user.SignIn(email, name, _now).IsSuccess);
        return user;
    }

    private static List<IIntegrationEvent> Events(User user) => [.. ((IHasIntegrationEvents)user).IntegrationEvents];
}
