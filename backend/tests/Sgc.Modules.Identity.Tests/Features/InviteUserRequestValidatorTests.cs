using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Invitations;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Identity.Tests.Features;

/// <summary>The codes of <c>POST /api/v1/users/invitations</c> (Phase 1 task D3). The endpoint's 400 is in the integration tests.</summary>
public sealed class InviteUserRequestValidatorTests
{
    /// <summary>The characters Keycloak refuses in a name, as of 26.8.2 (<c>IdentityProviderAdminTests</c> checks that it does).</summary>
    public static readonly TheoryData<string> ProhibitedCharacters = [.. "<>&\"$%!#?§;*~/\\|^=[]{}()".Select(character => character.ToString())];

    [Theory]
    [InlineData("ada@example.test", "Ada", "Lovelace", null)]
    [InlineData(" Ada.King@Example.TEST ", " Marie-Ange ", "O'Neil", "ht")]
    [InlineData("jean@example.test", "Jean Baptiste", "Saint-Éloi", "fr")]
    [InlineData("ti@example.test", "Tèt", "Ñuñez Çelik", "en")]
    public void Validate_AcceptsAnAddress_TwoNames_AndALanguageSgcHas_OrNone(string email, string firstName, string lastName, string? language)
    {
        Assert.Empty(Validate(new InviteUserRequest(email, firstName, lastName, language)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_RequiresTheAddressAndBothNames(string? value)
    {
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["email"] = ValidationCodes.Required,
                ["firstName"] = ValidationCodes.Required,
                ["lastName"] = ValidationCodes.Required,
            },
            Validate(new InviteUserRequest(value!, value!, value!)));
    }

    [Theory]
    [InlineData("ada")]
    [InlineData("ada@")]
    [InlineData("@example.test")]
    [InlineData("ada lovelace@example.test")]
    [InlineData("ada@@example.test")]
    public void Validate_RefusesAnAddressOfTheWrongShape(string email)
    {
        Assert.Equal(new Dictionary<string, string> { ["email"] = ValidationCodes.Format }, Validate(new InviteUserRequest(email, "Ada", "Lovelace")));
    }

    [Fact]
    public void Validate_RefusesAnAddressLongerThanTheIdentityProviderTakes()
    {
        var email = $"{new string('a', 64)}@{new string('b', 186)}.test"; // 256 characters

        Assert.Equal(new Dictionary<string, string> { ["email"] = ValidationCodes.Length }, Validate(new InviteUserRequest(email, "Ada", "Lovelace")));
    }

    [Fact]
    public void Validate_TakesNamesOf100Characters_AndRefusesLonger()
    {
        Assert.Empty(Validate(new InviteUserRequest("ada@example.test", new string('a', 100), new string('b', 100))));
        Assert.Equal(
            new Dictionary<string, string> { ["firstName"] = ValidationCodes.Length, ["lastName"] = ValidationCodes.Length },
            Validate(new InviteUserRequest("ada@example.test", new string('a', 101), new string('b', 101))));
    }

    [Theory]
    [MemberData(nameof(ProhibitedCharacters))]
    public void Validate_RefusesANameWithACharacterTheIdentityProviderRefuses(string character)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["firstName"] = ValidationCodes.Format, ["lastName"] = ValidationCodes.Format },
            Validate(new InviteUserRequest("ada@example.test", $"Ada{character}", $"{character}Lovelace")));
    }

    [Theory]
    [InlineData("Ada\nKing")]
    [InlineData("Ada\tKing")]
    [InlineData("Ada\u0000King")]
    [InlineData("Ada\u2028King")]
    public void Validate_RefusesANameWithALineBreakOrAControlCharacterInside(string name)
    {
        Assert.Equal(new Dictionary<string, string> { ["firstName"] = ValidationCodes.Format }, Validate(new InviteUserRequest("ada@example.test", name, "Lovelace")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("de")]
    [InlineData("FR")]
    [InlineData("fr-HT")]
    public void Validate_RefusesALanguageSgcDoesntHave(string language)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["language"] = IdentityErrors.InvitationLanguageNotSupported },
            Validate(new InviteUserRequest("ada@example.test", "Ada", "Lovelace", language)));
    }

    private static Dictionary<string, string> Validate(InviteUserRequest request)
    {
        var errors = new ValidationErrors();
        new InviteUserRequestValidator().Validate(request, errors);
        return errors.Codes.ToDictionary();
    }
}
