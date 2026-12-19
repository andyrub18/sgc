using System.Text.Json;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Tests.Contracts;

/// <summary>
/// What Identity's security and invitation events say to the audit log (ADR-0014, ADR-0022): each is an <see cref="IAuditFact"/> that describes itself.
/// The Audit module writes the data with its own serializer; JSON's web defaults give the same camelCase object for these values.
/// </summary>
public sealed class UserEventsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 9, 9, 30, 0, TimeSpan.Zero);

    private readonly UserId _user = UserId.New();

    private readonly UserId _admin = UserId.New();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UserSignedIn_IsTheUserSigningIn_WithWhetherItWasTheirFirstTime(bool firstSignIn)
    {
        IAuditFact fact = new UserSignedIn(_user, _now, firstSignIn);

        Assert.Equal("identity.user.signed_in", fact.Action);
        Assert.Equal(new AuditSubject("user", _user.Value.ToString("D")), fact.Subject);
        Assert.Equal($$"""{"firstSignIn":{{(firstSignIn ? "true" : "false")}}}""", JsonSerializer.Serialize(fact.Data, JsonSerializerOptions.Web));
        Assert.Equal(_user, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Equal(_now, fact.OccurredAt);
        Assert.Null(fact.ConcernedTenant);
    }

    [Fact]
    public void UserSignedOut_IsTheUserSigningOut_WithNoDetails()
    {
        IAuditFact fact = new UserSignedOut(_user, _now);

        Assert.Equal("identity.user.signed_out", fact.Action);
        Assert.Equal(new AuditSubject("user", _user.Value.ToString("D")), fact.Subject);
        Assert.Null(fact.Data);
        Assert.Equal(_user, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Equal(_now, fact.OccurredAt);
        Assert.Null(fact.ConcernedTenant);
    }

    [Theory]
    [InlineData("fr", false)]
    [InlineData("ht", true)]
    public void UserInvited_IsTheAdministratorInvitingTheUser_WithTheLanguage_AndWhetherTheAccountExisted_ButNoAddress(string language, bool existingAccount)
    {
        // Owner's decision, 2026-12-19: the address stays out of the log, which keeps the data for good (ADR-0014).
        IAuditFact fact = new UserInvited(_user, "Ada Lovelace", _admin, language, existingAccount, _now);

        Assert.Equal("identity.user.invited", fact.Action);
        Assert.Equal(new AuditSubject("user", _user.Value.ToString("D"), "Ada Lovelace"), fact.Subject);
        Assert.Equal(
            $$"""{"language":"{{language}}","existingAccount":{{(existingAccount ? "true" : "false")}}}""",
            JsonSerializer.Serialize(fact.Data, JsonSerializerOptions.Web));
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Equal(_now, fact.OccurredAt);
        Assert.Null(fact.ConcernedTenant);
    }

    [Fact]
    public void UserInvitationResent_IsTheAdministratorSendingItAgain_WithNoDetails()
    {
        IAuditFact fact = new UserInvitationResent(_user, "Ada Lovelace", _admin, _now);

        Assert.Equal("identity.user.invitation_resent", fact.Action);
        Assert.Equal(new AuditSubject("user", _user.Value.ToString("D"), "Ada Lovelace"), fact.Subject);
        Assert.Null(fact.Data);
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Equal(_now, fact.OccurredAt);
        Assert.Null(fact.ConcernedTenant);
    }

    [Fact]
    public void EachEvent_HasItsOwnFactId_AUuidVersion7()
    {
        IAuditFact[] facts =
        [
            new UserSignedIn(_user, _now, FirstSignIn: false), new UserSignedIn(_user, _now, FirstSignIn: false), new UserSignedOut(_user, _now),
            new UserInvited(_user, "Ada Lovelace", _admin, "fr", ExistingAccount: false, _now), new UserInvitationResent(_user, "Ada Lovelace", _admin, _now),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.Equal(facts.Length, facts.Select(fact => fact.FactId).Distinct().Count());
    }
}
